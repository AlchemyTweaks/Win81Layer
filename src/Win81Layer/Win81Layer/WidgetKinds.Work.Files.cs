#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.ApplicationModel.DataTransfer;
using Clip = Windows.ApplicationModel.DataTransfer.Clipboard;
using DataFormats = System.Windows.DataFormats;
using DataObject = System.Windows.DataObject;

namespace Win81Layer;

// ===== clipboard: what Windows itself keeps (Win+V), only while its history is on and only through its own call. It lives in memory as
// long as the card is there; nothing of it is written to a file or into the log.

internal sealed class ClipboardView : WorkView
{
	internal sealed record Kept(string Id, string Text, ImageSource? Picture, object? From);

	private enum State { Asking, Off, Denied, Here }

	private State _state = State.Asking;

	private List<Kept> _kept = new List<Kept>();

	private FrameworkElement? _off, _none, _cover;

	private TextBlock? _noneText;

	private string? _copied;

	private long _since;

	private bool _listens, _reading, _again;

	private Dispatcher? _ui;

	internal override bool Titled => true;

	internal override bool OnlyWhenSeen => true;

	private bool Covered => Item.Get("cover") == "1";

	protected override FrameworkElement Make()
	{
		_ui = Dispatcher.CurrentDispatcher;
		List = new WorkList(Tone);
		_noneText = Sentence("Nothing copied yet", Size == "S" ? Tone.Small + 1.0 : Tone.Normal);
		_none = new StackPanel { VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false, Visibility = Visibility.Collapsed, Children = { Put(Glyph(0xE77F, Size == "S" ? 18.0 : 22.0, Tone.Ink2), 0.0, 0.0, 0.0, 5.0), _noneText } };
		_cover = new StackPanel { VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false, Visibility = Visibility.Collapsed, Children = { Put(Glyph(0xED1A, Size == "S" ? 18.0 : 22.0, Tone.Ink2), 0.0, 0.0, 0.0, 5.0), Sentence(Size == "S" ? "Covered" : "Covered. Point here to see it", Size == "S" ? Tone.Small + 1.0 : Tone.Normal) } };
		_off = Size == "S" ? Empty(0xE77F, "History is off", "", "Settings", Settings) : Empty(0xE77F, "Clipboard history is off in Windows", Size == "L" ? "With it on, what you copy stays here for a while. This card keeps nothing itself." : "", "Open settings", Settings);
		_off.Visibility = Visibility.Collapsed;
		Grid all = new Grid { Background = Look.HitOnly, Children = { Put(List, -6.0, 0.0, -6.0), _none, _cover, _off } };
		all.MouseEnter += delegate { Show(); };
		all.MouseLeave += delegate { Show(); };
		if (!Sample)
		{
			Listen(true);
			Read();
		}
		return all;
	}

	internal override void Dispose()
	{
		Listen(false);
		_kept = new List<Kept>();
		base.Dispose();
	}

	private static void Settings() => FileShell.Open("ms-settings:clipboard");

	private static Task _line = Task.CompletedTask;

	// ----- Windows' own list

	private void Listen(bool on)
	{
		if (on == _listens || SettingsStore.ReadOnlyDiagnostics)
		{
			return;
		}
		_listens = on;
		// (one after the other: a card that is closed at once must not be left listening)
		_line = _line.ContinueWith(delegate
		{
			try
			{
				if (on)
				{
					Clip.HistoryChanged += Changes;
					Clip.HistoryEnabledChanged += Turned;
				}
				else
				{
					Clip.HistoryChanged -= Changes;
					Clip.HistoryEnabledChanged -= Turned;
				}
			}
			catch (Exception ex)
			{
				Logger.Log("Clipboard card: " + ex.GetType().Name);
			}
		}, TaskScheduler.Default);
	}

	private void Changes(object? sender, ClipboardHistoryChangedEventArgs e) => Turned(sender, e);

	private void Turned(object? sender, object e) => _ui?.BeginInvoke(DispatcherPriority.Background, (Action)delegate
	{
		if (_listens)
		{
			Read();
		}
	});

	private void Read()
	{
		if (_reading || SettingsStore.ReadOnlyDiagnostics)
		{
			_again = _reading;
			return;
		}
		_reading = true;
		Dictionary<string, Kept> had = _kept.ToDictionary(k => k.Id, StringComparer.Ordinal);
		int px = Size == "L" ? 96 : 54;
		Task.Run(async delegate
		{
			State state = State.Denied;
			List<Kept> kept = new List<Kept>();
			try
			{
				(state, kept) = await Ask(had, px);
			}
			catch (Exception ex)
			{
				Logger.Log("Clipboard card: " + ex.GetType().Name);
			}
			_ui?.BeginInvoke(DispatcherPriority.Background, (Action)delegate
			{
				_reading = false;
				if (!_listens)
				{
					return;
				}
				(_state, _kept) = (state, kept);
				if (Owner != null && Owner.Seen())
				{
					Show();
				}
				if (_again)
				{
					_again = false;
					Read();
				}
			});
		});
	}

	// Only the beginning of a text is taken, and a picture as small as it is shown.
	private static async Task<(State, List<Kept>)> Ask(Dictionary<string, Kept> had, int px)
	{
		List<Kept> kept = new List<Kept>();
		if (!Clip.IsHistoryEnabled())
		{
			return (State.Off, kept);
		}
		ClipboardHistoryItemsResult r = await Clip.GetHistoryItemsAsync();
		if (r.Status != ClipboardHistoryItemsResultStatus.Success)
		{
			return (r.Status == ClipboardHistoryItemsResultStatus.ClipboardHistoryDisabled ? State.Off : State.Denied, kept);
		}
		foreach (ClipboardHistoryItem i in r.Items)
		{
			if (had.TryGetValue(i.Id, out Kept? old))
			{
				kept.Add(old with { From = i });
				continue;
			}
			try
			{
				if (i.Content.Contains(StandardDataFormats.Text))
				{
					string text = await i.Content.GetTextAsync();
					kept.Add(new Kept(i.Id, text.Length > 400 ? text.Substring(0, 400) : text, null, i));
				}
				else if (i.Content.Contains(StandardDataFormats.Bitmap))
				{
					using Windows.Storage.Streams.IRandomAccessStreamWithContentType from = await (await i.Content.GetBitmapAsync()).OpenReadAsync();
					using Stream s = from.AsStreamForRead();
					using MemoryStream all = new MemoryStream();
					await s.CopyToAsync(all);
					all.Position = 0L;
					BitmapImage b = new BitmapImage();
					b.BeginInit();
					(b.CacheOption, b.DecodePixelHeight, b.StreamSource) = (BitmapCacheOption.OnLoad, px, all);
					b.EndInit();
					b.Freeze();
					kept.Add(new Kept(i.Id, "", b, i));
				}
			}
			catch (Exception ex) when (ex is not OutOfMemoryException)
			{
				// (one that cannot be read is not shown)
			}
		}
		return (State.Here, kept);
	}

	// For the test: whether Windows' call answers here at all. Nothing of what it answers is looked at.
	internal static async Task<string> QaState() => !Clip.IsHistoryEnabled() ? "off" : (await Clip.GetHistoryItemsAsync()).Status.ToString();

	// ----- shown

	protected override void Fill() => Show();

	private void Show()
	{
		if (List == null)
		{
			return;
		}
		List<Kept> kept = Sample ? Pretend() : _kept;
		State state = Sample ? WorkSample.State == "empty" ? State.Off : State.Here : _state;
		bool cover = Covered && !Sample && state == State.Here && kept.Count > 0 && Owner?.IsMouseOver != true;
		_off!.Visibility = state == State.Off ? Visibility.Visible : Visibility.Collapsed;
		_cover!.Visibility = cover ? Visibility.Visible : Visibility.Collapsed;
		_none!.Visibility = state == State.Denied || (state == State.Here && kept.Count == 0) ? Visibility.Visible : Visibility.Collapsed;
		_noneText!.Text = state == State.Denied ? "Windows does not give its list now" : "Nothing copied yet";
		List.Visibility = cover || state != State.Here ? Visibility.Hidden : Visibility.Visible;
		Aside(state == State.Here && kept.Count > 0 && !cover ? kept.Count.ToString(Local) : "");
		double high = Size == "L" ? 30.0 : 27.0;
		List.Set(kept.Select(k => new WorkLine(k.Id, _copied == k.Id ? "1" : "", k.Picture != null ? Size == "L" ? 60.0 : 40.0 : high, () => Line(k, k.Picture != null ? Size == "L" ? 60.0 : 40.0 : high))));
	}

	internal static string OneLine(string text)
	{
		string s = string.Join(" ", text.Split(new[] { ' ', '\t', '\r', '\n', '\u00A0' }, StringSplitOptions.RemoveEmptyEntries));
		return s.Length > 160 ? s.Substring(0, 160) : s;
	}

	private WorkRow Line(Kept k, double high)
	{
		bool done = _copied == k.Id;
		string line = OneLine(k.Text);
		FrameworkElement mark;
		if (done)
		{
			mark = Glyph(0xE73E, 12.0, Tone.Tiles ? Tone.Ink : Tone.Good);
		}
		else if (k.Picture != null)
		{
			double tall = high - 8.0;
			mark = new Border { Height = tall, Width = Math.Min(Size == "S" ? 74.0 : 150.0, Math.Max(20.0, tall * k.Picture.Width / Math.Max(1.0, k.Picture.Height))), CornerRadius = new CornerRadius(Tone.Tiles ? 0.0 : 4.0), Background = new ImageBrush(k.Picture) { Stretch = Stretch.UniformToFill } };
		}
		else if (ColourOf(line) is Color c)
		{
			mark = new Border { Width = 14.0, Height = 14.0, CornerRadius = new CornerRadius(Tone.Tiles ? 0.0 : Tone.Mac ? 7.0 : 3.0), Background = Tone.Paint(c), BorderBrush = Tone.Line, BorderThickness = new Thickness(1.0) };
		}
		else
		{
			mark = Glyph(line.StartsWith("http", StringComparison.OrdinalIgnoreCase) && line.Contains("://") && !line.Contains(' ') ? 0xE71B : 0xE8E4, 12.0, Tone.Ink2);
		}
		if (k.Picture == null || done)
		{
			mark.Width = 16.0;
		}
		WorkRow r = Entry(k.Id, high, mark, done ? "Copied" : line.Length > 0 ? line : k.Picture != null ? Size == "S" ? "" : "Picture" : "(empty)", size: Size == "L" ? Tone.Normal : Tone.Normal - 1.0);
		if (k.Picture != null && !done)
		{
			r.Title!.Foreground = Tone.Ink2;
		}
		r.Click = delegate { Copy(k); };
		r.Tools = new (int, string, Action)[] { (0xE711, "Take it off Windows' list", delegate { Forget(k); }) };
		return r;
	}

	// "#C8692F", "c8692f" alone on its line
	internal static Color? ColourOf(string s)
	{
		string h = s.TrimStart('#');
		return h.Length == 6 && (s.Length == 7 || h.Any(char.IsAsciiDigit)) && h.All(char.IsAsciiHexDigit) ? WidgetTone.Hex(int.Parse(h, NumberStyles.HexNumber, CultureInfo.InvariantCulture)) : null;
	}

	private void Copy(Kept k)
	{
		if (Sample || k.From is not ClipboardHistoryItem i)
		{
			return;
		}
		Task.Run(delegate
		{
			try
			{
				if (Clip.SetHistoryItemAsContent(i) != SetHistoryItemAsContentStatus.Success)
				{
					return;
				}
				_ui?.BeginInvoke(DispatcherPriority.Normal, (Action)delegate
				{
					(_copied, _since) = (k.Id, Environment.TickCount64);
					Show();
					if (Owner != null)
					{
						Owner.Due = Environment.TickCount64 + 1300L;
						Widgets.Plan();
					}
				});
			}
			catch (Exception ex)
			{
				Logger.Log("Clipboard card: " + ex.GetType().Name);
			}
		});
	}

	private void Forget(Kept k)
	{
		if (!Sample && k.From is ClipboardHistoryItem i)
		{
			Task.Run(delegate
			{
				try
				{
					Clip.DeleteItemFromHistory(i);
				}
				catch (Exception ex)
				{
					Logger.Log("Clipboard card: " + ex.GetType().Name);
				}
			});
		}
	}

	// (the word "Copied" goes again)
	protected override long Later(long now)
	{
		if (_copied == null)
		{
			return long.MaxValue;
		}
		if (now - _since >= 1250L)
		{
			_copied = null;
			Show();
			return long.MaxValue;
		}
		return _since + 1300L;
	}

	protected override void RowMenu(ContextMenu m, WorkRow row)
	{
		if (_kept.Find(k => k.Id == row.Id) is not Kept k)
		{
			return;
		}
		m.Items.Add(TaskbarContextMenu.Leaf("Copy it again", 0xE8C8, delegate { Copy(k); }));
		if (OneLine(k.Text) is { } link && link.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && !link.Contains(' ') && link.Length < 160)
		{
			m.Items.Add(TaskbarContextMenu.Leaf("Open the link", 0xE8A7, delegate { WidgetFeeds.Open(link); }));
		}
		m.Items.Add(TaskbarContextMenu.Leaf("Take it off Windows' list", 0xE74D, delegate { Forget(k); }));
	}

	protected override void CardMenu(ContextMenu m)
	{
		m.Items.Add(TaskbarContextMenu.Check("Cover it until I point here", Covered, on =>
		{
			Keep("cover", on ? "1" : null);
			Show();
		}));
		m.Items.Add(TaskbarContextMenu.Leaf("Clipboard settings", 0xE713, Settings));
	}

	private static List<Kept> Pretend()
	{
		List<Kept> list = new List<Kept> { new Kept("1", "The meeting moves to Thursday at ten", null, null), new Kept("2", "https://www.wikipedia.org/", null, null), new Kept("3", "#C8692F", null, null), new Kept("p", "", Sunset(), null), new Kept("4", "Αριθμός παραγγελίας 20417", null, null), new Kept("5", "Thank you, see you on Monday", null, null) };
		if (WorkSample.State == "full")
		{
			list.Insert(0, new Kept("0", "Ηλεκτροεγκεφαλογράφημα και ωτορινολαρυγγολόγος: μία πολύ μεγάλη γραμμή\r\n που δεν χωράει", null, null));
			list.AddRange(Enumerable.Range(0, 14).Select(i => new Kept("n" + i, "Line " + i, null, null)));
		}
		return list;
	}

	private static ImageSource Sunset()
	{
		DrawingGroup g = new DrawingGroup();
		g.Children.Add(new GeometryDrawing(new LinearGradientBrush(WidgetTone.Hex(0xE9B872), WidgetTone.Hex(0x8C4A3C), 90.0), null, new RectangleGeometry(new Rect(0.0, 0.0, 160.0, 90.0))));
		g.Children.Add(new GeometryDrawing(new SolidColorBrush(WidgetTone.Hex(0xFFF1D6)), null, new EllipseGeometry(new Point(108.0, 44.0), 14.0, 14.0)));
		g.Children.Add(new GeometryDrawing(new SolidColorBrush(WidgetTone.Hex(0x3C2A2E)), null, Geometry.Parse("M0,66 L40,48 L70,62 L112,54 L160,70 L160,90 L0,90 Z")));
		DrawingImage i = new DrawingImage(g);
		i.Freeze();
		return i;
	}
}

// Pictures of files for the cards: a photograph small, everything else its icon; made off the UI thread and kept while the card is there.
internal sealed class WorkPictures
{
	private readonly Dictionary<string, ImageSource?> _had = new Dictionary<string, ImageSource?>(StringComparer.OrdinalIgnoreCase);

	internal void Later(string path, Image into, int px)
	{
		if (_had.TryGetValue(path, out ImageSource? had))
		{
			into.Source = had;
			return;
		}
		Dispatcher ui = Dispatcher.CurrentDispatcher;
		Task.Run(delegate
		{
			ImageSource? s = null;
			try
			{
				s = (File.Exists(path) ? FilePictures.Photo(path, px) : null) ?? AppInventory.LoadShellIcon(path, px);
			}
			catch (Exception ex) when (ex is not OutOfMemoryException)
			{
			}
			if (s is { IsFrozen: false })
			{
				s.Freeze();
			}
			ui.BeginInvoke(DispatcherPriority.Background, (Action)delegate
			{
				_had[path] = s;
				into.Source = s;
			});
		});
	}
}

// Lies over a line that can be dragged out of the card: a press is a click, a drag takes what the line stands for with it.
internal sealed class WorkPull : Thumb
{
	internal WorkPull(Action click, Action pull)
	{
		Template = WorkKey.Nothing;
		Focusable = false;
		Point down = default;
		DragStarted += delegate { down = Mouse.GetPosition(this); };
		DragDelta += delegate
		{
			Vector by = Mouse.GetPosition(this) - down;
			if (Math.Abs(by.X) > SystemParameters.MinimumHorizontalDragDistance || Math.Abs(by.Y) > SystemParameters.MinimumVerticalDragDistance)
			{
				CancelDrag();
				pull();
			}
		};
		DragCompleted += delegate(object sender, DragCompletedEventArgs e)
		{
			if (!e.Canceled)
			{
				click();
			}
		};
	}

	protected override void OnRender(DrawingContext dc) => dc.DrawRectangle(Look.HitOnly, null, new Rect(RenderSize));
}

// ===== shelf: put files or links down here while you work, take them along later. It holds where they are, nothing else: a file is never
// moved, changed or deleted by it.

internal sealed class ShelfView : WorkView
{
	private readonly WorkPictures _pictures = new WorkPictures();

	private readonly Dictionary<string, bool> _there = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

	private FrameworkElement? _none;

	internal override bool Titled => true;

	internal override bool OnlyWhenSeen => true;

	internal override bool Drops => true;

	internal static bool IsLink(string s) => s.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || s.StartsWith("http://", StringComparison.OrdinalIgnoreCase);

	private List<string> Things => Sample ? WorkSample.State == "empty" ? new List<string>() : WorkSample.State == "full" ? Pretend.Concat(Enumerable.Range(1, 9).Select(i => "D:\\Photos\\IMG_020" + i + ".jpg")).ToList() : Pretend : Book.Shelf;

	private static readonly List<string> Pretend = new List<string> { "D:\\Work\\Proposal.docx", "D:\\Work\\Ηλεκτροεγκεφαλογράφημα και ωτορινολαρυγγολόγος.pdf", "https://www.wikipedia.org/wiki/Shelf", "D:\\Work\\Budget 2027.xlsx" };

	internal static string NameOf(string s)
	{
		if (!IsLink(s))
		{
			string n = Path.GetFileName(s.TrimEnd('\\'));
			return n.Length > 0 ? n : s;
		}
		return Uri.TryCreate(s, UriKind.Absolute, out Uri? u) ? u.Host.Replace("www.", "") + (u.AbsolutePath.Length > 1 ? Uri.UnescapeDataString(u.AbsolutePath) : "") : s;
	}

	private double High => Size == "L" ? 40.0 : 34.0;

	protected override FrameworkElement Make()
	{
		List = new WorkList(Tone) { Moved = (id, behind, _) => Do(b =>
		{
			if (b.Shelf.Remove(id))
			{
				b.Shelf.Insert(behind == null ? 0 : b.Shelf.IndexOf(behind) + 1, id);
			}
		}) };
		_none = Empty(0xE896, Size == "S" ? "Drop files here" : "Drop files or links here", Size == "L" ? "Drag them out again where you need them" : "");
		_none.IsHitTestVisible = false;
		return new Grid { Children = { Put(List, -6.0, 0.0, -6.0), _none } };
	}

	protected override void Fill()
	{
		List<string> all = Things;
		_none!.Visibility = all.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
		Aside(all.Count > 1 ? all.Count.ToString(Local) : "");
		List!.Set(all.Select(s => new WorkLine(s, _there.TryGetValue(s, out bool t) && !t ? "gone" : "", High, () => Line(s))));
		Look(all);
	}

	// Is each file still where it was? Asked in the background: a drive that sleeps or is away takes its time.
	private bool _looking;

	private void Look(List<string> all)
	{
		string[] ask = all.Where(s => !IsLink(s)).ToArray();
		if (Sample || _looking || ask.Length == 0)
		{
			return;
		}
		_looking = true;
		Dispatcher ui = Dispatcher.CurrentDispatcher;
		Task.Run(delegate
		{
			Dictionary<string, bool> now = ask.Distinct(StringComparer.OrdinalIgnoreCase).ToDictionary(s => s, s => File.Exists(s) || Directory.Exists(s), StringComparer.OrdinalIgnoreCase);
			ui.BeginInvoke(DispatcherPriority.Background, (Action)delegate
			{
				bool other = now.Any(n => !_there.TryGetValue(n.Key, out bool had) ? !n.Value : had != n.Value);
				foreach (KeyValuePair<string, bool> n in now)
				{
					_there[n.Key] = n.Value;
				}
				if (other)
				{
					Fill();
				}
				_looking = false;
			});
		});
	}

	private WorkRow Line(string s)
	{
		bool link = IsLink(s), gone = _there.TryGetValue(s, out bool t) && !t;
		double side = Size == "L" ? 28.0 : 22.0;
		WorkRow r = new WorkRow(Tone, s, High);
		FrameworkElement mark;
		if (link || gone)
		{
			mark = new Grid { Children = { Put(Glyph(gone ? 0xE7BA : 0xE71B, 16.0, Tone.Ink2), down: VerticalAlignment.Center) } };
		}
		else
		{
			Image i = new Image { Stretch = Stretch.Uniform };
			if (Sample)
			{
				i.Source = FilePictures.Paper(Path.GetExtension(s), 40);
			}
			else
			{
				_pictures.Later(s, i, (int)Math.Ceiling(side * 1.5));
			}
			mark = i;
		}
		(mark.Width, mark.Height) = (side, side);
		r.Title = Text(NameOf(s), Tone.Normal);
		StackPanel two = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { r.Title } };
		string where = gone ? "Not there any more" : link ? "Link" : NameOf(Path.GetDirectoryName(s) ?? "");
		if (Size == "L" && where.Length > 0)
		{
			two.Children.Add(r.Under = Text(where, Tone.Small, Tone.Ink2));
		}
		if (gone)
		{
			r.Title.Foreground = Tone.Ink2;
		}
		DockPanel inside = new DockPanel { Children = { To(Put(mark, 0.0, 0.0, 10.0), Dock.Left), two } };
		// (the whole line can be taken and dragged out)
		WorkPull pull = new WorkPull(delegate { Open(s); }, delegate { Pull(r, new[] { s }); }) { ToolTip = link || gone ? null : s };
		AutomationProperties.SetName(pull, NameOf(s));
		r.Middle.VerticalAlignment = VerticalAlignment.Stretch;
		r.Middle.Children.Add(inside);
		r.Middle.Children.Add(pull);
		r.Dock.Children.Add(r.Middle);
		r.Click = delegate { Open(s); };
		r.Tools = new (int, string, Action)[] { (0xE711, "Take it off the shelf (the file stays)", delegate { Off(s); }) };
		AutomationProperties.SetName(r, NameOf(s) + ", " + where);
		return r;
	}

	private void Open(string s)
	{
		if (Sample)
		{
			return;
		}
		if (IsLink(s))
		{
			WidgetFeeds.Open(s);
		}
		else
		{
			FileShell.Open(s);
		}
	}

	private void Off(string s) => Delete(Book.Shelf, x => x == s, NameOf(s));

	// Out of the card: copied or linked where they are dropped, never moved away from their place.
	private void Pull(UIElement from, string[] what)
	{
		if (Sample || what.Length == 0)
		{
			return;
		}
		DragDropEffects done = DragDropEffects.None;
		try
		{
			from.Opacity = 0.5;
			done = DragDrop.DoDragDrop(from, Pack(what), DragDropEffects.Copy | DragDropEffects.Link);
		}
		catch (Exception ex)
		{
			Logger.Log("Shelf: " + ex.GetType().Name);
		}
		finally
		{
			from.Opacity = 1.0;
		}
		if (done != DragDropEffects.None && Item.Get("leave") == "1" && !_back)
		{
			Delete(Book.Shelf, x => what.Contains(x), what.Length == 1 ? NameOf(what[0]) : what.Length + " things");
		}
		_back = false;
	}

	private bool _back;

	internal static DataObject Pack(string[] what)
	{
		DataObject d = new DataObject();
		string[] files = what.Where(s => !IsLink(s)).ToArray(), links = what.Where(IsLink).ToArray();
		if (files.Length > 0)
		{
			d.SetData(DataFormats.FileDrop, files);
		}
		if (links.Length > 0)
		{
			d.SetData(DataFormats.UnicodeText, string.Join("\r\n", links));
			byte[] url = System.Text.Encoding.Unicode.GetBytes(links[0] + "\0");
			d.SetData("UniformResourceLocatorW", new MemoryStream(url));
		}
		return d;
	}

	internal override bool Takes(IDataObject data) => data.GetDataPresent(DataFormats.FileDrop) || data.GetDataPresent(DataFormats.UnicodeText) && IsLink(((data.GetData(DataFormats.UnicodeText) as string) ?? "").Trim());

	internal override void Take(IDataObject data)
	{
		string[] what = FilesDrag.PathsOf(data);
		if (what.Length == 0 && data.GetData(DataFormats.UnicodeText) is string text)
		{
			what = text.Split('\n').Select(s => s.Trim()).Where(s => IsLink(s) && s.Length < 2000).ToArray();
		}
		_back = true;   // (dragged from the shelf to the shelf: it stays)
		Do(b => Put(b.Shelf, what));
	}

	// What is put down last stands first; what was there already comes forward.
	internal static void Put(List<string> shelf, string[] what)
	{
		shelf.RemoveAll(s => what.Contains(s, StringComparer.OrdinalIgnoreCase));
		shelf.InsertRange(0, what.Distinct(StringComparer.OrdinalIgnoreCase));
		if (shelf.Count > 60)
		{
			shelf.RemoveRange(60, shelf.Count - 60);
		}
	}

	protected override void RowMenu(ContextMenu m, WorkRow row)
	{
		string s = row.Id;
		m.Items.Add(TaskbarContextMenu.Leaf("Open", 0xE8E5, delegate { Open(s); }));
		if (!IsLink(s))
		{
			m.Items.Add(TaskbarContextMenu.Leaf("Show in its folder", 0xED25, delegate { ShellLaunch.Run(delegate { FileShell.OpenLocation(s); }); }));
		}
		m.Items.Add(TaskbarContextMenu.Leaf(IsLink(s) ? "Copy the link" : "Copy its path", 0xE8C8, delegate { FileShell.CopyText(s); }));
		m.Items.Add(TaskbarContextMenu.Leaf("Take it off the shelf", 0xE711, delegate { Off(s); }));
	}

	protected override void CardMenu(ContextMenu m)
	{
		m.Items.Add(TaskbarContextMenu.Check("What is dragged out leaves the shelf", Item.Get("leave") == "1", on => Keep("leave", on ? "1" : null)));
		if (Book.Shelf.Count > 0)
		{
			m.Items.Add(TaskbarContextMenu.Leaf("Copy all files", 0xE8C8, delegate
			{
				string[] files = Book.Shelf.Where(x => !IsLink(x)).ToArray();
				if (files.Length > 0)
				{
					FileShell.Work("shelf", delegate { System.Windows.Clipboard.SetDataObject(Pack(files), copy: true); });
				}
			}));
			m.Items.Add(TaskbarContextMenu.Leaf("Clear the shelf (the files stay)", 0xE74D, delegate { Delete(Book.Shelf, _ => true, "the whole shelf"); }));
		}
	}
}

// ===== project folders: each with the file in it that was changed last. Looked up in the background, with a limit in depth, number and
// time, when the card is opened, pointed at again after a while, and every quarter of an hour while it can be seen.

internal sealed class FoldersView : WorkView
{
	internal sealed record Newest(string? File, DateTime When, bool There);

	private static readonly Dictionary<string, Newest> Known = new Dictionary<string, Newest>(StringComparer.OrdinalIgnoreCase);

	private static readonly string[] Passed = { "node_modules", "bin", "obj", "__pycache__", "venv", "dist", "target", "packages" };

	private readonly WorkPictures _pictures = new WorkPictures();

	private FrameworkElement? _none;

	private long _looked = long.MinValue;

	private bool _looking;

	internal override bool Titled => true;

	internal override bool OnlyWhenSeen => true;

	internal override bool Drops => true;

	private double High => Size == "S" ? 34.0 : 40.0;

	private static readonly string[] Pretend = { "D:\\Work\\New site", "D:\\Work\\Video for March", "D:\\Work\\Ηλεκτροεγκεφαλογραφήματα πελατών", "D:\\Work\\Launcher" };

	private IReadOnlyList<string> All => !Sample ? Book.Folders : WorkSample.State == "empty" ? Array.Empty<string>() : WorkSample.State == "full" ? Pretend.Concat(Enumerable.Range(1, 9).Select(i => "D:\\Work\\Client " + i)).ToArray() : Pretend;

	protected override FrameworkElement Make()
	{
		List = new WorkList(Tone) { Moved = (id, behind, _) => Do(b =>
		{
			if (b.Folders.Remove(id))
			{
				b.Folders.Insert(behind == null ? 0 : b.Folders.IndexOf(behind) + 1, id);
			}
		}) };
		_none = Empty(0xE8B7, Size == "S" ? "No folders yet" : "Keep your project folders here", Size == "L" ? "Drop a folder here, or choose one" : "", Size == "S" ? "Choose" : "Choose a folder", Choose);
		Grid all = new Grid { Background = Win81Layer.Look.HitOnly, Children = { Put(List, -6.0, 0.0, -6.0), _none } };
		all.MouseEnter += delegate
		{
			if (Environment.TickCount64 - _looked > 30000L)
			{
				Look();
			}
		};
		return all;
	}

	protected override void Fill()
	{
		IReadOnlyList<string> all = All;
		_none!.Visibility = all.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
		List!.Set(all.Select(f => new WorkLine(f, "", High, () => Line(f), r => Update(r, f))));
		if (_looked == long.MinValue || Environment.TickCount64 - _looked > 890000L || all.Any(f => !Known.ContainsKey(f)))
		{
			Look();
		}
	}

	protected override long Later(long now) => All.Count == 0 ? long.MaxValue : now + 900000L;

	private WorkRow Line(string f)
	{
		double side = Size == "S" ? 20.0 : 28.0;
		Image i = new Image { Width = side, Height = side, Stretch = Stretch.Uniform };
		if (Sample)
		{
			i.Source = Folder();
		}
		else
		{
			_pictures.Later(f, i, (int)Math.Ceiling(side * 1.5));
		}
		WorkRow r = Entry(f, High, i, ShelfView.NameOf(f), " ", " ");
		r.Click = delegate { Open(f); };
		r.Tools = Size == "S" ? Array.Empty<(int, string, Action)>() : new (int, string, Action)[] { (0xE8A5, "Open its newest file", delegate { OpenNewest(f); }) };
		r.Moves = true;
		return r;
	}

	private static ImageSource Folder()
	{
		DrawingGroup g = new DrawingGroup();
		g.Children.Add(new GeometryDrawing(new SolidColorBrush(WidgetTone.Hex(0xD9A441)), null, Geometry.Parse("M1,5 Q1,3 3,3 L9,3 L12,6 L25,6 Q27,6 27,8 L27,23 Q27,25 25,25 L3,25 Q1,25 1,23 Z")));
		g.Children.Add(new GeometryDrawing(new SolidColorBrush(WidgetTone.Hex(0xF2C766)), null, Geometry.Parse("M1,10 Q1,9 2,9 L26,9 Q27,9 27,10 L27,23 Q27,25 25,25 L3,25 Q1,25 1,23 Z")));
		DrawingImage i = new DrawingImage(g);
		i.Freeze();
		return i;
	}

	private void Update(WorkRow r, string f)
	{
		Newest? n = Sample ? new Newest(new[] { "Offer.docx", "Ηλεκτροεγκεφαλογράφημα και ωτορινολαρυγγολόγος.docx", "Cut 3.mp4" }[f.Length % 3], DateTime.Now.AddMinutes(-f.Length * f.Length), true) : Known.GetValueOrDefault(f);
		r.Under!.Text = n == null ? "" : !n.There ? "Not there now" : n.File == null ? "Empty" : Path.GetFileName(n.File);
		r.End!.Text = n is { There: true, File: not null } && Size != "S" ? NewsView.Ago(n.When, DateTime.Now) : "";
		r.End.Visibility = r.End.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
		r.Title!.Foreground = n is { There: false } ? Tone.Ink2 : Tone.Ink;
		AutomationProperties.SetName(r, r.Title.Text + (r.Under.Text.Length > 0 ? ", newest: " + r.Under.Text : ""));
	}

	private void Look()
	{
		if (Sample || _looking || SettingsStore.ReadOnlyDiagnostics || Book.Folders.Count == 0)
		{
			return;
		}
		(_looking, _looked) = (true, Environment.TickCount64);
		string[] all = Book.Folders.ToArray();
		Dispatcher ui = Dispatcher.CurrentDispatcher;
		Task.Run(delegate
		{
			foreach (string f in all)
			{
				Newest n = Find(f, 400);
				ui.BeginInvoke(DispatcherPriority.Background, (Action)delegate
				{
					Known[f] = n;
					if (List?.Find(f) is WorkRow r)
					{
						Update(r, f);
					}
				});
			}
			ui.BeginInvoke(DispatcherPriority.Background, (Action)delegate { _looking = false; });
		});
	}

	// The file changed last in this folder and up to three below it. Hidden ones and those programs make by the thousand are passed by.
	internal static Newest Find(string folder, int ms)
	{
		string? best = null;
		DateTime when = DateTime.MinValue;
		Stopwatch sw = Stopwatch.StartNew();
		try
		{
			if (!Directory.Exists(folder))
			{
				return new Newest(null, when, false);
			}
			Queue<(DirectoryInfo D, int Deep)> next = new Queue<(DirectoryInfo, int)>();
			next.Enqueue((new DirectoryInfo(folder), 0));
			EnumerationOptions how = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint };
			int seen = 0;
			while (next.Count > 0 && sw.ElapsedMilliseconds < ms && seen < 20000)
			{
				(DirectoryInfo d, int deep) = next.Dequeue();
				foreach (FileSystemInfo i in d.EnumerateFileSystemInfos("*", how))
				{
					seen++;
					if (i is DirectoryInfo sub)
					{
						if (deep < 3 && !sub.Name.StartsWith('.') && !Passed.Contains(sub.Name, StringComparer.OrdinalIgnoreCase))
						{
							next.Enqueue((sub, deep + 1));
						}
					}
					else if (i.LastWriteTime > when && !i.Name.StartsWith('~') && !i.Name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
					{
						(best, when) = (i.FullName, i.LastWriteTime);
					}
					if ((seen & 255) == 0 && sw.ElapsedMilliseconds > ms)
					{
						break;
					}
				}
			}
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException)
		{
		}
		return new Newest(best, when, true);
	}

	private void Open(string f)
	{
		if (!Sample)
		{
			FileShell.Open(f);
		}
	}

	private void OpenNewest(string f)
	{
		if (!Sample && Known.GetValueOrDefault(f)?.File is string file)
		{
			FileShell.Open(file);
		}
	}

	private void Choose()
	{
		if (Sample)
		{
			return;
		}
		Microsoft.Win32.OpenFolderDialog ask = new Microsoft.Win32.OpenFolderDialog { Title = "A project folder", Multiselect = true };
		if (ask.ShowDialog() == true)
		{
			AddAll(ask.FolderNames);
		}
	}

	private void AddAll(string[] folders) => Do(b =>
	{
		foreach (string f in folders.Where(f => f.Length > 0 && !b.Folders.Contains(f, StringComparer.OrdinalIgnoreCase)))
		{
			b.Folders.Add(f);
		}
		_looked = long.MinValue;
	});

	internal override bool Takes(IDataObject data) => data.GetDataPresent(DataFormats.FileDrop);

	// (a file that is dropped stands for the folder it is in)
	internal override void Take(IDataObject data)
	{
		string[] what = FilesDrag.PathsOf(data);
		Dispatcher ui = Dispatcher.CurrentDispatcher;
		Task.Run(delegate
		{
			string[] folders = what.Select(p => Directory.Exists(p) ? p : Path.GetDirectoryName(p) ?? "").Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
			ui.BeginInvoke(DispatcherPriority.Normal, (Action)delegate { AddAll(folders); });
		});
	}

	private void Remove(string f) => Delete(Book.Folders, x => x == f, ShelfView.NameOf(f));

	protected override void RowMenu(ContextMenu m, WorkRow row)
	{
		string f = row.Id;
		m.Items.Add(TaskbarContextMenu.Leaf("Open", 0xE8B7, delegate { Open(f); }));
		if (Known.GetValueOrDefault(f)?.File is string newest)
		{
			m.Items.Add(TaskbarContextMenu.Leaf("Open \u201C" + Short(Path.GetFileName(newest)) + "\u201D", 0xE8A5, delegate { OpenNewest(f); }));
			m.Items.Add(TaskbarContextMenu.Leaf("Show its newest file", 0xED25, delegate { ShellLaunch.Run(delegate { FileShell.OpenLocation(newest); }); }));
		}
		m.Items.Add(TaskbarContextMenu.Leaf("Take it off this card (the folder stays)", 0xE711, delegate { Remove(f); }));
	}

	protected override void CardMenu(ContextMenu m) => m.Items.Add(TaskbarContextMenu.Leaf("Add a folder\u2026", 0xE710, Choose));
}
