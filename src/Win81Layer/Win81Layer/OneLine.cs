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

	internal void Draw(DrawingContext dc, double x, double y) => _line.Draw(dc, new Point(x, y), InvertAxes.None);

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

		internal Paragraph(Run run) => _run = run;

		public override FlowDirection FlowDirection => FlowDirection.LeftToRight;

		public override TextAlignment TextAlignment => TextAlignment.Left;

		public override double LineHeight => 0.0;

		public override bool FirstLineInParagraph => false;

		public override TextRunProperties DefaultTextRunProperties => _run;

		public override TextWrapping TextWrapping => TextWrapping.NoWrap;

		public override TextMarkerProperties? TextMarkerProperties => null;

		public override double Indent => 0.0;
	}
}
