#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Win81Layer;

// --appstest <folder> <which> [more]: checks and pictures of one of the launcher's small programs, off the screen and read-only.
internal static partial class AppsDiagnostics
{
	// What a program's test works with. Files only below Out.
	internal sealed class Test
	{
		internal readonly string Out;

		internal readonly string[] More;

		internal readonly List<string> Lines = new List<string>();

		internal bool Good = true;

		internal Test(string to, string[] more) => (Out, More) = (to, more);

		internal void Check(string name, bool ok, string note = "")
		{
			Good &= ok;
			Note((ok ? "PASS " : "FAIL ") + name + "  " + note);
		}

		internal static readonly System.Text.Encoding Plain = new System.Text.UTF8Encoding(false);   // (half a letter in a test value is written as a question mark, not thrown)

		internal void Note(string line)
		{
			Lines.Add(line);
			File.AppendAllText(Path.Combine(Out, "going.txt"), line + "\n", Plain);   // (seen even when the test never ends)
		}

		internal void Rest(int ms)
		{
			DispatcherFrame f = new DispatcherFrame();
			DispatcherTimer t = new DispatcherTimer(TimeSpan.FromMilliseconds(ms), DispatcherPriority.Background, delegate { f.Continue = false; }, Dispatcher.CurrentDispatcher);
			Dispatcher.PushFrame(f);
			t.Stop();
		}

		internal bool Until(Func<bool> done, int ms = 4000)
		{
			long end = Environment.TickCount64 + ms;
			while (!done())
			{
				if (Environment.TickCount64 > end)
				{
					return false;
				}
				Rest(15);
			}
			return true;
		}

		// A window off the screen that never takes the keyboard from the user.
		internal T Show<T>(T w, double width = 0.0, double height = 0.0) where T : Window
		{
			(w.WindowStartupLocation, w.Left, w.Top, w.ShowActivated, w.ShowInTaskbar) = (WindowStartupLocation.Manual, -6000.0, -6000.0, false, false);
			if (width > 0.0)
			{
				(w.Width, w.Height) = (width, height);
			}
			w.Show();
			Rest(120);
			return w;
		}

		internal BitmapSource Shot(Window w, double scale = 1.0)
		{
			w.UpdateLayout();
			RenderTargetBitmap r = new RenderTargetBitmap((int)(w.ActualWidth * scale), (int)(w.ActualHeight * scale), 96.0 * scale, 96.0 * scale, PixelFormats.Pbgra32);
			DrawingVisual v = new DrawingVisual();
			using (DrawingContext d = v.RenderOpen())
			{
				Rect all = new Rect(0.0, 0.0, w.ActualWidth, w.ActualHeight);
				// (about what Windows' glass makes of a desktop behind the window)
				d.DrawRectangle(ShellTheme.IsDark ? new LinearGradientBrush(Color.FromRgb(0x3A, 0x2C, 0x26), Color.FromRgb(0x1D, 0x22, 0x2C), 20.0) : new LinearGradientBrush(Color.FromRgb(0xF3, 0xDD, 0xC8), Color.FromRgb(0xC9, 0xDC, 0xF0), 20.0), null, all);
				if (w.Background is { } b && b != Brushes.Transparent)
				{
					d.DrawRectangle(b, null, all);
				}
			}
			r.Render(v);
			r.Render((Visual)w.Content);
			r.Freeze();
			return r;
		}

		internal void Save(BitmapSource b, string name)
		{
			PngBitmapEncoder png = new PngBitmapEncoder();
			png.Frames.Add(BitmapFrame.Create(b));
			using FileStream o = File.Create(Path.Combine(Out, name.EndsWith(".png", StringComparison.Ordinal) ? name : name + ".png"));
			png.Save(o);
		}

		// The program in each of the four styles, dark and light: made by make(kind, glass), prepared by then, one picture each.
		internal void Pictures(Func<StyleKind, bool, Window> make, Action<Window>? then = null, double width = 0.0, double height = 0.0, string tag = "")
		{
			foreach (bool dark in new[] { true, false })
			{
				ShellTheme.ForceForTest(dark);
				foreach (StyleKind kind in new[] { StyleKind.Mac, StyleKind.Windows11, StyleKind.Windows81, StyleKind.Windows7 })
				{
					WindowGlass.Qa = kind == StyleKind.Mac;
					ShellStyle.ForTest = kind;
					FilesLook.ForTest = kind;
					try
					{
						Window w = Show(make(kind, kind != StyleKind.Windows81), width, height);
						then?.Invoke(w);
						Rest(150);
						Save(Shot(w), kind.ToString().ToLowerInvariant() + (dark ? "-dark" : "-light") + (tag.Length > 0 ? "-" + tag : ""));
						w.Close();
						Rest(30);
					}
					finally
					{
						(WindowGlass.Qa, ShellStyle.ForTest, FilesLook.ForTest) = (false, null, null);
					}
				}
			}
			ShellTheme.ForceForTest(true);
		}
	}

	private static readonly Dictionary<string, Action<Test>> All = new Dictionary<string, Action<Test>>(StringComparer.OrdinalIgnoreCase)
	{
		["art"] = Art,
		["styles"] = SeasonalDiagnostics.StyleSheets,
		["pace"] = PaceDiagnostics.Run, ["springs"] = SpringDiagnostics.Run, ["slice"] = StartSliceDiagnostics.Run,
		["tokens"] = TokenDiagnostics.Run,
		["glass"] = GlassDiagnostics.Run,
		["notes"] = NotesDiagnostics.Run,
		["photos"] = PhotosDiagnostics.Run,
		["calc"] = static t => { PhotosDiagnostics.Rules(t); PlayDiagnostics.Rules(t); CalcDiagnostics.Run(t); },   // (their rules are numbers and bytes in memory: no file, no window)
		["play"] = PlayDiagnostics.Run,
		["run"] = RunDiagnostics.Run,
		["reg"] = RegDiagnostics.Run,
		["pol"] = PolDiagnostics.Run,
		["svc"] = SvcDiagnostics.Run,
		["tsk"] = TskDiagnostics.Run,
		["seek"] = SeekDiagnostics.Run,
		["auto"] = AutoDiagnostics.Run,
		["vm"] = VmDiagnostics.Run,
		["frames"] = OtherFramesDiagnostics.Run,
		["use"] = PictureUseDiagnostics.Run,
		["traymenu"] = TrayMenuDiagnostics.Run,
		["programs"] = ProgramsWatchDiagnostics.Run,
		["outside"] = OwnOutsideDiagnostics.Run,
		["ask"] = AskDiagnostics.Run,
		["defender"] = DefendDiagnostics.Run,
		["show"] = ShowDiagnostics.Run,
		["pick"] = PickerDiagnostics.Run,
		["notices"] = NoticesDiagnostics.Run,
		["quiet"] = Quiet
	};

	internal static void Begin(Application app, string[] args)
	{
		app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
		RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;   // (as the shell itself runs)
		int at = Array.IndexOf(args, "--appstest");
		string to = Path.GetFullPath(args[at + 1]), which = args[at + 2];
		Directory.CreateDirectory(to);
		SettingsStore.DiagnosticsOverride = new AppSettings { ShellLook = Look.PremiumId, MenuBar = true, TaskbarEnabled = true, IconSet = "Mac", OwnFiles = true };
		AppsKept.Qa = FilesKept.Qa = true;
		Test t = new Test(to, args.Skip(at + 3).ToArray());
		app.Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)delegate
		{
			Stopwatch sw = Stopwatch.StartNew();
			try
			{
				ShellTheme.ForceForTest(true);
				All[which](t);
			}
			catch (Exception ex)
			{
				t.Check("error", false, ex.ToString());
			}
			t.Lines.Add($"     {sw.Elapsed.TotalSeconds:0.0} s");
			File.WriteAllLines(Path.Combine(to, which + ".txt"), t.Lines, Test.Plain);
			app.Shutdown(t.Good ? 0 : 1);
		});
	}

	// A window of ours that nobody touches does nothing: each is opened, left alone for a moment, and then listened to.
	private static void Quiet(Test t)
	{
		string folder = Path.Combine(t.Out, "folder");
		Directory.CreateDirectory(folder);
		RegJournal.QaFolder = Path.Combine(t.Out, "journal");
		for (int i = 0; i < 12; i++)
		{
			File.WriteAllText(Path.Combine(folder, $"note {i:00}.txt"), "x");
		}
		string picture = Path.Combine(folder, "picture.png");
		RenderTargetBitmap r = new RenderTargetBitmap(640, 400, 96.0, 96.0, PixelFormats.Pbgra32);
		DrawingVisual v = new DrawingVisual();
		using (DrawingContext dc = v.RenderOpen())
		{
			dc.DrawRectangle(new LinearGradientBrush(Colors.SaddleBrown, Colors.Black, 30.0), null, new Rect(0.0, 0.0, 640.0, 400.0));
		}
		r.Render(v);
		PngBitmapEncoder png = new PngBitmapEncoder();
		png.Frames.Add(BitmapFrame.Create(r));
		using (FileStream o = File.Create(picture))
		{
			png.Save(o);
		}
		// (the task manager looks at the programs again every second and draws what has changed)
		(string Name, double Most, Func<Window> Make)[] all =
		{
			("notes", 40.0, () => NotesWindow.ForTest(StyleKind.Mac, false, restore: false)),
			("calculator", 40.0, () => CalcWindow.ForTest(StyleKind.Mac, false)),
			("photos", 40.0, () => new PhotosWindow(picture, StyleKind.Mac, false)),
			("player", 40.0, () => new PlayWindow(Array.Empty<string>(), StyleKind.Mac, false)),
			("run", 40.0, () => new RunWindow()),
			("about", 40.0, () => new WinverWindow(StyleKind.Mac, false)),
			("question", 40.0, () => new AskWindow("Rename", "", "OK", "Cancel", "New name", "holiday.jpg", 7)),
			("files-icons", 40.0, () => new FilesWindow(folder, null, 0L, StyleKind.Mac, false)),
			("files-computer", 40.0, () => new FilesWindow(FilePlace.Computer, null, 0L, StyleKind.Mac, false)),
			("registry", 40.0, () => new RegWindow(null, StyleKind.Mac, false)),
			("find files", 40.0, () => new SeekWindow("report", StyleKind.Mac, false, Path.Combine(t.Out, "none"), Array.Empty<char>())),
			("task manager", 400.0, () => new ActivityWindow("Programs"))
		};
		foreach ((string name, double most, Func<Window> make) in all)
		{
			try
			{
				Window w = t.Show(make());
				(double n, string what) = QuietCount.During(1800, 1000);
				t.Check("quiet " + name, n < most, $"{n:0} a second: {what}");
				w.Close();
				(n, what) = QuietCount.During(300, 400);
				t.Check("quiet after " + name, n < 40.0, $"{n:0} a second: {what}");
			}
			catch (Exception ex)
			{
				t.Check("quiet " + name, false, ex.Message);
			}
		}
	}

	// The pictures of the programs, in every style and the sizes they are seen in.
	private static void Art(Test t)
	{
		int[] sizes = { 16, 24, 32, 48, 96 };
		StyleKind[] kinds = { StyleKind.Mac, StyleKind.Windows11, StyleKind.Windows81, StyleKind.Windows7 };
		double wide = AppArt.All.Length * 112.0 + 130.0;
		DrawingVisual v = new DrawingVisual();
		using (DrawingContext dc = v.RenderOpen())
		{
			dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x2A, 0x2C, 0x30)), null, new Rect(0.0, 0.0, wide, 560.0));
			for (int k = 0; k < kinds.Length; k++)
			{
				for (int i = 0; i < AppArt.All.Length; i++)
				{
					dc.DrawImage(AppArt.Of(AppArt.All[i], 96, kinds[k]), new Rect(8.0 + i * 112.0, 8.0 + k * 108.0, 96.0, 96.0));
				}
			}
			for (int i = 0; i < AppArt.All.Length; i++)
			{
				double x = 8.0 + i * 112.0;
				foreach (int s in sizes.Take(3))
				{
					dc.DrawImage(AppArt.Of(AppArt.All[i], s, StyleKind.Mac), new Rect(x, 460.0, s, s));
					x += s + 8.0;
				}
			}
		}
		RenderTargetBitmap r = new RenderTargetBitmap((int)wide, 520, 96.0, 96.0, PixelFormats.Pbgra32);
		r.Render(v);
		r.Freeze();
		t.Save(r, "art");
		t.Check("art", AppArt.All.All(id => AppArt.Of(id, 32) is BitmapSource { PixelWidth: 32 }));
	}
}
