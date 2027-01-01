#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace Win81Layer;

// Quick Search: one field in the middle of the screen that finds programs, settings and files while one types. Its window is
// made ahead, when nobody is at the PC or the mouse comes over its sign (made on the click it took 0.3 s to appear), and
// kept. The lists of file names are open only while it is (and half a minute after, for the next question).
internal static class QuickSearch
{
	internal const string InWindow = "Window", InPane = "Pane";

	private static QuickSearchWindow? _window;

	private static FileNames? _names;

	private static DispatcherTimer? _letGo;

	internal static Func<string, int, List<AppEntry>>? Apps;

	internal static Action<AppEntry>? Launch;

	// Which of the two searches the search button and Win+S open: the window of the premium look or the 8.1 pane.
	internal static bool Wanted(AppSettings s) => s.SearchStyle == InWindow || (s.SearchStyle != InPane && s.ShellLook != Look.ClassicId);

	internal static bool IsOpen => _window is { IsVisible: true, Leaving: false };

	// The middle of the sign that was clicked (device pixels): the search comes out of it.
	internal static void From(System.Windows.Point at) => _from = (at, Environment.TickCount64);

	private static (System.Windows.Point At, long When) _from = (default, long.MinValue / 2);

	internal static bool FilesOn => SettingsStore.FastSnapshot.SearchFileNames && !SettingsStore.ReadOnlyDiagnostics;

	internal static void Toggle(string? text = null)
	{
		if (IsOpen && text == null)
		{
			_window!.Leave();
			return;
		}
		if (text == null && Environment.TickCount64 - _leftAt < 250L)
		{
			return;   // the click on the button that opened it: it has just closed because of it
		}
		Open(text);
	}

	internal static void Open(string? text = null)
	{
		_letGo?.Stop();
		long asked = System.Diagnostics.Stopwatch.GetTimestamp();
		bool shown = _window is { IsVisible: true }, made = Fresh();
		_window!.Come(text, Environment.TickCount64 - _from.When < 700L ? _from.At : null);
		_from.When = long.MinValue / 2;
		if (!shown)
		{
			int pictures = 0;
			Frames.Run(_ =>
			{
				if (++pictures < 2)
				{
					return true;   // (the second one begins once the first is on the screen)
				}
				Logger.Log($"Quick Search: open in {System.Diagnostics.Stopwatch.GetElapsedTime(asked).TotalMilliseconds:0} ms{(made ? ", made for it" : "")}");
				return false;
			});
		}
		if (FilesOn)
		{
			Files();
		}
	}

	// True when it had to be made.
	private static bool Fresh()
	{
		if (_window is { IsVisible: false, Fits: false })
		{
			_window.Close();
			_window = null;
		}
		if (_window != null)
		{
			return false;
		}
		_window = new QuickSearchWindow();
		return true;
	}

	// Ahead of the click. Nothing of it is seen.
	internal static void Ready()
	{
		if (Wanted(SettingsStore.FastSnapshot) && Fresh())
		{
			WindowUtil.Rehearse(_window!);
		}
	}

	private static long _leftAt = long.MinValue / 2;

	// The window has gone.
	internal static void Left()
	{
		_leftAt = Environment.TickCount64;
		if (_letGo == null)
		{
			_letGo = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(30.0) };
			_letGo.Tick += delegate
			{
				_letGo.Stop();
				if (!IsOpen)
				{
					LetGo();
				}
			};
		}
		_letGo.Stop();
		_letGo.Start();
	}

	private static void LetGo()
	{
		FileNames? names = _names;
		_names = null;
		if (Lite.On)
		{
			_window?.Close();
			_window = null;
		}
		if (names != null)
		{
			bool many = names.Many;
			Task.Run(async () =>
			{
				names.Dispose();
				if (many)
				{
					await FileNamesHelper.Ask(FileNames.Folder, FileNames.Letters(), (_, _) => { });
				}
			});
		}
		AfterWindow.Closed();
	}

	// The names cannot be read here (that takes administrator rights): then Windows' own search is offered for files.
	internal static bool NoNames;

	// Opens the lists, and has those written that are missing.
	private static void Files()
	{
		FileNames names = _names ??= new FileNames();
		QuickSearchWindow window = _window!;
		Dispatcher ui = window.Dispatcher;
		Task.Run(async () =>
		{
			try
			{
				char[] missing = names.Open(FileNames.Letters());
				Tell();
				if (missing.Length == 0)
				{
					return;
				}
				int left = missing.Length;
				Say($"Reading the names of your files for the first time ({string.Join(", ", missing.Select(m => m + ":"))})");
				await FileNamesHelper.Ask(FileNames.Folder, missing, (letter, count) =>
				{
					left--;
					NoNames = count < 0 && names.Count == 0L;
					if (count >= 0)
					{
						names.Open(new[] { letter });
						Tell();
					}
					Say(left > 0 ? $"Reading the names of your files, {left} {(left == 1 ? "drive" : "drives")} left" : "");
				});
				Say("");
			}
			catch (Exception ex)
			{
				Logger.Log("[names] " + ex.Message);
			}
		});
		void Tell() => ui.BeginInvoke(DispatcherPriority.Background, (Action)(() => window.NamesCame()));
		void Say(string what) => ui.BeginInvoke(DispatcherPriority.Background, (Action)(() => window.Say(what)));
	}

	internal static FileNames.Found? Find(string text, bool? folders, int max, CancellationToken stop) => QaFind != null ? QaFind(text) : _names?.Find(text, folders, max, stop);

	internal static Func<string, FileNames.Found?>? QaFind;

	// Once an hour: a list whose journal is about to be written over is brought up to date, so that it never has to be read
	// anew. Nothing is done for someone who has never searched.
	private static long _tended;

	internal static void Tend()
	{
		long now = Environment.TickCount64;
		if (_names != null || (_tended != 0 && now - _tended < 3600000L) || !FilesOn || Slipstream.Resting || FileNamesHelper.Busy)
		{
			return;
		}
		_tended = now;
		Task.Run(async () =>
		{
			char[] late = FileNames.Letters().Where(Late).ToArray();
			await FileNamesHelper.Ask(FileNames.Folder, late, (_, _) => { });
		});
	}

	// The lists are given up: the user does not want files found.
	internal static void Forget()
	{
		FileNames? names = _names;
		_names = null;
		Task.Run(() =>
		{
			names?.Dispose();
			try
			{
				if (System.IO.Directory.Exists(FileNames.Folder))
				{
					foreach (string f in System.IO.Directory.GetFiles(FileNames.Folder, "?-*.names").Concat(System.IO.Directory.GetFiles(FileNames.Folder, "?-*.facts")))
					{
						System.IO.File.Delete(f);
					}
				}
			}
			catch (Exception ex)
			{
				Logger.Log("[names] " + ex.Message);
			}
		});
	}

	// How much of the disk they take, or null: there are none.
	internal static long? OnDisk()
	{
		try
		{
			System.IO.DirectoryInfo at = new System.IO.DirectoryInfo(FileNames.Folder);
			long sum = at.GetFiles("?-*.names").Concat(at.GetFiles("?-*.facts")).Sum(f => f.Length);
			return sum == 0L ? null : sum;
		}
		catch (System.IO.IOException)
		{
			return null;
		}
	}

	private static bool Late(char letter)
	{
		if (NamesFile.Latest(FileNames.Folder, letter) is not string path || NamesFile.Peek(path) is not NamesFile.Header h)
		{
			return false;
		}
		if (NamesFile.Old(h))
		{
			return true;
		}
		using Microsoft.Win32.SafeHandles.SafeFileHandle volume = Volume.Open(letter);
		return !volume.IsInvalid && Volume.Journal(volume, out Volume.JournalFacts j) && (j.Id != h.Journal || j.Next - h.Next > j.Most / 2);
	}
}
