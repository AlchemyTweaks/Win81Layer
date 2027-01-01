#nullable enable

using System;
using System.IO;
using System.Linq;

namespace Win81Layer;

// "Starts by itself" on a real Windows: only in the virtual machine, called by its tests. Windows' own tools say what is there before,
// while it is off, and after it was put back.
internal static class AutoVm
{
	internal static void Run(AppsDiagnostics.Test t, Func<string, string, string> tool)
	{
		const string name = "Alchemy auto test", id = "{0A1C4E11-5D2B-4C7E-9A57-3B1F0E6D2C90}", cv = @"\Software\Microsoft\Windows\CurrentVersion";
		const string run = "HKCU" + cv + @"\Run", once = "HKCU" + cv + @"\RunOnce", approved = "HKCU" + cv + @"\Explorer\StartupApproved\Run", helper = "HKLM" + cv + @"\Explorer\Browser Helper Objects\" + id;
		string Query(string key, string? value = null) => tool("reg.exe", "query \"" + key + "\"" + (value != null ? " /v \"" + value + "\"" : " /s"));
		string Task() => tool("schtasks.exe", "/query /tn \"\\" + name + "\"");
		string Shell(string line) => tool(@"WindowsPowerShell\v1.0\powershell.exe", "-NoProfile -Command \"" + line + "\"");
		string Ties() => Shell("(Get-WmiObject -Namespace root\\subscription -Class __FilterToConsumerBinding | Where-Object { $_.Filter -like '*" + name + "*' } | Measure-Object).Count");
		bool There(string said) => said.StartsWith("0 ", StringComparison.Ordinal);

		string ping = Path.Combine(Environment.SystemDirectory, "PING.EXE");
		AutoPage.QaDisk = new AutoDisk(Path.Combine(t.Out, "auto"));
		ActivityWindow w = new ActivityWindow(AutoPage.Title);
		try
		{
			t.Note(tool("reg.exe", "add " + run + " /v \"" + name + "\" /t REG_EXPAND_SZ /d \"%windir%\\system32\\PING.EXE -n 1 127.0.0.1\" /f"));
			t.Note(tool("reg.exe", "add " + once + " /v \"" + name + "\" /t REG_EXPAND_SZ /d \"%windir%\\system32\\PING.EXE -n 1 127.0.0.1\" /f"));
			t.Note(tool("reg.exe", "add \"" + helper + "\" /ve /d \"" + name + "\" /f"));
			t.Note(tool("reg.exe", "add \"" + helper + "\\below\" /v odd /t REG_BINARY /d 010203 /f"));
			t.Note(tool("schtasks.exe", "/create /tn \"\\" + name + "\" /sc onlogon /tr \"" + ping + " -n 1 127.0.0.1\" /f"));
			t.Note(Shell("$f = Set-WmiInstance -Namespace root\\subscription -Class __EventFilter -Arguments @{Name='" + name + "'; EventNamespace='root\\cimv2'; QueryLanguage='WQL'; Query='SELECT * FROM __InstanceModificationEvent WITHIN 3600 WHERE TargetInstance ISA ''Win32_LocalTime'' AND TargetInstance.Year = 1999'}; $c = Set-WmiInstance -Namespace root\\subscription -Class NTEventLogEventConsumer -Arguments @{Name='" + name + "'; SourceName='" + name + "'; EventID=1; EventType=4; Category=0; NumberOfInsertionStrings=0}; $b = Set-WmiInstance -Namespace root\\subscription -Class __FilterToConsumerBinding -Arguments @{Filter=$f; Consumer=$c}"));

			t.Show(w);
			AutoPage p = w.QaPage<AutoPage>(AutoPage.Title);
			t.Check("everything of this PC is read", t.Until(() => p.QaRead && !p.QaChecking, 90000), $"{p.QaItems.Count()} entries, first {p.QaFirst} ms, all {p.QaAll} ms, looked at {p.QaSigned} ms");
			p.QaOnly("hide", false);

			// Off with our window, a look with Windows' own tool, back, and the same again.
			void Round(string what, Func<AutoItem, bool> which, Func<string> look, Func<string, bool> isOff)
			{
				AutoItem? Now() => p.QaItems.FirstOrDefault(which);
				string before = look();
				if (Now() is not AutoItem i)
				{
					t.Check(what, false, "it is not in the list | " + before);
					return;
				}
				p.QaTurn(i, false);
				if (w.QaAsked.Length > 0)
				{
					t.Note("asked: " + w.QaAsked);
					w.QaAnswer("Switch off");
				}
				bool off = t.Until(() => !p.QaBusy && Now() is { On: false, Mine: true }, 15000);
				string there = look(), said = w.QaFoot;
				if (Now() is { Mine: true } kept)
				{
					p.QaPutBack(kept);
				}
				bool back = t.Until(() => !p.QaBusy && Now() is { On: true, Mine: false }, 15000);
				string after = look();
				t.Check(what, off && isOff(there) && back && after == before, $"off {off}, back {back} | {said} | {w.QaFoot} | {there}" + (after == before ? "" : " | " + before + " | " + after));
			}
			Round("a program at sign-in, with the switch of Windows", i => i.Name == name && i.Where == AutoWhere.SignIn && i.How == AutoHow.Flag, () => Query(run, name) + (There(Query(approved, name)) ? Query(approved, name) : ""), s => s.Contains("REG_BINARY    03", StringComparison.Ordinal) && s.Contains("REG_EXPAND_SZ", StringComparison.Ordinal));
			Round("one that is taken out and kept", i => i.Name == name && i.Where == AutoWhere.SignIn && i.How == AutoHow.Away, () => Query(once, name), s => !There(s));
			Round("a whole key", i => i.Where == AutoWhere.Explorer && i.Place.EndsWith(id, StringComparison.OrdinalIgnoreCase), () => Query(helper), s => !There(s));
			Round("a task", i => i.Where == AutoWhere.Tasks && i.Name == name, Task, s => s.Contains("Disabled", StringComparison.Ordinal));
			Round("what WMI does at an event", i => i.Where == AutoWhere.Wmi && i.Name == name, Ties, s => s.Trim().EndsWith(" 0", StringComparison.Ordinal));
			t.Save(t.Shot(w), "auto");
		}
		finally
		{
			w.Close();
			AutoPage.QaDisk = null;
			t.Note("the ones of the test: " + string.Join(" | ", tool("reg.exe", "delete " + run + " /v \"" + name + "\" /f"), tool("reg.exe", "delete " + once + " /v \"" + name + "\" /f"), tool("reg.exe", "delete \"" + helper + "\" /f"), tool("schtasks.exe", "/delete /tn \"\\" + name + "\" /f"),
				Shell("foreach ($k in '__FilterToConsumerBinding','__EventFilter','NTEventLogEventConsumer') { Get-WmiObject -Namespace root\\subscription -Class $k | Where-Object { $_.__RELPATH -like '*" + name + "*' } | Remove-WmiObject }")));
		}
	}
}
