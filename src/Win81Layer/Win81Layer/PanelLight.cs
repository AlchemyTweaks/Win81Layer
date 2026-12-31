#nullable enable

using System;
using System.Collections;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Win81Layer;

// The screen that is built into a laptop. It takes no orders over its cable like a monitor on a desk does: Windows changes its
// light, and lets programs ask for it through WMI. The keys on the keyboard and Windows' own slider go the same way, so all
// of them show the same number.
internal static class PanelLight
{
	private const string Where = "root\\wmi";

	private static string _asked = "";

	private static bool _is;

	private static long _askedAt;

	private static readonly object Gate = new object();

	// Is this screen ("\\.\DISPLAY1") the laptop's own? Kept for a few seconds: a slider asks at every step.
	internal static bool Is(string device)
	{
		lock (Gate)
		{
			long now = Environment.TickCount64;
			if (_asked != device || now - _askedAt > 5000)
			{
				_is = DisplayNames.BuiltIn(device);
				_asked = device;
				_askedAt = now;
			}
			return _is;
		}
	}

	internal static int Get()
	{
		try
		{
			return Wmi.Read(Where, "SELECT CurrentBrightness FROM WmiMonitorBrightness WHERE Active=TRUE", "CurrentBrightness") is object v ? Math.Clamp(Convert.ToInt32(v), 0, 100) : -1;
		}
		catch (Exception ex)
		{
			Logger.Log("panel brightness: " + (ex.InnerException ?? ex).Message);
			return -1;
		}
	}

	internal static bool Set(int percent)
	{
		try
		{
			return Wmi.Do(Where, "SELECT * FROM WmiMonitorBrightnessMethods WHERE Active=TRUE", "WmiSetBrightness", ("Timeout", 1), ("Brightness", Math.Clamp(percent, 0, 100)));
		}
		catch (Exception ex)
		{
			Logger.Log("panel brightness: " + (ex.InnerException ?? ex).Message);
			return false;
		}
	}
}

// The little of WMI the shell needs, through Windows' own scripting objects: no library to carry along.
internal static class Wmi
{
	private static object? Ask(object on, string what, BindingFlags how, params object[] with) => on.GetType().InvokeMember(what, how, null, on, with);

	private static object? First(string where, string query, out object? service, out object? found)
	{
		Type kind = Type.GetTypeFromProgID("WbemScripting.SWbemLocator") ?? throw new InvalidOperationException("no WMI here");
		object locator = Activator.CreateInstance(kind)!;
		try
		{
			service = Ask(locator, "ConnectServer", BindingFlags.InvokeMethod, ".", where)!;
		}
		finally
		{
			Marshal.FinalReleaseComObject(locator);
		}
		found = Ask(service, "ExecQuery", BindingFlags.InvokeMethod, query)!;
		IEnumerator e = ((IEnumerable)found).GetEnumerator();
		return e.MoveNext() ? e.Current : null;
	}

	private static void Drop(params object?[] all)
	{
		foreach (object? o in all)
		{
			if (o != null && Marshal.IsComObject(o))
			{
				Marshal.FinalReleaseComObject(o);
			}
		}
	}

	// One value of the first thing the question finds; null when it finds nothing.
	internal static object? Read(string where, string query, string value)
	{
		object? service = null, found = null, thing = null;
		try
		{
			thing = First(where, query, out service, out found);
			return thing == null ? null : Ask(thing, value, BindingFlags.GetProperty);
		}
		finally
		{
			Drop(thing, found, service);
		}
	}

	// Calls a method of the first thing the question finds. The values go in by their names: their order is not the same everywhere.
	internal static bool Do(string where, string query, string method, params (string Name, object Value)[] with)
	{
		object? service = null, found = null, thing = null, methods = null, one = null, takes = null, values = null, answer = null;
		try
		{
			thing = First(where, query, out service, out found);
			if (thing == null)
			{
				return false;
			}
			methods = Ask(thing, "Methods_", BindingFlags.GetProperty)!;
			one = Ask(methods, "Item", BindingFlags.InvokeMethod, method)!;
			takes = Ask(one, "InParameters", BindingFlags.GetProperty)!;
			values = Ask(takes, "SpawnInstance_", BindingFlags.InvokeMethod)!;
			foreach ((string name, object value) in with)
			{
				Ask(values, name, BindingFlags.SetProperty, value);
			}
			answer = Ask(thing, "ExecMethod_", BindingFlags.InvokeMethod, method, values);
			return true;
		}
		finally
		{
			Drop(answer, values, takes, one, methods, thing, found, service);
		}
	}
}
