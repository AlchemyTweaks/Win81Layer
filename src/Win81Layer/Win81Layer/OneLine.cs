#nullable enable

using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.TextFormatting;

namespace Win81Layer;

// One line of text, laid out once and then drawn as often as needed. FormattedText lays it out again each time it is asked how
// wide it is and each time it is drawn, and a table has hundreds of them. Made and drawn on the UI thread.
internal sealed class OneLine
{
	[ThreadStatic] private static TextFormatter? _maker;

	private readonly TextLine _line;

	internal double Width => _line.WidthIncludingTrailingWhitespace;

	internal double Height => _line.Height;

	internal bool Cut { get; }   // it did not fit and ends in …

	internal OneLine(string text, Typeface face, double size, Brush ink, double dpi, double room = 0.0)
	{
		_maker ??= TextFormatter.Create(TextFormattingMode.Display);
		Run run = new Run(face, size, ink, dpi);
		// (0: as long as it is)
		_line = _maker.FormatLine(new Source(text, run), 0, room > 0.0 ? Math.Max(8.0, room) : 0.0, new Paragraph(run), null);
		if (room > 0.0 && _line.HasOverflowed)
		{
			_line = _line.Collapse(new TextTrailingCharacterEllipsis(Math.Max(8.0, room), run));
			Cut = true;
		}
	}

	private OneLine(TextLine line, bool cut) => (_line, Cut) = (line, cut);

	// A text on as many lines as this at most; what does not fit in the last one ends in ….
	internal static OneLine[] Wrap(string text, Typeface face, double size, Brush ink, double dpi, double room, int most)
	{
		if (most < 2)
		{
			return new[] { new OneLine(text, face, size, ink, dpi, room) };
		}
		_maker ??= TextFormatter.Create(TextFormattingMode.Display);
		Run run = new Run(face, size, ink, dpi);
		Paragraph wrapped = new Paragraph(run, TextWrapping.Wrap);
		System.Collections.Generic.List<OneLine> lines = new System.Collections.Generic.List<OneLine>();
		for (int at = 0; at < text.Length && lines.Count < most;)
		{
			if (lines.Count == most - 1)
			{
				lines.Add(new OneLine(text.Substring(at).TrimStart(), face, size, ink, dpi, room));
				break;
			}
			TextLine line = _maker.FormatLine(new Source(text, run), at, Math.Max(8.0, room), wrapped, null);
			lines.Add(new OneLine(line, false));
			at += Math.Max(1, line.Length);
		}
		return lines.ToArray();
	}

	internal void Draw(DrawingContext dc, double x, double y) => _line.Draw(dc, new Point(x, y), InvertAxes.None);

	// Where a letter of it begins.
	internal double To(int letter) => _line.GetDistanceFromCharacterHit(new CharacterHit(letter, 0));

	private sealed class Source : TextSource
	{
		private readonly string _text;

		private readonly Run _run;

		internal Source(string text, Run run)
		{
			_text = text.AsSpan().IndexOfAny('\r', '\n') >= 0 ? text.Replace('\r', ' ').Replace('\n', ' ') : text;
			_run = run;
			PixelsPerDip = run.PixelsPerDip;
		}

		public override TextRun GetTextRun(int at) => at < _text.Length ? new TextCharacters(_text, at, _text.Length - at, _run) : new TextEndOfParagraph(1);

		public override TextSpan<CultureSpecificCharacterBufferRange> GetPrecedingText(int limit) => new TextSpan<CultureSpecificCharacterBufferRange>(limit, new CultureSpecificCharacterBufferRange(_run.CultureInfo, new CharacterBufferRange(_text, 0, Math.Min(limit, _text.Length))));

		public override int GetTextEffectCharacterIndexFromTextSourceCharacterIndex(int at) => at;
	}

	private sealed class Run : TextRunProperties
	{
		private readonly Typeface _face;

		private readonly double _size;

		private readonly Brush _ink;

		internal Run(Typeface face, double size, Brush ink, double dpi) => (_face, _size, _ink, PixelsPerDip) = (face, size, ink, dpi);

		public override Typeface Typeface => _face;

		public override double FontRenderingEmSize => _size;

		public override double FontHintingEmSize => _size;

		public override TextDecorationCollection? TextDecorations => null;

		public override Brush ForegroundBrush => _ink;

		public override Brush? BackgroundBrush => null;

		public override CultureInfo CultureInfo => CultureInfo.CurrentUICulture;

		public override TextEffectCollection? TextEffects => null;
	}

	private sealed class Paragraph : TextParagraphProperties
	{
		private readonly Run _run;

		private readonly TextWrapping _wrap;

		internal Paragraph(Run run, TextWrapping wrap = TextWrapping.NoWrap) => (_run, _wrap) = (run, wrap);

		public override FlowDirection FlowDirection => FlowDirection.LeftToRight;

		public override TextAlignment TextAlignment => TextAlignment.Left;

		public override double LineHeight => 0.0;

		public override bool FirstLineInParagraph => false;

		public override TextRunProperties DefaultTextRunProperties => _run;

		public override TextWrapping TextWrapping => _wrap;

		public override TextMarkerProperties? TextMarkerProperties => null;

		public override double Indent => 0.0;
	}
}
