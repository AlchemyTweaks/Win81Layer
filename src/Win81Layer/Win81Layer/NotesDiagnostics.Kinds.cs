#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ICSharpCode.AvalonEdit.Document;
using Win32 = Microsoft.Win32;

namespace Win81Layer;

// What the notepad makes of a text: what kind it is, and everything that can be done with that kind, forth and back.
internal static partial class NotesDiagnostics
{
	private const string RegFull = "Windows Registry Editor Version 5.00\r\n\r\n[HKEY_LOCAL_MACHINE\\SYSTEM\\CurrentControlSet\\Control\\PriorityControl]\r\n\"Win32PrioritySeparation\"=dword:00000026\r\n\r\n[HKEY_CURRENT_USER\\Control Panel\\Mouse]\r\n\"MouseSpeed\"=\"0\"\r\n\"SmoothMouseXCurve\"=hex:00,00,00,00,00,00,00,00,c0,cc,0c,00,00,00,00,00,80,99,\\\r\n  19,00,00,00,00,00,40,66,26,00,00,00,00,00,00,33,33,00,00,00,00,00\r\n\"Old\"=-\r\n\r\n[-HKEY_CURRENT_USER\\Software\\Gone]\r\n";

	private static readonly (NotesForm Form, string Name, string Text)[] Samples =
	{
		(NotesForm.Registry, "a whole .reg file", RegFull),
		(NotesForm.Registry, "REGEDIT4", "REGEDIT4\r\n\r\n[HKEY_CURRENT_USER\\Software\\Test]\r\n\"a\"=\"b\"\r\n"),
		(NotesForm.Registry, "only the first line", "Windows Registry Editor Version 5.00\r\n"),
		(NotesForm.Registry, "key and values without the first line", "[HKEY_LOCAL_MACHINE\\SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\Multimedia\\SystemProfile]\n\"NetworkThrottlingIndex\"=dword:ffffffff\n\"SystemResponsiveness\"=dword:00000000"),
		(NotesForm.Registry, "short roots", "[HKLM\\SYSTEM\\CurrentControlSet\\Services\\Tcpip\\Parameters]\n\"TcpTimedWaitDelay\"=dword:1e\n"),
		(NotesForm.Registry, "only values", "\"MenuShowDelay\"=\"0\"\n\"AutoEndTasks\"=\"1\"\n\"ForegroundLockTimeout\"=dword:00000000\n"),
		(NotesForm.Registry, "one value", "\"HwSchMode\"=dword:00000002"),
		(NotesForm.Registry, "only keys that go", "[-HKEY_CLASSES_ROOT\\Directory\\shell\\Old]\n[-HKEY_CLASSES_ROOT\\Drive\\shell\\Old]\n"),
		(NotesForm.Registry, "with remarks", "; less waiting for the menus\n[HKEY_CURRENT_USER\\Control Panel\\Desktop]\n; in thousandths\n\"MenuShowDelay\"=\"0\" ; was 400\n"),
		(NotesForm.Registry, "curly marks from a web page", "[HKEY_CURRENT_USER\\Software\\Test]\n\u201CValue\u201D=dword:00000001\n"),
		(NotesForm.Registry, "Computer in front", "[Computer\\HKEY_CURRENT_USER\\Software\\Test]\n@=\"x\"\n"),

		(NotesForm.Batch, "echo off and more", "@echo off\r\nsetlocal\r\nset \"here=%~dp0\"\r\nif not exist \"%here%out\" mkdir \"%here%out\"\r\nfor %%f in (*.txt) do copy \"%%f\" \"%here%out\" >nul\r\npause\r\n"),
		(NotesForm.Batch, "two lines for reg", "reg add \"HKLM\\SYSTEM\\CurrentControlSet\\Control\\PriorityControl\" /v Win32PrioritySeparation /t REG_DWORD /d 38 /f\r\nreg delete \"HKCU\\Software\\Old\" /f\r\n"),
		(NotesForm.Batch, "one line for reg", "reg add \"HKCU\\Control Panel\\Desktop\" /v MenuShowDelay /t REG_SZ /d 0 /f"),
		(NotesForm.Batch, "powercfg and bcdedit", "powercfg -setactive 8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c\nbcdedit /set disabledynamictick yes\nbcdedit /set useplatformtick yes\n"),
		(NotesForm.Batch, "services", "sc config SysMain start= disabled\nsc stop SysMain\nnet stop wuauserv\n"),
		(NotesForm.Batch, "labels and goto", ":menu\ncls\necho 1. Start\necho 2. End\nset /p c=Choice: \nif \"%c%\"==\"1\" goto start\ngoto menu\n:start\necho on\n"),
		(NotesForm.Batch, "remarks with ::", ":: cleans the folder\n@echo off\ndel /q /f \"%TEMP%\\*.*\"\n"),
		(NotesForm.Batch, "robocopy", "robocopy \"C:\\Data\" \"D:\\Backup\" /MIR /R:1 /W:1 >nul\nif errorlevel 8 exit /b 1\n"),

		(NotesForm.PowerShell, "cmdlets and pipes", "Get-Service | Where-Object { $_.Status -eq 'Running' } | Sort-Object Name | Format-Table -AutoSize\n"),
		(NotesForm.PowerShell, "registry", "$path = 'HKLM:\\SOFTWARE\\Policies\\Microsoft\\Windows\\DataCollection'\nif (-not (Test-Path $path)) { New-Item -Path $path -Force | Out-Null }\nSet-ItemProperty -Path $path -Name AllowTelemetry -Value 0 -Type DWord\n"),
		(NotesForm.PowerShell, "a function", "function Get-Size {\n    param([string]$Path)\n    $sum = (Get-ChildItem $Path -Recurse | Measure-Object Length -Sum).Sum\n    return [math]::Round($sum / 1MB, 1)\n}\n"),
		(NotesForm.PowerShell, "apps away", "Get-AppxPackage *bing* | Remove-AppxPackage\nGet-AppxPackage *zune* | Remove-AppxPackage\n"),
		(NotesForm.PowerShell, "with an error action", "Stop-Service -Name 'DiagTrack' -ErrorAction SilentlyContinue\nSet-Service -Name 'DiagTrack' -StartupType Disabled\n"),
		(NotesForm.PowerShell, "a list and a loop", "$names = @('a', 'b')\nforeach ($n in $names) {\n    Write-Host \"Name: $n\"\n}\n"),

		(NotesForm.Json, "an object", "{\"name\":\"alpha\",\"size\":1.0,\"on\":true}"),
		(NotesForm.Json, "a list", "[1, 2, 3]"),
		(NotesForm.Json, "nested and wide", "{\n  \"a\": {\n    \"b\": [1, 2, {\"c\": null}]\n  }\n}\n"),
		(NotesForm.JsonNotes, "with remarks", "{\n  // the port\n  \"port\": 8080, /* usual */\n  \"host\": \"x\"\n}"),
		(NotesForm.JsonNotes, "a comma at the end", "{\n  \"a\": 1,\n  \"b\": 2,\n}"),
		(NotesForm.JsonLines, "one a line", "{\"t\":1,\"m\":\"a\"}\n{\"t\":2,\"m\":\"b\"}\n{\"t\":3,\"m\":\"c\"}\n"),

		(NotesForm.Xml, "with its first line", "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<root><a x=\"1\">t</a></root>"),
		(NotesForm.Xml, "without", "<Policy Name=\"x\"><Value>1</Value></Policy>"),
		(NotesForm.Xml, "xaml", "<Grid xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\">\n  <Button Width=\"10\" />\n</Grid>"),
		(NotesForm.Html, "a page", "<!DOCTYPE html>\n<html><head><title>Hello</title></head><body><p>x</p></body></html>"),
		(NotesForm.Html, "a piece of one", "<div class=\"a\">\n  <p>Hello<br>there</p>\n  <ul><li>one</li><li>two</li></ul>\n</div>"),
		(NotesForm.Css, "rules", ".card {\n  color: #333;\n  padding: 4px 8px;\n}\n.card:hover { background: red; }\n"),
		(NotesForm.Css, "with a query", "@media (max-width: 600px) {\n  body { margin: 0; font-size: 14px; }\n}\n"),
		(NotesForm.JavaScript, "a function", "const fs = require('fs');\nfunction read(name) {\n  const text = fs.readFileSync(name, 'utf8');\n  console.log(text.length);\n  return text;\n}\n"),
		(NotesForm.JavaScript, "a module", "import { useState } from 'react';\n\nexport default function App() {\n  const [n, setN] = useState(0);\n  return n === 0 ? null : n;\n}\n"),
		(NotesForm.JavaScript, "typescript", "interface User {\n  name: string;\n  age: number;\n}\nconst all: User[] = [];\nall.forEach((u) => {\n  console.log(u.name);\n});\n"),
		(NotesForm.CSharp, "a program", "using System;\n\nnamespace Test;\n\npublic static class Program\n{\n    public static void Main()\n    {\n        Console.WriteLine(\"x\");\n    }\n}\n"),
		(NotesForm.CSharp, "a class", "internal sealed class Item\n{\n\tpublic string Name { get; set; } = \"\";\n\n\tprivate readonly int _n;\n\n\tinternal Item(int n) => _n = n;\n}\n"),
		(NotesForm.Cpp, "c", "#include <stdio.h>\n\nint main(void)\n{\n    printf(\"%d\\n\", 1);\n    return 0;\n}\n"),
		(NotesForm.Cpp, "c++", "#include <vector>\n\nstd::vector<int> all;\nfor (auto x : all) {\n    std::cout << x;\n}\n"),
		(NotesForm.Java, "java", "import java.util.List;\n\npublic class Main {\n    public static void main(String[] args) {\n        System.out.println(\"x\");\n    }\n}\n"),
		(NotesForm.Python, "a script", "import os\nimport sys\n\ndef main():\n    for name in os.listdir('.'):\n        print(name)\n\nif __name__ == '__main__':\n    main()\n"),
		(NotesForm.Python, "a class", "class Point:\n    def __init__(self, x, y):\n        self.x = x\n        self.y = y\n"),
		(NotesForm.Php, "php", "<?php\n$a = 1;\necho $a;\n"),
		(NotesForm.Sql, "a question", "SELECT name, COUNT(*)\nFROM users\nWHERE age > 20\nGROUP BY name\nORDER BY name;\n"),
		(NotesForm.Sql, "a table", "CREATE TABLE users (\n  id INT PRIMARY KEY,\n  name VARCHAR(50) NOT NULL\n);\nINSERT INTO users VALUES (1, 'a');\n"),
		(NotesForm.Yaml, "compose", "version: \"3\"\nservices:\n  web:\n    image: nginx\n    ports:\n      - \"80:80\"\n"),
		(NotesForm.Yaml, "with its mark", "---\nname: test\non: push\njobs:\n  build:\n    runs-on: windows-latest\n"),
		(NotesForm.Toml, "toml", "[package]\nname = \"x\"\nversion = \"1.0\"\n\n[dependencies]\nserde = \"1\"\n"),
		(NotesForm.Ini, "ini", "[Settings]\nWidth=1920\nHeight=1080\nFullscreen=1\n\n[Sound]\nVolume=80\n"),
		(NotesForm.Ini, "ini with remarks", "; my settings\n[Engine]\nr.VSync=0\nr.MaxFPS=240\n"),
		(NotesForm.Csv, "commas", "name,age,city\nAnna,31,Athens\nBen,27,Berlin\nCleo,45,Cairo\n"),
		(NotesForm.Csv, "semicolons", "Datum;Wert;Einheit\n2026-01-01;1,5;ms\n2026-01-02;1,7;ms\n"),
		(NotesForm.Csv, "from a spreadsheet", "Game\tFPS\t1% low\nA\t240\t180\nB\t144\t120\n"),
		(NotesForm.Csv, "two columns", "time,ms\n1,16.6\n2,16.7\n3,16.5\n4,17.1\n"),
		(NotesForm.Csv, "with marks", "\"name\",\"note\",\"n\"\n\"a\",\"x, y\",1\n\"b\",\"z\",2\n"),
		(NotesForm.Markdown, "markdown", "# Title\n\nSome **strong** words and a [link](https://example.com).\n\n## Part\n\n- one\n- two\n"),
		(NotesForm.Markdown, "with code in it", "## Use\n\n```\nreg add \"HKCU\\x\" /f\n```\n\nThat is **all**.\n"),
		(NotesForm.Markdown, "a table", "| a | b |\n|---|---|\n| 1 | `x` |\n"),
		(NotesForm.Diff, "from git", "diff --git a/x.cs b/x.cs\nindex 1..2 100644\n--- a/x.cs\n+++ b/x.cs\n@@ -1,3 +1,3 @@\n a\n-b\n+c\n d\n"),
		(NotesForm.Diff, "plain", "--- old.txt\n+++ new.txt\n@@ -1 +1 @@\n-a\n+b\n"),
		(NotesForm.Log, "with levels", "2026-12-31 12:00:01 INFO  Started\n2026-12-31 12:00:02 WARN  Slow answer\n2026-12-31 12:00:03 ERROR No answer\n"),
		(NotesForm.Log, "in brackets", "[12:00:01] [info] started\n[12:00:02] [error] could not open x.dll\n   at Main()\n[12:00:03] [info] ended\n"),
		(NotesForm.Log, "without levels", "2026-12-31T12:00:01.123Z service started\n2026-12-31T12:00:01.456Z listening on 8080\n2026-12-31T12:00:02.789Z one connection\n"),
		(NotesForm.Log, "a web server", "10.0.0.1 - - [31/Dec/2026:12:00:01 +0000] \"GET / HTTP/1.1\" 200 512\n10.0.0.2 - - [31/Dec/2026:12:00:02 +0000] \"GET /a HTTP/1.1\" 404 12\n"),
		(NotesForm.Log, "syslog", "Dec 31 12:00:01 host kernel: a device came\nDec 31 12:00:02 host kernel: and it went\n"),
		(NotesForm.Log, "levels in front", "INFO: reading the list\nINFO: 20 entries\nERROR: entry 7 is broken\nINFO: done\n"),

		// ----- these are plain, and have to stay so
		(NotesForm.Plain, "prose", "The new front page goes live on the 14th. Anna has the texts, the pictures are still missing, and nobody has looked at the old links yet. We meet again on Monday at ten."),
		(NotesForm.Plain, "prose about programs", "If you want to select something from the list, use the menu. For each of them you can set a name, then call me and I will echo it to the others; do not delete the old ones."),
		(NotesForm.Plain, "greek prose", "Καλημέρα. Το παράθυρο ανοίγει πιο γρήγορα από πριν, όμως το μενού αργεί ακόμα λίγο. Θα το δω αύριο το πρωί.\nΑν θέλεις, στείλε μου τις εικόνες."),
		(NotesForm.Plain, "greek with colons", "Σημείωση: τα κείμενα τα έχει η Μαρία.\nΏρα: 10:30\nΜέρος: στο μικρό γραφείο\n"),
		(NotesForm.Plain, "a mail", "From: Anna <anna@example.com>\nTo: Ben <ben@example.com>\nSubject: the pictures\nDate: Thu, 31 Dec 2026 12:00:00 +0200\n\nHello Ben,\n\ncan you send me the pictures again? The link does not work.\n\nThanks,\nAnna"),
		(NotesForm.Plain, "a letter with a signature", "Hi,\n\nthanks for the quick answer. I will try it tonight.\n\nBest,\nBen\n--\nBen Example\nTel. 210 1234567"),
		(NotesForm.Plain, "shopping", "bread\nmilk\n2 x eggs\ncoffee (the dark one)\n"),
		(NotesForm.Plain, "shopping with colons", "Fruit: apples, pears\nVegetables: onions\nDrinks: water\n"),
		(NotesForm.Plain, "a list with dashes", "- ask for the pictures\n- go through the old links\n- a word to the people who write the newsletter\n"),
		(NotesForm.Plain, "a numbered list", "1. Open the settings\n2. Turn it off\n3. Start again\n"),
		(NotesForm.Plain, "to do with boxes", "[ ] call Anna\n[x] send the bill\n[ ] new mouse\n"),
		(NotesForm.Plain, "a chat", "[12:31] Anna: are you there?\n[12:32] Ben: yes, one moment\n[12:35] Anna: it works now\n[12:36] Ben: good\n"),
		(NotesForm.Plain, "a chat with days", "31/12/2026, 12:31 - Anna: are you there?\n31/12/2026, 12:32 - Ben: yes\n31/12/2026, 12:35 - Anna: it works now\n31/12/2026, 12:36 - Ben: good\n"),
		(NotesForm.Plain, "a path", "C:\\Users\\Public\\Documents\\report.txt"),
		(NotesForm.Plain, "some paths", "C:\\Windows\\System32\\drivers\\etc\\hosts\nC:\\Windows\\System32\\config\nD:\\Games\n"),
		(NotesForm.Plain, "a registry path", "HKEY_LOCAL_MACHINE\\SYSTEM\\CurrentControlSet\\Control\\PriorityControl"),
		(NotesForm.Plain, "a link", "https://learn.microsoft.com/en-us/windows/win32/procthread/scheduling-priorities?view=x#part"),
		(NotesForm.Plain, "some links", "https://example.com/a?x=1&y=2\nhttps://example.com/b\nhttp://example.org/\n"),
		(NotesForm.Plain, "a command in a sentence", "Open the command line and run sfc /scannow, then restart the PC."),
		(NotesForm.Plain, "a cmdlet in a sentence", "You can use Get-Process to see what is running, and Stop-Process when one of them hangs."),
		(NotesForm.Plain, "reg add in a sentence", "With reg add you can write a value, but it is easier in the editor."),
		(NotesForm.Plain, "one word", "ipconfig"),
		(NotesForm.Plain, "one number", "12345678"),
		(NotesForm.Plain, "a list of numbers", "12\n15\n18\n21\n"),
		(NotesForm.Plain, "numbers with commas", "1,200\n3,400\n12,000\n9,100\n"),
		(NotesForm.Plain, "a bracket", "[not sure]"),
		(NotesForm.Plain, "a sentence in brackets", "{something to fill in here}"),
		(NotesForm.Plain, "a hash", "3f2a9c11d0e4b7a65c8890ab12cd34ef"),
		(NotesForm.Plain, "a guid", "{8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c}"),
		(NotesForm.Plain, "ping", "Pinging 1.1.1.1 with 32 bytes of data:\nReply from 1.1.1.1: bytes=32 time=12ms TTL=57\nReply from 1.1.1.1: bytes=32 time=11ms TTL=57\n\nPing statistics for 1.1.1.1:\n    Packets: Sent = 2, Received = 2, Lost = 0 (0% loss),\n"),
		(NotesForm.Plain, "ipconfig", "Windows IP Configuration\n\nEthernet adapter Ethernet:\n\n   Connection-specific DNS Suffix  . : home\n   IPv4 Address. . . . . . . . . . . : 192.168.1.20\n   Subnet Mask . . . . . . . . . . . : 255.255.255.0\n"),
		(NotesForm.Plain, "what a PC has", "CPU: Ryzen 7 9800X3D\nGPU: RTX 4080\nRAM: 32 GB 6000 CL30\nBoard: B850\nWindows: 11 25H2\n"),
		(NotesForm.Plain, "a poem-like text", "over the hill,\nunder the tree,\nbehind the house,\nthere it was\n"),
		(NotesForm.Plain, "a question with code words", "Does anybody know why my function returns null? I import the class and then it is undefined."),
		(NotesForm.Plain, "lyrics-like lines with a colon at the end", "For everyone who asked:\nHere is what I found:\nIt is slower while the window is hidden.\n"),
		(NotesForm.Plain, "equal signs in prose", "a = the old one, b = the new one.\nThe new one is better.\n"),
		(NotesForm.Plain, "opening times", "Monday: 9:00 - 17:00\nTuesday: 9:00 - 17:00\nWednesday: closed\n"),
		(NotesForm.Plain, "a hash before a word", "#windows #tuning #games\nNew video tomorrow!"),
		(NotesForm.Plain, "minutes of a video", "00:00 Intro\n01:12 What it does\n03:40 How to turn it on\n08:05 Results\n"),
		(NotesForm.Plain, "an address", "Anna Example\nMain Street 5\n10557 Athens\n"),
		(NotesForm.Plain, "a sentence with less-than", "<3 this is the best one so far, and x > y for all of them"),
		(NotesForm.Plain, "names with commas", "Anna, Ben, Cleo\nDora, Emil, Fay\nGina, Hans, Ida\n"),
		(NotesForm.Plain, "a heading and a remark", "# only one line with a sign\nand then a text that goes on like any other text."),
		(NotesForm.Plain, "driver versions", "NVIDIA 566.36\nAMD chipset 7.02.13.148\nRealtek 10.72\n"),
		(NotesForm.Plain, "empty", "   \r\n\r\n  "),
	};

	private static void Kinds(AppsDiagnostics.Test t)
	{
		List<string> wrong = new List<string>();
		List<double> times = new List<double>();
		NotesKind.Of(RegFull);
		foreach ((NotesForm form, string name, string text) in Samples)
		{
			long t0 = Stopwatch.GetTimestamp();
			NotesKind.Guess g = NotesKind.Of(text);
			times.Add(Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
			if (g.Form != form)
			{
				wrong.Add($"{form} \"{name}\": {g.Form} {g.Sure:0.00}");
			}
			// the same with the other line ends, and with space around it
			NotesForm other = NotesKind.Of("\r\n" + NotesEnds.Made(text, NotesEnding.Crlf) + "\r\n\r\n").Form;
			if (other != form)
			{
				wrong.Add($"{form} \"{name}\" with other line ends: {other}");
			}
		}
		int plain = Samples.Count(s => s.Form == NotesForm.Plain);
		t.Check("kinds: each sample is known for what it is, and plain stays plain", wrong.Count == 0, $"{Samples.Length} samples, {plain} of them plain; {string.Join("; ", wrong)}");
		t.Check("kinds: enough samples", Samples.Length >= 60 && plain >= 25);
		// pieces of a text that are cut off in the middle, as they come from a page
		int silent = 0, off = 0;
		foreach ((NotesForm form, _, string text) in Samples.Where(s => s.Form != NotesForm.Plain))
		{
			NotesForm half = NotesKind.Of(text.Substring(0, text.Length / 2)).Form;
			silent += half == NotesForm.Plain ? 1 : 0;
			off += half != NotesForm.Plain && NotesKind.Language(half) != NotesKind.Language(form) ? 1 : 0;
		}
		t.Check("kinds: half a text is seldom taken for something else", off <= 3, $"{off} wrong, {silent} silent");
		// each sentence of prose alone, and prose with one line of a program in it
		string prose = string.Join("\n", Samples.Where(s => s.Form == NotesForm.Plain).Select(s => s.Text));
		t.Check("kinds: all the plain ones together are plain", NotesKind.Of(prose).Form == NotesForm.Plain, NotesKind.Of(prose).Form.ToString());
		// long ones
		string line = "2026-12-31 12:34:56.789 [info] something happened\r\n";
		(string Name, string Text, NotesForm Form)[] large =
		{
			("log", string.Concat(Enumerable.Repeat(line, 100_000)), NotesForm.Log), ("json", "{\"all\":[" + string.Join(",", Enumerable.Range(0, 300_000).Select(i => "{\"n\":" + i + ".0}")) + "]}", NotesForm.Json),
			("one line", new string('x', 5_000_000), NotesForm.Plain), ("xml", "<r>" + string.Concat(Enumerable.Repeat("<a b=\"1\">t</a>", 300_000)) + "</r>", NotesForm.Xml),
			("reg", RegFull + string.Concat(Enumerable.Range(0, 50_000).Select(i => "[HKEY_CURRENT_USER\\Software\\T" + i + "]\r\n\"a\"=dword:00000001\r\n\r\n")), NotesForm.Registry), ("prose", string.Concat(Enumerable.Repeat(Samples.First(s => s.Name == "prose").Text + "\r\n", 30_000)), NotesForm.Plain),
			("brackets", new string('[', 3_000_000), NotesForm.Plain), ("signs", string.Concat(Enumerable.Repeat("%\"<$", 1_000_000)), NotesForm.Plain)
		};
		StringBuilder said = new StringBuilder();
		double most = 0.0;
		bool right = true;
		foreach ((string name, string text, NotesForm form) in large)
		{
			double best = 1e9;
			NotesForm f = NotesForm.Plain;
			for (int i = 0; i < 4; i++)
			{
				long t0 = Stopwatch.GetTimestamp();
				f = NotesKind.Of(text).Form;
				best = Math.Min(best, Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
			}
			right &= f == form;
			most = Math.Max(most, best);
			said.Append($"{name} {text.Length / 1e6:0.0} MB {best:0.0} ms{(f == form ? "" : " " + f)}, ");
		}
		times.Sort();
		t.Check("kinds: quick, whatever the size", right && times[times.Count / 2] < 5.0 && most < 20.0, $"usual {times[times.Count / 2]:0.00} ms, the slowest sample {times[^1]:0.0} ms (first use); {said}");
		// whatever comes, it answers
		Random rnd = new Random(11);
		for (int i = 0; i < 4000; i++)
		{
			string s = Samples[rnd.Next(Samples.Length)].Text;
			int a = rnd.Next(s.Length), b = rnd.Next(a, s.Length);
			string broken = s.Substring(0, a) + (i % 2 == 0 ? "" : ((char)rnd.Next(1, 0x2100)).ToString()) + s.Substring(b);
			NotesForm f = NotesKind.Of(broken).Form;
			string language = NotesKind.Language(f);
			NotesKind.Title(language, broken);
			NotesKind.Ending(language, broken);
			Mangle(broken);
		}
		t.Check("kinds: 4,000 broken texts do not trouble it nor any act", true);
	}

	// Every act on any text: none may throw.
	private static void Mangle(string s)
	{
		foreach (Func<string, NotesMade> f in new Func<string, NotesMade>[]
		{
			x => NotesReg.Tidy(x), NotesReg.ToBatch, NotesReg.ToPowerShell, NotesReg.FromBatch, NotesReg.FromPowerShell, NotesJson.Tidy, NotesJson.Flat, NotesJson.Sort, NotesJson.ToList, NotesXml.Tidy, NotesXml.Flat, x => NotesScript.IndentBatch(x), x => NotesScript.IndentShell(x), NotesTable.Align, NotesTable.Tight,
			x => NotesTable.Marked(x, ';'), NotesShape.Once, NotesShape.Full, NotesShape.Trim, NotesShape.Join, NotesShape.Number, NotesShape.From64, NotesShape.FromUrl, NotesShape.FromEscapes, NotesShape.ToDecimal, NotesShape.ToHex, NotesShape.Title
		})
		{
			f(s);
		}
		NotesReg.Check(s, out _);
		NotesReg.Meaning(s);
		NotesScript.CheckBatch(s, out _);
		NotesScript.CheckShell(s, out _);
		NotesTable.Check(s, out _);
		List<NotesTongues.Piece> pieces = new List<NotesTongues.Piece>();
		foreach (string line in s.Split('\n').Take(20))
		{
			foreach (string n in NotesTongues.Names)
			{
				pieces.Clear();
				NotesTongues.Read(n, line, pieces);
				if (pieces.Exists(p => p.At < 0 || p.Length < 0 || p.At + p.Length > line.Length))
				{
					throw new InvalidOperationException(n + " colours outside of the line: " + line);
				}
			}
		}
	}

	// ----- registry files

	private static string N(string? s) => (s ?? "(nothing)").Replace("\r\n", "\n");

	private static bool Twice(Func<string, NotesMade> f, string s) => f(s).Text is string one && f(one).Text == one;

	// What a registry file asks for, in order, whatever it looks like.
	private static string Wishes(string s) => string.Join("\n", RegFile.Parse(s).Wishes.Select(w => $"{w.Path}|{w.Away}|{w.Name}|{w.Value?.Type}|{(w.Value == null ? "" : Convert.ToHexString(w.Value.Data))}"));

	private static void Reg(AppsDiagnostics.Test t)
	{
		const string rough = "; menus\n[HKLM\\SOFTWARE\\Test]\n\n\n\"A\"=dword:1\n  \"B\" = dword:FF ; was 0\n\n\"C\"=hex:1,2, 03,\\\n  4\n@=\"x\"\n[Computer\\HKEY_CURRENT_USER\\Software\\T;est]\n\u201CD\u201D=\"C:\\\\x\"\n\"E\"=-\n; the end\n";
		string tidy = N(NotesReg.Tidy(rough).Text);
		t.Check("reg: tidy", tidy == "Windows Registry Editor Version 5.00\n\n; menus\n[HKEY_LOCAL_MACHINE\\SOFTWARE\\Test]\n\"A\"=dword:00000001\n\"B\"=dword:000000ff ; was 0\n\"C\"=hex:01,02,03,04\n@=\"x\"\n\n[HKEY_CURRENT_USER\\Software\\T;est]\n\"D\"=\"C:\\\\x\"\n\"E\"=-\n; the end\n", tidy.Replace("\n", "\u00B6"));
		t.Check("reg: what is tidy stays as it is", N(NotesReg.Tidy(RegFull).Text) == N(RegFull) && Twice(s => NotesReg.Tidy(s), rough), N(NotesReg.Tidy(RegFull).Text).Replace("\n", "\u00B6"));
		t.Check("reg: a piece gets no first line", N(NotesReg.Tidy("[HKCU\\x]\n\"a\"=dword:2", part: true).Text) == "[HKEY_CURRENT_USER\\x]\n\"a\"=dword:00000002");
		// a real file from Windows' own way of writing: every type, long bytes, odd names
		RegBranch b = new RegBranch("All");
		Random rnd = new Random(3);
		byte[] bytes = new byte[300];
		rnd.NextBytes(bytes);
		foreach (RegVal v in new[] { RegVal.Of("", "default \"here\" \\ there"), RegVal.Of("plain", "C:\\Program Files\\A b\\c.exe \"%1\" & more ^ 100 %"), RegVal.Of("expand", "%SystemRoot%\\x", RegVal.Expand), RegVal.Of("lines", new[] { "one", "two words", "three" }), RegVal.Of("n", 255u), RegVal.Of("large", 0xFFFFFFFFu), RegVal.Of("q", 0x123456789ABCUL), new RegVal("bytes", RegVal.Binary, bytes), new RegVal("none", RegVal.None, new byte[] { 1, 2 }), RegVal.Of("with = and \"", "x"), RegVal.Of("ελληνικά", "καλημέρα"), RegVal.Of("it's", "it's 'so'"), RegVal.Of("empty", ""), RegVal.Of("100%", "a%b%c") })
		{
			b.Put(v);
		}
		b.Subs.Add(new RegBranch("Sub [1]"));
		string full = RegFile.Text("HKEY_CURRENT_USER\\Software\\All", b);
		NotesMade kept = NotesReg.Tidy(full);
		t.Check("reg: tidy means the same as before, and regedit's own file is tidy", Wishes(kept.Text!) == Wishes(full) && N(kept.Text).TrimEnd() == N(full).TrimEnd(), Differs(N(kept.Text), N(full)));
		NotesMade cmd = NotesReg.ToBatch(full), ps = NotesReg.ToPowerShell(full);
		t.Note("     " + N(cmd.Text).Replace("\n", "\n     ")[..Math.Min(1500, N(cmd.Text).Length)]);
		NotesMade fromCmd = NotesReg.FromBatch(cmd.Text!), fromPs = NotesReg.FromPowerShell(ps.Text!);
		// (reg.exe takes what is given for REG_NONE for a text: the one value of that kind is left out, and that is said)
		string sayable = string.Join("\n", Wishes(full).Split('\n').Where(l => !l.Contains("|none|", StringComparison.Ordinal)));
		t.Check("reg: as commands and back", Wishes(fromCmd.Text!) == sayable && cmd.Word is { Length: > 10 } && N(cmd.Text).Contains("REM reg.exe cannot say this: ", StringComparison.Ordinal), $"{cmd.Word} {fromCmd.Word} {Differs(Wishes(fromCmd.Text!), Wishes(full))}");
		t.Check("reg: as PowerShell and back", Wishes(fromPs.Text!) == Wishes(full), $"{ps.Word} {fromPs.Word} {Differs(Wishes(fromPs.Text!), Wishes(full))}");
		string gone = "Windows Registry Editor Version 5.00\n\n; old things\n[-HKEY_CURRENT_USER\\Software\\Gone]\n\n[HKEY_CURRENT_USER\\Software\\Here]\n\"a\"=-\n@=-\n\"b*\"=-\n";
		t.Check("reg: what goes, both ways", Wishes(NotesReg.FromBatch(NotesReg.ToBatch(gone).Text!).Text!) == Wishes(gone) && N(NotesReg.ToBatch(gone).Text).Contains("REM old things\nreg delete \"HKCU\\Software\\Gone\" /f\n", StringComparison.Ordinal) && N(NotesReg.FromBatch(NotesReg.ToBatch(gone).Text!).Text).Contains("; old things\n[-HKEY", StringComparison.Ordinal), N(NotesReg.ToBatch(gone).Text).Replace("\n", "\u00B6") + " " + N(NotesReg.ToPowerShell(gone).Text).Replace("\n", "\u00B6"));
		// commands as people write them
		NotesMade own = NotesReg.FromBatch("@echo off\r\nREM less waiting\r\nREG ADD \"HKCU\\Control Panel\\Desktop\" /v MenuShowDelay /t REG_SZ /d 0 /f >nul 2>&1\r\nreg.exe add HKLM\\SOFTWARE\\X /v Path /t REG_EXPAND_SZ /d \"%%SystemRoot%%\\a\" /f && reg add HKLM\\SOFTWARE\\X /v N /t REG_DWORD /d 0x10 /f\r\nreg add HKLM\\SOFTWARE\\X ^\r\n  /v Two /d \"a b\" /f\r\nreg delete HKLM\\SOFTWARE\\X /v Old /f\r\nsc stop SysMain\r\npause\r\n");
		t.Check("reg: commands as people write them", N(own.Text) == "Windows Registry Editor Version 5.00\n\n; less waiting\n[HKEY_CURRENT_USER\\Control Panel\\Desktop]\n\"MenuShowDelay\"=\"0\"\n\n[HKEY_LOCAL_MACHINE\\SOFTWARE\\X]\n\"Path\"=hex(2):25,00,53,00,79,00,73,00,74,00,65,00,6d,00,52,00,6f,00,6f,00,74,\\\n  00,25,00,5c,00,61,00,00,00\n\"N\"=dword:00000010\n\"Two\"=\"a b\"\n\"Old\"=-\n\n; not understood: sc stop SysMain\n", own.Word + " " + N(own.Text).Replace("\n", "\u00B6"));
		NotesMade shell = NotesReg.FromPowerShell("# telemetry\n$p = 'HKLM:\\SOFTWARE\\Policies\\X'\nIf (!(Test-Path $p)) { New-Item -Path $p -Force | Out-Null }\nSet-ItemProperty -Path $p -Name \"Allow\" -Type DWord -Value 0\nNew-ItemProperty -Path \"$p\\Sub\" -Name B -PropertyType Binary -Value ([byte[]](0x01,0x02)) -Force | Out-Null\nRemove-ItemProperty -Path 'HKCU:\\Software\\Y' -Name 'Z' -ErrorAction SilentlyContinue\nRemove-Item -Path 'HKCU:\\Software\\Old' -Recurse\nSet-ItemProperty -Path $p -Name N -Value (Get-Date).Year\n");
		t.Check("reg: PowerShell as people write it", N(shell.Text) == "Windows Registry Editor Version 5.00\n\n; telemetry\n[HKEY_LOCAL_MACHINE\\SOFTWARE\\Policies\\X]\n\"Allow\"=dword:00000000\n\n[HKEY_LOCAL_MACHINE\\SOFTWARE\\Policies\\X\\Sub]\n\"B\"=hex:01,02\n\n[HKEY_CURRENT_USER\\Software\\Y]\n\"Z\"=-\n\n[-HKEY_CURRENT_USER\\Software\\Old]\n\n; not understood: Set-ItemProperty -Path $p -Name N -Value (Get-Date).Year\n", shell.Word + " " + N(shell.Text).Replace("\n", "\u00B6"));
		t.Check("reg: what has no command in it says so", NotesReg.FromBatch("echo hello").Text == null && NotesReg.FromPowerShell("Get-Process").Text == null);
		// mistakes, each with its line
		(string Line, string Word)[] bad =
		{
			("\"a\"=dword:12345678a", "8 digits"), ("\"a\"=dword:xyz", "digits 0 to 9"), ("\"a\"=text", "quotation marks"), ("\"a=dword:1", "closing quotation"), ("a=dword:1", "stands in quotation"), ("\"a\" dword:1", "= is missing"), ("\"a\"=hex:01,022", "two digits"), ("\"a\"=hex:01 02", "comma is missing"),
			("\"a\"=\"C:\\Games\"", "\\\\"), ("\"a\"=\"b\" c", "follows the text"), ("[HKEY_CURRENT_USER\\x", "closing ]"), ("[HKXX\\x]", "another root"), ("[HKLM\\x]", "whole name"), ("\"a\"=\"b", "closing quotation"), ("\u201Ca\u201D=dword:1", "curly"), ("\"b\"=dword:1\n\"B\"=dword:2", "twice"), ("nonsense", "no key"), ("\"a\"=", "nothing behind")
		};
		List<string> missed = new List<string>();
		foreach ((string line, string word) in bad)
		{
			string text = NotesReg.Head + "\n\n[HKEY_CURRENT_USER\\Software\\T]\n" + line + "\n\"after\"=dword:00000001\n";
			List<NotesFault> f = NotesReg.Check(text, out _);
			if (f.Count != 1 || !f[0].Why.Contains(word, StringComparison.Ordinal) || text.AsSpan(0, f[0].At).Count('\n') != (line.Contains('\n') ? 4 : 3))
			{
				missed.Add(line + " -> " + string.Join(" / ", f.Select(x => x.At + " " + x.Why)));
			}
		}
		t.Check("reg: each mistake is found, in its line, and nothing after it", missed.Count == 0 && NotesReg.Check(RegFull, out string good).Count == 0 && good.Contains("3 keys and 4 values", StringComparison.Ordinal) && NotesReg.Check(full, out _).Count == 0, string.Join("; ", missed));
		t.Check("reg: a value before its key, and no first line", NotesReg.Check("\"a\"=dword:00000001\n", out _).Count == 2);
		t.Check("reg: what a value means", NotesReg.Meaning("\"a\"=dword:00000026") == "38  (0x26)" && NotesReg.Meaning("\"a\"=dword:ffffffff") is { } max && max.Contains("-1", StringComparison.Ordinal) && NotesReg.Meaning("\"Path\"=hex(2):25,00,78,00,25,00,00,00") == "%x%\nREG_EXPAND_SZ" && NotesReg.Meaning("\"q\"=hex(b):0a,00,00,00,00,00,00,00") is { } q && q.StartsWith("10  (0xa)", StringComparison.Ordinal) && NotesReg.Meaning("\"s\"=\"x\"") == null && NotesReg.Meaning("[HKEY_CURRENT_USER]") == null);
		string many = RegFull + string.Concat(Enumerable.Range(0, 20_000).Select(i => "[HKEY_CURRENT_USER\\Software\\T" + i + "]\r\n\"a\"=dword:1\r\n"));
		long t0 = Stopwatch.GetTimestamp();
		NotesReg.Tidy(many);
		double tidied = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
		t0 = Stopwatch.GetTimestamp();
		NotesReg.ToBatch(many);
		t.Note($"     20,000 keys: tidy {tidied:0} ms, as commands {Stopwatch.GetElapsedTime(t0).TotalMilliseconds:0} ms");
	}

	private static string Differs(string a, string b)
	{
		int i = a.AsSpan().CommonPrefixLength(b);
		return i == a.Length && i == b.Length ? "alike" : $"differs at {i}: \"{a.Substring(Math.Max(0, i - 40), Math.Min(120, a.Length - Math.Max(0, i - 40)))}\" and \"{b.Substring(Math.Max(0, i - 40), Math.Min(120, b.Length - Math.Max(0, i - 40)))}\"".Replace("\n", "\u00B6");
	}

	// On a key of its own below HKCU\Software, which goes again at the end.
	private static void UndoFile(AppsDiagnostics.Test t)
	{
		string own = "Software\\Win81LayerNotesTest" + Environment.ProcessId, top = "HKEY_CURRENT_USER\\" + own;
		try
		{
			using (Win32.RegistryKey k = Win32.Registry.CurrentUser.CreateSubKey(own))
			{
				k.SetValue("Number", 5, Win32.RegistryValueKind.DWord);
				k.SetValue("Text", "C:\\old \"place\"");
				k.SetValue("Stays", "untouched");
				k.SetValue("Path", "%TEMP%\\x", Win32.RegistryValueKind.ExpandString);
				using Win32.RegistryKey s = k.CreateSubKey("Whole\\Deep");
				s.SetValue("Lines", new[] { "a", "b" });
				s.SetValue("Bytes", new byte[] { 1, 2, 3 });
			}
			// (texts a registry file only holds as bytes: with line ends of their own, and one without an end)
			RegKeys.Set(top, RegVal.Of("Notice", "one\r\ntwo\rthree\nfour"));
			RegKeys.Set(top, new RegVal("Bare", RegVal.Sz, new byte[] { 0x61, 0 }));
			RegKeys.Set(top + "\\Whole", RegVal.Of("Notice", "one\r\n\r\ntwo"));
			RegBranch before = RegKeys.Branch(top, new List<string>(), out _)!;
			string file = $"{NotesReg.Head}\r\n\r\n[{top}]\r\n\"Number\"=dword:00000009\r\n\"Text\"=\"new\"\r\n\"Path\"=-\r\n\"Notice\"=\"new\"\r\n\"Bare\"=-\r\n\"Fresh\"=\"was not there\"\r\n\r\n[{top}\\New\\Below]\r\n\"x\"=dword:00000001\r\n\r\n[{top}\\New]\r\n\"y\"=\"\"\r\n\r\n[-{top}\\Whole]\r\n\r\n[{top}\\Whole\\Other]\r\n\"z\"=\"\"\r\n\r\n[-{top}\\NeverThere]\r\n";
			NotesMade undo = NotesReg.Undo(file, "now");
			t.Check("undo: reading changes nothing", RegBranch.Same(before, RegKeys.Branch(top, new List<string>(), out _)));
			t.Note("     " + undo.Word + "\n     " + N(undo.Text).Replace("\n", "\n     "));
			// the file and then its undo file, done by hand on this key
			Do(file, top);
			RegBranch changed = RegKeys.Branch(top, new List<string>(), out _)!;
			Do(NotesEnds.Made(undo.Text!, NotesEnding.Crlf), top);   // (as it comes into its tab)
			RegBranch after = RegKeys.Branch(top, new List<string>(), out _)!;
			t.Check("undo: the file and then its undo file leave everything as it was", !RegBranch.Same(before, changed) && RegBranch.Same(before, after), Differs(RegFile.Text(top, after), RegFile.Text(top, before)));
			t.Check("undo: it is a tidy file without mistakes", NotesReg.Check(undo.Text!, out _).Count == 0 && N(NotesReg.Tidy(undo.Text!).Text) == N(undo.Text), Differs(N(NotesReg.Tidy(undo.Text!).Text), N(undo.Text)));
			// through the window
			NotesWindow w = t.Show(NotesWindow.ForTest(StyleKind.Mac, false, restore: false));
			w.QaPage.Pasted(file);
			w.MakeUndo();
			t.Until(() => w.Working.IsCompleted && w.QaTabs.Count == 2, 3000);
			t.Check("undo: in a tab of its own", w.QaTabs.Count == 2 && w.QaTab.Kind == "Registry" && w.QaName.StartsWith("Undo ", StringComparison.Ordinal) && w.QaName.EndsWith(".reg", StringComparison.Ordinal) && w.QaPage.Document.Text.Contains("\"Number\"=dword:00000005\r\n", StringComparison.Ordinal) && w.QaCard.Contains("as they are now", StringComparison.Ordinal), $"{w.QaName}, {w.QaCard}");
			w.QaCrash();
			using CancellationTokenSource stop = new CancellationTokenSource();
			stop.Cancel();
			t.Check("undo: it can be stopped", NotesReg.Undo(file, "now", stop.Token).Text == null && NotesReg.Undo("nothing", "now").Text == null);
		}
		finally
		{
			Win32.Registry.CurrentUser.DeleteSubKeyTree(own, throwOnMissingSubKey: false);
		}
		t.Check("undo: the test key is gone", !RegKeys.Exists(top));

		static void Do(string file, string only)
		{
			foreach (RegFile.Wish w in RegFile.Parse(file).Wishes)
			{
				if (!RegKeys.Below(w.Path, only))
				{
					throw new InvalidOperationException("outside of the test key: " + w.Path);
				}
				using Win32.RegistryKey root = Win32.Registry.CurrentUser.OpenSubKey("Software", writable: true)!;
				string sub = w.Path.Substring("HKEY_CURRENT_USER\\Software\\".Length);
				if (w.Name == null)
				{
					if (w.Away)
					{
						root.DeleteSubKeyTree(sub, throwOnMissingSubKey: false);
					}
					else
					{
						root.CreateSubKey(sub).Dispose();
					}
				}
				else if (w.Value == null)
				{
					RegKeys.Unset(w.Path, w.Name);
				}
				else
				{
					RegKeys.Set(w.Path, w.Value);
				}
			}
		}
	}

	// ----- JSON and XML

	private static void Json(AppsDiagnostics.Test t)
	{
		const string flat = "{\"z\":1.0,\"a\":12345678901234567890123,\"e\":1E+2,\"s\":\"\\u00e9 \\/ x\",\"l\":[],\"o\":{},\"n\":[1,[2,{\"k\":null}]],\"z\":-0}";
		string wide = "{\n  \"z\": 1.0,\n  \"a\": 12345678901234567890123,\n  \"e\": 1E+2,\n  \"s\": \"\\u00e9 \\/ x\",\n  \"l\": [],\n  \"o\": {},\n  \"n\": [\n    1,\n    [\n      2,\n      {\n        \"k\": null\n      }\n    ]\n  ],\n  \"z\": -0\n}";
		t.Check("json: tidy and one line, number for number", NotesJson.Tidy(flat).Text == wide && NotesJson.Flat(wide).Text == flat && Twice(NotesJson.Tidy, flat) && Twice(NotesJson.Flat, wide), NotesJson.Tidy(flat).Text?.Replace("\n", "\u00B6") ?? NotesJson.Tidy(flat).Word);
		const string notes = "{\n    // first\n    \"a\": 1, // behind\n    /* above */\n    \"b\": [1, /* in it */ 2],\n\n    \"c\": {}, // last one\n}\n";
		string tidy = NotesJson.Tidy(notes).Text ?? "";
		t.Check("json: remarks stay, and the space it had", tidy == "{\n    // first\n    \"a\": 1, // behind\n    /* above */\n    \"b\": [\n        1, /* in it */\n        2\n    ],\n    \"c\": {}, // last one\n}\n" || tidy == "{\n    // first\n    \"a\": 1, // behind\n    /* above */\n    \"b\": [\n        1,\n        /* in it */ 2\n    ],\n    \"c\": {}, // last one\n}\n", tidy.Replace("\n", "\u00B6"));
		t.Check("json: tidy with remarks is tidy", Twice(NotesJson.Tidy, notes));
		t.Check("json: what remarks forbid is refused with a word", NotesJson.Flat(notes) is { Text: null, At: > 0, Word.Length: > 20 } && NotesJson.Sort(notes) is { Text: null, At: > 0 });
		t.Check("json: sorted, with the same numbers", NotesJson.Sort("{\"b\":1.50,\"A\":{\"y\":1,\"x\":2},\"a\":[{\"d\":1,\"c\":2}]}").Text == "{\"A\":{\"x\":2,\"y\":1},\"a\":[{\"c\":2,\"d\":1}],\"b\":1.50}" && Twice(NotesJson.Sort, wide), NotesJson.Sort("{\"b\":1.50,\"A\":{\"y\":1,\"x\":2},\"a\":[{\"d\":1,\"c\":2}]}").Text);
		const string lines = "{\"a\": 1}\n{\"a\": 2}\n";
		t.Check("json: one a line stays one a line, or becomes a list", NotesJson.Tidy(lines).Text == "{\"a\":1}\n{\"a\":2}\n" && NotesJson.ToList(lines).Text == "[\n  {\n    \"a\": 1\n  },\n  {\n    \"a\": 2\n  }\n]\n", NotesJson.ToList(lines).Text?.Replace("\n", "\u00B6"));
		(string Text, int At, string Word)[] bad =
		{
			("{\"a\":1,,}", 7, "name"), ("{\"a\" 1}", 5, "colon"), ("{\"a\":1 \"b\":2}", 7, "comma"), ("{'a':1}", 1, "double"), ("{\"a\":01}", 5, "begin with 0"), ("{\"a\":1.}", 5, "number"), ("{\"a\":tru}", 5, "quotation"), ("{\"a\":\"x\ny\"}", 5, "closing"), ("[1,2", 0, "never closed"), ("[1,2}", 4, "expected"), ("{\"a\":1}}", 7, "follow"), ("{\"a\":\"\\q\"}", 6, "means nothing"), ("{\"a\":}", 5, "missing"), ("{a:1}", 1, "name"), ("", 0, "no value"), ("{\"a\":\"\\u12g4\"}", 6, "four digits")
		};
		List<string> missed = bad.Where(b => NotesJson.Check(b.Text) is var m && !(m.Text == null && m.At == b.At && m.Word!.Contains(b.Word, StringComparison.Ordinal))).Select(b => b.Text + " -> " + NotesJson.Check(b.Text).At + " " + NotesJson.Check(b.Text).Word).ToList();
		t.Check("json: each mistake at its place", missed.Count == 0, string.Join("; ", missed));
		// against .NET's own reader: what one takes the other takes, and the values are the same
		Random rnd = new Random(5);
		int same = 0, tried = 0, off = 0;
		string first = "";
		for (int i = 0; i < 6000; i++)
		{
			char[] c = flat.Replace(",\"z\":-0", ",\"y\":-0").ToCharArray();
			for (int k = 0; k < i % 3; k++)
			{
				c[rnd.Next(c.Length)] = "{}[],:\"01.e-\\ntx "[rnd.Next(17)];
			}
			string s = new string(c);
			bool theirs;
			try
			{
				using System.Text.Json.JsonDocument d = System.Text.Json.JsonDocument.Parse(s);
				theirs = true;
			}
			catch (System.Text.Json.JsonException)
			{
				theirs = false;
			}
			NotesMade m = NotesJson.Check(s);
			bool ours = m.Text != null && !m.Word!.Contains("comma with nothing", StringComparison.Ordinal) && NotesJson.Read(s).Tops == 1;
			tried++;
			if (theirs != ours)
			{
				off++;
				first = first.Length == 0 ? s + " " + m.Word : first;
			}
			else if (ours && Same(s, NotesJson.Tidy(s).Text!) is { } alike && alike)
			{
				same++;
			}
			else if (ours && Same(s, NotesJson.Tidy(s).Text!) == false)
			{
				off++;
				first = first.Length == 0 ? "values: " + s : first;
			}
		}
		t.Check("json: agrees with .NET on 6,000 texts", off == 0 && same > 2000, $"{same} good ones with the same values, {off} of {tried} not: {first}");
		string large = "{\"all\":[" + string.Join(",", Enumerable.Range(0, 200_000).Select(i => "{\"n\":" + i + ".0}")) + "]}";
		long t0 = Stopwatch.GetTimestamp();
		string? done = NotesJson.Tidy(large).Text;
		t.Note($"     tidy of {large.Length / 1e6:0.0} MB: {Stopwatch.GetElapsedTime(t0).TotalMilliseconds:0} ms, {done!.Length / 1e6:0.0} MB");

		const string xml = "<?xml version=\"1.0\"?><!-- top --><r a=\"1\"   b='2'><x/><y>text here</y><z><q>1</q><q> </q></z><m>some <b>mixed</b> words</m><c><![CDATA[a < b]]></c></r>";
		string wideXml = "<?xml version=\"1.0\"?>\n<!-- top -->\n<r a=\"1\" b='2'>\n  <x/>\n  <y>text here</y>\n  <z>\n    <q>1</q>\n    <q> </q>\n  </z>\n  <m>some <b>mixed</b> words</m>\n  <c><![CDATA[a < b]]></c>\n</r>";
		t.Check("xml: tidy, with mixed text untouched", NotesXml.Tidy(xml).Text == wideXml && Twice(NotesXml.Tidy, xml), NotesXml.Tidy(xml).Text?.Replace("\n", "\u00B6") ?? NotesXml.Tidy(xml).Word);
		t.Check("xml: one line, and back", NotesXml.Flat(wideXml).Text == xml.Replace("   b", " b") && NotesXml.Tidy(NotesXml.Flat(wideXml).Text!).Text == wideXml, NotesXml.Flat(wideXml).Text);
		NotesMade broken = NotesXml.Check("<r>\r\n  <a></b>\r\n</r>");
		t.Check("xml: a mistake at its place", broken.Text == null && broken.At is >= 9 and <= 14 && broken.Word!.Length > 10, $"{broken.At} {broken.Word}");

		// Null: .NET's own tree cannot hold it (a name twice, a number far too large).
		static bool? Same(string a, string b)
		{
			try
			{
				return System.Text.Json.Nodes.JsonNode.DeepEquals(System.Text.Json.Nodes.JsonNode.Parse(a), System.Text.Json.Nodes.JsonNode.Parse(b));
			}
			catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
			{
				return null;
			}
		}
	}

	// ----- lines, letters, tables, scripts

	private static void Shape(AppsDiagnostics.Test t)
	{
		List<string> bad = new List<string>();
		void Is(string name, NotesMade made, string? wanted)
		{
			if (made.Text != wanted)
			{
				bad.Add(name + ": " + (made.Text ?? "(" + made.Word + ")").Replace("\n", "\u00B6").Replace("\t", "\u2192"));
			}
		}
		Is("sort", NotesShape.Sort("b10\r\nb2\r\na\r\n", false), "a\nb2\nb10\n");
		Is("sort down", NotesShape.Sort("a\nc\nb", true), "c\nb\na");
		Is("reverse", NotesShape.Reverse("1\n2\n3\n"), "3\n2\n1\n");
		Is("once", NotesShape.Once("a\nb\na\n\nb\n\nc"), "a\nb\n\n\nc");
		Is("once, none", NotesShape.Once("a\nb"), null);
		Is("full", NotesShape.Full("a\n\n  \nb\n"), "a\nb\n");
		Is("trim", NotesShape.Trim("a  \n b\t\nc"), "a\n b\nc");
		Is("join", NotesShape.Join("one\n  two\n\nthree\n"), "one two three\n");
		Is("number", NotesShape.Number("a\nb"), "1  a\n2  b");
		Is("upper", NotesShape.Upper("abc ά"), "abc ά".ToUpper());
		Is("lower", NotesShape.Lower("ΟΔΟΣ ΣΟΦΟΣ, ABC"), "οδος σοφος, abc");
		Is("title", NotesShape.Title("the OLD house, ο νέος δρόμος"), "The Old House, Ο Νέος Δρόμος");
		Is("url", NotesShape.ToUrl("a b&c=ä"), "a%20b%26c%3D%C3%A4");
		Is("url back", NotesShape.FromUrl("a%20b%26c%3D%C3%A4"), "a b&c=ä");
		Is("escapes", NotesShape.ToEscapes("a\t\"b\"\\\n"), "a\\t\\\"b\\\"\\\\\\n");
		Is("escapes back", NotesShape.FromEscapes("\"a\\t\\\"b\\\"\\\\\\n\\u0041\\x42\""), "a\t\"b\"\\\nAB");
		Is("hex", NotesShape.ToDecimal("0x1F"), "31");
		Is("hex bare", NotesShape.ToDecimal("ff"), "255");
		Is("hex dword", NotesShape.ToDecimal("dword:00000026"), "38");
		Is("hex in a text", NotesShape.ToDecimal("from 0x10 to 0x20, not 0xzz"), "from 16 to 32, not 0xzz");
		Is("hex none", NotesShape.ToDecimal("hello there"), null);
		Is("to hex", NotesShape.ToHex("255"), "0xff");
		Is("to hex below", NotesShape.ToHex("-1"), "0xffffffff");
		foreach (string s in new[] { "hello", "Καλημέρα \U0001F600\r\nx", "a" })
		{
			Is("64", NotesShape.From64(NotesShape.To64(s, false).Text!), s);
			Is("64 wide", NotesShape.From64(NotesShape.To64(s, true).Text!), s == "a" ? s : s);
			Is("escapes of " + s, NotesShape.FromEscapes(NotesShape.ToEscapes(s + "\n").Text!), s + "\n");
		}
		Is("64 of data", NotesShape.From64(Convert.ToBase64String(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3 })), null);
		Is("64, none", NotesShape.From64("this is not it!"), null);
		t.Check("shape: lines, letters, encodings", bad.Count == 0, string.Join("; ", bad));
		bad.Clear();
		(int words, int letters, int full, int lines) = NotesShape.Count("It's a well-known fact.\r\nΝαι, \U0001F600 2.\r\n");
		t.Check("shape: counted", (words, letters, full, lines) == (7, 32, 27, 3), $"{words} {letters} {full} {lines}");

		const string table = "name,age,note\nAnna,31,\"x, y\"\nBenjamin,7,\n";
		Is("align", NotesTable.Align(table), "name    , age, note\nAnna    , 31 , \"x, y\"\nBenjamin, 7  ,\n");
		Is("and back", NotesTable.Tight(NotesTable.Align(table).Text!), table);
		Is("aligned twice", NotesTable.Align(NotesTable.Align(table).Text!), NotesTable.Align(table).Text);
		Is("semicolons", NotesTable.Marked("a,b;c\n1,2\n", ';'), "a;\"b;c\"\n1;2\n");
		Is("tabs", NotesTable.Marked(table, '\t'), "name\tage\tnote\nAnna\t31\t\"x, y\"\nBenjamin\t7\t\n");
		Is("tabs in columns", NotesTable.Align("a\tlonger\tc\n1\t2\t3\n"), "a   \tlonger  \tc\n1   \t2       \t3\n");
		Is("tabs and back", NotesTable.Tight("a   \tlonger  \tc\n1   \t2       \t3\n"), "a\tlonger\tc\n1\t2\t3\n");
		Is("a field that is not closed", NotesTable.Align("a,b\n\"x,y\n"), null);
		List<NotesFault> uneven = NotesTable.Check("a,b,c\n1,2,3\n1,2\n1,2,3\n", out _);
		t.Check("shape: tables", bad.Count == 0 && uneven.Count == 1 && uneven[0].At == 12, string.Join("; ", bad) + " " + string.Join(",", uneven));
		bad.Clear();

		const string bat = "@echo off\nsetlocal\nfor %%f in (*.txt) do (\nif exist \"%%f\" (\necho %%f ^(here^)\n) else (\necho none\n)\n)\n:end\nif \"%1\"==\"\" goto end\nset \"x=(\"\ncall :sub \"a b\"\ngoto :eof\n:sub\nexit /b 0\n";
		t.Check("shape: a good batch file has no mistakes", NotesScript.CheckBatch(bat, out _) is { Count: 0 }, string.Join("; ", NotesScript.CheckBatch(bat, out _)));
		Is("batch", NotesScript.IndentBatch(bat), "@echo off\nsetlocal\nfor %%f in (*.txt) do (\n    if exist \"%%f\" (\n        echo %%f ^(here^)\n    ) else (\n        echo none\n    )\n)\n:end\nif \"%1\"==\"\" goto end\nset \"x=(\"\ncall :sub \"a b\"\ngoto :eof\n:sub\nexit /b 0\n");
		Is("batch twice", NotesScript.IndentBatch(NotesScript.IndentBatch(bat).Text!), NotesScript.IndentBatch(bat).Text);
		foreach ((string s, string word, int line) in new[] { ("echo a\nif exist x (\necho b\n", "never closed", 1), ("echo a\n)\n", "closes nothing", 1), ("goto nowhere\n:there\n", ":nowhere", 0), ("call :gone\n", ":gone", 0), ("echo a\nset x=\"a\n", "partner", 1), ("set name = 5\n", "space before", 0) })
		{
			List<NotesFault> f = NotesScript.CheckBatch(s, out _);
			if (f.Count != 1 || !f[0].Why.Contains(word, StringComparison.Ordinal) || s.AsSpan(0, f[0].At).Count('\n') != line)
			{
				bad.Add(s.Replace("\n", "\u00B6") + " -> " + string.Join(" / ", f));
			}
		}
		Is("echo off", NotesScript.WithEchoOff("dir\n"), "@echo off\ndir\n");
		t.Check("shape: batch", bad.Count == 0, string.Join("; ", bad));
		bad.Clear();

		const string ps = "function A {\nparam([string]$b)\n# a ( in a remark\nif ($b -eq 'x(') {\nWrite-Host \"a $(Get-Date -f \"yyyy\") }\"\n} else {\n$c = @{\na = 1\n}\n}\n$t = @\"\n  stays ( as it is\n\"@\nGet-Item x |\nSelect-Object Name\n}\n";
		Is("shell", NotesScript.IndentShell(ps), "function A {\n    param([string]$b)\n    # a ( in a remark\n    if ($b -eq 'x(') {\n        Write-Host \"a $(Get-Date -f \"yyyy\") }\"\n    } else {\n        $c = @{\n            a = 1\n        }\n    }\n    $t = @\"\n  stays ( as it is\n\"@\n    Get-Item x |\n        Select-Object Name\n}\n");
		Is("shell twice", NotesScript.IndentShell(NotesScript.IndentShell(ps).Text!), NotesScript.IndentShell(ps).Text);
		foreach ((string s, string word, int line) in new[] { ("a\nif ($x) {\n b\n", "never closed", 1), ("a\n}\n", "closes nothing", 1), ("$a = (1]\n", "expected", 0), ("'abc\nx\n", "closing '", 0), ("$x = \"abc\nx\n", "closing \"", 0), ("Get-Item ` \n  x\n", "behind this `", 0), ("$t = @\"\nabc\n", "no end", 0), ("<# a\nb", "no end", 0) })
		{
			List<NotesFault> f = NotesScript.CheckShell(s, out _);
			if (f.Count < 1 || !f[0].Why.Contains(word, StringComparison.Ordinal) || s.AsSpan(0, f[0].At).Count('\n') != line)
			{
				bad.Add(s.Replace("\n", "\u00B6") + " -> " + string.Join(" / ", f));
			}
		}
		t.Check("shape: PowerShell", bad.Count == 0, string.Join("; ", bad));
	}

	// ----- in the window

	// Kept and brought back: it writes files of its own, so it is not among the parts for this PC.
	private static void Again(AppsDiagnostics.Test t)
	{
		const string json = "{\"b\":1.0,\n\"a\":[1,2]}\n";
		try
		{
			NotesWindow.FolderForTest = Path.Combine(_dir, "kept-kinds");
			NotesWindow k = t.Show(NotesWindow.ForTest(StyleKind.Mac, false));
			k.QaPage.Pasted(json);
			k.QaKeepNow();
			t.Rest(200);
			k.QaCrash();
			k = t.Show(NotesWindow.ForTest(StyleKind.Mac, false));
			t.Until(() => k.QaTab.Reading == null && k.QaTab.Waiting == null && k.QaTab.Length > 0);
			t.Check("paste: what it was is known again the next time", k.QaTab.Kind == "Json" && k.QaPage.Document.Text == json && k.QaPage.Tongue == "Json", k.QaTab.Language);
			k.QaCrash();
		}
		finally
		{
			NotesWindow.FolderForTest = null;
		}
	}

	private static void Paste(AppsDiagnostics.Test t)
	{
		string? was = AppsKept.Get("notes.knows"), tidies = AppsKept.Get("notes.tidies");
		try
		{
			NotesWindow w = t.Show(NotesWindow.ForTest(StyleKind.Mac, false, restore: false));
			NotesEditor e = w.QaPage;
			List<string> changed = new List<string>();
			foreach ((NotesForm form, string name, string text) in Samples.Where(s => s.Text.Trim().Length > 0))
			{
				w.NewTab();
				w.QaPage.Pasted(text);
				string language = NotesKind.Language(form);
				t.Until(() => w.QaTab.Kind == language, 1000);   // (the first time of all it takes longer and comes a moment later)
				if (w.QaPage.Document.Text != text || w.QaTab.Kind != language || w.QaPage.Tongue != language || (w.QaTell.Length > 0) != (language.Length > 0) || w.QaPage.Numbers != (language is not ("" or "MarkDown")))
				{
					changed.Add($"{name}: {w.QaTab.Kind} {w.QaTell} {w.QaPage.Tongue} {(w.QaPage.Document.Text == text ? "" : "changed")}");
				}
				w.QaPage.Undo();
				if (w.QaPage.Document.TextLength != 0)
				{
					changed.Add(name + ": undo");
				}
				w.CloseTab(w.QaTab);
			}
			t.Check("paste: every sample is in the page letter for letter, with its language and its line", changed.Count == 0, string.Join("; ", changed));
			const string json = "{\"b\":1.0,\n\"a\":[1,2]}\n";
			w.NewTab();
			e = w.QaPage;
			e.Pasted(json);
			t.Check("paste: the lines end as they did there", w.QaTab.Ending == NotesEnding.Lf && e.Document.Text == json);
			t.Check("paste: the line says what it is and what can be done", w.QaTell == "JSON" && w.QaTellActs.Length == 2 && w.QaTellActs[0].StartsWith("Tidy", StringComparison.Ordinal), w.QaTell + ": " + string.Join(", ", w.QaTellActs));
			t.Check("paste: the keyboard stays in the text", !w.QaPage.IsKeyboardFocusWithin || Keyboard.FocusedElement is ICSharpCode.AvalonEdit.Editing.TextArea);
			w.QaTellDo(0);
			t.Check("paste: tidy from the line", e.Document.Text == "{\n  \"b\": 1.0,\n  \"a\": [\n    1,\n    2\n  ]\n}\n" && w.QaTell.Length == 0, e.Document.Text.Replace("\n", "\u00B6") + w.QaTell);
			e.Undo();
			t.Check("paste: one step back is what was pasted, two are nothing", e.Document.Text == json && Back(e).Length == 0 && w.QaTab.Ending == NotesEnding.Crlf, e.Document.Text);
			e.Redo();
			e.Redo();
			t.Check("paste: and forth again", e.Document.Text.Contains("    1,\n", StringComparison.Ordinal) && w.QaTab.Ending == NotesEnding.Lf);
			w.CloseTab(w.QaTab);
			w.QaAnswer("Do not save");

			w.NewTab();
			w.QaPage.Pasted("[HKCU\\Software\\T]\r\n\"a\"=dword:1\r\n");
			t.Check("paste: a name and an ending to save it by", w.QaName == "T.reg" && w.QaTab.Name == "T" && w.QaTellActs[1].StartsWith("Save as .reg", StringComparison.Ordinal), w.QaName + " " + string.Join(", ", w.QaTellActs));
			w.QaTellDo(0);
			t.Check("paste: the first line from the line", w.QaPage.Document.Text == NotesReg.Head + "\r\n\r\n[HKCU\\Software\\T]\r\n\"a\"=dword:1\r\n");
			w.QaKey(Key.F, shift: true, alt: true);
			t.Check("paste: Shift+Alt+F", w.QaPage.Document.Text == NotesReg.Head + "\r\n\r\n[HKEY_CURRENT_USER\\Software\\T]\r\n\"a\"=dword:00000001\r\n", w.QaPage.Document.Text);
			w.QaPage.Undo();
			w.QaPage.Undo();
			t.Check("paste: each act is one step", w.QaPage.Document.Text == "[HKCU\\Software\\T]\r\n\"a\"=dword:1\r\n");
			string file = Path.Combine(_dir, "pasted.reg");
			w.QaPage.CaretOffset = w.QaPage.Document.TextLength;
			w.QaPage.Type("\"b\"=\"\u03B1\"");
			w.AskPathForTest = _ => file;
			Task<bool> saved = w.Save(w.QaTab);
			t.Until(() => saved.IsCompleted, 5000);
			byte[] bytes = File.Exists(file) ? File.ReadAllBytes(file) : Array.Empty<byte>();
			t.Check("paste: a registry file with Greek in it is written so that Windows can read it", bytes.Length > 2 && bytes[0] == 0xFF && bytes[1] == 0xFE && RegFile.Decode(bytes) == w.QaPage.Document.Text && w.QaTab.Coding == NotesCoding.Little && w.QaTab.Kind == "Registry", w.QaTab.Coding.Name + " " + w.QaCard);

			// a file with a name keeps what it is
			string txt = Path.Combine(_dir, "named.txt"), cs = Path.Combine(_dir, "named.cs");
			File.WriteAllText(txt, "");
			File.WriteAllText(cs, "");
			_ = w.OpenFile(txt);
			t.Until(() => w.QaTab.Reading == null);
			w.QaPage.Pasted(json);
			bool named = w.QaTab.Kind == "" && w.QaTell.Length == 0 && w.QaPage.Document.Text == json.Replace("\n", "\r\n");
			_ = w.OpenFile(cs);
			t.Until(() => w.QaTab.Reading == null);
			w.QaPage.Pasted(json);
			t.Check("paste: a file with a name keeps its language", named && w.QaTab.Kind == "C#" && w.QaTell.Length == 0, w.QaTab.Kind + w.QaTell);

			// chosen by hand
			w.NewTab();
			w.QaTab.Language = "C#";
			w.QaPage.Pasted(json);
			bool hand = w.QaTab.Kind == "C#" && w.QaTell.Length == 0;
			w.NewTab();
			w.QaTab.Language = "-";
			w.QaPage.Pasted(json);
			t.Check("paste: what the user chose stays", hand && w.QaTab.Kind == "" && w.QaTell.Length == 0);

			// a little in a large one, and one thing after another
			w.NewTab();
			w.QaPage.Pasted(Samples.First(s => s.Name == "prose").Text + "\r\n");
			w.QaPage.Pasted("{\"a\":1}");
			bool little = w.QaTab.Kind == "";
			w.QaPage.SelectAll();
			w.QaPage.Pasted(json);
			bool now = w.QaTab.Kind == "Json";
			w.QaPage.SelectAll();
			w.QaPage.Pasted("Only a few words.");
			t.Check("paste: a small piece changes nothing, a new text does", little && now && w.QaTab.Kind == "", $"{little} {now} {w.QaTab.Kind}");

			// the line goes
			w.NewTab();
			w.QaPage.Pasted(json);
			bool there = w.QaTell.Length > 0;
			w.QaKey(Key.LeftCtrl, ctrl: true);
			bool still = w.QaTell.Length > 0;
			bool taken = w.QaKey(Key.A);
			t.Check("paste: the line goes with the next key and takes none away", there && still && !taken && w.QaTell.Length == 0);
			// a mistake
			w.NewTab();
			w.QaPage.Pasted("{\r\n  \"a\": 1,\r\n  \"b\": x\r\n}");
			w.QaKey(Key.F8);
			t.Check("paste: a mistake with its line and column", w.QaTell.StartsWith("Line 3, column 8: ", StringComparison.Ordinal) && w.QaPage.TextArea.Caret.Line == 3, w.QaTell);
			w.QaKey(Key.A);
			bool stays = w.QaTell.Length > 0;
			t.Check("paste: and it stays until Esc", stays && w.QaKey(Key.Escape) && w.QaTell.Length == 0);

			// turned off, and tidied by itself
			w.QaSet("knows", "0");
			w.NewTab();
			w.QaPage.Pasted(json);
			bool off = w.QaTab.Kind == "" && w.QaTell.Length == 0;
			w.QaSet("knows", null);
			w.QaSet("tidies", "1");
			w.NewTab();
			w.QaPage.Pasted(json);
			bool tidied = w.QaPage.Document.Text.StartsWith("{\n  \"b\": 1.0,\n", StringComparison.Ordinal) && w.QaTell.Contains("tidied", StringComparison.Ordinal);
			w.QaPage.Undo();
			t.Check("paste: turned off, and tidied at once when that is wished", off && tidied && w.QaPage.Document.Text == json, $"{off} {tidied} {w.QaTell}");
			w.QaSet("tidies", null);

			// selection, mixed endings, menus
			w.NewTab("b\na\nc\nz\ny\n");
			w.QaPage.Choose(2, 3);
			Do(w, "Sort and clean up", "Sort, Z to A");
			t.Check("paste: only the lines that are selected, with the endings of the file", w.QaPage.Document.Text == "b\nc\na\nz\ny\n" && w.QaPage.SelectedText == "c\na", w.QaPage.Document.Text.Replace("\n", "\u00B6") + w.QaPage.SelectedText.Replace("\n", "\u00B6"));
			w.NewTab("# x\r\n\r\nsome words\r\n");
			w.QaTab.Language = "MarkDown";
			w.QaPage.CaretOffset = 9;
			w.QaPage.Around("**");
			bool bold = w.QaPage.Document.Text == "# x\r\n\r\n**some** words\r\n";
			w.QaPage.Around("**");
			bool plain = w.QaPage.Document.Text == "# x\r\n\r\nsome words\r\n";
			w.QaPage.Listed(false);
			t.Check("paste: markdown keys", bold && plain && w.QaPage.Document.Text == "# x\r\n\r\n- some words\r\n", w.QaPage.Document.Text);

			// lines with a word, errors of a log
			w.NewTab();
			w.QaPage.Pasted(Samples.First(s => s.Name == "with levels").Text);
			w.QaFind("sta");
			t.Until(() => w.QaHits.Length > 0);
			w.OnlyLines();
			t.Until(() => w.Working.IsCompleted);
			bool only = w.QaPage.Document.Text == "2026-12-31 12:00:01 INFO  Started\n" && w.QaTab.Kind == "Log";
			w.QaCloseBar();
			w.QaTo(w.QaTabs.IndexOf(w.QaTab) - 1);
			Do(w, null, "Errors and warnings in a new tab");
			t.Until(() => w.Working.IsCompleted);
			t.Check("paste: only some lines, in a tab of their own", only && w.QaPage.Document.LineCount == 3 && w.QaPage.Document.Text.Contains("WARN", StringComparison.Ordinal), $"{only} {w.QaPage.Document.Text}");

			// (one value a line: one row more)
			bool Listed(string text)
			{
				w.NewTab().Language = "Json";
				w.QaPage.Put(text);
				return Rows(w.QaKindRows()).Any(m => m.Header is "Entries as one list");
			}
			t.Check("paste: only JSON lines are offered as one list", Listed(string.Concat(Enumerable.Repeat("{\"at\": 1, \"what\": \"something\"}\n", 300))) && !Listed("{\n  \"a\": 1\n}\n"));

			// every row of the menu for every kind can be pressed
			int pressed = 0;
			foreach (string kind in NotesColours.Names.Append("-"))
			{
				NotesTab at = w.NewTab("{\"a\": 1}\r\n");
				at.Language = kind;
				// (what is there for every text: once)
				foreach (MenuItem m in Rows(w.QaKindRows().TakeWhile(x => kind == "-" || x is not MenuItem { Header: "Sort and clean up" })).Where(m => m.IsEnabled && m.Items.Count == 0 && !m.IsCheckable && (string)m.Header is not ("Comment" or "Only lines with\u2026")))
				{
					w.QaTo(w.QaTabs.IndexOf(at));
					m.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
					t.Rest(1);
					pressed++;
				}
				t.Until(() => w.Working.IsCompleted);
				foreach (NotesTab x in w.QaTabs.Skip(1).ToList())
				{
					w.CloseTab(x);
					if (w.QaCard.Contains("Save the changes", StringComparison.Ordinal))
					{
						w.QaAnswer("Do not save");
					}
				}
			}
			t.Check("paste: every row of every kind's menu", pressed > 40, pressed + " pressed");

			// large
			foreach ((string name, string text) in new[] { ("5 MB of log", string.Concat(Enumerable.Repeat("2026-12-31 12:34:56.789 [info] something happened\r\n", 105_000))), ("5 MB in one line", "{\"all\":[" + string.Join(",", Enumerable.Range(0, 400_000).Select(i => "{\"n\":" + i + "}")) + "]}") })
			{
				w.NewTab();
				t.Rest(20);
				long t0 = Stopwatch.GetTimestamp();
				w.QaPage.Pasted(text);
				double put = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
				w.UpdateLayout();
				double shown = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
				long longest = 0L, last = Stopwatch.GetTimestamp();
				t.Until(delegate
				{
					long n = Stopwatch.GetTimestamp();
					longest = Math.Max(longest, n - last);
					last = n;
					return w.QaTab.Kind.Length > 0 && Stopwatch.GetElapsedTime(t0).TotalMilliseconds > shown + 300.0;
				}, 4000);
				double held = longest * 1000.0 / Stopwatch.Frequency;
				string kind = w.QaTab.Kind;
				double acted = 0.0, free = 0.0;
				if (kind == "Json")
				{
					t0 = Stopwatch.GetTimestamp();
					w.Tidy();
					free = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
					t0 = Stopwatch.GetTimestamp();
					NotesMade m = NotesJson.Tidy(text);
					double alone = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
					t0 = last = Stopwatch.GetTimestamp();
					longest = 0L;
					t.Until(delegate
					{
						long n = Stopwatch.GetTimestamp();
						longest = Math.Max(longest, n - last);
						last = n;
						return w.Working.IsCompleted;
					}, 15000);
					t.Note($"     (tidy alone {alone:0} ms, {m.Text!.Length / 1e6:0.0} MB; the window stood for at most {longest * 1000.0 / Stopwatch.Frequency:0} ms)");
					t.Check("paste: tidying it does not hang either", longest * 1000.0 / Stopwatch.Frequency < 4500.0);   // (0.8 s on a quiet PC, for 1.2 million lines)
					acted = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
				}
				t.Check("paste: " + name + " does not hang", put < 1200.0 && shown < 1500.0 && held < 400.0 && kind is "Log" or "Json" && free < 200.0 && (kind == "Log" || w.QaPage.Document.LineCount == 1_200_004), $"{text.Length / 1e6:0.0} MB in {put:0} ms, shown {shown:0} ms, then at most {held:0} ms without an answer, {kind}" + (acted > 0.0 ? $", tidied in {acted:0} ms ({free:0} ms until the window was free), {w.QaPage.Document.LineCount:N0} lines" : ""));
				w.QaPage.Document = new ICSharpCode.AvalonEdit.Document.TextDocument();
			}
			w.QaCrash();
			t.Rest(30);
		}
		finally
		{
			AppsKept.Set("notes.knows", was);
			AppsKept.Set("notes.tidies", tidies);
		}

		static string Back(NotesEditor e)
		{
			e.Undo();
			return e.Document.Text;
		}

		void Do(NotesWindow w, string? sub, string row)
		{
			Rows(w.QaKindRows()).First(m => (string)m.Header == row).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
			t.Rest(20);
		}
	}

	private static IEnumerable<MenuItem> Rows(IEnumerable<object> rows) => rows.OfType<MenuItem>().SelectMany(m => Rows(m.Items.Cast<object>()).Prepend(m));

	// ----- pictures

	private const string LogText = "2026-12-31 12:00:01.204 INFO  Service started, version 4.1\r\n2026-12-31 12:00:01.310 DEBUG Reading C:\\ProgramData\\Example\\settings.json\r\n2026-12-31 12:00:02.871 WARN  The answer took 1,561 ms\r\n2026-12-31 12:00:03.002 INFO  12 devices found\r\n2026-12-31 12:00:04.450 ERROR Could not open \\\\.\\PhysicalDrive3: access denied\r\n    at Example.Disks.Open(String path)\r\n    at Example.Program.Main()\r\n2026-12-31 12:00:04.460 INFO  Going on without it\r\n2026-12-31 12:00:09.118 INFO  Ended\r\n";

	private const string BatText = "@echo off\r\nsetlocal enabledelayedexpansion\r\nrem Turns the power plan to high performance and back\r\n\r\nset \"plan=8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c\"\r\nif /i \"%~1\"==\"back\" goto back\r\n\r\npowercfg /setactive %plan% >nul 2>&1\r\nif errorlevel 1 (\r\n    echo The plan is not there.\r\n    exit /b 1\r\n) else (\r\n    reg add \"HKCU\\Software\\Example\" /v Plan /t REG_SZ /d \"%plan%\" /f >nul\r\n)\r\nfor %%f in (\"%TEMP%\\*.tmp\") do del /q \"%%f\"\r\ngoto :eof\r\n\r\n:back\r\npowercfg /setactive 381b4222-f694-41f0-9685-ff5bb260df2e\r\n";

	private const string JsonText = "{\r\n  \"name\": \"Example\",\r\n  \"version\": \"4.1.0\",\r\n  \"enabled\": true,\r\n  \"limit\": 144.0,\r\n  \"devices\": [\r\n    { \"id\": 1, \"path\": \"\\\\\\\\.\\\\HID1\" },\r\n    { \"id\": 2, \"path\": null }\r\n  ]\r\n}\r\n";

	private static void Small(AppsDiagnostics.Test t)
	{
		TextDocument d = new TextDocument("Windows Registry Editor Version 5.00\r\n\r\n[HKEY_CURRENT_USER\\Software\\Example]\r\n\"Where\"=hex(2):25,00,41,00,\\\r\n  42,00,25,00,\\\r\n  00,00\r\n\"Wait\"=dword:00000026\r\n; only a remark\r\n");
		string?[] hints = Enumerable.Range(1, d.LineCount).Select(n => NotesWindow.Hint(d, n)).ToArray();
		t.Check("small: what a value means, over all of its lines", hints[3] is { } h && h.StartsWith("%AB%\n") && hints[4] == h && hints[5] == h && hints[6] == "38  (0x26)", string.Join(" | ", hints.Skip(3).Take(4).Select(x => x?.Replace("\n", " / "))));
		t.Check("small: and nothing where there is none", hints[0] == null && hints[1] == null && hints[2] == null && hints[7] == null && hints[8] == null);

		const string abc = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";
		NotesWindow w = t.Show(NotesWindow.ForTest(StyleKind.Mac, false, restore: false));
		w.NewTab("abc");
		w.Sum();
		t.Check("small: SHA-256 of a text", t.Until(() => w.QaTell.Contains("SHA-256")) && w.QaTell.Contains(abc) && w.QaPage.Text == "abc", w.QaTell);
		w.NewTab("x abc x");
		w.QaPage.Select(2, 3);
		w.Sum();
		t.Check("small: and of what is selected", t.Until(() => w.QaTell.Contains("selection")) && w.QaTell.Contains(abc), w.QaTell);

		w.NewTab("at ");
		w.QaPage.CaretOffset = 3;
		DateTime before = DateTime.Now;
		w.Now();   // (F5 itself asks for the keyboard in the text, which a test does not take)
		string[] fit = { "at " + before.ToString("g"), "at " + DateTime.Now.ToString("g") };
		t.Check("small: the date and the time", fit.Contains(w.QaPage.Text), w.QaPage.Text);
		w.QaPage.Undo();
		t.Check("small: one step back", w.QaPage.Text == "at ", w.QaPage.Text);
		w.QaPage.CaretOffset = 3;
		w.Guid_();
		t.Check("small: a new GUID", Guid.TryParseExact(w.QaPage.Text.Substring(3), "D", out Guid g) && g != Guid.Empty, w.QaPage.Text);
		w.QaCrash();
	}

	private static void Forms(AppsDiagnostics.Test t)
	{
		string reg = "Windows Registry Editor Version 5.00\r\n\r\n; Less waiting for the menus\r\n[HKEY_CURRENT_USER\\Control Panel\\Desktop]\r\n\"MenuShowDelay\"=\"0\" ; was 400\r\n\"AutoEndTasks\"=\"1\"\r\n\r\n[HKEY_LOCAL_MACHINE\\SYSTEM\\CurrentControlSet\\Control\\PriorityControl]\r\n\"Win32PrioritySeparation\"=dword:00000026\r\n\r\n[HKEY_CURRENT_USER\\Control Panel\\Mouse]\r\n\"SmoothMouseXCurve\"=hex:00,00,00,00,00,00,00,00,c0,cc,0c,00,00,00,00,00,80,99,19,\\\r\n  00,00,00,00,00,40,66,26,00,00,00,00,00,00,33,33,00,00,00,00,00\r\n\"OldValue\"=-\r\n\r\n[-HKEY_CURRENT_USER\\Software\\Example\\Old]\r\n";
		string csv = "Game;Average;1% low;Note\r\nAlpha;241,3;188,0;first run\r\nBeta;144,0;121,7;\r\nGamma;97,5;61,2;with \"DLSS\"\r\n";
		foreach ((string name, string text) in new[] { ("reg", reg), ("batch", BatText), ("json", JsonText), ("log", LogText) })
		{
			Some(t, name is "json" or "reg", (k, g) =>
			{
				NotesWindow w = NotesWindow.ForTest(k, g, restore: false);
				w.QaPage.Pasted(text);
				return w;
			}, w =>
			{
				w.UpdateLayout();
				if (name is "json" or "batch")
				{
					((NotesWindow)w).QaKey(Key.LeftShift);
				}
				else
				{
					((NotesWindow)w).QaKey(Key.A);
				}
				t.Rest(300);
			}, 820.0, 520.0, name);
		}
		Some(t, true, (k, g) =>
		{
			NotesWindow w = NotesWindow.ForTest(k, g, restore: false);
			w.QaPage.Pasted("{\r\n  \"a\": 1,\r\n  \"b\": [1, 2,, 3]\r\n}\r\n");
			return w;
		}, w =>
		{
			((NotesWindow)w).Check();
			t.Rest(300);
		}, 760.0, 420.0, "mistake");
		Some(t, true, (k, g) =>
		{
			NotesWindow w = NotesWindow.ForTest(k, g, restore: false);
			w.QaPage.Pasted(csv);
			w.Tidy();
			return w;
		}, w => t.Rest(300), 760.0, 420.0, "table");
		foreach ((string name, string text) in new[] { ("reg", reg), ("json", JsonText), ("plain", "Only a few words.") })
		{
			Some(t, name == "reg", (k, g) =>
			{
				NotesWindow w = NotesWindow.ForTest(k, g, restore: false);
				w.QaPage.Pasted(text);
				return w;
			}, null, 300.0, 200.0, "menu-" + name);
		}
		t.Check("forms: pictures", true);
		// nothing goes on while the line stands there, nor after it has gone
		NotesWindow q = NotesWindow.ForTest(StyleKind.Mac, false, restore: false);
		q.QaPage.Pasted(reg);
		t.Show(q, 820.0, 520.0);
		t.Rest(700);
		(double n, string what) = QuietCount.During(1000, 1000);
		t.Check("forms: quiet with the line there", q.QaTell.Length > 0 && n < 40.0, $"{n:0} a second: {what}");
		t.Check("forms: the line goes by itself", t.Until(() => q.QaTell.Length == 0, 12000));
		t.Rest(600);
		(n, what) = QuietCount.During(1000, 1000);
		t.Check("forms: quiet after it", n < 40.0, $"{n:0} a second: {what}");
		q.QaCrash();
	}

	// In the Mac look dark and light, and if all, in the others dark. then null: the menu of the kind instead of the window.
	private static void Some(AppsDiagnostics.Test t, bool all, Func<StyleKind, bool, NotesWindow> make, Action<Window>? then, double width, double height, string tag)
	{
		foreach ((StyleKind kind, bool dark) in new[] { (StyleKind.Mac, true), (StyleKind.Mac, false), (StyleKind.Windows11, true), (StyleKind.Windows81, true), (StyleKind.Windows7, true) }.Take(all ? 5 : 2))
		{
			ShellTheme.ForceForTest(dark);
			WindowGlass.Qa = kind == StyleKind.Mac;
			ShellStyle.ForTest = FilesLook.ForTest = kind;
			try
			{
				NotesWindow w = make(kind, kind != StyleKind.Windows81);
				t.Show(w, width, height);
				then?.Invoke(w);
				string name = kind.ToString().ToLowerInvariant() + (dark ? "-dark-" : "-light-") + tag;
				if (then != null)
				{
					if (_draws)
					{
						t.Save(t.Shot(w), name);
					}
				}
				else
				{
					ContextMenu m = w.QaKindMenu();
					TaskbarContextMenu.PrepareForInstantOpen(m);
					System.Windows.Media.Imaging.RenderTargetBitmap b = new System.Windows.Media.Imaging.RenderTargetBitmap(Math.Max(1, (int)Math.Ceiling(m.ActualWidth)), Math.Max(1, (int)Math.Ceiling(m.ActualHeight)), 96.0, 96.0, System.Windows.Media.PixelFormats.Pbgra32);
					b.Render(m);
					if (_draws)
					{
						t.Save(b, name);
					}
				}
				w.QaCrash();
				t.Rest(20);
			}
			finally
			{
				(WindowGlass.Qa, ShellStyle.ForTest, FilesLook.ForTest) = (false, null, null);
			}
		}
		ShellTheme.ForceForTest(true);
	}
}
