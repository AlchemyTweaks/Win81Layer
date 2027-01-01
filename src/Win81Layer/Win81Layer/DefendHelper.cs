#nullable enable

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Win81Layer;

// --defender add|remove|read <answer> <path>...: one change of what Defender leaves out, in a process of its own with administrator
// rights, on the user's own click and after Windows has asked. It says how it went with its exit code, tells the new list to the
// window that started it, and ends.
internal static class DefendHelper
{
	internal const string Switch = "--defender", Add = "add", Remove = "remove", Read = "read";

	private const string Pipe = "AlchemyDefender.";

	// All names together have to fit on one line for Windows.
	internal const int LineMost = 20000;

	private const int PatienceMs = 60000;

	// What the one who tells needs on the pipe when it is not the user who made it: opening it to write asks for the two Read rights too.
	internal const PipeAccessRights Teller = PipeAccessRights.Write | PipeAccessRights.ReadAttributes | PipeAccessRights.ReadPermissions | PipeAccessRights.Synchronize;

	internal static ProcessStartInfo Line(string what, string answer, string[] paths)
	{
		ProcessStartInfo p = new ProcessStartInfo(ProgramFile.Here) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = Environment.SystemDirectory };
		foreach (string a in new[] { Switch, what, answer }.Concat(paths))
		{
			p.ArgumentList.Add(a);
		}
		return p;
	}

	// Not on the thread of the windows: Windows' own question is on the screen meanwhile.
	internal static DefendSaid Ask(string what, string[] paths)
	{
		SettingsGuard.ThrowIfReadOnly("what Defender leaves out");
		if (paths.Sum(p => p.Length + 3) > LineMost)
		{
			return new DefendSaid(DefendAnswer.Refused, "These are too many at once. Leave out their folder instead, or fewer of them.");
		}
		string name = Pipe + Guid.NewGuid().ToString("N");
		// (an administrator of another name may be the one who says yes)
		PipeSecurity who = new PipeSecurity();
		who.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User!, PipeAccessRights.FullControl, AccessControlType.Allow));
		who.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), Teller, AccessControlType.Allow));
		using NamedPipeServerStream pipe = NamedPipeServerStreamAcl.Create(name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, who);
		using CancellationTokenSource stop = new CancellationTokenSource();
		Task<string> heard = Hear(pipe, stop.Token);
		try
		{
			using Process? p = Process.Start(Line(what, name, paths));
			if (p == null || !p.WaitForExit(PatienceMs))
			{
				return new DefendSaid(DefendAnswer.Silent, Heard: false);
			}
			return Parsed(Enum.IsDefined((DefendAnswer)p.ExitCode) ? (DefendAnswer)p.ExitCode : DefendAnswer.Silent, Text(heard));
		}
		catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
		{
			return new DefendSaid(DefendAnswer.Cancelled);
		}
		finally
		{
			stop.Cancel();
			try { heard.Wait(500); } catch (AggregateException) { }
		}
	}

	private static string? Text(Task<string> heard)
	{
		try
		{
			return heard.Wait(1500) ? heard.Result : null;
		}
		catch (AggregateException)
		{
			return null;
		}
	}

	internal static async Task<string> Hear(NamedPipeServerStream pipe, CancellationToken stop)
	{
		await pipe.WaitForConnectionAsync(stop).ConfigureAwait(false);
		using StreamReader r = new StreamReader(pipe, Encoding.UTF8, false, 4096, leaveOpen: true);
		return await r.ReadToEndAsync(stop).ConfigureAwait(false);
	}

	// One line each: the reason, "l" when the list follows at all, "l" and "h" with a path: in the list, and there before us.
	internal static string Written(DefendSaid said) => string.Join("\n", new[] { "w\t" + said.Why.Replace('\r', ' ').Replace('\n', ' ') }
		.Concat(said.List == null ? Array.Empty<string>() : said.List.Select(p => "l\t" + p).Prepend("l")).Concat((said.Had ?? Array.Empty<string>()).Select(p => "h\t" + p)));

	// text: null or empty when it did not arrive. The answer itself came with the exit code.
	internal static DefendSaid Parsed(DefendAnswer answer, string? text)
	{
		if (string.IsNullOrEmpty(text))
		{
			return new DefendSaid(answer, Heard: false);
		}
		string[] lines = text.Split('\n');
		string[] Of(string what) => lines.Where(l => l.StartsWith(what, StringComparison.Ordinal)).Select(l => l.Substring(what.Length)).ToArray();
		return new DefendSaid(answer, Of("w\t").FirstOrDefault() ?? "", lines.Contains("l") ? Of("l\t") : null, Of("h\t"));
	}

	// ----- in the process of its own

	internal static int Run(string[] args)
	{
		if (args.Length < 3 || args[1] is not (Add or Remove or Read) || !Named(args[2]) || args[1] != Read && args.Length < 4)
		{
			return (int)DefendAnswer.Bad;
		}
		// Defender may not answer at all: nobody waits for this process then, and it must not stay.
		using Timer end = new Timer(delegate { Environment.Exit((int)DefendAnswer.Silent); }, null, PatienceMs - 5000, Timeout.Infinite);
		try
		{
			DefendReal defender = new DefendReal();
			DefendSaid said = args[1] == Read ? Defend.Seen(defender) : Defend.Do(defender, args[1] == Add, args.Skip(3).ToArray(), DefendPlaces.Here);
			Tell(args[2], said);
			return (int)said.Answer;
		}
		catch (Exception ex)
		{
			Logger.Log("Defender: " + (ex.InnerException ?? ex).Message);
			return (int)DefendAnswer.Silent;
		}
	}

	internal static bool Named(string name) => name.Length == Pipe.Length + 32 && name.StartsWith(Pipe, StringComparison.Ordinal) && name.Skip(Pipe.Length).All(char.IsAsciiHexDigitLower);

	internal static void Tell(string name, DefendSaid said)
	{
		try
		{
			// (whoever listens there learns nothing about this process and gets none of its rights)
			using NamedPipeClientStream pipe = new NamedPipeClientStream(".", name, PipeDirection.Out, PipeOptions.None, TokenImpersonationLevel.Anonymous);
			pipe.Connect(2000);
			byte[] b = new UTF8Encoding(false).GetBytes(Written(said));
			pipe.Write(b, 0, b.Length);
			pipe.Flush();
			pipe.WaitForPipeDrain();
		}
		catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException)
		{
			Logger.Log("Defender: the answer did not arrive: " + ex.Message);
		}
	}
}
