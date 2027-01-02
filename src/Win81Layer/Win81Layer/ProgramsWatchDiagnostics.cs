using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Media;

namespace Win81Layer;

// --appstest <folder> programs: programs that come and go while the shell runs, on folders and a registry key made for the test.
internal static class ProgramsWatchDiagnostics
{
	private static AppEntry A(string name, string? path = null) => new AppEntry { Name = name, LaunchPath = path ?? NativePinSync.AppsFolderPrefix + name.Replace(" ", ""), TileBrush = Brushes.Gray };

	internal static void Run(AppsDiagnostics.Test t)
	{
		List<AppEntry> had = Enumerable.Range(0, 20).Select(i => A("App " + i)).ToList();
		had.Add(A("Desktop", "win81:desktop"));
		had.Add(A("By file", @"C:\Tools\byfile.exe"));
		List<AppEntry> Now(Func<int, bool> keep, params AppEntry[] more) => Enumerable.Range(0, 20).Where(keep).Select(i => A("App " + i)).Concat(more).ToList();

		ProgramsWatch.Change c = ProgramsWatch.Compare(had, Now(_ => true), _ => false)!;
		t.Check("the same programs: nothing came, nothing went, the same objects", c.Came.Count == 0 && c.Gone.Count == 0 && c.List.Count == had.Count && c.List.All(had.Contains));
		c = ProgramsWatch.Compare(had, Now(i => i != 3, A("New one")), _ => false)!;
		t.Check("one came and one went", c.Came.Single().Name == "New one" && c.Gone.Single() == had[3] && c.List.Count == had.Count && !c.List.Contains(had[3]));
		t.Check("what is not of Windows' list stays", c.List.Contains(had[20]) && c.List.Contains(had[21]));
		c = ProgramsWatch.Compare(had, Now(i => i != 3), p => p.EndsWith("App3"))!;
		t.Check("one that the reading left out but that is still there stays", c.Gone.Count == 0 && c.List.Contains(had[3]));
		c = ProgramsWatch.Compare(had, Now(i => i != 3, A("App 3", NativePinSync.AppsFolderPrefix + "other")), _ => true)!;
		t.Check("the same name with another path takes its place", c.Gone.Single() == had[3] && c.Came.Single().LaunchPath.EndsWith("other"));
		c = ProgramsWatch.Compare(had, Now(i => i != 3, A("Another name", had[3].LaunchPath)), _ => true)!;
		t.Check("the same program with another name is shown with the new one", c.Gone.Single() == had[3] && c.Came.Single().Name == "Another name");
		t.Check("half a reading is not believed", ProgramsWatch.Compare(had, Now(i => i < 11), _ => false) == null && ProgramsWatch.Compare(had, new List<AppEntry>(), _ => false) == null);

		string root = Path.Combine(t.Out, "menu"), key = @"Software\AlchemyTest\Packages" + Environment.ProcessId;
		if (Directory.Exists(root))
		{
			Directory.Delete(root, true);
		}
		Directory.CreateDirectory(Path.Combine(root, "Group"));
		string data = Path.Combine(t.Out, "packages of apps");
		Directory.CreateDirectory(Path.Combine(data, "Never opened", "LocalState"));
		using Microsoft.Win32.RegistryKey packages = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(key);
		int reads = 0, asked = 0;
		bool open = false;
		List<string> heard = new List<string>();
		IReadOnlyList<AppEntry> live = had;
		List<AppEntry> Read()
		{
			System.Threading.Interlocked.Increment(ref reads);
			return Now(_ => true, Directory.GetFiles(root, "*.lnk", SearchOption.AllDirectories).Select(f => A(Path.GetFileNameWithoutExtension(f))).Concat(packages.GetSubKeyNames().Select(n => A(n))).Concat(Directory.GetDirectories(data).Skip(1).Select(d => A(Path.GetFileName(d)))).ToArray());
		}
		bool Take(ProgramsWatch.Change x)
		{
			asked++;
			if (open)
			{
				return false;
			}
			live = x.List;
			lock (heard) heard.Add(string.Join(",", x.Came.Select(a => "+" + a.Name).Concat(x.Gone.Select(a => "-" + a.Name)).OrderBy(s => s, StringComparer.Ordinal)));
			return true;
		}
		string Heard() { lock (heard) { string s = string.Join(" ", heard); heard.Clear(); return s; } }
		try
		{
			using (ProgramsWatch w = new ProgramsWatch(new[] { root, Path.Combine(t.Out, "no such folder") }, key, () => live, Read, _ => false, Take, quietMs: 300, lateMs: 600, longestMs: 1500, packageFolders: data))
			{
				t.Rest(900);
				t.Check("nothing changes: nothing is read", reads == 0);
				for (int i = 0; i < 12; i++)
				{
					File.WriteAllText(Path.Combine(root, "Group", $"Tool {i:00}.lnk"), "");
					t.Rest(20);
				}
				t.Until(() => heard.Count > 0);
				string one = Heard();
				t.Check("a setup that writes twelve of them is heard once", one.Split(',').Length == 12 && one.StartsWith("+Tool 00"), one);
				t.Rest(1100);
				t.Check("read once more a little later, and then no more", reads == 2, reads + " readings");
				t.Rest(900);
				t.Check("still no more", reads == 2, reads + " readings");

				File.Delete(Path.Combine(root, "Group", "Tool 03.lnk"));
				File.Move(Path.Combine(root, "Group", "Tool 04.lnk"), Path.Combine(root, "Tool four.lnk"));
				t.Until(() => heard.Count > 0);
				string two = Heard();
				t.Check("one taken off, one with another name", two == "+Tool four,-Tool 03,-Tool 04", two);

				packages.CreateSubKey("Package one").Dispose();
				t.Until(() => heard.Count > 0);
				string three = Heard();
				t.Check("an app package is heard too", three == "+Package one", three);

				t.Rest(1300);
				int quiet = reads;
				Directory.CreateDirectory(Path.Combine(data, "Never opened", "LocalState", "Cache"));
				Directory.CreateDirectory(Path.Combine(data, "Never opened", "TempState"));
				t.Rest(900);
				t.Check("what an app writes in its own folder rings nothing", reads == quiet, reads - quiet + " readings");
				Directory.CreateDirectory(Path.Combine(data, "Second app"));
				t.Until(() => heard.Count > 0);
				string came = Heard();
				t.Rest(1300);
				Directory.Delete(Path.Combine(data, "Second app"));
				t.Until(() => heard.Count > 0);
				string went = Heard();
				t.Check("an app that is not in the registry comes and goes too", came == "+Second app" && went == "-Second app", came + " " + went);

				t.Rest(1300);
				open = true;
				asked = 0;
				Directory.Delete(Path.Combine(root, "Group"), true);
				t.Until(() => asked > 1, 6000);
				t.Check("Start is open: it waits and asks again", asked > 1 && heard.Count == 0, asked + " times");
				open = false;
				t.Until(() => heard.Count > 0, 6000);
				string four = Heard();
				t.Check("and gives the list once it is closed", four.Split(',').Length == 10 && four.Contains("-Tool 11"), four);

				// a setup that never goes quiet
				int before = reads;
				long began = Environment.TickCount64;
				for (int i = 0; i < 40 && reads == before; i++)
				{
					File.WriteAllText(Path.Combine(root, "x" + i + ".tmp"), "");
					t.Rest(100);
				}
				long took = Environment.TickCount64 - began;
				t.Check("a setup that never goes quiet does not keep the list waiting for ever", reads > before && took < 3000, took + " ms");
				t.Rest(1500);

				before = reads;
				w.Ask(50);
				t.Until(() => reads > before);
				t.Check("it can be asked", reads == before + 1);
			}
			int end = reads;
			File.WriteAllText(Path.Combine(root, "after.lnk"), "");
			t.Rest(900);
			t.Check("after the end nothing is read", reads == end);
		}
		finally
		{
			Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(key, false);
			Microsoft.Win32.Registry.CurrentUser.DeleteSubKey(@"Software\AlchemyTest", false);
		}

		// The real list, only read.
		System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
		List<(AppEntry Entry, AppInventory.IShellItem Item)> items = AppInventory.EnumerateAppsFolder();
		List<AppEntry> real = items.Select(i => i.Entry).ToList();
		AppInventory.ReleaseAppsFolderItems(items);
		t.Note($"the real list: {real.Count} in {sw.ElapsedMilliseconds} ms");
		t.Check("a program of the real list is there, a made-up one is not", AppInventory.Exists(real[real.Count / 2].LaunchPath) && !AppInventory.Exists(NativePinSync.AppsFolderPrefix + @"{7C5A40EF-A0FB-4BFC-874A-C0F2E0B9FA8E}\Alchemy\nothing.exe"));
		c = ProgramsWatch.Compare(real, real.Where((_, i) => i % 9 != 0).ToList(), AppInventory.Exists)!;
		t.Check("with a reading that misses some, none of the real ones is lost", c.Gone.Count == 0 && c.List.Count == real.Count, c.Gone.Count + " lost");
	}
}
