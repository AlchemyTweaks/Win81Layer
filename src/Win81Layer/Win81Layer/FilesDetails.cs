#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Win81Layer;

// What is chosen, large, with what there is to say about it: at the right, or (Windows 7) in a strip below. The size of a folder
// is counted only while this is open.
internal sealed class FileDetails : FrameworkElement
{
	private readonly FilesLook _look;

	private readonly FilePictures _pictures;

	private readonly bool _flat;

	private IReadOnlyList<FileEntry> _all = Array.Empty<FileEntry>();

	private FileEntry? _one;      // an entry of its own, so that the list keeps its smaller picture

	private string _name = "", _kind = "";

	private readonly List<(string What, string Value)> _facts = new List<(string, string)>();

	private CancellationTokenSource? _counting;

	private DispatcherTimer? _later;

	private string _key = "";

	private long _bytes = -1;

	private int _files;

	private bool _counted;

	internal FileDetails(FilesLook look, FilePictures pictures, bool flat)
	{
		(_look, _pictures, _flat) = (look, pictures, flat);
		ClipToBounds = true;
		AutomationProperties.SetName(this, "Details");
		TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
		RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
		IsVisibleChanged += delegate
		{
			if (IsVisible)
			{
				Count();
			}
			else
			{
				Stop();
			}
		};
	}

	internal void Stop()
	{
		_later?.Stop();
		_counting?.Cancel();
		_counting = null;
	}

	internal void Show(IReadOnlyList<FileEntry> picked, string place, int count, FileReader.Listing data)
	{
		if (!IsVisible)
		{
			_key = "";
		}
		string key = picked.Count == 0 ? place + "|" + count : string.Join('|', picked.Take(40).Select(p => p.Path + p.Size + p.Changed.Ticks)) + picked.Count;
		if (key == _key)
		{
			return;
		}
		_key = key;
		Stop();
		_all = picked;
		_facts.Clear();
		(_bytes, _files, _counted) = (-1L, 0, false);
		if (picked.Count == 0)
		{
			string? role = place == FilePlace.Computer ? "computer" : place == FilePlace.Bin ? "bin" : place.Length == 3 ? "drive" : FileKnown.Of(place)?.Role;
			_one = new FileEntry { At = place, Name = FilePlace.NameOf(place), Is = FileAttributes.Directory, Role = role };
			_name = FileKnown.Of(place)?.Name ?? FilePlace.NameOf(place);
			_kind = count.ToString("N0") + (count == 1 ? " item" : " items");
		}
		else if (picked.Count == 1)
		{
			FileEntry e = picked[0];
			_one = new FileEntry { In = e.In, Name = e.Name, At = e.At, Is = e.Is, Size = e.Size, Changed = e.Changed, Role = e.Role, Was = e.Was, Full = e.Full };
			_name = e.Shown;
			_kind = e.Kind;
			if (e.Drive)
			{
				if (e.Note != null)
				{
					_facts.Add(("Space", e.Note));
				}
			}
			else
			{
				if (!e.Folder || e.Was != null)
				{
					_facts.Add(("Size", QuickLookFile.Size(e.Size)));
				}
				_facts.Add((e.Was != null ? "Deleted" : _look.Mac ? "Modified" : "Date modified", FileReader.Date(e.Changed)));
				if (e.Made.Year > 1980)
				{
					_facts.Add((_look.Mac ? "Created" : "Date created", FileReader.Date(e.Made)));
				}
				if (e.Was != null || e.At != null)
				{
					_facts.Add((e.Was != null ? "Was in" : "Where", e.Was ?? e.In));
				}
				string marks = string.Join(", ", new[] { (e.Is & FileAttributes.ReadOnly) != 0 && !e.Folder ? "read-only" : "", e.Hidden ? "hidden" : "" }.Where(s => s.Length > 0));
				if (marks.Length > 0)
				{
					_facts.Add(("Marked", marks));
				}
			}
		}
		else
		{
			_one = null;
			_name = picked.Count.ToString("N0") + " items";
			int folders = picked.Count(p => p.Folder);
			_kind = folders == 0 ? "Files" : folders == picked.Count ? "Folders" : (picked.Count - folders).ToString("N0") + " files, " + folders.ToString("N0") + (folders == 1 ? " folder" : " folders");
			if (folders == 0)
			{
				_facts.Add(("Size", QuickLookFile.Size(picked.Sum(p => p.Size))));
			}
		}
		if (IsVisible)
		{
			Count();
		}
		InvalidateVisual();
	}

	// The size of chosen folders, once the choice rests for a moment.
	private void Count()
	{
		string[] folders = _all.Where(e => e.Folder && !e.Drive && e.Was == null).Select(e => e.Path).ToArray();
		if (folders.Length == 0 || _counted)
		{
			return;
		}
		long begin = _all.Where(e => !e.Folder).Sum(e => e.Size);
		if (_later == null)
		{
			_later = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(260.0) };
			_later.Tick += delegate
			{
				_later.Stop();
				_run?.Invoke();
			};
		}
		_run = delegate
		{
			CancellationTokenSource stop = _counting = new CancellationTokenSource();
			Task.Run(delegate
			{
				long bytes = begin, said = Environment.TickCount64;
				int files = 0;
				EnumerationOptions o = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
				try
				{
					foreach (string f in folders)
					{
						foreach (long size in new System.IO.Enumeration.FileSystemEnumerable<long>(f, (ref System.IO.Enumeration.FileSystemEntry e) => e.IsDirectory ? -1L : e.Length, o))
						{
							if (size >= 0L)
							{
								bytes += size;
								files++;
							}
							if ((files & 1023) == 0 && Environment.TickCount64 - said > 200L)
							{
								said = Environment.TickCount64;
								if (stop.IsCancellationRequested)
								{
									return;
								}
								Tell(bytes, files, false);
							}
						}
					}
				}
				catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
				{
				}
				Tell(bytes, files, true);
			});

			void Tell(long bytes, int files, bool done) => Dispatcher.BeginInvoke((Action)delegate
			{
				if (!stop.IsCancellationRequested)
				{
					(_bytes, _files, _counted) = (bytes, files, done);
					InvalidateVisual();
				}
			});
		};
		_later.Stop();
		_later.Start();
	}

	private Action? _run;

	private IEnumerable<(string, string)> Facts()
	{
		if (_bytes >= 0L)
		{
			yield return ("Size", QuickLookFile.Size(_bytes) + (_counted ? "" : " \u2026"));
			yield return ("Contains", _files.ToString("N0") + (_files == 1 ? " file" : " files"));
		}
		foreach ((string, string) f in _facts)
		{
			yield return f;
		}
	}

	protected override void OnRender(DrawingContext dc)
	{
		double w = ActualWidth, h = ActualHeight, dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
		dc.DrawRectangle(Brushes.Transparent, null, new Rect(0.0, 0.0, w, h));
		if (w < 40.0 || h < 20.0)
		{
			return;
		}
		if (_flat)
		{
			double x = 12.0;
			Picture(dc, new Rect(x, (h - 48.0) / 2.0, 48.0, 48.0), dpi);
			x += 62.0;
			OneLine name = new OneLine(_name, _look.Strong, 13.0, _look.Ink, dpi, Math.Min(260.0, w - x - 10.0)), kind = new OneLine(_kind, _look.Face, 12.5, _look.Ink2, dpi, 260.0);
			name.Draw(dc, x, h / 2.0 - 18.0);
			kind.Draw(dc, x, h / 2.0 + 1.0);
			x += Math.Max(180.0, Math.Max(name.Width, kind.Width) + 34.0);
			(string What, string Value)[] facts = Facts().ToArray();
			for (int i = 0; i < facts.Length && x < w - 90.0; i += 2)
			{
				double most = 0.0;
				for (int n = i; n < Math.Min(i + 2, facts.Length); n++)
				{
					double y = n == i ? h / 2.0 - 18.0 : h / 2.0 + 1.0;
					OneLine what = new OneLine(facts[n].What + ":", _look.Face, 12.5, _look.Ink2, dpi), value = new OneLine(facts[n].Value, _look.Face, 12.5, _look.Ink, dpi, Math.Max(40.0, Math.Min(300.0, w - x - what.Width - 18.0)));
					what.Draw(dc, x, y);
					value.Draw(dc, x + what.Width + 6.0, y);
					most = Math.Max(most, what.Width + value.Width + 34.0);
				}
				x += most;
			}
			return;
		}
		double side = 18.0, large = Math.Min(w - 2.0 * side, Math.Min(208.0, Math.Max(64.0, h * 0.42)));
		double box = _one != null && FilePictures.HasPicture(_one) ? large : Math.Min(large, 128.0);
		Picture(dc, new Rect(Math.Round((w - box) / 2.0), 20.0, box, box), dpi);
		double top = 20.0 + box + 16.0;
		foreach (OneLine l in OneLine.Wrap(_name, _look.Strong, 14.0, _look.Ink, dpi, w - 2.0 * side, 3))
		{
			l.Draw(dc, Math.Round((w - l.Width) / 2.0), top);
			top += 19.0;
		}
		OneLine k = new OneLine(_kind, _look.Face, 12.5, _look.Ink2, dpi, w - 2.0 * side);
		k.Draw(dc, Math.Round((w - k.Width) / 2.0), top + 2.0);
		top += 34.0;
		foreach ((string what, string value) in Facts())
		{
			if (value.Length == 0)
			{
				continue;
			}
			dc.DrawRectangle(_look.Line, null, new Rect(side, top - 6.0, w - 2.0 * side, 1.0));
			OneLine a = new OneLine(what, _look.Face, 12.0, _look.Ink2, dpi);
			a.Draw(dc, side, top);
			double room = w - 2.0 * side - a.Width - 14.0;
			OneLine b = new OneLine(value, _look.Face, 12.0, _look.Ink, dpi, Math.Max(40.0, room));
			if (b.Cut)
			{
				top += 17.0;
				foreach (OneLine l in OneLine.Wrap(value, _look.Face, 12.0, _look.Ink, dpi, w - 2.0 * side, 3))
				{
					l.Draw(dc, side, top);
					top += 16.0;
				}
				top += 11.0;
			}
			else
			{
				b.Draw(dc, Math.Round(w - side - b.Width), top);
				top += 27.0;
			}
			if (top > h)
			{
				break;
			}
		}
	}

	private void Picture(DrawingContext dc, Rect box, double dpi)
	{
		if (_one == null)
		{
			// a few of them, one behind the other
			int n = Math.Min(3, _all.Count);
			double size = box.Width * 0.72, step = (box.Width - size) / Math.Max(1, n - 1);
			for (int i = n - 1; i >= 0; i--)
			{
				if (_all[i].Picture is ImageSource p)
				{
					Fit(dc, p, new Rect(box.X + i * step, box.Y + i * step, size, size), _all[i].Thumb, dpi);
				}
			}
			return;
		}
		if (_pictures.Of(_one, (int)Math.Round(box.Width * dpi)) is ImageSource s)
		{
			Fit(dc, s, box, _one.Thumb, dpi);
		}
	}

	private void Fit(DrawingContext dc, ImageSource s, Rect box, bool edge, double dpi)
	{
		(double w, double h) = s is BitmapSource b ? (b.PixelWidth / dpi, b.PixelHeight / dpi) : (s.Width, s.Height);
		double k = Math.Min(box.Width / w, box.Height / h);
		(w, h) = (Math.Round(w * k), Math.Round(h * k));
		Rect at = new Rect(Math.Round(box.X + (box.Width - w) / 2.0), Math.Round(box.Y + (box.Height - h) / 2.0), w, h);
		dc.DrawImage(s, at);
		if (edge)
		{
			dc.DrawRectangle(null, _look.Hair, new Rect(at.X + 0.5, at.Y + 0.5, Math.Max(0.0, w - 1.0), Math.Max(0.0, h - 1.0)));
		}
	}

	internal long QaBytes => _counted ? _bytes : -1L;
}
