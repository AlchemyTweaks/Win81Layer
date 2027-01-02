#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Rendering;

namespace Win81Layer;

// The page one writes on: AvalonEdit's engine in our own clothes (its templates are not loaded at all), with what a notepad does
// to lines, the marks of a search, calm colours for code and a wheel that glides.
internal sealed class NotesEditor : TextEditor
{
	internal const int LongLine = 20_000;   // what is shown of one line at most

	internal const double Side = 20.0, Top = 12.0;

	private const string Ns = "xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" ";

	private static ControlTemplate? _mine, _area, _view;

	private static string Bar(bool across)
	{
		string page = "<RepeatButton Command=\"ScrollBar.Page{0}Command\" Focusable=\"False\" IsTabStop=\"False\" OverridesDefaultStyle=\"True\"><RepeatButton.Template><ControlTemplate TargetType=\"RepeatButton\"><Border Background=\"Transparent\"/></ControlTemplate></RepeatButton.Template></RepeatButton>";
		string thin = across ? "Height" : "Width", margin = across ? "2,0,2,3" : "0,2,3,2", place = across ? "VerticalAlignment=\"Bottom\"" : "HorizontalAlignment=\"Right\"";
		string over = "<Setter TargetName=\"Bd\" Property=\"" + thin + "\" Value=\"9\"/><Setter TargetName=\"Bd\" Property=\"Background\" Value=\"{DynamicResource Hub.ScrollThumbHover}\"/>";
		return "<ScrollBar x:Name=\"PART_" + (across ? "Horizontal" : "Vertical") + "ScrollBar\" " + (across ? "Grid.Row=\"1\" Height=\"14\" MinHeight=\"0\" Width=\"Auto\" Orientation=\"Horizontal\" Margin=\"12,0,12,0\"" : "HorizontalAlignment=\"Right\" Orientation=\"Vertical\" Width=\"14\"")
			+ " Focusable=\"False\" IsTabStop=\"False\" OverridesDefaultStyle=\"True\" Cursor=\"Arrow\""
			+ (across ? " Maximum=\"{TemplateBinding ScrollableWidth}\" ViewportSize=\"{TemplateBinding ViewportWidth}\" Visibility=\"{TemplateBinding ComputedHorizontalScrollBarVisibility}\" Value=\"{Binding HorizontalOffset, RelativeSource={RelativeSource TemplatedParent}, Mode=OneWay}\">"
				: " Maximum=\"{TemplateBinding ScrollableHeight}\" ViewportSize=\"{TemplateBinding ViewportHeight}\" Visibility=\"{TemplateBinding ComputedVerticalScrollBarVisibility}\" Value=\"{Binding VerticalOffset, RelativeSource={RelativeSource TemplatedParent}, Mode=OneWay}\">")
			+ "<ScrollBar.Template><ControlTemplate TargetType=\"ScrollBar\"><Grid Background=\"Transparent\"><Track x:Name=\"PART_Track\"" + (across ? " Orientation=\"Horizontal\"" : " Orientation=\"Vertical\" IsDirectionReversed=\"True\"") + ">"
			+ "<Track.DecreaseRepeatButton>" + string.Format(CultureInfo.InvariantCulture, page, across ? "Left" : "Up") + "</Track.DecreaseRepeatButton><Track.IncreaseRepeatButton>" + string.Format(CultureInfo.InvariantCulture, page, across ? "Right" : "Down") + "</Track.IncreaseRepeatButton>"
			+ "<Track.Thumb><Thumb Min" + (across ? "Width" : "Height") + "=\"32\" Focusable=\"False\" OverridesDefaultStyle=\"True\"><Thumb.Template><ControlTemplate TargetType=\"Thumb\"><Grid Background=\"Transparent\">"
			+ "<Border x:Name=\"Bd\" " + thin + "=\"6\" Margin=\"" + margin + "\" " + place + " SnapsToDevicePixels=\"True\" Background=\"{DynamicResource Hub.ScrollThumb}\" CornerRadius=\"{DynamicResource Notes.Thumb}\"/></Grid>"
			+ "<ControlTemplate.Triggers><Trigger Property=\"IsMouseOver\" Value=\"True\">" + over + "</Trigger><Trigger Property=\"IsDragging\" Value=\"True\">" + over + "</Trigger></ControlTemplate.Triggers></ControlTemplate></Thumb.Template></Thumb></Track.Thumb>"
			+ "</Track></Grid></ControlTemplate></ScrollBar.Template></ScrollBar>";
	}

	// The text takes the whole width; the bar at the right floats over the margin, the one below has a line of its own.
	internal static ControlTemplate View => _view ??= (ControlTemplate)XamlReader.Parse("<ControlTemplate " + Ns + "TargetType=\"ScrollViewer\"><Grid Background=\"Transparent\"><Grid.RowDefinitions><RowDefinition/><RowDefinition Height=\"Auto\"/></Grid.RowDefinitions>"
		+ "<ScrollContentPresenter x:Name=\"PART_ScrollContentPresenter\" CanContentScroll=\"{TemplateBinding CanContentScroll}\" Margin=\"{TemplateBinding Padding}\"/>" + Bar(false) + Bar(true) + "</Grid></ControlTemplate>");

	private static ControlTemplate Mine => _mine ??= (ControlTemplate)XamlReader.Parse("<ControlTemplate " + Ns + "TargetType=\"Control\"><ScrollViewer x:Name=\"PART_ScrollViewer\" Focusable=\"False\" CanContentScroll=\"True\" OverridesDefaultStyle=\"True\""
		+ " VerticalScrollBarVisibility=\"{TemplateBinding ScrollViewer.VerticalScrollBarVisibility}\" HorizontalScrollBarVisibility=\"{TemplateBinding ScrollViewer.HorizontalScrollBarVisibility}\" Padding=\"{TemplateBinding Padding}\""
		+ " Content=\"{Binding TextArea, RelativeSource={RelativeSource TemplatedParent}}\"/></ControlTemplate>");

	private static ControlTemplate Area => _area ??= (ControlTemplate)XamlReader.Parse("<ControlTemplate " + Ns + "TargetType=\"Control\"><DockPanel Focusable=\"False\"><ItemsControl DockPanel.Dock=\"Left\" Focusable=\"False\" ItemsSource=\"{Binding LeftMargins, RelativeSource={RelativeSource TemplatedParent}}\">"
		+ "<ItemsControl.Template><ControlTemplate TargetType=\"ItemsControl\"><StackPanel Orientation=\"Horizontal\" IsItemsHost=\"True\"/></ControlTemplate></ItemsControl.Template></ItemsControl>"
		+ "<ContentPresenter Panel.ZIndex=\"-1\" Focusable=\"False\" Content=\"{Binding TextView, RelativeSource={RelativeSource TemplatedParent}}\"/></DockPanel></ControlTemplate>");

	private sealed class Room : FrameworkElement
	{
		protected override Size MeasureOverride(Size a) => new Size(Width, 0.0);
	}

	private readonly Room _before = new Room { Width = Side }, _after = new Room { Width = 0.0 };

	private LineNumberMargin? _numbers;

	private ScrollViewer? _scroll;

	private readonly Marks _marks;

	private FilesLook _look = null!;

	internal NotesEditor()
	{
		OverridesDefaultStyle = true;
		Template = Mine;
		FocusVisualStyle = null;
		Background = null;
		VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
		HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
		Padding = new Thickness(0.0, Top, Side, 0.0);
		Cursor = Cursors.Arrow;
		TextArea.OverridesDefaultStyle = true;
		TextArea.Template = Area;
		TextArea.FocusVisualStyle = null;
		TextArea.Cursor = Cursors.IBeam;
		TextArea.SelectionForeground = null;
		TextArea.LeftMargins.Add(_before);
		TextArea.LeftMargins.Add(_after);
		AutomationProperties.SetName(this, "Text");
		AutomationProperties.SetName(TextArea, "Text");
		Options.EnableHyperlinks = false;   // (they are looked for in every line that is shown)
		Options.EnableEmailHyperlinks = false;
		Options.CutCopyWholeLine = false;
		Options.AllowScrollBelowDocument = false;
		Options.IndentationSize = 4;
		Options.InheritWordWrapIndentation = false;
		TextArea.TextView.ElementGenerators.Add(new LongLines());
		_marks = new Marks(this);
		TextArea.TextView.BackgroundRenderers.Add(_marks);
		TextArea.IndentationStrategy = null;
		TextArea.TextEntering += Typed;
		CommandManager.AddPreviewExecutedHandler(TextArea, Ordered);
		CommandManager.AddPreviewCanExecuteHandler(TextArea, delegate(object _, CanExecuteRoutedEventArgs e)
		{
			if (e.Command == ApplicationCommands.Paste)
			{
				(e.CanExecute, e.Handled) = (true, true);   // (the engine asks the clipboard here, which fails while another program holds it)
			}
		});
		DataObject.AddSettingDataHandler(TextArea, delegate(object _, DataObjectSettingDataEventArgs e)
		{
			if (e.Format == DataFormats.Html)
			{
				e.CancelCommand();   // (plain text only: with colours a long selection would take seconds to copy)
			}
		});
	}

	public override void OnApplyTemplate()
	{
		base.OnApplyTemplate();
		_scroll = (ScrollViewer?)Template.FindName("PART_ScrollViewer", this);
		if (_scroll != null)
		{
			_scroll.Template = View;
		}
	}

	internal ScrollViewer? Scroll => _scroll;

	// ----- colours and letters

	internal void Dress(FilesLook look)
	{
		_look = look;
		Resources["Notes.Thumb"] = new CornerRadius(look.Kind is StyleKind.Mac or StyleKind.Windows11 || Look.Premium && look.Kind != StyleKind.Windows81 ? 3.0 : 0.0);
		Foreground = look.Ink;
		Color tone = look.Accent is SolidColorBrush { Color: var c } ? c : SystemColors.HighlightColor;
		SolidColorBrush picked = new SolidColorBrush(Color.FromArgb(look.Pal.HighContrast ? (byte)0xFF : look.Dark ? (byte)0x70 : (byte)0x50, tone.R, tone.G, tone.B));
		picked.Freeze();
		TextArea.SelectionBrush = picked;
		TextArea.SelectionForeground = look.Pal.HighContrast ? SystemColors.HighlightTextBrush : null;
		TextArea.SelectionBorder = null;
		TextArea.SelectionCornerRadius = look.Kind switch { StyleKind.Mac => 3.0, StyleKind.Windows11 => 2.0, _ => 0.0 };
		TextArea.Caret.CaretBrush = look.Mac && !look.Pal.HighContrast ? look.Sign : look.Ink;
		TextArea.TextView.NonPrintableCharacterBrush = look.Ink2;
		_marks.Dress(look);
		if (_numbers != null)
		{
			_numbers.SetValue(Control.ForegroundProperty, look.Ink2);
		}
		if (_tongue.Length > 0)
		{
			string tongue = _tongue;
			Tongue = "";
			Tongue = tongue;
		}
	}

	private string _tongue = "";

	private NotesTongues? _own;

	// Whose colours the text has: one of NotesColours.Names, or none.
	internal string Tongue
	{
		get => _tongue;
		set
		{
			if (_tongue == value)
			{
				return;
			}
			_tongue = value;
			SyntaxHighlighting = value.Length == 0 || NotesTongues.Names.Contains(value) ? null : HighlightingManager.Instance.GetDefinition(value);
			if (_own != null)
			{
				TextArea.TextView.LineTransformers.Remove(_own);
				_own = null;
			}
			if (NotesTongues.Names.Contains(value))
			{
				TextArea.TextView.LineTransformers.Insert(0, _own = new NotesTongues(value, _look));
			}
		}
	}

	internal bool Numbers
	{
		get => _numbers != null;
		set
		{
			if (value == (_numbers != null))
			{
				return;
			}
			if (value)
			{
				_numbers = new LineNumberMargin { Margin = new Thickness(Side - 8.0, 0.0, 0.0, 0.0), Opacity = 0.72 };
				_numbers.SetValue(Control.ForegroundProperty, _look?.Ink2 ?? Brushes.Gray);
				TextArea.LeftMargins.Insert(0, _numbers);
				(_before.Width, _after.Width) = (0.0, 18.0);
			}
			else
			{
				TextArea.LeftMargins.Remove(_numbers!);
				_numbers = null;
				(_before.Width, _after.Width) = (Side, 0.0);
			}
		}
	}

	internal bool Wraps
	{
		get => WordWrap;
		set
		{
			WordWrap = value;
			HorizontalScrollBarVisibility = value ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
		}
	}

	protected override IVisualLineTransformer CreateColorizer(IHighlightingDefinition d) => new NotesColours(d, _look);

	// One line of millions of letters would hold up every key. Its beginning is shown and can be changed; the rest stays as it is.
	private sealed class LongLines : VisualLineElementGenerator
	{
		public override int GetFirstInterestedOffset(int startOffset)
		{
			DocumentLine l = CurrentContext.VisualLine.LastDocumentLine ?? CurrentContext.Document.GetLineByOffset(startOffset);
			return l.Length > LongLine && startOffset <= l.Offset + LongLine ? l.Offset + LongLine : -1;
		}

		public override VisualLineElement ConstructElement(int offset)
		{
			int rest = CurrentContext.Document.GetLineByOffset(offset).EndOffset - offset;
			return new FormattedTextElement(" \u2026 and " + rest.ToString("N0", CultureInfo.CurrentCulture) + " more characters in this line", rest);
		}
	}

	// ----- the hits of a search

	private sealed class Marks : IBackgroundRenderer
	{
		private readonly NotesEditor _of;

		private Brush _each = Brushes.Transparent, _now = Brushes.Transparent;

		private Pen? _edge;

		private double _round;

		internal NotesHits Hits = NotesHits.None;

		internal int Now = -1;

		internal Marks(NotesEditor of) => _of = of;

		internal void Dress(FilesLook look)
		{
			static Brush Solid(byte a, int rgb)
			{
				SolidColorBrush b = new SolidColorBrush(Color.FromArgb(a, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
				b.Freeze();
				return b;
			}
			_each = look.Dark ? Solid(0x4C, 0xE8B04A) : Solid(0x80, 0xFFD873);
			_now = look.Dark ? Solid(0x90, 0xE8A030) : Solid(0xC0, 0xFFB638);
			_edge = new Pen(look.Dark ? Solid(0xE0, 0xF0BC60) : Solid(0xE0, 0xC07A00), 1.0);
			_edge.Freeze();
			_round = look.Kind switch { StyleKind.Mac => 3.0, StyleKind.Windows11 => 2.0, _ => 0.0 };
		}

		public KnownLayer Layer => KnownLayer.Selection;

		public void Draw(TextView view, DrawingContext dc)
		{
			if (Hits.Count == 0 || !view.VisualLinesValid || view.VisualLines.Count == 0)
			{
				return;
			}
			int end = Math.Min(view.VisualLines[^1].LastDocumentLine.EndOffset, view.Document.TextLength);
			int drawn = 0;
			foreach (VisualLine line in view.VisualLines)
			{
				int from = line.FirstDocumentLine.Offset, to = Math.Min(end, line.LastDocumentLine.EndOffset);
				to = Math.Min(to, from + LongLine);
				for (int i = Math.Max(0, Hits.From(from) - 1); i < Hits.Count && Hits.At[i] <= to && drawn < 4000; i++)
				{
					int at = Hits.At[i], length = Math.Min(Hits.Length(i), view.Document.TextLength - at);
					if (at + length < from || (length > 0 && at < from && i != Hits.From(from)) || at < 0)
					{
						continue;
					}
					drawn++;
					foreach (Rect r in BackgroundGeometryBuilder.GetRectsForSegment(view, new TextSegment { StartOffset = at, Length = length }))
					{
						Rect box = new Rect(Math.Round(r.X) - 0.5, Math.Round(r.Y) + 0.5, Math.Max(2.0, Math.Round(r.Width) + 1.0), Math.Max(2.0, Math.Round(r.Height) - 1.0));
						dc.DrawRoundedRectangle(i == Now ? _now : _each, i == Now ? _edge : null, box, _round, _round);
					}
				}
			}
		}
	}

	internal void Mark(NotesHits hits, int now)
	{
		if (ReferenceEquals(_marks.Hits, hits) && _marks.Now == now)
		{
			return;
		}
		(_marks.Hits, _marks.Now) = (hits, now);
		TextArea.TextView.InvalidateLayer(KnownLayer.Selection);
	}

	internal NotesHits Hits => _marks.Hits;

	// ----- typing

	internal Func<string> Ending = () => "\r\n";   // what a new line gets

	private static readonly object Typing = new object();

	private int _typedTo = -1;

	// The letters of one word are one step back, as everywhere else; a new line brings the beginning of the last one with it.
	private void Typed(object sender, TextCompositionEventArgs e)
	{
		if (e.Handled || e.Text.Length == 0 || Document == null || TextArea.OverstrikeMode)
		{
			return;
		}
		e.Handled = true;
		Type(e.Text);
	}

	internal void Type(string text)
	{
		TextDocument d = Document;
		if (IsReadOnly)
		{
			return;
		}
		bool line = text is "\n" or "\r" or "\r\n";
		if (line)
		{
			DocumentLine now = d.GetLineByOffset(SelectionLength > 0 ? SelectionStart : CaretOffset);
			int at = (SelectionLength > 0 ? SelectionStart : CaretOffset) - now.Offset, n = 0;
			while (n < at && n < 400 && d.GetCharAt(now.Offset + n) is ' ' or '\t')
			{
				n++;
			}
			text = Ending() + d.GetText(now.Offset, Math.Min(n, at));
		}
		bool goes = !line && TextArea.Selection.IsEmpty && _typedTo == CaretOffset && d.UndoStack.LastGroupDescriptor == Typing && !(char.IsWhiteSpace(text[0]) && CaretOffset > 0 && !char.IsWhiteSpace(d.GetCharAt(CaretOffset - 1)));
		if (goes)
		{
			d.UndoStack.StartContinuedUndoGroup(Typing);
		}
		else
		{
			d.UndoStack.StartUndoGroup(Typing);
		}
		try
		{
			TextArea.Selection.ReplaceSelectionWithText(text);
		}
		finally
		{
			d.UndoStack.EndUndoGroup();
		}
		_typedTo = line ? -1 : CaretOffset;
		TextArea.Caret.BringCaretToView();
	}

	internal void Pause() => _typedTo = -1;   // the next letter begins a step of its own

	internal void Put(string text)
	{
		if (IsReadOnly || text.Length == 0)
		{
			return;
		}
		PutRaw(NotesEnds.Made(text, Ending() switch { "\n" => NotesEnding.Lf, "\r" => NotesEnding.Cr, _ => NotesEnding.Crlf }));
	}

	// The window's own way with what was pasted; true: it is in the text already.
	internal Func<string, bool>? Pasting;

	// What the clipboard gives, and what the tests give without it.
	internal void Pasted(string text)
	{
		if (!IsReadOnly && text.Length > 0 && Pasting?.Invoke(text) != true)
		{
			Put(text);
		}
	}

	// In the place of what is selected, letter for letter.
	internal void PutRaw(string text)
	{
		_typedTo = -1;
		TextArea.Selection.ReplaceSelectionWithText(text);
		TextArea.Caret.BringCaretToView();
	}

	internal static Func<IDataObject?>? ClipboardForTest;

	private void Ordered(object sender, ExecutedRoutedEventArgs e)
	{
		if (e.Command != ApplicationCommands.Paste)
		{
			return;
		}
		try
		{
			IDataObject? data = ClipboardForTest != null ? ClipboardForTest() : Clipboard.GetDataObject();
			if (data == null || data.GetDataPresent("AvalonEditRectangularSelection"))
			{
				return;   // (a block: the engine knows how)
			}
			e.Handled = true;
			if (data.GetData(DataFormats.UnicodeText) is string s || (s = (data.GetData(DataFormats.Text) as string)!) != null)
			{
				Pasted(s);
			}
		}
		catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or OutOfMemoryException)
		{
			Logger.Log("Notes: paste: " + ex.GetType().Name);
			e.Handled = true;
		}
	}

	// ----- whole lines

	private (DocumentLine First, DocumentLine Last) Lines
	{
		get
		{
			int from = SelectionLength > 0 ? SelectionStart : CaretOffset, to = SelectionLength > 0 ? SelectionStart + SelectionLength : CaretOffset;
			DocumentLine a = Document.GetLineByOffset(from), b = Document.GetLineByOffset(to);
			return (a, b.LineNumber > a.LineNumber && to == b.Offset ? b.PreviousLine : b);   // (a selection that ends at the start of a line does not mean that line)
		}
	}

	internal void DuplicateLines()
	{
		(DocumentLine a, DocumentLine b) = Lines;
		string text = Document.GetText(a.Offset, b.EndOffset - a.Offset), sign = b.DelimiterLength > 0 ? Document.GetText(b.EndOffset, b.DelimiterLength) : Ending();
		int from = SelectionStart, length = SelectionLength, caret = CaretOffset, more = text.Length + sign.Length;
		Document.Insert(b.EndOffset, sign + text);
		Again(from + more, length, caret + more);
	}

	internal void DeleteLines()
	{
		(DocumentLine a, DocumentLine b) = Lines;
		int from = a.Offset, to = b.Offset + b.TotalLength;
		if (b.DelimiterLength == 0 && a.PreviousLine is { } before)
		{
			from = before.EndOffset;   // (the last line goes with the end of the one before it)
		}
		if (to > from)
		{
			Document.Remove(from, to - from);
			CaretOffset = Math.Min(from, Document.TextLength);
		}
	}

	internal void MoveLines(bool up)
	{
		(DocumentLine a, DocumentLine b) = Lines;
		DocumentLine? other = up ? a.PreviousLine : b.NextLine;
		if (other == null)
		{
			return;
		}
		int from = SelectionStart, length = SelectionLength, caret = CaretOffset;
		DocumentLine first = up ? other : a, last = up ? b : other;
		string block = Document.GetText(a.Offset, b.EndOffset - a.Offset), one = Document.GetText(other.Offset, other.Length);
		DocumentLine middle = up ? other : b;
		string between = Document.GetText(middle.EndOffset, middle.DelimiterLength);
		int shift = up ? -(one.Length + between.Length) : one.Length + between.Length;
		Document.Replace(first.Offset, last.EndOffset - first.Offset, up ? block + between + one : one + between + block);
		Again(from + shift, length, caret + shift);
		TextArea.Caret.BringCaretToView();
	}

	private void Again(int from, int length, int caret)
	{
		int most = Document.TextLength;
		from = Math.Clamp(from, 0, most);
		length = Math.Clamp(length, 0, most - from);
		if (length == 0)
		{
			TextArea.ClearSelection();
			CaretOffset = Math.Clamp(caret, 0, most);
			return;
		}
		Choose(from, length, caret <= from);
	}

	// Select(from, length) with the caret at one end or the other.
	internal void Choose(int from, int length, bool backwards = false)
	{
		int to = from + length;
		TextArea.Selection = Selection.Create(TextArea, backwards ? to : from, backwards ? from : to);
		CaretOffset = backwards ? from : to;
	}

	// The same sign on both sides of what is selected, or of the word the caret is in; away again when it is there.
	internal void Around(string sign)
	{
		TextDocument d = Document;
		int from = SelectionStart, to = from + SelectionLength, n = sign.Length;
		if (from == to)
		{
			while (from > 0 && char.IsLetterOrDigit(d.GetCharAt(from - 1)))
			{
				from--;
			}
			while (to < d.TextLength && char.IsLetterOrDigit(d.GetCharAt(to)))
			{
				to++;
			}
		}
		string text = d.GetText(from, to - from);
		// (one * is not the half of two)
		bool Is(int at) => at >= 0 && at + n <= d.TextLength && d.GetText(at, n) == sign && (n > 1 || !(at > 0 && d.GetCharAt(at - 1) == sign[0]) && !(at + 1 < d.TextLength && d.GetCharAt(at + 1) == sign[0]));
		_typedTo = -1;
		if (to > from && Is(from - n) && Is(to))
		{
			d.Replace(from - n, to - from + 2 * n, text);
			Choose(from - n, text.Length);
		}
		else if (text.Length > 2 * n && Is(from) && Is(to - n))
		{
			d.Replace(from, to - from, text.Substring(n, text.Length - 2 * n));
			Choose(from, text.Length - 2 * n);
		}
		else
		{
			d.Replace(from, to - from, sign + text + sign);
			if (text.Length == 0)
			{
				CaretOffset = from + n;
			}
			else
			{
				Choose(from + n, text.Length);
			}
		}
	}

	// A list of the lines, with a dash or with numbers; away again when all of them have it.
	internal void Listed(bool numbers)
	{
		(DocumentLine a, DocumentLine b) = Lines;
		List<DocumentLine> full = new List<DocumentLine>();
		for (DocumentLine? l = a; l != null && l.LineNumber <= b.LineNumber; l = l.NextLine)
		{
			if (a == b || Document.GetText(l.Offset, l.Length).AsSpan().Trim().Length > 0)
			{
				full.Add(l);
			}
		}
		List<(int At, int Dash, int Number)> has = full.Select(l => Has(l)).ToList();
		bool off = has.All(h => (numbers ? h.Number : h.Dash) > 0);
		_typedTo = -1;
		using (Document.RunUpdate())
		{
			for (int i = full.Count - 1; i >= 0; i--)
			{
				Document.Replace(has[i].At, Math.Max(has[i].Dash, has[i].Number), off ? "" : numbers ? (i + 1).ToString(CultureInfo.InvariantCulture) + ". " : "- ");
			}
		}

		(int At, int Dash, int Number) Has(DocumentLine l)
		{
			string s = Document.GetText(l.Offset, l.Length);
			int i = s.Length - s.AsSpan().TrimStart().Length, n = i;
			bool dash = i + 1 < s.Length && s[i] is '-' or '*' or '+' && s[i + 1] == ' ';
			while (n < s.Length && char.IsAsciiDigit(s[n]))
			{
				n++;
			}
			return (l.Offset + i, dash ? 2 : 0, n > i && n + 1 < s.Length && s[n] is '.' or ')' && s[n + 1] == ' ' ? n + 2 - i : 0);
		}
	}

	// The lines a selection touches, whole: what is done with lines is not done with half a one.
	internal (int From, int To) Whole
	{
		get
		{
			(DocumentLine a, DocumentLine b) = Lines;
			return (a.Offset, b.EndOffset);
		}
	}

	// Puts the sign of a comment before the lines, or takes it away when all of them have one.
	internal void Comment(string open, string close)
	{
		(DocumentLine a, DocumentLine b) = Lines;
		List<DocumentLine> lines = new List<DocumentLine>();
		for (DocumentLine? l = a; l != null && l.LineNumber <= b.LineNumber; l = l.NextLine)
		{
			lines.Add(l);
		}
		List<(DocumentLine Line, string Text, int In)> full = lines.Select(l => (Line: l, Text: Document.GetText(l.Offset, l.Length))).Where(p => p.Text.AsSpan().Trim().Length > 0).Select(p => (p.Line, p.Text, p.Text.Length - p.Text.AsSpan().TrimStart().Length)).ToList();
		if (full.Count == 0)
		{
			return;
		}
		bool off = full.All(p => p.Text.AsSpan(p.In).StartsWith(open) && (close.Length == 0 || p.Text.AsSpan().TrimEnd().EndsWith(close)));
		int least = full.Min(p => p.In);
		using (Document.RunUpdate())
		{
			for (int i = full.Count - 1; i >= 0; i--)
			{
				(DocumentLine l, string text, int inside) = full[i];
				if (off)
				{
					if (close.Length > 0)
					{
						int end = text.AsSpan().TrimEnd().Length, n = close.Length;
						n += end - n - 1 >= inside + open.Length && text[end - n - 1] == ' ' ? 1 : 0;
						Document.Remove(l.Offset + end - n, n);
					}
					int k = open.Length + (text.Length > inside + open.Length && text[inside + open.Length] == ' ' ? 1 : 0);
					Document.Remove(l.Offset + inside, Math.Min(k, l.Length - inside));
				}
				else
				{
					if (close.Length > 0)
					{
						Document.Insert(l.EndOffset, " " + close);
					}
					Document.Insert(l.Offset + least, open + " ");
				}
			}
		}
	}

	// The whole text becomes another one: only what differs is changed, so that the place one reads at stays and it can be undone.
	internal void Become(string text)
	{
		_typedTo = -1;
		TextDocument d = Document;
		string old = d.Text;
		int front = old.AsSpan().CommonPrefixLength(text), back = 0, most = Math.Min(old.Length, text.Length) - front;
		while (back < most && old[old.Length - 1 - back] == text[text.Length - 1 - back])
		{
			back++;
		}
		// (not between the two halves of a pair or of a line end)
		while (front > 0 && (front < old.Length && Half(old, front) || front < text.Length && Half(text, front)))
		{
			front--;
		}
		while (back > 0 && (Half(old, old.Length - back) || Half(text, text.Length - back)))
		{
			back--;
		}
		// (very many lines: the engine makes them all at once only when nothing at all stays, and that is ten times as quick)
		if (text.AsSpan(front, text.Length - front - back).Count('\n') + text.AsSpan(front, text.Length - front - back).Count('\r') > 20_000)
		{
			(front, back) = (0, 0);
		}
		if (front + back < old.Length || front + back < text.Length)
		{
			d.Replace(front, old.Length - front - back, text.Substring(front, text.Length - front - back));
		}

		static bool Half(string s, int i) => i > 0 && i < s.Length && ((s[i - 1] == '\r' && s[i] == '\n') || (char.IsHighSurrogate(s[i - 1]) && char.IsLowSurrogate(s[i])));
	}

	// ----- the wheel

	private Spring? _glide;

	protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
	{
		base.OnPreviewMouseWheel(e);
		if (e.Handled || _scroll == null || Keyboard.Modifiers != ModifierKeys.None)
		{
			return;
		}
		e.Handled = true;
		Wheel(e.Delta);
	}

	internal void Wheel(int delta)
	{
		int lines = SystemParameters.WheelScrollLines;
		double step = lines < 0 ? _scroll!.ViewportHeight * 0.9 : lines * TextArea.TextView.DefaultLineHeight, by = -delta / 120.0 * step;
		if (!Motion.Enabled || Math.Abs(delta) < 60)
		{
			_glide?.Jump(0.0);
			ScrollToVerticalOffset(Math.Max(0.0, _scroll!.VerticalOffset + by));   // (a touch pad glides by itself)
			return;
		}
		_glide ??= new Spring(0.0, 0.16, 1.0, 0.4);
		if (_glide.Resting)
		{
			_glide.Jump(_scroll!.VerticalOffset);
		}
		_glide.Go(Math.Clamp(_glide.Target + by, 0.0, _scroll!.ScrollableHeight), MacSprings.Of27.Scroll);
		Frames.Run(Glide);
	}

	private bool Glide(double dt)
	{
		if (_glide == null || _scroll == null || !IsVisible)
		{
			return false;
		}
		bool more = _glide.Step(dt);
		ScrollToVerticalOffset(more ? _glide.Value : Math.Round(_glide.Target));
		return more;
	}

	internal void StopGlide()
	{
		Frames.Stop(Glide);
		_glide?.Jump(0.0);
	}
}

// A hint of a light behind the line the caret is in, from margin to margin. Beside the text and not a part of it, so that a step
// of the caret does not draw the text again.
internal sealed class NotesLine : FrameworkElement
{
	private NotesEditor? _of;

	private readonly Brush _body;

	private readonly double _round, _in;

	private Rect _drawn;

	internal NotesLine(FilesLook look)
	{
		Color ink = look.Pal.InkColor;
		SolidColorBrush b = new SolidColorBrush(Color.FromArgb(look.Dark ? (byte)0x0C : (byte)0x08, ink.R, ink.G, ink.B));
		b.Freeze();
		_body = b;
		bool soft = look.Kind is StyleKind.Mac or StyleKind.Windows11;
		(_round, _in) = (soft ? 5.0 : 0.0, soft ? 8.0 : 0.0);
		IsHitTestVisible = false;
		ClipToBounds = true;
	}

	internal void Follow(NotesEditor? e)
	{
		if (_of != null)
		{
			_of.TextArea.Caret.PositionChanged -= Moved;
			_of.TextArea.TextView.VisualLinesChanged -= Moved;
			_of.TextArea.TextView.ScrollOffsetChanged -= Moved;
		}
		_of = e;
		if (e != null)
		{
			e.TextArea.Caret.PositionChanged += Moved;
			e.TextArea.TextView.VisualLinesChanged += Moved;
			e.TextArea.TextView.ScrollOffsetChanged += Moved;
		}
		InvalidateVisual();
	}

	private void Moved(object? sender, EventArgs e)
	{
		if (Now() != _drawn)
		{
			InvalidateVisual();
		}
	}

	private Rect Now()
	{
		TextView? v = _of?.TextArea.TextView;
		if (v == null || !v.VisualLinesValid || _of!.Document == null || v.VisualLines.Count == 0 || !IsAncestor())
		{
			return default;
		}
		TextViewPosition at = _of.TextArea.Caret.Position;
		if (v.GetVisualLine(at.Line) is not { } line || at.VisualColumn < 0)
		{
			return default;
		}
		System.Windows.Media.TextFormatting.TextLine row = line.GetTextLine(Math.Clamp(at.VisualColumn, 0, line.VisualLength));
		double top = line.GetTextLineVisualYPosition(row, VisualYPosition.LineTop) - v.VerticalOffset;
		double y = v.TranslatePoint(new Point(0.0, top), this).Y;
		return new Rect(_in, Math.Round(y) - 1.0, Math.Max(0.0, ActualWidth - 2.0 * _in), Math.Round(row.Height) + 2.0);

		bool IsAncestor() => PresentationSource.FromVisual(v) != null || VisualTreeHelper.GetParent(v) != null;
	}

	protected override void OnRender(DrawingContext dc)
	{
		_drawn = Now();
		if (_drawn.Width > 0.0)
		{
			dc.DrawRoundedRectangle(_body, null, _drawn, _round, _round);
		}
	}
}

// The colours of code. The definitions are AvalonEdit's own, with a dozen loud colours made for a white page; here each of their
// names gets one of six quiet ones that can be read on our page, dark or light, and on glass.
internal sealed class NotesColours : HighlightingColorizer
{
	internal enum Part { Plain, Comment, String, Number, Keyword, Name, Added, Removed }

	private static readonly Dictionary<Part, (int Dark, int Light)> Tones = new Dictionary<Part, (int, int)>
	{
		[Part.Comment] = (0x93A08A, 0x5A6E50),
		[Part.String] = (0xD9AD8A, 0x94481C),
		[Part.Number] = (0xD6C48C, 0x765800),
		[Part.Keyword] = (0xA3B8EE, 0x2C4FB0),
		[Part.Name] = (0xD3B3DE, 0x7A3B96),
		[Part.Added] = (0x9CC48E, 0x2F6B2F),
		[Part.Removed] = (0xE6A09A, 0xA3302A)
	};

	private readonly Dictionary<Part, Brush> _inks = new Dictionary<Part, Brush>();

	private readonly Dictionary<HighlightingColor, (Brush? Ink, bool Strong, bool Slant)> _known = new Dictionary<HighlightingColor, (Brush?, bool, bool)>();

	internal NotesColours(IHighlightingDefinition d, FilesLook look) : base(d)
	{
		foreach (Part p in Tones.Keys)
		{
			SolidColorBrush b = new SolidColorBrush(Tone(p, look));
			b.Freeze();
			_inks[p] = b;
		}
	}

	// At least 4.5:1 on the page; on a page of glass 3.1:1 over the brightest thing that can lie behind it, as all soft text here.
	internal static Color Tone(Part p, FilesLook look)
	{
		(int dark, int light) = Tones[p];
		int rgb = look.Dark ? dark : light;
		Color c = Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
		if (look.Pal.HighContrast)
		{
			return look.Pal.InkColor;
		}
		Color page = look.Plain is SolidColorBrush plain ? plain.Color : look.Dark ? Colors.Black : Colors.White;
		c = HubPalette.UntilContrast(c, page, 4.6, darker: !look.Dark);
		return look.Page is SolidColorBrush { Color: { A: < 0xFF } glass } ? HubPalette.UntilContrast(c, Behind(glass, look.Dark), 3.1, darker: !look.Dark) : c;
	}

	internal static Color Behind(Color glass, bool dark)
	{
		double k = glass.A / 255.0, back = (1.0 - k) * (dark ? 150.0 : 134.0);
		return Color.FromRgb((byte)(glass.R * k + back), (byte)(glass.G * k + back), (byte)(glass.B * k + back));
	}

	internal static Part Of(HighlightingColor c)
	{
		string n = (c.Name ?? "").ToLowerInvariant();
		bool Has(params string[] words) => words.Any(w => n.Contains(w, StringComparison.Ordinal));
		if (n.Length == 0)
		{
			return c.Foreground?.GetColor(null) is { } k && (k.R > 24 || k.G > 24 || k.B > 24) ? k.G > k.R + 40 && k.G > k.B + 40 ? Part.Comment : Part.Name : c.Foreground == null ? Part.Plain : Part.Keyword;
		}
		return Has("punctuation", "operators", "colon", "slash", "curlybraces", "assignment", "unchanged", "linebreak", "interpolation") ? Part.Plain
			: Has("comment", "javadoc", "knowndoc", "blockquote") ? Part.Comment
			: Has("added") ? Part.Added
			: Has("removed") ? Part.Removed
			: Has("number", "digit", "literal", "constant", "truefalse", "bool", "null") && !Has("keyword") ? Part.Number
			: n is "string" or "xmlstring" or "char" or "character" or "regex" or "attributevalue" or "value" or "code" or "entities" or "entityreference" ? Part.String
			: Has("method", "function", "command", "variable", "property", "attribute", "class", "heading", "header", "selector", "fieldname", "package", "image", "link", "filename", "position", "emphasis") ? Part.Name
			: Part.Keyword;
	}

	protected override void ApplyColorToElement(VisualLineElement element, HighlightingColor color)
	{
		if (!_known.TryGetValue(color, out (Brush? Ink, bool Strong, bool Slant) how))
		{
			Part p = Of(color);
			string n = color.Name ?? "";
			how = _known[color] = (p == Part.Plain ? null : _inks[p], n.StartsWith("Heading", StringComparison.Ordinal) || n == "StrongEmphasis", color.FontStyle == FontStyles.Italic);
		}
		if (how.Ink != null)
		{
			element.TextRunProperties.SetForegroundBrush(how.Ink);
		}
		if (how.Strong || how.Slant)
		{
			Typeface t = element.TextRunProperties.Typeface;
			element.TextRunProperties.SetTypeface(new Typeface(t.FontFamily, how.Slant ? FontStyles.Italic : t.Style, how.Strong ? FontWeights.SemiBold : t.Weight, t.Stretch));
		}
	}

	// ----- which one for which file

	internal static readonly string[] Names = { "Batch", "C#", "C++", "CSS", "CSV", "Patch", "HTML", "INI", "Java", "JavaScript", "Json", "Log", "MarkDown", "PHP", "PowerShell", "Python", "Registry", "TSQL", "TOML", "VB", "XML", "YAML" };

	internal static string Shown(string name) => name switch { "Json" => "JSON", "MarkDown" => "Markdown", "TSQL" => "SQL", "VB" => "Visual Basic", "Patch" => "Diff", _ => name };

	// "": none
	internal static string NameFor(string? path) => Ext(path) switch
	{
		".reg" => "Registry",
		".bat" or ".cmd" => "Batch",
		".ini" or ".inf" or ".cfg" or ".conf" => "INI",
		".log" => "Log",
		".csv" or ".tsv" => "CSV",
		".yaml" or ".yml" => "YAML",
		".toml" => "TOML",
		".diff" or ".patch" => "Patch",
		".cs" or ".csx" => "C#",
		".c" or ".h" or ".cc" or ".cpp" or ".cxx" or ".hpp" or ".hxx" or ".ino" => "C++",
		".css" or ".scss" or ".less" => "CSS",
		".htm" or ".html" or ".xhtml" => "HTML",
		".java" or ".kt" => "Java",
		".js" or ".mjs" or ".cjs" or ".ts" or ".jsx" or ".tsx" => "JavaScript",
		".json" or ".jsonc" or ".webmanifest" => "Json",
		".md" or ".markdown" => "MarkDown",
		".php" => "PHP",
		".ps1" or ".psm1" or ".psd1" => "PowerShell",
		".py" or ".pyw" => "Python",
		".sql" => "TSQL",
		".vb" or ".vbs" => "VB",
		".xml" or ".xaml" or ".xsl" or ".xslt" or ".xsd" or ".csproj" or ".props" or ".targets" or ".config" or ".manifest" or ".svg" or ".resx" or ".vcxproj" or ".plist" or ".nuspec" or ".wxs" or ".rss" => "XML",
		_ => ""
	};

	private static string Ext(string? path) => path == null ? "" : System.IO.Path.GetExtension(path).ToLowerInvariant();

	// A file for a machine: line numbers, no wrapping, with or without colours.
	internal static bool IsCode(string? path, string language) => language is not ("" or "MarkDown") || Ext(path) is ".sh" or ".rs" or ".go" or ".rb" or ".lua" or ".pl" or ".r" or ".swift" or ".asm" or ".cmake" or ".gradle" or ".sln";

	internal static (string Open, string Close) CommentOf(string? path, string language) => language switch
	{
		"C#" or "C++" or "Java" or "JavaScript" or "Json" or "PHP" => ("//", ""),
		"CSS" => ("/*", "*/"),
		"HTML" or "XML" or "MarkDown" => ("<!--", "-->"),
		"PowerShell" or "Python" or "YAML" or "TOML" => ("#", ""),
		"Batch" => ("REM", ""),
		"INI" when Ext(path) is ".cfg" or ".conf" => ("#", ""),
		"Registry" or "INI" => (";", ""),
		"TSQL" => ("--", ""),
		"VB" => ("'", ""),
		_ => Ext(path) switch
		{
			".asm" => (";", ""),
			".sh" or ".rb" or ".pl" or ".r" or ".cmake" => ("#", ""),
			".rs" or ".go" or ".swift" or ".gradle" => ("//", ""),
			".lua" => ("--", ""),
			_ => ("", "")
		}
	};
}
