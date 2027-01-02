#nullable enable

using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Threading;
using Rectangle = System.Drawing.Rectangle;

namespace Win81Layer;

// A bar that is called over a window shows, in the new design of the macOS style, what lies under it there and not the wallpaper,
// which cannot be seen. The bar never waits for that: it comes with the glass of the wallpaper as always, while another thread
// copies the strip of the screen, and that glass takes the place of the first within its first pictures. A copy that was not
// through before the bar could have been on the screen is thrown away, or the bar would be seen in itself.
public partial class TaskbarWindow
{
	private GlassPane? _under;

	private System.Windows.Media.Color _underBody;

	private int _underTurn;

	// When the bar could be on the screen for the first time after it was called; 0: not yet.
	private long _underDrawn;

	internal static int QaCopies, QaLate;

	private bool CanCopyUnder => MacTokens.IsNew(SettingsStore.Peek()) && Look.Premium && Motion.AllowPress && (HasIslands || _role == BarRole.Menu) && _tbTargetValid && AppIsland.HasPane && !_stopped;

	// Just before the bar is shown. Costs its way nothing but the start of a task.
	private void CopyUnder()
	{
		if (!CanCopyUnder)
		{
			return;
		}
		int turn = ++_underTurn;
		Rectangle strip = new Rectangle(_tbTargetX, _tbTargetY, _tbTargetW, _tbTargetH);
		System.Windows.Media.Color body = SurfaceBody;
		double scale = DpiScale();
		(Rectangle At, double Round, bool Edge)[] pieces = { AppIsland.Place, TrayIsland.Place };
		Volatile.Write(ref _underDrawn, 0L);
		int pictures = 0;
		EventHandler? next = null;
		next = delegate
		{
			// (in the first one the bar is still where it slides in from, outside its window)
			if (++pictures == 2)
			{
				CompositionTarget.Rendering -= next;
				Volatile.Write(ref _underDrawn, Stopwatch.GetTimestamp());
			}
		};
		CompositionTarget.Rendering += next;
		MacSet t = MacTokens.Now;
		Task.Run(delegate
		{
			GlassPane? pane = GlassBack.PaneUnder(strip, body, scale, t, () => Volatile.Read(ref _underDrawn) == 0L);
			if (pane == null)
			{
				Interlocked.Increment(ref QaLate);
				return;
			}
			Interlocked.Increment(ref QaCopies);
			GlassPane.Piece?[] cut = new GlassPane.Piece?[2];
			for (int i = 0; i < 2; i++)
			{
				cut[i] = pane.PieceOf(pieces[i].At, pieces[i].Round, scale, pieces[i].Edge);
			}
			Dispatcher.BeginInvoke(DispatcherPriority.Render, (Action)delegate
			{
				if (turn != _underTurn || _hidden || _stopped || body != SurfaceBody || !CanCopyUnder)
				{
					return;
				}
				(_under, _underBody) = (pane, body);
				AppIsland.SetPane(pane, part: true, cut[0], fade: true);
				TrayIsland.SetPane(pane, part: true, cut[1], fade: true);
			});
		});
	}

	private bool _wasPlain;

	// Windows' switch for transparency, or the power line: looked at when Windows says that a setting changed, and once a minute.
	private void SeePlain()
	{
		bool plain = Look.Premium && GlassBack.BarsPlain;
		if (plain != _wasPlain && !_stopped)
		{
			_wasPlain = plain;
			ApplyTaskbarColor();   // (the bands inside the panels, too)
		}
	}

	// The bar is away, or no window lies there any more: the wallpaper's glass again.
	private void ForgetUnder()
	{
		_underTurn++;
		if (_under != null)
		{
			_under = null;
			ApplyBarSurface();
		}
	}
}
