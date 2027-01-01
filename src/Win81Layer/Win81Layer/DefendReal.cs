#nullable enable

using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Win81Layer;

// Microsoft Defender itself, through the interface it documents for that: WMI, root\Microsoft\Windows\Defender. Its state everybody
// may read; its list and the changes need administrator rights.
internal sealed class DefendReal : IDefend
{
	private const string Where = @"root\Microsoft\Windows\Defender", Status = "MSFT_MpComputerStatus", Choices = "MSFT_MpPreference";

	// "Normal": it is the antivirus here. Beside another one it is "Passive Mode" or "Not running".
	public bool Works()
	{
		try
		{
			// (its service stands still beside another antivirus: then the slow question is not worth asking)
			if (SvcFacts.Status("WinDefend") is not { State: 4 })
			{
				return false;
			}
			return Wmi.Read(Where, "SELECT AMRunningMode FROM " + Status, "AMRunningMode") as string == "Normal" && Wmi.Read(Where, "SELECT RealTimeProtectionEnabled FROM " + Status, "RealTimeProtectionEnabled") is true;
		}
		catch (Exception ex)
		{
			// (where Defender was taken out of Windows, or its service does not run: the same answer)
			Logger.Log("Defender does not answer: " + (ex.InnerException ?? ex).Message);
			return false;
		}
	}

	public string[]? List()
	{
		object? all = Wmi.Read(Where, "SELECT ExclusionPath FROM " + Choices, "ExclusionPath");
		if (all is null or DBNull)
		{
			return Array.Empty<string>();
		}
		string[] list = (all as IEnumerable)?.Cast<object>().Select(o => o?.ToString() ?? "").Where(s => s.Length > 0).ToArray() ?? Array.Empty<string>();
		// (instead of the list there is a sentence when this user may not see it: "N/A: Must be an administrator to view exclusions")
		return list.Any(s => s.StartsWith("N/A:", StringComparison.OrdinalIgnoreCase)) ? null : list;
	}

	public string Change(bool add, string[] paths)
	{
		SettingsGuard.ThrowIfReadOnly("what Defender leaves out");
		try
		{
			object? said = Call(Where, Choices, add ? "Add" : "Remove", "ExclusionPath", paths, really: true);
			return said is null or DBNull || Convert.ToInt64(said) == 0L ? "" : "error " + Convert.ToInt64(said).ToString("X");
		}
		catch (Exception ex)
		{
			return (ex.InnerException ?? ex).Message.Trim();
		}
	}

	private static object? Of(object on, string what, BindingFlags how, params object[] with) => on.GetType().InvokeMember(what, how, null, on, with);

	// A method of a class itself (not of one thing of its kind) that takes a list of words. really false: everything but the call;
	// then the answer is the list as WMI has taken it.
	internal static object? Call(string where, string kind, string method, string name, string[] words, bool really)
	{
		object? locator = null, service = null, it = null, methods = null, one = null, takes = null, values = null, answer = null;
		try
		{
			locator = Activator.CreateInstance(Type.GetTypeFromProgID("WbemScripting.SWbemLocator") ?? throw new InvalidOperationException("no WMI here"))!;
			service = Of(locator, "ConnectServer", BindingFlags.InvokeMethod, ".", where)!;
			it = Of(service, "Get", BindingFlags.InvokeMethod, kind)!;
			methods = Of(it, "Methods_", BindingFlags.GetProperty)!;
			one = Of(methods, "Item", BindingFlags.InvokeMethod, method)!;
			takes = Of(one, "InParameters", BindingFlags.GetProperty)!;
			values = Of(takes, "SpawnInstance_", BindingFlags.InvokeMethod)!;
			// (a list goes over as one value: an array in an array of arguments)
			Of(values, name, BindingFlags.SetProperty, new object[] { words.Cast<object>().ToArray() });
			if (!really)
			{
				return Of(values, name, BindingFlags.GetProperty);
			}
			answer = Of(it, "ExecMethod_", BindingFlags.InvokeMethod, method, values);
			return answer == null ? null : Of(answer, "ReturnValue", BindingFlags.GetProperty);
		}
		finally
		{
			foreach (object? o in new[] { answer, values, takes, one, methods, it, service, locator })
			{
				if (o != null && Marshal.IsComObject(o))
				{
					Marshal.FinalReleaseComObject(o);
				}
			}
		}
	}
}
