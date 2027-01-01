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
		try
		{
			void Try(string name, Action<DesktopWallpaperApi.PretendDesk> before, Action<DesktopWallpaperApi.PretendDesk> middle, Func<DesktopWallpaperApi.PretendDesk, bool> right, bool noteStays = false)
			{
				string note = Path.Combine(OwnArt.Folder, "before.json");
				File.Delete(note);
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
			Try("a screen that is not connected keeps its place in the note", Nothing, d => { OwnArt.SetFile(ours[0]); d.Away.Add("B"); }, d => d.On["A"] == Own(1), noteStays: true);
			Try("nothing of ours on the desktop: the note stays", Nothing, d => { OwnArt.SetFile(ours[0]); (d.On["A"], d.On["B"]) = (Own(3), Own(3)); }, d => Back(d, 3, 3), noteStays: true);
			Try("one colour, both screens", d => { (d.On["A"], d.On["B"]) = ("", ""); d.Colour = 0x203040; }, d => { OwnArt.SetFile(ours[0]); d.Colour = 0; }, d => d.On["A"] == "" && d.On["B"] == "" && d.Colour == 0x203040);
			Try("one colour, and an own picture on the second screen since", d => { (d.On["A"], d.On["B"]) = ("", ""); d.Colour = 0x203040; }, d => { OwnArt.SetFile(ours[0], first); d.On["B"] = Own(3); }, d => d.On["A"].EndsWith("colour-203040.png", StringComparison.Ordinal) && File.Exists(d.On["A"]) && d.On["B"] == Own(3));
			Try("the same where Windows takes none for one screen", d => { (d.On["A"], d.On["B"]) = ("", ""); d.TakesNone = true; }, d => { OwnArt.SetFile(ours[0], first); d.On["B"] = Own(3); }, d => d.On["A"] == "" && d.On["B"] == Own(3));

			// a picture whose file is gone: the other screen gets its own all the same, and the note stays
			using (DesktopWallpaperApi.Pretend(out DesktopWallpaperApi.PretendDesk desk))
			{
				(desk.On["A"], desk.On["B"]) = (Path.Combine(home, "gone.jpg"), Own(2));
				OwnArt.SetFile(ours[0]);
				string said = OwnArt.PutBack();
				t.Check("Your picture: one that is gone does not keep the other back", desk.On["B"] == Own(2) && said.Length > 0 && OwnArt.CanPutBack, desk.Said + " | " + said);
			}

			// what Windows writes over is copied
			string themes = Path.Combine(home, "Themes");
			Directory.CreateDirectory(themes);
			string cached = Path.Combine(themes, "TranscodedWallpaper");
			File.WriteAllBytes(cached, new byte[] { 0x89, 0x50, 0x4E, 0x47, 1 });
			string kept = DesktopWallpaperApi.Lasting(cached, OwnArt.UserFolder, themes);
			File.WriteAllBytes(cached, new byte[] { 0xFF, 0xD8, 0, 0 });
			t.Check("Your picture: what Windows writes over is copied", kept != cached && kept.EndsWith(".png", StringComparison.Ordinal) && File.ReadAllBytes(kept).Length == 5 && !OwnArt.IsOurs(kept) && DesktopWallpaperApi.Lasting(Own(1), OwnArt.UserFolder, themes) == Own(1) && DesktopWallpaperApi.Lasting("", OwnArt.UserFolder, themes) == "");
			byte[] noted = new byte[24].Concat(Encoding.Unicode.GetBytes("C:\\Pictures\\\u03B2\u03BF\u03C5\u03BD\u03CC.jpg\0rest")).ToArray();
			t.Check("Your picture: the name Windows notes", DesktopWallpaperApi.NameIn(noted) == "C:\\Pictures\\\u03B2\u03BF\u03C5\u03BD\u03CC.jpg" && DesktopWallpaperApi.NameIn(null) == "" && DesktopWallpaperApi.NameIn(new byte[10]) == "");
		}
		finally
		{
			OwnArt.HomeForTest = null;
		}
	}
}
