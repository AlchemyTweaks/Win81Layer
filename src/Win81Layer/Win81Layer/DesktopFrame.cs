#nullable enable

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Win81Layer;

// The frame that is pulled open over the desktop, in the colour of the style. Windows draws it, and takes its line from the system colour
// "highlight" and its inside from "hot tracking"; older programs mark their text and links with the same two. Both are changed the way
// Windows itself does it (SetSysColors, and the two values of this user that are read at the sign-in), and what was there is noted first.
internal static class DesktopFrame
{
	internal const string StyleId = "Style";

	// Windows' two colours, as text ("0 120 212"; empty: no such value), one after the other with ; between them.
	internal interface IColours
	{
		string Kept { get; }

		string Shown { get; }

		void Set(string pair);
	}

	// "before|ours", or "before|ours|ours" while one colour is being changed for another: what was there, and what was put there. It lies in a
	// small file of its own and not among the settings: those are carried to other PCs and brought back from older days, and this is only true
	// for the colours Windows has here and now.
	internal interface INote
	{
		string Text { get; set; }
	}

	private static readonly object Gate = new object();

	private static Task _last = Task.CompletedTask;

	private static volatile bool _stopped;

	// The colour for now; null: as Windows has it.
	internal static Color? Wanted(AppSettings s) => s.DesktopFrame != StyleId || SystemParameters.HighContrast || ShellProfileManager.StandsBack(s) ? null : Of(ShellStyle.Of(s));

	internal static Color Of(StyleKind kind) => Of(new FilesLook(kind, glass: false).Pal.ToggleOnColor);

	// White letters lie on it in older programs, and links are written with it on white: it has to be readable both ways.
	internal static Color Of(Color tone) => HubPalette.UntilContrast(Color.FromRgb(tone.R, tone.G, tone.B), Colors.White, 4.6, darker: true);

	internal static string Pair(Color c)
	{
		string one = FormattableString.Invariant($"{c.R} {c.G} {c.B}");
		return one + ";" + one;
	}

	private static DispatcherTimer? _soon;

	// The shell is up. From now on a theme that is chosen in Windows' own settings is noticed too.
	internal static void Begin()
	{
		if (_soon == null && !SettingsStore.ReadOnlyDiagnostics && Application.Current is App { IsRunningShell: true } app)
		{
			_soon = new DispatcherTimer(DispatcherPriority.Background, app.Dispatcher) { Interval = TimeSpan.FromSeconds(2) };   // (a theme writes its colours one after the other)
			_soon.Tick += delegate
			{
				_soon.Stop();
				Follow();
			};
			SystemEvents.UserPreferenceChanged += delegate(object _, UserPreferenceChangedEventArgs e)
			{
				if (e.Category == UserPreferenceCategory.Color && !_stopped)
				{
					app.Dispatcher.BeginInvoke(delegate
					{
						_soon.Stop();
						_soon.Start();
					});
				}
			};
		}
		Follow();
	}

	// The setting, the style or its colours changed. UI thread; the work is done beside it, because every window is told of it.
	internal static void Follow()
	{
		if (_stopped || SettingsStore.ReadOnlyDiagnostics || Application.Current is not App { IsRunningShell: true })
		{
			return;
		}
		AppSettings s = SettingsStore.FastSnapshot;
		Color? c = Wanted(s);
		if (c == null && (Nothing || s.DesktopFrame == StyleId && SystemParameters.HighContrast))
		{
			return;   // (high contrast has colours of its own, and brings back the ones from before it by itself)
		}
		_ = Later(c is { } to ? Pair(to) : null);
	}

	// Nothing of ours is there, and nothing is on its way.
	private static bool Nothing => _last.IsCompleted && !File.Exists(Kept.Where);

	private static Task Later(string? to)
	{
		lock (Gate)
		{
			return _last = _last.ContinueWith(_ =>
			{
				try
				{
					Bring(new Real(), new Kept(), to, SystemParameters.HighContrast);
				}
				catch (Exception ex)
				{
					Logger.Log("frame on the desktop: " + ex.Message);
				}
			}, TaskScheduler.Default);
		}
	}

	// The shell ends and Windows' own comes back: its colours too. (Not at a sign-out: they would change twice for nothing.)
	internal static void Stop()
	{
		_stopped = true;
		if (!SettingsStore.ReadOnlyDiagnostics && !Nothing)
		{
			Later(null).Wait(1500);   // (every window is told; one that hangs does not keep us)
		}
	}

	// true: something was changed.
	internal static bool Bring(IColours w, INote note, string? to, bool contrast = false)
	{
		string kept = w.Kept, noted = note.Text;
		string[] had = noted.Split('|'), ours = had.Length > 1 ? had[1..] : Array.Empty<string>();
		string[] now = kept.Split(';'), was = had[0].Split(';');
		// What would be there without us. Each of the two colours for itself: one that is not ours any more was chosen by somebody since, and stays.
		string back = ours.Length == 0 ? kept : string.Join(";", now.Select((c, i) => ours.Any(o => o.Split(';')[i] == c) ? was[i] : c));
		if (to == null)
		{
			if (noted.Length == 0 || contrast && back == kept)
			{
				return false;   // (high contrast brings back what was there before it, and that was ours: the note is for then)
			}
			if (back != kept)
			{
				w.Set(back);
			}
			note.Text = "";
			return back != kept;
		}
		if (ours.Length == 0 && kept == to)
		{
			back = Windows;   // (ours are there and nobody knows what was before them: as a fresh Windows has it)
		}
		string after = back + "|" + to;
		if (kept == to && w.Shown == to)
		{
			if (noted != after)
			{
				note.Text = after;
			}
			return false;
		}
		// (the note first, with the colours that are still there: wherever it ends, what is ours is known, and so is the way back)
		string during = string.Join("|", ours.Where(o => o != to && o.Split(';').Where((c, i) => c == now[i]).Any()).Prepend(back).Append(to));
		if (noted != during)
		{
			note.Text = during;
		}
		w.Set(to);
		if (during != after)
		{
			note.Text = after;
		}
		return true;
	}

	private const string Windows = "0 120 212;0 102 204";

	// For whoever takes the shell away: true when there was something to put back.
	internal static bool PutBack()
	{
		SettingsGuard.ThrowIfReadOnly("frame on the desktop");
		return Bring(new Real(), new Kept(), null, SystemParameters.HighContrast);
	}

	private sealed class Kept : INote
	{
		internal static readonly string Where = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer", "desktopframe.was");

		public string Text
		{
			get
			{
				string text = File.Exists(Where) ? File.ReadAllText(Where).Trim() : "";
				return text.Split('|') is { Length: > 1 } parts && Array.TrueForAll(parts, static p => p.Split(';').Length == 2) ? text : "";
			}
			set
			{
				SettingsGuard.ThrowIfReadOnly("frame on the desktop");
				if (value.Length == 0)
				{
					File.Delete(Where);
					return;
				}
				// (on the disk before a colour changes, and whole or not at all)
				Directory.CreateDirectory(Path.GetDirectoryName(Where)!);
				using (FileStream f = new FileStream(Where + ".new", FileMode.Create, FileAccess.Write, FileShare.None, 256, FileOptions.WriteThrough))
				{
					f.Write(System.Text.Encoding.ASCII.GetBytes(value));
					f.Flush(flushToDisk: true);
				}
				File.Move(Where + ".new", Where, overwrite: true);
			}
		}
	}

	private sealed class Real : IColours
	{
		private const string Key = @"Control Panel\Colors";

		private static readonly (string Name, int Index, string Windows)[] Two = { ("Hilight", 13, "0 120 212"), ("HotTrackingColor", 26, "0 102 204") };

		string IColours.Kept
		{
			get
			{
				using RegistryKey? k = Registry.CurrentUser.OpenSubKey(Key);
				return (k?.GetValue(Two[0].Name) as string ?? "") + ";" + (k?.GetValue(Two[1].Name) as string ?? "");
			}
		}

		public string Shown => Say(GetSysColor(Two[0].Index)) + ";" + Say(GetSysColor(Two[1].Index));

		public void Set(string pair)
		{
			SettingsGuard.ThrowIfReadOnly("frame on the desktop");
			string[] to = pair.Split(';');
			using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Key))
			{
				for (int i = 0; i < 2; i++)
				{
					if (to[i].Length == 0)
					{
						k.DeleteValue(Two[i].Name, throwOnMissingValue: false);
					}
					else
					{
						k.SetValue(Two[i].Name, to[i], RegistryValueKind.String);
					}
				}
				k.Flush();   // (the note may go after this)
			}
			if (!SetSysColors(2, new[] { Two[0].Index, Two[1].Index }, new[] { Ref(to[0], Two[0].Windows), Ref(to[1], Two[1].Windows) }))
			{
				throw new System.ComponentModel.Win32Exception();
			}
		}

		private static string Say(uint c) => FormattableString.Invariant($"{c & 0xFF} {c >> 8 & 0xFF} {c >> 16 & 0xFF}");

		private static uint Ref(string text, string or)
		{
			string[] p = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
			if (p.Length != 3 || !byte.TryParse(p[0], NumberStyles.None, CultureInfo.InvariantCulture, out byte r) || !byte.TryParse(p[1], NumberStyles.None, CultureInfo.InvariantCulture, out byte g)
				|| !byte.TryParse(p[2], NumberStyles.None, CultureInfo.InvariantCulture, out byte b))
			{
				return Ref(or, "0 0 0");
			}
			return (uint)(r | g << 8 | b << 16);
		}

		[DllImport("user32.dll")]
		private static extern uint GetSysColor(int index);

		[DllImport("user32.dll", SetLastError = true)]
		[return: MarshalAs(UnmanagedType.Bool)]
		private static extern bool SetSysColors(int count, int[] which, uint[] to);
	}
}
