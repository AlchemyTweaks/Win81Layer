#nullable enable

using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;

namespace Win81Layer;

// The user's own desktop picture always comes back: every way it could be lost, on two screens that are only thought of.
internal static class OwnArtDiagnostics
{
	internal static void Run(AppsDiagnostics.Test t, string[] ours)
	{
		string home = Path.Combine(t.Out, "own");
		Directory.CreateDirectory(home);
		string Own(int n)
		{
			string file = Path.Combine(home, $"mine{n}.jpg");
			if (!File.Exists(file))
			{
				File.WriteAllBytes(file, new byte[] { 0xFF, 0xD8, 0xFF, (byte)n });
			}
			return file;
		}
		Rectangle first = new Rectangle(0, 0, 1920, 1080), second = new Rectangle(1920, 0, 1920, 1080);
		OwnArt.HomeForTest = home;
		Directory.CreateDirectory(OwnArt.Folder);
		Directory.CreateDirectory(Path.Combine(home, "snapshots"));
		try
		{
			void Try(string name, Action<DesktopWallpaperApi.PretendDesk> before, Action<DesktopWallpaperApi.PretendDesk> middle, Func<DesktopWallpaperApi.PretendDesk, bool> right, bool noteStays = false)
			{
				string note = Path.Combine(OwnArt.Folder, "before.json");
				File.Delete(note);
				File.Delete(Path.Combine(home, "snapshots", "wallpaper.json"));
				using IDisposable _ = DesktopWallpaperApi.Pretend(out DesktopWallpaperApi.PretendDesk desk);
				(desk.On["A"], desk.On["B"]) = (Own(1), Own(2));
				string said = "";
				try
				{
					before(desk);
					middle(desk);
					said = OwnArt.PutBack();
				}
				catch (Exception ex)
				{
					said = "ERROR " + ex.Message;
				}
				t.Check("Your picture: " + name, right(desk) && said.Length == 0 && File.Exists(note) == noteStays, desk.Said + (said.Length > 0 ? " | " + said : "") + (File.Exists(note) ? " | the note stays" : ""));
			}
			bool Back(DesktopWallpaperApi.PretendDesk d, int a, int b) => d.On["A"] == Own(a) && d.On["B"] == Own(b);
			static void Nothing(DesktopWallpaperApi.PretendDesk d)
			{
			}

			Try("one of ours on both screens and back", Nothing, _ => OwnArt.SetFile(ours[0]), d => Back(d, 1, 2));
			Try("only on one screen", Nothing, d => OwnArt.SetFile(ours[0], second), d => Back(d, 1, 2));
			Try("another own one on the second screen in between", Nothing, d => { OwnArt.SetFile(ours[0], first); d.On["B"] = Own(3); OwnArt.SetFile(ours[1]); }, d => Back(d, 1, 3));
			Try("a screen that came later", d => d.Away.Add("B"), d => { OwnArt.SetFile(ours[0]); d.Away.Clear(); OwnArt.SetFile(ours[1]); }, d => Back(d, 1, 2));
			Try("what was chosen since stays", Nothing, d => { OwnArt.SetFile(ours[0]); d.On["B"] = Own(3); }, d => Back(d, 1, 3));
			Try("a screen that is not connected keeps its place in the note", Nothing, d => { OwnArt.SetFile(ours[0]); d.Away.Add("B"); d.TakesAway = false; }, d => d.On["A"] == Own(1) && OwnArt.IsOurs(d.On["B"]), noteStays: true);
			Try("and gets its picture when it is back", Nothing, d => { OwnArt.SetFile(ours[0]); d.Away.Add("B"); d.TakesAway = false; OwnArt.PutBack(); d.TakesAway = true; d.Back("B"); }, d => Back(d, 1, 2));
			Try("the same where ours was set for that screen alone", Nothing, d => { OwnArt.SetFile(ours[1], second); OwnArt.SetFile(ours[0], first); d.Away.Add("B"); d.TakesAway = false; OwnArt.PutBack(); d.TakesAway = true; d.Back("B"); }, d => Back(d, 1, 2));
			Try("three screens: one away, another own picture since, ours on one only", d => d.On["C"] = Own(3), d => { OwnArt.SetFile(ours[0]); d.Away.Add("B"); d.SetWallpaper("C", Own(1)); OwnArt.SetFile(ours[1], first); OwnArt.PutBack(); d.Back("B"); }, d => Back(d, 1, 2) && d.On["C"] == Own(1));
			Try("a way back while a picture is being set waits", Nothing, d => { string no = ""; d.Meanwhile = () => { d.Meanwhile = null; no = System.Threading.Tasks.Task.Run(OwnArt.PutBack).Result; }; OwnArt.SetFile(ours[0]); if (no.Length == 0) { throw new InvalidOperationException("it did not wait"); } }, d => Back(d, 1, 2));
			Try("a screen that is not connected has its own again", Nothing, d => { OwnArt.SetFile(ours[0]); d.Away.Add("B"); }, d => Back(d, 1, 2));
			Try("a screen that is not connected is not taken for the main one", d => { DesktopWallpaperApi.SetOn(new[] { "A" }, Own(1)); d.Away.Add("A"); }, d => OwnArt.SetFile(ours[0], second), d => Back(d, 1, 2) && DesktopWallpaperApi.IdAt(first) == null && DesktopWallpaperApi.PathAt(second) == Own(2));
			Try("nothing of ours on the desktop: the note stays", Nothing, d => { OwnArt.SetFile(ours[0]); (d.On["A"], d.On["B"]) = (Own(3), Own(3)); }, d => Back(d, 3, 3), noteStays: true);
			Try("one colour, both screens", d => { (d.On["A"], d.On["B"]) = ("", ""); d.Colour = 0x203040; }, d => { OwnArt.SetFile(ours[0]); d.Colour = 0; }, d => d.On["A"] == "" && d.On["B"] == "" && d.Colour == 0x203040);
			Try("one colour, and an own picture on the second screen since", d => { (d.On["A"], d.On["B"]) = ("", ""); d.Colour = 0x203040; }, d => { OwnArt.SetFile(ours[0], first); d.On["B"] = Own(3); }, d => d.On["A"].EndsWith("colour-203040.png", StringComparison.Ordinal) && File.Exists(d.On["A"]) && d.On["B"] == Own(3));
			Try("the same where Windows takes none for one screen", d => { (d.On["A"], d.On["B"]) = ("", ""); d.TakesNone = true; }, d => { OwnArt.SetFile(ours[0], first); d.On["B"] = Own(3); }, d => d.On["A"] == "" && d.On["B"] == Own(3));

			Try("one colour on the first screen only", d => { d.On["A"] = ""; d.Colour = 0x203040; }, _ => OwnArt.SetFile(ours[0]), d => d.On["A"].EndsWith("colour-203040.png", StringComparison.Ordinal) && d.On["B"] == Own(2));

			// the picture of Windows 8.1 goes the same way, and a note of an older version is taken over
			string eight = OwnArt.EightPicture, older = Path.Combine(home, "snapshots", "wallpaper.json");
			Directory.CreateDirectory(Path.GetDirectoryName(eight)!);
			Directory.CreateDirectory(Path.GetDirectoryName(older)!);
			File.Copy(Own(1), eight, overwrite: true);
			Try("ours, the one of Windows 8.1, ours again", Nothing, _ => { OwnArt.SetFile(ours[0]); WallpaperModule.Apply(); OwnArt.SetFile(ours[1]); }, d => Back(d, 1, 2));
			void Older(string path) => File.WriteAllText(older, System.Text.Json.JsonSerializer.Serialize(new { WallPaper = path, Style = "10", Tile = "0" }));
			Try("the note of an older version", d => (d.On["A"], d.On["B"]) = (eight, Own(3)), _ => Older(Own(1)), d => Back(d, 1, 3) && !File.Exists(older));
			Try("the note of an older version under one of ours", Nothing, d => { OwnArt.SetFile(ours[0]); Older(ours[0]); d.All(eight); }, d => Back(d, 1, 2) && !File.Exists(older));

			Try("ours over the one of Windows 8.1, noted by the older version", d => { d.All(eight); OwnArt.SetFile(ours[0]); }, d => { NoteEight(); Older(Own(1)); }, d => Back(d, 1, 1) && !File.Exists(older));
			Try("the same, and another of ours first", d => { d.All(eight); OwnArt.SetFile(ours[0]); }, d => { NoteEight(); Older(Own(1)); OwnArt.SetFile(ours[1]); }, d => Back(d, 1, 1) && !File.Exists(older));
			void NoteEight() => File.WriteAllText(Path.Combine(OwnArt.Folder, "before.json"), System.Text.Json.JsonSerializer.Serialize(new DesktopWallpaperSnapshot { Monitors = { new MonitorWallpaper { MonitorId = "A", Path = eight }, new MonitorWallpaper { MonitorId = "B", Path = eight } }, Position = 4 }));
			Try("a damaged older note does not stand in the way", Nothing, _ => { OwnArt.SetFile(ours[0]); File.WriteAllText(older, ""); }, d => Back(d, 1, 2) && !File.Exists(older));
			Try("a damaged older note, and another of ours", Nothing, d => { OwnArt.SetFile(ours[0]); d.On["B"] = Own(3); File.WriteAllText(older, "[1]"); OwnArt.SetFile(ours[1]); }, d => Back(d, 1, 3) && !File.Exists(older));
			Try("an older note nobody needs", Nothing, _ => Older(Own(3)), d => Back(d, 1, 2) && !File.Exists(older) && !OwnArt.CanPutBack);
			Try("a picture chosen since is not pushed aside on a screen that is away", Nothing, d => { OwnArt.SetFile(ours[0]); d.All(Own(3)); d.Away.Add("B"); OwnArt.SetFile(ours[1]); }, d => { d.Back("B"); return Back(d, 3, 3); });
			Try("a screen away at the click and at the way back", d => { d.All(Own(1)); d.Away.Add("B"); }, _ => OwnArt.SetFile(ours[0]), d => { d.Back("B"); return Back(d, 1, 1); });
			Try("one colour on a screen that is away", d => { d.On["B"] = ""; d.Colour = 0x203040; }, d => { OwnArt.SetFile(ours[0]); d.Away.Add("B"); }, d => { d.Back("B"); return d.On["A"] == Own(1) && d.On["B"].EndsWith("colour-203040.png", StringComparison.Ordinal); });
			string Passing(DesktopWallpaperApi.PretendDesk d)
			{
				string mine = Path.Combine(home, "passing.jpg");
				File.Copy(Own(1), mine, overwrite: true);
				d.Cached[mine] = Own(3);
				return mine;
			}
			bool Spared(string file) => file.StartsWith(OwnArt.UserFolder, StringComparison.OrdinalIgnoreCase) && File.Exists(file) && File.ReadAllBytes(file)[3] == 3;
			Try("its file goes away and a screen came later", d => { d.All(Passing(d)); d.Away.Add("B"); }, d => { OwnArt.SetFile(ours[0]); File.Delete(Path.Combine(home, "passing.jpg")); d.Back("B"); d.On["B"] = ours[0]; }, d => Spared(d.On["A"]) && Spared(d.On["B"]));
			Try("a good copy stays when no new one can be made", d => d.On["A"] = Passing(d), d => { OwnArt.SetFile(ours[0], second); d.Cached.Clear(); OwnArt.SetFile(ours[1], second); File.Delete(Path.Combine(home, "passing.jpg")); OwnArt.SetFile(ours[0]); }, d => Spared(d.On["A"]) && d.On["B"] == Own(2));
			using (DesktopWallpaperApi.Pretend(out DesktopWallpaperApi.PretendDesk desk))
			{
				File.Delete(Path.Combine(OwnArt.Folder, "before.json"));
				(desk.On["A"], desk.On["B"]) = (Path.Combine(home, "gone.jpg"), Own(2));
				string all = OwnArt.SetFile(ours[0]);
				bool same = desk.On["A"].EndsWith("gone.jpg", StringComparison.Ordinal) && desk.On["B"] == Own(2);
				string one = OwnArt.SetFile(ours[0], second);
				t.Check("Your picture: one that cannot be kept is not covered", all.Length > 0 && same && one.Length == 0 && OwnArt.IsOurs(desk.On["B"]), all + " | " + one);
			}
			using (DesktopWallpaperApi.Pretend(out DesktopWallpaperApi.PretendDesk desk))
			{
				(desk.On["A"], desk.On["B"]) = (Own(1), Own(2));
				string note = Path.Combine(OwnArt.Folder, "before.json");
				File.Delete(note);
				OwnArt.SetFile(ours[0]);
				desk.On["B"] = Own(3);
				string said;
				using (new FileStream(note, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
				{
					said = OwnArt.SetFile(ours[1]);
				}
				bool untouched = said.Length > 0 && desk.On["B"] == Own(3);
				string back = OwnArt.PutBack();
				t.Check("Your picture: a note that is in use is not written over", untouched && back.Length == 0 && Back(desk, 1, 3), said + " | " + desk.Said);
				OwnArt.SetFile(ours[0]);
				File.WriteAllText(note, "{ damaged");
				string first1 = OwnArt.PutBack();
				t.Check("Your picture: a damaged note is said and makes room", first1.Length > 0 && !OwnArt.CanPutBack && OwnArt.SetFile(ours[1]).Length == 0 && OwnArt.PutBack().Length == 0, first1);
			}

			// a file that goes away while ours is shown: the copy Windows had made of it is put back
			Try("its file goes away while ours is shown", d => { string mine = Path.Combine(home, "passing.jpg"); File.Copy(Own(1), mine, overwrite: true); d.On["A"] = mine; d.Cached[mine] = Own(3); }, _ => { OwnArt.SetFile(ours[0]); File.Delete(Path.Combine(home, "passing.jpg")); OwnArt.SetFile(ours[1]); }, d => d.On["A"].StartsWith(OwnArt.UserFolder, StringComparison.OrdinalIgnoreCase) && File.ReadAllBytes(d.On["A"])[3] == 3 && d.On["B"] == Own(2));

			// a picture whose file is gone: the other screen gets its own all the same, and the note stays
			using (DesktopWallpaperApi.Pretend(out DesktopWallpaperApi.PretendDesk desk))
			{
				string gone = Path.Combine(home, "gone.jpg");
				File.Delete(Path.Combine(OwnArt.Folder, "before.json"));
				File.Copy(Own(1), gone, overwrite: true);
				(desk.On["A"], desk.On["B"]) = (gone, Own(2));
				OwnArt.SetFile(ours[0]);
				File.Delete(gone);
				string said = OwnArt.PutBack();
				t.Check("Your picture: one that is gone does not keep the other back", desk.On["B"] == Own(2) && said.Length > 0 && OwnArt.CanPutBack && OwnArt.IsOurs(desk.On["A"]), desk.Said + " | " + said);
				File.Copy(Own(1), gone, overwrite: true);
				said = OwnArt.PutBack();
				t.Check("Your picture: and it comes back when its file is there again", desk.On["A"] == gone && desk.On["B"] == Own(2) && said.Length == 0 && !OwnArt.CanPutBack, desk.Said + " | " + said);
			}

			// Dark rest and its picture go the same way
			using (DesktopWallpaperApi.Pretend(out DesktopWallpaperApi.PretendDesk desk))
			{
				string rest = Path.Combine(SeasonalArt.SeasonalDir, "rest.png");   // (only its name counts here)
				DesktopWallpaperSnapshot Was(string a, string b) => new DesktopWallpaperSnapshot { Monitors = { new MonitorWallpaper { MonitorId = "A", Path = a }, new MonitorWallpaper { MonitorId = "B", Path = b } }, Position = 4, AppliedPath = rest };
				(desk.On["A"], desk.On["B"]) = (rest, rest);
				desk.Away.Add("B");
				desk.TakesAway = false;
				string how = new RealSeasonalWorld().RestoreWallpaper(Was(Own(1), Own(2)));
				bool first1 = desk.On["A"] == Own(1) && desk.On["B"] == rest && OwnArt.CanPutBack;
				desk.TakesAway = true;
				desk.Back("B");
				string said = OwnArt.PutBack();
				t.Check("Dark rest: a screen that was away at its end still gets its picture", first1 && Back(desk, 1, 2) && said.Length == 0 && !OwnArt.CanPutBack, how + " | " + desk.Said + " | " + said);

				string gone = Path.Combine(home, "gone.jpg");
				File.Delete(gone);
				DesktopWallpaperSnapshot? none = new RealSeasonalWorld().PreserveVolatileFiles(Was(gone, Own(2)));
				desk.Cached[gone] = Own(3);
				DesktopWallpaperSnapshot? copied = new RealSeasonalWorld().PreserveVolatileFiles(Was(gone, Own(2)));
				t.Check("Dark rest: a picture whose file is gone is copied, or not covered", none == null && copied != null && Spared(copied.Monitors[0].Path) && copied.Monitors[1].Path == Own(2), copied?.Monitors[0].Path ?? "");
			}

			// what Windows writes over is copied
			string themes = Path.Combine(home, "Themes");
			Directory.CreateDirectory(themes);
			string cached = Path.Combine(themes, "TranscodedWallpaper");
			File.WriteAllBytes(cached, new byte[] { 0x89, 0x50, 0x4E, 0x47, 1 });
			string kept = DesktopWallpaperApi.Lasting(cached, OwnArt.UserFolder, themes);
			File.WriteAllBytes(cached, new byte[] { 0xFF, 0xD8, 0, 0 });
			t.Check("Your picture: what Windows writes over is copied", kept != cached && kept.EndsWith(".png", StringComparison.Ordinal) && File.ReadAllBytes(kept).Length == 5 && !OwnArt.IsOurs(kept) && DesktopWallpaperApi.Lasting(Own(1), OwnArt.UserFolder, themes) == Own(1) && DesktopWallpaperApi.Lasting("", OwnArt.UserFolder, themes) == "");
			Directory.CreateDirectory(OwnArt.SeasonalCopies);
			string passing = Path.Combine(OwnArt.SeasonalCopies, "original-0-1.jpg");
			File.Copy(Own(1), passing, overwrite: true);
			t.Check("Your picture: a copy that Dark rest clears away is copied", DesktopWallpaperApi.Lasting(passing, OwnArt.UserFolder, themes) is string safe && safe.StartsWith(OwnArt.UserFolder, StringComparison.OrdinalIgnoreCase) && File.Exists(safe));
			byte[] noted = new byte[24].Concat(Encoding.Unicode.GetBytes("C:\\Pictures\\\u03B2\u03BF\u03C5\u03BD\u03CC.jpg\0rest")).ToArray();
			t.Check("Your picture: the name Windows notes", DesktopWallpaperApi.NameIn(noted) == "C:\\Pictures\\\u03B2\u03BF\u03C5\u03BD\u03CC.jpg" && DesktopWallpaperApi.NameIn(null) == "" && DesktopWallpaperApi.NameIn(new byte[10]) == "");
		}
		finally
		{
			OwnArt.HomeForTest = null;
		}
	}
}
