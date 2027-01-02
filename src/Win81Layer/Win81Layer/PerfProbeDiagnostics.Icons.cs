#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Win81Layer;

// --perfprobe <dir> icons: every link of the Start menu and every item of the Applications folder, its icon from its own file and
// from the shell: is it the same picture, and what does each way leave in the memory of the process. The names stay in the
// report of this run on this PC.
internal static partial class PerfProbeDiagnostics
{
	private static async Task RunIcons()
	{
		string[] links = new[] { Environment.SpecialFolder.CommonPrograms, Environment.SpecialFolder.Programs }.Select(Environment.GetFolderPath)
			.SelectMany(d => Directory.EnumerateFiles(d, "*.lnk", SearchOption.AllDirectories)).ToArray();
		string[] apps = AppInventory.EnumerateAppsFolder().Select(a => a.Entry.LaunchPath).Distinct().ToArray();
		List<object> rows = new List<object>();
		foreach ((string what, string[] items) in new[] { ("links", links), ("apps", apps) })
		{
			foreach (int px in new[] { 256, 96, 64, 48, 32 })
			{
				Dictionary<string, (int W, int H, byte[] Dots)?> own = new(), shell = new();
				double start = Held();
				AppInventory.ShellPicturesOnly = false;
				long t0 = Environment.TickCount64;
				await Task.Run(() => { foreach (string i in items) { own[i] = Dots(i, px); } });
				long t1 = Environment.TickCount64;
				double left = Held() - start - own.Values.Sum(v => v?.Dots.Length ?? 0) / 1048576.0;
				AppInventory.ShellPicturesOnly = true;
				start = Held();
				long t2 = Environment.TickCount64;
				await Task.Run(() => { foreach (string i in items) { shell[i] = Dots(i, px); } });
				long t3 = Environment.TickCount64;
				double shellLeft = Held() - start - shell.Values.Sum(v => v?.Dots.Length ?? 0) / 1048576.0;
				AppInventory.ShellPicturesOnly = false;
				int fromFile = items.Count(i => IconFile.Of(i) != null);
				List<string> other = new List<string>();
				int same = 0;
				foreach (string i in items)
				{
					(string note, bool ok) = Compare(own[i], shell[i]);
					same += ok ? 1 : 0;
					if (!ok) { other.Add(note + "  " + i); }
				}
				rows.Add(new { what, px, items = items.Length, haveAFile = fromFile, same, differ = other.ToArray(), ownMs = t1 - t0, shellMs = t3 - t2, ownLeavesMB = Math.Round(left, 1), shellLeavesMB = Math.Round(shellLeft, 1) });
			}
		}
		Report["icons"] = rows.ToArray();
	}

	private static double Held()
	{
		GC.Collect(2, GCCollectionMode.Aggressive, true, true);
		GC.WaitForPendingFinalizers();
		GC.Collect(2, GCCollectionMode.Aggressive, true, true);
		return AfterWindow.Private() / 1048576.0;
	}

	private static (int, int, byte[])? Dots(string path, int px)
	{
		if ((px == 256 ? AppInventory.LoadShellIcon(path, px) : AppInventory.ExactShellIcon(path, px)) is not BitmapSource s)
		{
			return null;
		}
		BitmapSource b = new FormatConvertedBitmap(s, PixelFormats.Pbgra32, null, 0.0);
		byte[] dots = new byte[b.PixelWidth * b.PixelHeight * 4];
		b.CopyPixels(dots, b.PixelWidth * 4, 0);
		return (b.PixelWidth, b.PixelHeight, dots);
	}

	private static (string, bool) Compare((int W, int H, byte[] Dots)? a, (int W, int H, byte[] Dots)? b)
	{
		if (a == null || b == null)
		{
			return (a == null && b == null ? "none" : a == null ? "only the shell has one" : "only the file has one", a == null && b == null);
		}
		if (a.Value.W != b.Value.W || a.Value.H != b.Value.H)
		{
			return ($"{a.Value.W}x{a.Value.H} against {b.Value.W}x{b.Value.H}", false);
		}
		long sum = 0L;
		for (int i = 0; i < a.Value.Dots.Length; i++) { sum += Math.Abs(a.Value.Dots[i] - b.Value.Dots[i]); }
		double mean = (double)sum / a.Value.Dots.Length;
		return (FormattableString.Invariant($"mean difference {mean:0.0} of 255"), mean < 1.0);
	}
}
