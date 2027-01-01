#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;

namespace Win81Layer;

// Part of --appstest <folder> defender: install, update and uninstall. setup.ps1 is read here and never run, not even a part of it:
// what it does is tried in a virtual machine. What can be seen in its text is that no step after the launcher was stopped can end
// it without a way back.
internal static class DefendSetupDiagnostics
{
	internal static void Run(AppsDiagnostics.Test t, Func<bool, System.Threading.ManualResetEventSlim?, string[], IDefend> fake)
	{
		Script(t);
		Stands(t);
		Report(t, fake);
		Before(t, fake);
	}

	private static void Script(AppsDiagnostics.Test t)
	{
		string? path = null;
		for (DirectoryInfo? d = new DirectoryInfo(AppContext.BaseDirectory); d != null && path == null; d = d.Parent)
		{
			path = new[] { Path.Combine(d.FullName, "src", "Setup", "setup.ps1"), Path.Combine(d.FullName, "Setup", "setup.ps1") }.FirstOrDefault(File.Exists);
		}
		if (path == null)
		{
			t.Note("     setup.ps1 is not here (this is not the folder of the source): its checks are left out");
			return;
		}
		string text = File.ReadAllText(path);
		t.Check("setup.ps1 is pure ASCII", File.ReadAllBytes(path).All(b => b is (>= 32 and < 127) or 10 or 13 or 9));
		List<Line> all = Read(text);
		string[] whole = text.Split('\n').Select(l => l.Trim()).Where(l => !l.StartsWith('#')).ToArray();
		t.Check("(the reader of it comes out even)", all.Count > 200 && all[^1].Depth == 0 && all.Any(l => l.In == "Move-Folder") && all.Any(l => l.Safe), all.Count > 0 ? all[^1].Depth.ToString() : "nothing");

		// one place that renames, with several tries
		string[] renames = all.Where(l => Regex.IsMatch(l.Code, @"Rename-Item|Move-Item|\]::Move\(") && !l.Code.Contains(".part") && l.In is not ("Move-Folder" or "Move-Inside")).Select(l => l.Code.Trim()).ToArray();
		t.Check("folders are renamed in one place only", renames.Length == 0, string.Join(" / ", renames));
		string move = Body(all, "Move-Folder"), back = Body(all, "Restore-Before"), undo = Body(all, "Undo-Install"), aside = Body(all, "Get-Aside");
		t.Check("and that tries for some seconds, and says who is in the way", move.Contains("for(") && move.Contains("catch") && move.Contains("$seconds") && move.Contains("Get-InWay"));
		t.Check("one that did not come up goes to a name that is free, whatever an earlier one left", back.Contains("Move-Folder $live (Get-Aside 'bad')") && aside.Contains("Remove-Folder") && aside.Contains("foreach"));

		// from the moment the launcher is stopped to the end of an installation
		int from = all.FindIndex(l => l.In.Length == 0 && l.Code.Contains("Stop-Shell") && !l.Code.StartsWith("function", StringComparison.Ordinal)), to = all.FindIndex(Math.Max(from, 0), l => l.Code.StartsWith("if($Do -eq 'uninstall')", StringComparison.Ordinal));
		const string risky = @"\b(Stop-Shell|Restore-Before|Move-Folder|Get-Aside|Get-Waiting|Copy-Item|Move-Item|New-Item|Set-ItemProperty|Write-Note|Set-LeftOut|Set-DefenderNote|Start-ScheduledTask|Start-Process|Remove-Item|Get-Item)\b";
		string[] loose = from < 0 || to < 0 ? new[] { "not found" } : all.GetRange(from, to - from).Where(l => !l.Safe && Regex.IsMatch(l.Code, risky)).Select(l => l.Code.Trim()).ToArray();
		t.Check("no step after that can end it by itself", loose.Length == 0, Cut(loose));
		loose = all.Where(l => l.In == "Undo-Install" && !l.Safe && Regex.IsMatch(l.Code, risky)).Select(l => l.Code.Trim()).ToArray();
		t.Check("nor one on the way back", undo.Length > 0 && loose.Length == 0, Cut(loose));
		t.Check("no way back without a bar: the version before runs, or Windows' own is shown", undo.Contains("Start-Shell") && Count(undo, "return $false") == 2 && Count(undo, "Show-WindowsBar") == 2 && Count(undo, "return $true") == 1);
		t.Check("what nobody thought of: a bar, and words that stay to be read", Regex.IsMatch(text, @"\ntrap \{[^\n]*\n(?:  [^\n]*\n)*?[^\n]*Show-WindowsBar(?:[^\n]*\n)+?  Done 8 \}"));
		string[] ends = all.Where(l => l.In != "Done" && Regex.IsMatch(l.Code, @"(^|[\s;{])exit\b")).Select(l => l.Code.Trim()).ToArray();
		t.Check("nowhere else the window closes by itself (but behind the other one, which has said it all)", ends.Length == 1 && text.Contains("if($null -eq $code -or $code -eq 0 -or ($code -ge 2 -and $code -le 8)){ exit $code }"), Cut(ends));

		// two windows: the first knows a run that was cut off from one that had said its last words and was closed with its X
		string done = Body(all, "Done");
		t.Check("the last words leave their number before the window waits for Enter", InOrder(done, "WriteAllText($Sign,", "ReadLine()", "Delete($Sign)", "exit $code"), done);
		t.Check("and the window before it looks there before it says that something was cut off", InOrder(text, "-Sign \"{3}\"' -f $PSCommandPath,$Do,$me.User.Value,$last", "Start-Process powershell.exe", "ReadAllText($last)", "exit $code", "was closed before it was done"));
		t.Check("it waits for that window alone, not for what was started there (that can be the launcher)", text.Contains("$p.WaitForExit(500)") && !all.Any(l => Regex.IsMatch(l.Code, @"Start-Process\b.*\s-Wait\b")));

		// while Ctrl+C is off, the console gives Enter without its line feed, and a question would have to be answered twice
		int leaves = to < 0 ? -1 : all.FindIndex(to, l => l.In.Length == 0 && l.Code.Contains("Stop-Shell"));
		Regex question = new Regex(@"(^|[\s;{(=])Ask\s");
		string[] asked = from < 0 || leaves < 0 ? new[] { "not found" } : all.GetRange(from, to - from).Concat(all.Skip(leaves)).Concat(all.Where(l => l.In.Length > 0)).Where(l => question.IsMatch(l.Code)).Select(l => l.Code.Trim()).ToArray();
		t.Check("every question comes before the launcher is stopped", asked.Length == 0 && all.Count(l => question.IsMatch(l.Code)) >= 5, Cut(asked));

		// uninstall: who puts Windows back
		string taking = leaves < 0 ? "" : string.Join("\n", all.Skip(leaves).Select(l => l.Code));
		t.Check("uninstall: the version that stands there puts Windows back, the one aside only when that gave no report", InOrder(taking, "foreach($which in 'live','aside')", "if($which -eq 'aside')", "Get-Waiting", "Restore-Before", "'--put-all-back'", "if(Test-Path -LiteralPath $report)", "break")
			&& Count(taking, "Restore-Before") == 1 && Count(taking, "'--put-all-back'") == 1 && Regex.IsMatch(text, @"foreach\(\$which in 'live','aside'\)\{\n\s+if\(\$which -eq 'aside'\)\{[^\n]*Restore-Before \}\n"));
		t.Check("when neither could, it is not called done, and the one aside is kept for the next time", Regex.IsMatch(text, @"Restore-Before \}\n(?:      [^\n]*\n)+?  catch \{ \$good=\$false; \$blocked=Why \$_ \}\n") && InOrder(taking, "$blocked -and $x -eq $script:aside", "continue", "Remove-Folder $x"));
		t.Check("setup itself does not stand in the launcher's folder, nor start anything there", text.Contains("[Environment]::CurrentDirectory=[Environment]::SystemDirectory") && !text.Contains("-WorkingDirectory $live"));

		// the entry in Installed apps
		string[] gone = whole.Where(l => l.Contains("Remove-Item $listed")).ToArray();
		t.Check("the entry in Installed apps goes only when all is done", gone.Length == 2 && gone.Count(g => g.StartsWith("if($good){", StringComparison.Ordinal)) == 1 && gone.Count(g => g.Contains("is not installed for this user")) == 1, Cut(gone));
		t.Check("otherwise it says so, without the picture that is gone, and the last words name it", text.Contains("DisplayName 'Alchemy Launcher (not finished)'") && text.Contains("Remove-ItemProperty $listed DisplayIcon") && Regex.IsMatch(text, @"run it once more: [^\n]*Installed apps[^\n]*Done 6"));
		foreach (string name in new[] { "Install.cmd", "Uninstall.cmd" })
		{
			string cmd = File.ReadAllText(Path.Combine(Path.GetDirectoryName(path)!, name));
			t.Check(name + " knows where it is before it changes the folder", InOrder(cmd, "\r\nsetlocal\r\nset \"here=%~dp0\"\r\ncd /d \"%windir%\"\r\n", "-File \"%here%setup\\setup.ps1\"") && Count(cmd, "%~dp0") == 1);
			t.Check(name + " stays open when PowerShell could not even begin", Regex.IsMatch(cmd, @"\r\nset r=%errorlevel%\r\nif not %r%==0 if %r% lss 2 pause\r\nexit /b %r%\r\n$") && !Regex.IsMatch(cmd, "[^\r]\n"));
		}
	}

	private static string Cut(string[] lines) => string.Join(" / ", lines.Select(l => l.Length > 90 ? l[..90] : l).Take(6)) + (lines.Length > 6 ? $" and {lines.Length - 6} more" : "");

	private static bool InOrder(string text, params string[] parts)
	{
		int at = 0;
		foreach (string p in parts)
		{
			at = text.IndexOf(p, at, StringComparison.Ordinal);
			if (at < 0)
			{
				return false;
			}
			at += p.Length;
		}
		return true;
	}

	private static int Count(string text, string what) => text.Split(what).Length - 1;

	private static string Body(List<Line> all, string name) => string.Join("\n", all.Where(l => l.In == name).Select(l => l.Code));

	// A piece of the script between two line ends or braces: the function it stands in, and whether a try is around it.
	private sealed record Line(string Code, string In, bool Safe, int Depth);

	// Enough of PowerShell to know which braces are real: comments, both kinds of strings, and what stands in $( ) inside of one.
	private static List<Line> Read(string s)
	{
		List<Line> found = new List<Line>();
		List<string> open = new List<string>();   // what each open brace belongs to: try, fun:<name>, or something else
		int i = 0, start = 0;
		void Piece(int end)
		{
			string code = s[start..end].Trim('\r', '\n');
			if (code.Trim().Length > 0)
			{
				found.Add(new Line(code, open.FirstOrDefault(o => o.StartsWith("fun:", StringComparison.Ordinal))?[4..] ?? "", open.Contains("try"), open.Count));
			}
			start = end;
		}
		void Text()
		{
			for (i++; i < s.Length && s[i] != '"'; i++)
			{
				if (s[i] == '`')
				{
					i++;
				}
				else if (s[i] == '$' && i + 1 < s.Length && s[i + 1] == '(')
				{
					int deep = 0;
					for (i++; i < s.Length; i++)
					{
						if (s[i] == '\'')
						{
							i = s.IndexOf('\'', i + 1);
						}
						else if (s[i] == '"')
						{
							Text();
						}
						else if (s[i] == '(')
						{
							deep++;
						}
						else if (s[i] == ')' && --deep == 0)
						{
							break;
						}
					}
				}
			}
		}
		for (; i < s.Length; i++)
		{
			switch (s[i])
			{
				case '@' when string.CompareOrdinal(s, i, "@'\n", 0, 3) == 0:
					i = s.IndexOf("\n'@", i, StringComparison.Ordinal) + 2;
					break;
				case '#' when i == 0 || char.IsWhiteSpace(s[i - 1]):
					Piece(i);
					i = s.IndexOf('\n', i);
					i = i < 0 ? s.Length : i;
					start = i;
					break;
				case '\'':
					i = s.IndexOf('\'', i + 1);
					break;
				case '"':
					Text();
					break;
				case '{':
					string head = s[start..i];
					Match fun = Regex.Match(head, @"function\s+([\w-]+)[^{]*$");
					Piece(i);
					open.Add(fun.Success ? "fun:" + fun.Groups[1].Value : Regex.IsMatch(head, @"(^|[\s;{}])try\s*$") ? "try" : "other");
					start = i + 1;
					break;
				case '}':
					Piece(i);
					if (open.Count > 0)
					{
						open.RemoveAt(open.Count - 1);
					}
					start = i + 1;
					break;
				case '\n':
					Piece(i);
					break;
			}
		}
		Piece(s.Length);
		found.Add(new Line("", "", false, open.Count));
		return found;
	}

	// A folder somebody stands in cannot be renamed: what stays running must not stand in the launcher's.
	private static void Stands(AppsDiagnostics.Test t)
	{
		const BindingFlags any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly;
		MethodInfo stand = typeof(Program).GetMethod("Stand", any)!, main = typeof(Program).GetMethod("Main", any)!, shell = typeof(App).GetMethod("OnShellStartup", any)!;
		int[] supervisor = Calls(main, stand), own = Calls(shell, stand), mark = Calls(shell, typeof(BootTimeline).GetMethod("Mark", any)!), early = Calls(main, typeof(EarlyShell).GetMethod("Start", any)!), pad = Calls(main, typeof(OwnNotepad).GetMethod("Run", any)!);
		byte[] il = shell.GetMethodBody()!.GetILAsByteArray()!;
		int mutex = mark.FirstOrDefault(at => Enumerable.Range(at - 9, 5).Any(i => il[i] == 0x72 && il[i + 4] == 0x70 && shell.Module.ResolveString(BitConverter.ToInt32(il, i + 1)) == "mutex"));   // (0x72: a text goes to Mark, its two numbers after it)
		t.Check("the supervisor leaves the folder it was started in", supervisor.Length == 1 && early.Length == 1 && supervisor[0] > early[0] && supervisor[0] - early[0] < 24, string.Join(", ", supervisor));
		t.Check("the shell does as soon as it is the one", own.Length == 1 && mutex > 0 && own[0] > mutex && own[0] - mutex < 24, $"{string.Join(", ", own)} after {mutex}");
		int others = new[] { typeof(Program), typeof(App), typeof(OwnNotepad), typeof(ToolRun), typeof(OwnOutside) }.SelectMany(Parts).SelectMany(p => p.GetMethods(any)).Where(m => m != main && m != shell).Sum(m => Calls(m, stand).Length);
		t.Check("nobody else does: a helper is handed names that count from where it was started", others == 0 && pad.Length == 1 && supervisor.Length > 0 && pad[0] < supervisor[0]);

		string was = Environment.CurrentDirectory, here = Path.Combine(t.Out, "stands"), there = Path.Combine(t.Out, "moved");
		try
		{
			Directory.CreateDirectory(here);
			Environment.CurrentDirectory = here;
			bool held = false;
			try { Directory.Move(here, there); } catch (IOException) { held = true; }
			Program.Stand(Environment.SystemDirectory);
			bool left = DefendRules.Same(Environment.CurrentDirectory, Environment.SystemDirectory);
			if (!Directory.Exists(there))
			{
				Directory.Move(here, there);
			}
			t.Check("then the folder can be renamed, and not before", held && left && Directory.Exists(there) && !Directory.Exists(here));
			Program.Stand(here);
			t.Check("a folder that is not there: Windows' own", DefendRules.Same(Environment.CurrentDirectory, Environment.SystemDirectory), Environment.CurrentDirectory);
		}
		finally
		{
			Environment.CurrentDirectory = was;
			foreach (string d in new[] { here, there }.Where(Directory.Exists))
			{
				Directory.Delete(d);
			}
		}
	}

	private static IEnumerable<Type> Parts(Type of) => of.GetNestedTypes(BindingFlags.NonPublic | BindingFlags.Public).SelectMany(Parts).Prepend(of);

	// Where a method calls another one, or hands it on.
	private static int[] Calls(MethodBase from, MethodInfo to)
	{
		byte[] il = from.GetMethodBody()?.GetILAsByteArray() ?? Array.Empty<byte>(), token = BitConverter.GetBytes(to.MetadataToken);
		return Enumerable.Range(1, Math.Max(0, il.Length - 4)).Where(i => i + 4 <= il.Length && il.AsSpan(i, 4).SequenceEqual(token) && (il[i - 1] is 0x28 or 0x6F || i > 1 && il[i - 2] == 0xFE && il[i - 1] == 0x06)).Select(i => i - 1).ToArray();
	}

	// The uninstaller's own part: Defender is asked once, with a limit, and what was not taken back is named.
	private static void Report(AppsDiagnostics.Test t, Func<bool, System.Threading.ManualResetEventSlim?, string[], IDefend> fake)
	{
		const BindingFlags any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly;
		const string a = @"C:\Nowhere\a", b = @"C:\Nowhere\b";
		MethodInfo back = typeof(Defend).GetMethod("PutBack", any)!, limited = typeof(PutAllBack).GetMethod("Defender", any)!, run = typeof(PutAllBack).GetMethod("Run", any)!, write = typeof(AppsKept).GetMethod("Write", any)!;
		MethodBase[] all = Parts(typeof(PutAllBack)).SelectMany(p => p.GetMethods(any)).ToArray();
		t.Check("uninstall asks Defender in one place, the one with the limit", all.Sum(m => Calls(m, back).Length) == 1 && Calls(limited, back).Length == 1, string.Join(", ", all.Where(m => Calls(m, back).Length > 0).Select(m => m.Name)));
		t.Check("and always writes down what is no longer noted", Calls(run, write).Length == 1);
		using System.Threading.ManualResetEventSlim go = new System.Threading.ManualResetEventSlim();
		try
		{
			Defend.Qa = fake(false, go, new[] { a, b });
			Defend.QaReset();
			AppsKept.Set("defender.ours", a);
			AppsKept.Set("defender.maybe", b);
			System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
			string said = "";
			try { said = PutAllBack.Defender(200); } catch (InvalidOperationException ex) { said = ex.Message; }
			t.Check("Defender does not answer: the report is written all the same, with the names", sw.ElapsedMilliseconds < 2000 && said.Contains("does not answer") && said.Contains(a) && said.Contains(b), $"{sw.ElapsedMilliseconds} ms: {said}");
			go.Set();
			t.Check("(it answers later: then ours is taken back)", t.Until(() => Defend.Ours.Length == 0, 8000));
			t.Rest(60);
			AppsKept.Set("defender.maybe", null);
			t.Check("nothing was left out: it is not asked", PutAllBack.Defender(200) == "never changed");
		}
		finally
		{
			go.Set();
			Defend.QaReset();
		}
	}

	// Defender hides its list, and the folder was left out long before us: nobody can know that, so it is not called ours.
	private static void Before(AppsDiagnostics.Test t, Func<bool, System.Threading.ManualResetEventSlim?, string[], IDefend> fake)
	{
		const string a = @"C:\Nowhere\old";
		IDefend f = fake(true, null, new[] { a });
		Defend.Qa = f;
		Defend.QaReset();
		DefendSaid? said = null;
		Defend.Change(true, new[] { a }, s => said = s);
		t.Check("a hidden list: what is left out now is only perhaps ours", t.Until(() => said != null) && said is { Answer: DefendAnswer.Unseen, Heard: true } && Defend.Ours.Length == 0 && Defend.Maybe.SequenceEqual(new[] { a }), $"{said?.Answer}, ours: {string.Join(", ", Defend.Ours)}, perhaps: {string.Join(", ", Defend.Maybe)}");
		string no = "";
		try { no = Defend.PutBack(); } catch (InvalidOperationException ex) { no = ex.Message; }
		t.Check("uninstall names it and leaves it as it is", no.StartsWith("perhaps added here", StringComparison.Ordinal) && no.Contains(a) && DefendDiagnostics.Left(f).SequenceEqual(new[] { a }), no);
		said = null;
		Defend.Change(false, new[] { a }, s => said = s);
		t.Check("taken back by the user's own click it is not noted any more", t.Until(() => said != null) && Defend.Maybe.Length == 0 && DefendDiagnostics.Left(f).Length == 0);
		Defend.QaReset();
	}
}
