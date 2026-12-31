#nullable enable

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Win81Layer;

// The modes in the menus: of the sign on the bar, of the tile in the Action Center and of the logo.
internal static class ModeMenu
{
	private static readonly (string Name, int? Minutes)[] Ends = { ("When I end it", null), ("30 minutes", 30), ("1 hour", 60), ("2 hours", 120), ("4 hours", 240) };

	internal static ContextMenu Whole()
	{
		ContextMenu m = new ContextMenu { Style = (Style)Application.Current.Resources["Win81ContextMenu"] };
		TaskbarContextMenu.ApplyTheme(m);
		foreach (object o in Items())
		{
			m.Items.Add(o);
		}
		return m;
	}

	internal static List<object> Items()
	{
		List<object> all = new List<object>();
		WorkModes.Running? r = WorkModes.Now;
		if (r != null)
		{
			all.Add(TaskbarContextMenu.Caption(Line(r)));
			if (r.Mode.Work > 0)
			{
				all.Add(r.Held != null ? TaskbarContextMenu.Leaf("Go on", 0xE768, () => WorkModes.Hold(false)) : TaskbarContextMenu.Leaf("Pause", 0xE769, () => WorkModes.Hold(true)));
				all.Add(TaskbarContextMenu.Leaf(r.Resting ? "End the rest" : "Rest now", r.Resting ? 0xEB9D : 0xEC32, () => WorkModes.Turn(byHand: true)));
			}
			if (WorkModes.Left != null)
			{
				all.Add(TaskbarContextMenu.Leaf("5 more minutes", 0xE710, () => WorkModes.More(5)));
			}
			all.Add(TaskbarContextMenu.Leaf("End " + r.Mode.Name, 0xE71A, () => WorkModes.End()));
			all.Add(TaskbarContextMenu.Sep());
		}
		foreach (WorkMode m in WorkModes.Made)
		{
			if (r?.Mode.Id != m.Id)
			{
				all.Add(TaskbarContextMenu.Leaf(m.Name, m.Glyph, () => WorkModes.Start(m.Id)));
			}
		}
		if (r != null)
		{
			List<object> ends = new List<object>();
			foreach ((string name, int? minutes) in Ends)
			{
				ends.Add(minutes == null ? TaskbarContextMenu.Choice(name, r.Ends == null, () => WorkModes.EndAfter(null)) : TaskbarContextMenu.Leaf(name, () => WorkModes.EndAfter(minutes)));
			}
			all.Add(TaskbarContextMenu.Sub("It ends", 0xE823, ends.ToArray()));
		}
		all.Add(TaskbarContextMenu.Sep());
		all.Add(TaskbarContextMenu.Check("Evening light", SettingsStore.FastSnapshot.EveningLight, EveningLight.Set));
		all.Add(TaskbarContextMenu.Leaf("Settings\u2026", 0xE713, delegate { (Application.Current as App)?.OpenPcSettings("modes"); }));
		return all;
	}

	private static readonly (string Name, string Words, string Id)[] Said =
	{
		("Focus", "focus concentrate dim do not disturb συγκεντρωση συγκέντρωση εστιαση εστίαση", "focus"),
		("Study", "study pomodoro timer rounds διαβασμα διάβασμα μελετη μελέτη", "study"),
		("Wind down", "wind down bedtime sleep night relax υπνος ύπνος χαλαρωση χαλάρωση", "winddown"),
		("Recording", "recording record presentation screen share εγγραφη εγγραφή παρουσιαση παρουσίαση", "recording"),
		("Evening light", "evening light warm night blue flux βραδινο βραδινό φως ζεστο ζεστό", "")
	};

	// What the search has to say about the modes.
	internal static IEnumerable<(string Title, string Detail, char Glyph, Action Do)> Find(string text)
	{
		string t = text.Trim().ToLowerInvariant();
		if (t.Length < 3)
		{
			yield break;
		}
		foreach ((string name, string words, string id) in Said)
		{
			if (!name.StartsWith(t, StringComparison.OrdinalIgnoreCase) && !(" " + words).Contains(" " + t, StringComparison.Ordinal))
			{
				continue;
			}
			if (id.Length == 0)
			{
				bool on = SettingsStore.FastSnapshot.EveningLight;
				yield return ((on ? "Turn off " : "Turn on ") + "Evening light", "Warmer screens from sunset to sunrise", '\uE706', () => EveningLight.Set(!on));
			}
			else if (WorkModes.Now?.Mode.Id == id)
			{
				yield return ("End " + name, Line(WorkModes.Now), '\uE71A', () => WorkModes.End());
			}
			else
			{
				WorkMode m = WorkModes.Of(id);
				yield return ("Start " + name, m.About, m.Glyph, () => WorkModes.Start(id));
			}
		}
	}

	internal static string Line(WorkModes.Running r)
	{
		string left = WorkModes.Short();
		return r.Mode.Name + (r.Held != null ? ", paused" : r.Resting ? ", resting" : r.Mode.Work > 0 ? ", round " + r.Round + " of " + r.Mode.Rounds : "") + (left.Length > 0 ? ", " + left + " left" : "");
	}
}

// The sign of the mode that is on, before the clock: its picture and what is left of it. Not there otherwise.
public partial class TaskbarWindow
{
	private Button? _modeSign;

	private TextBlock? _modeGlyph, _modeLeft;

	internal static void ShowMode()
	{
		foreach (TaskbarWindow bar in Standing.ToArray())
		{
			bar.ApplyMode();
		}
	}

	internal void ApplyMode()
	{
		if (_role == BarRole.Dock || _stopped)
		{
			return;
		}
		WorkModes.Running? r = WorkModes.Now;
		if (r == null)
		{
			if (_modeSign != null)
			{
				_modeSign.Visibility = Visibility.Collapsed;
			}
			return;
		}
		if (_modeSign == null)
		{
			_modeGlyph = new TextBlock { FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
			_modeLeft = new TextBlock { FontFamily = MenuFont, FontSize = _role == BarRole.Menu ? 12.5 : 12.0, FontWeight = _role == BarRole.Menu ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6.0, 0.0, 0.0, 1.0) };
			_modeGlyph.SetResourceReference(TextBlock.ForegroundProperty, "TB.GlyphInk");
			_modeGlyph.SetResourceReference(TextBlock.FontSizeProperty, "TB.GlyphSize");
			_modeLeft.SetResourceReference(TextBlock.ForegroundProperty, "TB.Ink");
			_modeSign = new Button { Style = (Style)FindResource("TrayGlyph"), Padding = new Thickness(9.0, 0.0, 9.0, 0.0), Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { _modeGlyph, _modeLeft } } };
			_modeSign.Click += delegate { OpenModeMenu(); };
			_modeSign.MouseRightButtonUp += delegate(object _, MouseButtonEventArgs e)
			{
				e.Handled = true;
				OpenModeMenu();
			};
			int at = _role == BarRole.Menu ? TrayRoot.Children.IndexOf(SearchBtn) : TrayRoot.Children.IndexOf(TrayPanel);
			TrayRoot.Children.Insert(Math.Max(0, at), _modeSign);
		}
		bool side = _orientedVertical == true;
		string left = side ? "" : r.Held != null ? "Paused" : WorkModes.Short();
		_modeGlyph!.Text = (r.Resting ? '\uEC32' : r.Mode.Glyph).ToString();
		_modeLeft!.Text = left;
		_modeLeft.Visibility = left.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
		_modeSign.ToolTip = ModeMenu.Line(r);
		AutomationProperties.SetName(_modeSign, ModeMenu.Line(r));
		_modeSign.Visibility = Visibility.Visible;
	}

	private void OpenModeMenu()
	{
		CloseOpenContextMenu();
		ContextMenu m = ModeMenu.Whole();
		m.PlacementTarget = _modeSign;
		m.Placement = _role == BarRole.Menu ? PlacementMode.Bottom : PlacementMode.MousePoint;
		m.VerticalOffset = _role == BarRole.Menu ? 4.0 : 0.0;
		OpenTrackedMenu(m);
	}

	internal Rect QaMode() => _modeSign is { IsVisible: true } b ? b.TransformToAncestor(this).TransformBounds(new Rect(0.0, 0.0, b.ActualWidth, b.ActualHeight)) : default;
}
