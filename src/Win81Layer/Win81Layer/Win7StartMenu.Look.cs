#nullable enable annotations

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace Win81Layer;

// The board of the Premium Start: pinned programs in a grid of tiles, suggestions in two columns, everything else across
// the full width. The rows stay its direct children, so selection, icons and themes work as they do in a plain list.
internal sealed class StartBoard : Panel
{
    internal const int Columns = 6;

    internal const double TileHeight = 92.0;

    private static int SlotsOf(UIElement e)
    {
        return e is W7Row { RowKind: W7Row.Kind.Tile } ? Columns : (e is W7Row { RowKind: W7Row.Kind.Program36 } ? 2 : 1);
    }

    protected override Size MeasureOverride(Size available)
    {
        double width = double.IsInfinity(available.Width) ? 600.0 : available.Width;
        return new Size(width, Walk(width, (e, r) => e.Measure(r.Size)));
    }

    protected override Size ArrangeOverride(Size final)
    {
        Walk(final.Width, (e, r) => e.Arrange(r));
        return final;
    }

    private double Walk(double width, Action<UIElement, Rect> place)
    {
        double y = 0.0;
        double line = 0.0;
        int slots = 0;
        int at = 0;
        foreach (UIElement e in InternalChildren)
        {
            if (e == null || e.Visibility == Visibility.Collapsed)
            {
                continue;
            }
            int n = SlotsOf(e);
            if (n != slots || at == n)
            {
                y += line;
                line = 0.0;
                at = 0;
                slots = n;
            }
            double w = Math.Floor(width / n);
            double h = e is FrameworkElement { Height: var fixedHeight } && !double.IsNaN(fixedHeight) ? fixedHeight : 32.0;
            place(e, new Rect(at * w, y, w, h));
            line = Math.Max(line, h);
            at++;
        }
        return y + line;
    }
}

// Start in the Premium look: one rounded panel that floats above the taskbar. The search field is on top, the pinned
// programs are a grid of icons, a few suggestions follow, and one quiet row at the bottom holds the account, the folders,
// the settings and the power button. The inventory, the pins, the search, the menus and the mouse code are the shared
// ones; only the frame, the sizes and the arrow keys differ.
public sealed partial class Win7StartMenu
{
    // The transparent band around the panel: room for the short rise when it opens.
    private const double Band = 12.0;

    internal static double QaBand => Band;

    private const double Side = 24.0;

    private const double Inner = 564.0;

    private const double PanelWidth = Inner + 2.0 * Side;

    // Everything in the panel's height that is not the list.
    private const double Fixed = 190.0;

    private const double PremiumVMin = 364.0;

    private const double PremiumGap = 6.0;

    internal static double RowHeight => Look.Premium ? 36.0 : 22.0;

    internal static double HeaderHeight => Look.Premium ? 34.0 : 24.0;

    private const double SuggestHeight = 48.0;

    private TextBlock? _heading;

    private Grid? _page;

    private TextBlock? _cmdGlyph;

    private static readonly FontFamily IconFont = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");

    private static double PremiumContent(int pins, int suggested)
    {
        double tiles = Math.Ceiling(pins / (double)StartBoard.Columns) * StartBoard.TileHeight;
        return tiles + (pins > 0 && suggested > 0 ? HeaderHeight : 0.0) + Math.Ceiling(suggested / 2.0) * SuggestHeight;
    }

    private static LayoutInfo PremiumLayout(int pins, int suggested, double maxWindowDip)
    {
        double vmax = Math.Max(160.0, Math.Floor(maxWindowDip) - Fixed - 2.0 * PremiumGap);
        double v = Math.Clamp(PremiumContent(pins, suggested), Math.Min(PremiumVMin, vmax), vmax);
        double gh = v + Fixed;
        return new LayoutInfo(v, PanelWidth, gh, 0.0, PanelWidth + 2.0 * Band, gh + 2.0 * Band, false);
    }

    // Three lines of suggestions under the pins, or five when nothing is pinned; fewer when the screen is short.
    private static int PremiumSuggestions(int pins, double viewport)
    {
        int most = pins == 0 ? 10 : 6;
        while (most > 0 && PremiumContent(pins, most) > viewport)
        {
            most -= 2;
        }
        return Math.Max(0, most);
    }

    private void ApplyPremiumLayout(LayoutInfo l)
    {
        _layout = l;
        Width = l.W;
        Height = l.H;
        _glass.Width = l.Gw;
        _glass.Height = l.Gh;
        _progScroll.Height = l.V;
    }

    // Before the window shows: the panel's glass, from what it is about to cover.
    private void TakeGlass(int x, int y, double scale)
    {
        int band = (int)Math.Round(Band * scale);
        ((RimBorder)_glassOuter).TakeGlass(new System.Drawing.Rectangle(x + band, y + band, (int)Math.Round(_layout.Gw * scale), (int)Math.Round(_layout.Gh * scale)));
    }

    // QA (--looktest): the glass again for the picture that follows.
    internal void QaTakeGlass()
    {
        RimBorder.QaNoneOpen();
        ((RimBorder)_glassOuter).TakeGlass(new System.Drawing.Rectangle(0, 0, (int)_layout.Gw, (int)_layout.Gh));
    }

    private UIElement BuildPremiumRoot()
    {
        Grid root = new Grid
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            UseLayoutRounding = true,
            SnapsToDevicePixels = true,
            Cursor = Cursors.Arrow
        };
        TextOptions.SetTextFormattingMode(root, TextFormattingMode.Display);
        _glass = new Grid
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(Band)
        };
        _glassOuter = new RimBorder
        {
            CornerRadius = Sprung ? MacTokens.Now.LargeCorner.Round : Look.PanelRadius,
            BorderThickness = new Thickness(1.0),
            Panel = Sprung   // (it grows by its outline, with glass or without)
        };
        _glassOuter.SetResourceReference(Border.BackgroundProperty, "W7.PaneBg");
        _glassOuter.SetResourceReference(Border.BorderBrushProperty, "W7.PaneBorder");
        _pane = _glassOuter;
        _glass.Children.Add(_glassOuter);

        StackPanel column = new StackPanel { Margin = new Thickness(Side, 20.0, 0.0, 0.0) };
        BuildSearchBox();
        DressSearchBox();
        column.Children.Add(_searchBox);
        column.Children.Add(BuildHeading());
        column.Children.Add(BuildLists());
        // (all that is written on the body: it goes along with it as one, while the panel comes and goes)
        _page = new Grid();
        _page.Children.Add(column);
        _page.Children.Add(BuildFooter());
        _glass.Children.Add(_page);
        root.Children.Add(_glass);

        ApplyPremiumLayout(PremiumLayout(0, 0, 1036.0));
        root.MouseRightButtonUp += OnEmptyAreaRightUp;
        return root;
    }

    // The shared search box, larger, with the magnifier in front of the text.
    private void DressSearchBox()
    {
        _searchBox.Width = Inner;
        _searchBox.Height = 40.0;
        _searchBox.CornerRadius = Look.CardRadius;
        _search.FontSize = 14.0;
        _search.Padding = new Thickness(38.0, 0.0, 34.0, 0.0);
        _searchCue.Text = "Search apps and settings";
        _searchCue.FontSize = 14.0;
        _searchCue.FontStyle = FontStyles.Normal;
        _searchCue.Margin = new Thickness(42.0, 0.0, 0.0, 0.0);
        _searchMag.HorizontalAlignment = HorizontalAlignment.Left;
        _searchMag.Margin = new Thickness(15.0, 0.0, 0.0, 0.0);
        _searchClear.Width = 28.0;
        _searchClear.Height = 28.0;
        _searchClear.Margin = new Thickness(0.0, 0.0, 5.0, 0.0);
        if (Sprung)
        {
            MacSet t = MacTokens.Now;
            _searchBox.CornerRadius = t.LargeCorner.RoundInner;
            (_search.FontFamily, _search.FontSize) = (t.TextSubtitle.Family, t.TextSubtitle.Size);
            (_searchCue.FontFamily, _searchCue.FontSize) = (t.TextSubtitle.Family, t.TextSubtitle.Size);
        }
    }

    // The name of the view on the left; All apps, Back or See more results on the right (the shared command row).
    private Grid BuildHeading()
    {
        Grid g = new Grid { Width = Inner, Height = 30.0, Margin = new Thickness(0.0, 14.0, 0.0, 6.0), HorizontalAlignment = HorizontalAlignment.Left };
        _heading = new TextBlock
        {
            FontFamily = W7Row.UiFont,
            FontSize = 13.0,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(10.0, 0.0, 0.0, 0.0),
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };
        _heading.SetResourceReference(TextBlock.ForegroundProperty, "W7.Ink");
        if (Sprung)
        {
            MacTokens.Now.TextBodyStrong.On(_heading);
        }
        g.Children.Add(_heading);
        _cmdRow = new W7Row(W7Row.Kind.Command30, onGlass: false)
        {
            HorizontalAlignment = HorizontalAlignment.Right,
            Tag = "w7:allprograms",
            ToolTipFactory = W7ToolTip
        };
        _cmdGlyph = GlyphText(0xE71D, 12.0);
        _cmdRow.SetGlyph(_cmdGlyph, 11.0);
        // The classic row's own drawings: the shared code switches them, nothing shows them here.
        _cmdTriangle = W7Glyphs.TriangleRight("W7.Arrow");
        _cmdMagnifier = W7Glyphs.Magnifier("W7.SearchGlyph", 12.0);
        _cmdRow.SetText("All apps");
        WireRow(_cmdRow);
        g.Children.Add(_cmdRow);
        return g;
    }

    private static TextBlock GlyphText(int code, double size)
    {
        TextBlock t = new TextBlock
        {
            Text = ((char)code).ToString(),
            FontFamily = IconFont,
            FontSize = size,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };
        t.SetResourceReference(TextBlock.ForegroundProperty, "W7.Ink");
        return t;
    }

    private void UpdatePremiumHeading()
    {
        (string title, string command, int glyph) = _view switch
        {
            View.Search => ("Results", "See more results", 0xE721),
            View.AllPrograms => ("All apps", "Back", 0xE76B),
            _ => (_mainPins > 0 ? "Pinned" : "Suggested", "All apps", 0xE71D)
        };
        _heading!.Text = title;
        _cmdGlyph!.Text = ((char)glyph).ToString();
        _cmdRow.SetText(command);
    }

    private ScrollViewer BuildLists()
    {
        // The scrollbar stands in the panel's side margin, so the rows keep one width whether it shows or not.
        _progScroll = new ScrollViewer
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            Width = Inner + 16.0,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            CanContentScroll = false,
            Focusable = false
        };
        KeyboardNavigation.SetIsTabStop(_progScroll, false);
        if (!SystemParameters.HighContrast && ScrollBarStyle.Value is Style sbStyle)
        {
            _progScroll.Resources[typeof(ScrollBar)] = sbStyle;
        }
        _progScroll.PreviewMouseWheel += OnListWheel;
        _mainList = new StartBoard();
        _allList = new StackPanel { Visibility = Visibility.Collapsed };
        _searchList = new StackPanel { Visibility = Visibility.Collapsed };
        Grid lists = new Grid { Width = Inner, HorizontalAlignment = HorizontalAlignment.Left };
        lists.Children.Add(_mainList);
        lists.Children.Add(_allList);
        lists.Children.Add(_searchList);
        _progList = _mainList;
        _progScroll.Content = lists;
        return _progScroll;
    }

    private Border BuildFooter()
    {
        Border line = new Border
        {
            Height = 60.0,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(1.0, 0.0, 1.0, 1.0),
            BorderThickness = new Thickness(0.0, 1.0, 0.0, 0.0),
            CornerRadius = Look.PanelBottomRadius
        };
        line.SetResourceReference(Border.BorderBrushProperty, "W7.GroupRule");
        line.SetResourceReference(Border.BackgroundProperty, "W7.FooterBg");
        Grid row = new Grid { Margin = new Thickness(Side - 1.0, 0.0, Side - 1.0, 0.0) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _picFrame = new Grid { Width = 32.0, Height = 32.0, VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent, Tag = "w7:picture", ToolTip = W7ToolTip("Account settings") };
        _picFill = new Border { CornerRadius = new CornerRadius(16.0) };
        _picFill.SetResourceReference(Border.BackgroundProperty, "W7.PicFallbackBg");
        RenderOptions.SetBitmapScalingMode(_picFill, BitmapScalingMode.HighQuality);
        _picSilhouette = W7Glyphs.Silhouette();
        _picSilhouette.LayoutTransform = new ScaleTransform(32.0 / 48.0, 32.0 / 48.0);
        _picFrame.Children.Add(_picFill);
        _picFrame.Children.Add(_picSilhouette);
        _picFrame.MouseLeftButtonUp += delegate
        {
            LaunchAndClose("account picture", delegate { Act("ms-settings:accounts", PowerActions.AccountSettings); });
        };
        row.Children.Add(_picFrame);

        StackPanel links = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6.0, 0.0, 0.0, 0.0) };
        _rightLinks = links;
        _nameRow = PlaceRow(SafeUserName(), delegate
        {
            Act("shell:UsersFilesFolder", delegate { OpenShell("shell:UsersFilesFolder"); });
        }, key: null, what: "user folder");
        _nameRow.Width = 200.0;
        _nameRow.TextMaxWidth = 180.0;
        links.Children.Add(_nameRow);
        // Six icons and the power button end at the panel's right margin.
        links.Children.Add(new Border { Width = Inner - 32.0 - 6.0 - 200.0 - 7.0 * 40.0 });
        links.Children.Add(DockRow("Documents", 0xE8A5, () => Act("shell:Personal", () => OpenShell("shell:Personal"))));
        links.Children.Add(DockRow("Downloads", 0xE896, () => Act("shell:Downloads", () => OpenShell("shell:Downloads"))));
        links.Children.Add(DockRow("Pictures", 0xE8B9, () => Act("shell:My Pictures", () => OpenShell("shell:My Pictures"))));
        links.Children.Add(DockRow("This PC", 0xE977, () => Act("shell:MyComputerFolder", () => OpenShell("shell:MyComputerFolder"))));
        links.Children.Add(DockRow("Control Panel", 0xE9E9, () => Act("control.exe", () => RunShell("control.exe", null))));
        links.Children.Add(DockRow("PC settings", 0xE713, () => Act("win81:pcsettings", () => _launch(new AppEntry { Name = "PC settings", LaunchPath = "win81:pcsettings", TileBrush = Brushes.Transparent }, false))));
        Grid.SetColumn(links, 1);
        row.Children.Add(links);

        // One round button that opens the power menu. The separate Shut down part of the classic look exists for the shared
        // code but is not shown: nothing here turns the computer off with a single click.
        _powerMain = PowerPart(new Grid(), default, default, default, Zone.PowerMain);
        _powerArrow = PowerPart(GlyphText(0xE7E8, 16.0), default, new CornerRadius(20.0), default, Zone.PowerArrow);
        _powerArrow.Width = 40.0;
        _powerArrow.Height = 40.0;
        _powerArrow.VerticalAlignment = VerticalAlignment.Center;
        _powerArrow.BorderThickness = new Thickness(Sprung ? 1.0 : 0.0);   // (its line is seen in high contrast only)
        _powerArrow.Tag = "w7:power";
        _powerArrow.ToolTip = W7ToolTip("Power");
        AutomationProperties.SetName(_powerArrow, "Power");
        _powerMenu = BuildPowerMenu();
        TaskbarContextMenu.PrepareForInstantOpen(_powerMenu);
        _powerArrow.Click += delegate
        {
            OpenPowerMenu(keyboard: false);
        };
        Grid.SetColumn(_powerArrow, 2);
        row.Children.Add(_powerArrow);
        line.Child = row;
        return line;
    }

    private W7Row DockRow(string label, int glyph, Action onClick)
    {
        W7Row row = new W7Row(W7Row.Kind.Dock, onGlass: false)
        {
            Tag = "w7:place",
            ToolTipFactory = W7ToolTip,
            FixedTip = label
        };
        row.SetText(label);
        row.SetGlyph(GlyphText(glyph, 16.0), 0.0);
        row.OnActivate = delegate
        {
            LaunchAndClose(label, onClick);
        };
        WireRow(row);
        _placeRows.Add(row);
        _placeLinks[label] = row;
        return row;
    }

    // The power menu opens above its button, its right edge level with the button's.
    private static CustomPopupPlacement[] PlacePremiumPowerMenu(Size popup, Size target)
    {
        double s = target.Width / 40.0;
        return new[]
        {
            new CustomPopupPlacement(new Point(target.Width - popup.Width, -popup.Height - 8.0 * s), PopupPrimaryAxis.Horizontal),
            new CustomPopupPlacement(new Point(target.Width - popup.Width, target.Height + 8.0 * s), PopupPrimaryAxis.Horizontal)
        };
    }

    // Where the window goes, in physical pixels: the panel is a small gap away from the bar, in the middle when the bar's
    // buttons are, otherwise at the bar's start.
    // The free area less the one bar of the macOS style, which may lie over it: Start opens beside that bar, not on it.
    internal static System.Drawing.Rectangle Beside(System.Drawing.Rectangle work, System.Drawing.Rectangle sign, string edge, double s)
    {
        return edge switch
        {
            "Left" => System.Drawing.Rectangle.FromLTRB(Math.Max(work.Left, sign.Right), work.Top, work.Right, work.Bottom),
            "Right" => System.Drawing.Rectangle.FromLTRB(work.Left, work.Top, Math.Min(work.Right, sign.Left), work.Bottom),
            "Top" => System.Drawing.Rectangle.FromLTRB(work.Left, Math.Max(work.Top, sign.Bottom), work.Right, work.Bottom),
            _ => System.Drawing.Rectangle.FromLTRB(work.Left, work.Top, work.Right, Math.Min(work.Bottom, sign.Top + (int)Math.Round(TaskbarWindow.Head * s)))
        };
    }

    internal static (int X, int Y) PremiumPlace(System.Drawing.Rectangle work, System.Drawing.Rectangle mon, string edge, bool centered, System.Drawing.Rectangle? button, double s, double wDip, double hDip)
    {
        static int R(double v) => (int)Math.Round(v, MidpointRounding.AwayFromZero);
        int gap = R(PremiumGap * s);
        int band = R(Band * s);
        int w = R(wDip * s) - 2 * band;
        int h = R(hDip * s) - 2 * band;
        int x = centered ? mon.Left + (mon.Width - w) / 2 : work.Left + gap;
        int y = centered ? mon.Top + (mon.Height - h) / 2 : (button?.Top ?? work.Top + gap);
        switch (edge)
        {
        case "Left":
            x = work.Left + gap;
            break;
        case "Right":
            x = work.Right - gap - w;
            break;
        case "Top":
            y = work.Top + gap;
            break;
        default:
            y = work.Bottom - gap - h;
            break;
        }
        x = Math.Clamp(x, work.Left + gap, Math.Max(work.Left + gap, work.Right - gap - w));
        y = Math.Clamp(y, work.Top + gap, Math.Max(work.Top + gap, work.Bottom - gap - h));
        return (x - band, y - band);
    }

    private bool InsidePremium(NativeRect r, int x, int y, double s)
    {
        int band = (int)Math.Round(Band * s, MidpointRounding.AwayFromZero);
        return x >= r.Left + band && x < r.Right - band && y >= r.Top + band && y < r.Bottom - band;
    }

    private string _placedEdge = "Bottom";

    // ---- The new design of the macOS style: out of its sign on the bar and back into it, on the springs all panels have ----------

    private static bool Sprung => Look.Premium && MacTokens.NewNow;

    // Its sizes and corners are those of the design it was made for: after a change of the design or of the style it is made again.
    private readonly bool _madeSprung = Sprung;

    internal bool OfThisDesign => _madeSprung == Sprung;

    private Point? _sign;   // the middle of the sign, as this window sees it

    private void SpringOpen()
    {
        if (_root.ActualWidth <= 0.0)
        {
            _root.Measure(new Size(_layout.W, _layout.H));
            _root.Arrange(new Rect(0.0, 0.0, _layout.W, _layout.H));
        }
        double w = _root.ActualWidth, h = _root.ActualHeight;
        Point from = _sign ?? _placedEdge switch { "Top" => new Point(w * 0.5, 0.0), "Left" => new Point(0.0, h * 0.5), "Right" => new Point(w, h * 0.5), _ => new Point(w * 0.5, h) };
        // (its body can be read on within 60 ms, and what is on it comes a moment later; too large to be made smaller for each picture)
        Bloom.Open(_root, from, now: 0.94, light: 0.06, inner: new FrameworkElement[] { _page! }, body: (RimBorder)_glassOuter);
    }

    // Something was started here. It is started before anything moves, and from that moment the mouse reaches what lies behind this menu.
    // The chosen row blinks once, as in a Mac's menus, and the menu leaves. (With less motion it only fades away.)
    private void LeaveWith(string what, Action act, bool blinks)
    {
        Trace($"Win7 Start: hide cause = launch {what} at +{Environment.TickCount64 - _shownTick}ms");
        W7Row? row = blinks && !Motion.Still ? _sel as W7Row : null;
        (_dismissing, _dismissStartTick) = (true, Environment.TickCount64);
        int g = ++_gen;
        _root.IsHitTestVisible = false;
        try
        {
            act();
        }
        catch (Exception ex)
        {
            Trace("Win7 Start: launch " + what + " failed: " + ex.Message);
        }
        if (g != _gen || !_dismissing || !IsVisible)
        {
            return;   // (what was started has opened it again, or put it away)
        }
        CloseChildMenu();
        CancelPress();
        RaiseOpen(false);
        CloseLater(g);
        if (row == null)
        {
            SpringClose(g);
            return;
        }
        Bloom.LetThrough(_root);
        _blinked = row;
        row.SetChosen(false);
        double left = BlinkTime;
        Frames.Run(_blink = dt =>
        {
            left -= dt;
            if (left > 0.0)
            {
                return true;
            }
            _blink = null;
            row.SetChosen(true);
            SpringClose(g);
            return false;
        });
    }

    private const double BlinkTime = 0.06;

    private Func<double, bool>? _blink;

    // The row that was chosen last. It has its light again after the blink, and nobody else puts that out: the mouse was off it by
    // then, and the rows of All apps are kept for the next time.
    private W7Row? _blinked;

    private void StopBlink()
    {
        _blinked?.SetChosen(false);
        _blinked = null;
        if (_blink != null)
        {
            Frames.Stop(_blink);
            _blink = null;
        }
    }

    private void SpringClose(int g)
    {
        Bloom.Close(_root, delegate
        {
            if (!_qaSuppressCompleted && g == _gen && _dismissing)
            {
                HardHide(cleanFrame: !_qa);
            }
        }, now: 0.97);
    }

    // The panel comes a few pixels from the taskbar's side into place while it fades in.
    private void BeginRise(double from)
    {
        if (!Look.Premium || !Motion.AllowPress)
        {
            return;
        }
        bool horizontal = _placedEdge is "Left" or "Right";
        double distance = Band * (1.0 - Math.Clamp(from, 0.0, 1.0)) * (_placedEdge is "Top" or "Left" ? -1.0 : 1.0);
        if (_root.RenderTransform is not TranslateTransform { IsFrozen: false } t)
        {
            _root.RenderTransform = t = new TranslateTransform();
        }
        DoubleAnimation rise = new DoubleAnimation(distance, 0.0, TimeSpan.FromMilliseconds(200.0))
        {
            EasingFunction = Motion.Ease(Motion.Cat.ViewEnter),
            FillBehavior = FillBehavior.Stop
        };
        rise.Freeze();
        t.BeginAnimation(horizontal ? TranslateTransform.XProperty : TranslateTransform.YProperty, rise);
    }

    // ---- Arrow keys -------------------------------------------------------------------------------------------------
    // The main view is a grid, so the arrows go to what is next to the highlight on the screen. The lists (All apps, search)
    // keep the shared up and down; the bottom row is one line from the name to the power button.

    private Rect BoundsOf(FrameworkElement e)
    {
        return e.TransformToAncestor(_glass).TransformBounds(new Rect(e.RenderSize));
    }

    private FrameworkElement? NextTo(FrameworkElement from, int dx, int dy, IEnumerable<FrameworkElement> candidates)
    {
        Rect a = BoundsOf(from);
        FrameworkElement? best = null;
        double bestScore = double.MaxValue;
        foreach (FrameworkElement c in candidates)
        {
            if (ReferenceEquals(c, from))
            {
                continue;
            }
            Rect b = BoundsOf(c);
            double ahead = dx > 0 ? b.Left - a.Right : dx < 0 ? a.Left - b.Right : dy > 0 ? b.Top - a.Bottom : a.Top - b.Bottom;
            if (ahead < -2.0)
            {
                continue;
            }
            double apart = dx != 0 ? Math.Max(b.Top - a.Bottom, a.Top - b.Bottom) : Math.Max(b.Left - a.Right, a.Left - b.Right);
            if (dx != 0 && apart > -2.0)
            {
                continue;   // left and right stay on their own line
            }
            double centre = dx != 0 ? Math.Abs((a.Top + a.Bottom - b.Top - b.Bottom) / 2.0) : Math.Abs((a.Left + a.Right - b.Left - b.Right) / 2.0);
            double score = Math.Max(0.0, ahead) * 4.0 + Math.Max(0.0, apart) + centre * 0.5;
            if (score < bestScore)
            {
                bestScore = score;
                best = c;
            }
        }
        return best;
    }

    private List<FrameworkElement> FooterItems()
    {
        List<FrameworkElement> items = new List<FrameworkElement>(RightRows());
        items.Add(_powerArrow);
        return items;
    }

    private void SelectItem(FrameworkElement e)
    {
        SelectKb(e is W7Row row ? ZoneOf(row) : Zone.PowerArrow, e);
    }

    private void SelectLastLeft()
    {
        List<W7Row> left = LeftRows();
        SelectKb(Zone.Left, _lastLeft != null && left.Contains(_lastLeft) ? _lastLeft : left[0]);
    }

    // True when the key is dealt with here; false leaves it to the shared code.
    private bool PremiumVertical(int dir)
    {
        if (_zone == Zone.None || _sel == null || (_zone == Zone.Left && _view != View.Main))
        {
            return false;
        }
        if (_view != View.Main)
        {
            if (dir < 0)
            {
                SelectLastLeft();
            }
            return true;
        }
        FrameworkElement? next = NextTo(_sel, 0, dir, ListRows().Cast<FrameworkElement>().Append(_cmdRow).Concat(FooterItems()));
        if (next != null)
        {
            SelectItem(next);
        }
        return true;
    }

    // Left and Right. In the grid they go on to the next line at the end of one.
    private bool PremiumHorizontal(int dir)
    {
        if (_sel == null || _zone == Zone.None)
        {
            return false;
        }
        if (_zone == Zone.Left)
        {
            if (_view != View.Main || ReferenceEquals(_sel, _cmdRow))
            {
                return false;
            }
            List<W7Row> rows = ListRows();
            int i = rows.IndexOf((W7Row)_sel);
            FrameworkElement? next = NextTo(_sel, dir, 0, rows) ?? (i + dir >= 0 && i + dir < rows.Count ? rows[i + dir] : null);
            if (next != null)
            {
                SelectItem(next);
            }
            return true;
        }
        List<FrameworkElement> footer = FooterItems();
        int at = footer.IndexOf(_sel) + dir;
        if (at < 0)
        {
            SelectLastLeft();
        }
        else if (at < footer.Count)
        {
            SelectItem(footer[at]);
        }
        else
        {
            OpenPowerMenu(keyboard: true);
        }
        return true;
    }

    // QA (--looktest): the menu in one of its views with sample pins, on a transparent bitmap.
    // (a name and a picture that are nobody's, for pictures that are compared with each other)
    internal static (string Name, ImageSource Picture)? QaWho;

    internal BitmapSource QaLook(string view)
    {
        QaInit();
        QaReset();
        if (QaWho is { } who)
        {
            (_qaName, _qaPicture) = (who.Name, who.Picture);
        }
        EnsurePalette();
        EnsureShortcutIndex(synchronous: true);
        QaInjectDefault();
        _qaPins.Clear();
        _qaPins.AddRange(LoadApps().Where(IsMenuEntry).Take(12).Select(a => a.LaunchPath));
        ShowMenu("qa");
        if (view == "all")
        {
            ToggleAllPrograms();
        }
        else if (view == "habits")
        {
            // the test fed habits of its own; the browser is open already
            _qaIsOpen = key => key.Contains("browser", StringComparison.Ordinal);
            RefreshMain();
            _qaIsOpen = null;
        }
        else if (view == "search")
        {
            _search.Text = "s";
        }
        QaEnsureShown();
        if (QaShot.Take == null)
        {
            return SnapBitmap(backdrop: false);
        }
        if (Look.Premium)
        {
            QaTakeGlass();
        }
        BitmapSource shot = SnapBitmap(backdrop: false);   // (only then everything stands where it belongs)
        QaShot.Taken((Visual)Content, ActualWidth, ActualHeight);
        return shot;
    }

    // QA (--looktest): walks the arrow keys over the main view and says what was highlighted at every step.
    // Offscreen: what is inside the panel, Esc one step at a time, the power menu above its button, and every icon of the
    // bottom row starting its own place (recorded, nothing is launched).
    internal (bool Ok, string Trace) QaPremiumBehavior()
    {
        List<string> bad = new List<string>();
        void Need(string what, bool ok)
        {
            if (!ok)
            {
                bad.Add(what);
            }
        }
        QaLook("main");
        NativeRect r = new NativeRect { Left = 100, Top = 100, Right = 100 + (int)Width, Bottom = 100 + (int)Height };
        int band = (int)Band;
        Need("the panel is inside", InsidePremium(r, r.Left + band, r.Top + band, 1.0) && InsidePremium(r, r.Right - band - 1, r.Bottom - band - 1, 1.0));
        Need("the clear band is outside", !InsidePremium(r, r.Left + band - 1, r.Top + 200, 1.0) && !InsidePremium(r, r.Left + 200, r.Bottom - band, 1.0));
        Rect panel = new Rect(0.0, 0.0, _glass.ActualWidth, _glass.ActualHeight);
        foreach (FrameworkElement e in new FrameworkElement[] { _searchBox, _cmdRow, _progScroll, _picFrame, _powerArrow }.Concat(_placeRows))
        {
            Need((e as W7Row)?.Text + " " + e.GetType().Name + " stands inside the panel", panel.Contains(BoundsOf(e)));
        }
        CustomPopupPlacement up = PlacePremiumPowerMenu(new Size(134.0, 184.0), new Size(40.0, 40.0))[0];
        Need("the power menu ends above its button, right edges level", up.Point.Y + 184.0 <= 0.0 && up.Point.X + 134.0 == 40.0);
        Need("no single click turns the computer off", !_powerMain.IsVisible);
        string[] power = _powerMenu.Items.OfType<MenuItem>().Select(m => m.Header as string ?? "").ToArray();
        Need("the power menu has Restart and Shut down: " + string.Join(",", power), power.Contains("Restart") && power.Contains("Shut down"));
        (string Label, string Action)[] places =
        {
            ("Documents", "shell:Personal"), ("Downloads", "shell:Downloads"), ("Pictures", "shell:My Pictures"), ("This PC", "shell:MyComputerFolder"),
            ("Control Panel", "control.exe"), ("PC settings", "win81:pcsettings")
        };
        foreach ((string label, string action) in places)
        {
            QaLook("main");
            int n = _qaActions.Count;
            ((W7Row)_placeLinks[label]).OnActivate?.Invoke();
            Need(label + " starts " + action, _qaActions.Count == n + 1 && _qaActions[^1] == action);
            Need(label + " has a tip", ((W7Row)_placeLinks[label]).FixedTip == label);
        }
        QaLook("search");
        Need("search shows results", _view == View.Search && ListRows().Count > 0 && _heading!.Text == "Results");
        _search.Clear();
        Need("clearing goes back to the pins", _view == View.Main && _cmdRow.Text == "All apps");
        ToggleAllPrograms();
        Need("All apps", _view == View.AllPrograms && _cmdRow.Text == "Back" && ListRows().Count > 0);
        ToggleAllPrograms();
        Need("Back", _view == View.Main && _cmdRow.Text == "All apps");
        return (bad.Count == 0, bad.Count == 0 ? $"{places.Length} places, power [{string.Join(", ", power)}]" : string.Join(" ; ", bad));
    }

    internal (bool Ok, string Trace) QaPremiumKeys()
    {
        QaLook("main");
        List<string> seen = new List<string>();
        string Now() => _sel switch { W7Row r => r.Text, Button => "Power", _ => "nothing" };
        void Press(params Key[] keys)
        {
            foreach (Key k in keys)
            {
                _ = k switch { Key.Down => KeyVertical(1), Key.Up => KeyVertical(-1), Key.Right => KeyRight(), _ => KeyLeft() };
                seen.Add(k + "=" + Now());
            }
        }
        List<W7Row> rows = ListRows();
        List<W7Row> tiles = rows.Where(r => r.RowKind == W7Row.Kind.Tile).ToList();
        if (tiles.Count != 12)
        {
            return (false, $"view={_view} rows={rows.Count} tiles={tiles.Count} pins={_qaPins.Count} mainPins={_mainPins} children={_mainList.Children.Count} kinds={string.Join(",", rows.Select(r => r.RowKind))}");
        }
        bool ok = true;
        Press(Key.Down);
        ok &= ReferenceEquals(_sel, tiles[0]);
        Press(Key.Right, Key.Down);
        ok &= ReferenceEquals(_sel, tiles[7]);
        Press(Key.Up, Key.Up);
        ok &= ReferenceEquals(_sel, _cmdRow);
        Press(Key.Down, Key.Down);
        ok &= _sel is W7Row { RowKind: W7Row.Kind.Tile };
        // the end of a line goes on to the next one
        SelectKb(Zone.Left, tiles[5]);
        Press(Key.Right);
        ok &= ReferenceEquals(_sel, tiles[6]);
        Press(Key.Down);
        ok &= _sel is W7Row { RowKind: W7Row.Kind.Program36 };
        Press(Key.Down, Key.Down, Key.Down);
        ok &= _zone == Zone.Right;
        for (int i = 0; i < 8 && _zone == Zone.Right; i++)
        {
            Press(Key.Right);
        }
        ok &= _zone == Zone.PowerArrow;
        Press(Key.Up);
        ok &= _zone == Zone.Left;
        return (ok, string.Join(" ", seen));
    }
}
