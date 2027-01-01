#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace Win81Layer;

// "For presentations": the tools, their keys, and how they begin. Under "Built-in programs".
public partial class PcSettingsWindow
{
	// What a row says about the last key that was tried for it.
	private (ShowAct Act, string Why)? _showSaid;

	private Action? _showStops;

	private FrameworkElement ShowDrill() => DrillRow("programs.show", ShowTools.On ? "On" : "Off", delegate { Navigate("programs/show", null, push: true); }, "Zoom, draw on the screen, a break timer and a board");

	private ScrollViewer ShowPage()
	{
		_showStops?.Invoke();
		Pg pg = new Pg(this, "programs/show");
		bool on = ShowTools.On;
		pg.Header("For presentations");
		pg.Add(ToggleRow("show.on", on, delegate(bool v)
		{
			_showSaid = null;
			ShowTools.Switch(v);
			RebuildCurrentPage();
		}, "While this is on, the keys below belong to these tools in every program. Off, no key is taken and nothing of them is there. They can also be started from the menu of the launcher, from the card for the desktop, and here.",
			secondary: on ? "Their keys work in every program" : "Off. No key is taken"));
		pg.Header("Tools and keys");
		foreach (var tool in ShowTools.All)
		{
			pg.Add(ShowRow(tool.Act, on));
		}
		pg.Footnote("To change a key, click it and press the new one. Backspace leaves the tool without a key, Esc changes nothing.");
		pg.Header("How they begin");
		double[] sizes = { 1.5, 2.0, 2.5, 3.0, 4.0 };
		pg.Add(ChoiceRow("show.level", sizes.Select(z => z.ToString("0.#", CultureInfo.CurrentCulture) + " times").ToArray(), Nearest(sizes, ShowWindow.FirstSize), delegate(int i) { AppsKept.Set("show.level", sizes[i].ToString(CultureInfo.InvariantCulture)); }, secondary: "How large the screen becomes at first"));
		double[] minutes = new[] { 5.0, 10.0, 15.0, 20.0, 30.0, 45.0, 60.0 }.Append(ShowBreak.Minutes).Distinct().Order().ToArray();
		pg.Add(ChoiceRow("show.minutes", minutes.Select(m => m == 1.0 ? "1 minute" : m + " minutes").ToArray(), Nearest(minutes, ShowBreak.Minutes), delegate(int i) { AppsKept.Set("show.minutes", ((int)minutes[i]).ToString(CultureInfo.InvariantCulture)); }, secondary: "The wheel or the number keys change it while it runs"));
		pg.Add(ToggleRow("show.sound", ShowBreak.Sound, delegate(bool v) { AppsKept.Set("show.sound", v ? "1" : null); }, secondary: "One quiet sound when the break is over"));
		return pg.Done();
	}

	private static int Nearest(double[] all, double to) => Enumerable.Range(0, all.Length).MinBy(i => Math.Abs(all[i] - to));

	private FrameworkElement ShowRow(ShowAct act, bool on)
	{
		var tool = ShowTools.Of(act);
		ShowChord key = ShowTools.KeyOf(act);
		string says = tool.Says;
		bool bad = false;
		if (_showSaid is { } said && said.Act == act)
		{
			(says, bad) = (said.Why, true);
		}
		else if (on && ShowTools.IsTaken(act))
		{
			(says, bad) = ("Another program has " + key + ". Choose a different key", true);
		}
		else if (on && key.Is && ShowTools.AlsoTypes(key) is string letter)
		{
			says = "This key also types " + letter + ", which it cannot while this is on";
		}
		Button choose = null!;
		choose = HubButton(key.Is ? key.ToString() : "No key", delegate { ShowRecord(act, choose); });
		choose.MinWidth = 112.0;
		choose.IsEnabled = on;
		choose.ToolTip = "Choose another key";
		Button start = HubButton("Start", delegate { ShowTools.Do(act, clicked: true); });
		start.Margin = new Thickness(8.0, 0.0, 0.0, 0.0);
		StackPanel both = new StackPanel { Orientation = Orientation.Horizontal };
		both.Children.Add(choose);
		both.Children.Add(start);
		// (a long word of ours stays on the row and does not become a help text that nobody opens)
		Grid row = RowShell(tool.Name, says.Length > SecondaryMax ? "" : says, says.Length > SecondaryMax ? says : null, both, out _);
		if (says.Length > SecondaryMax || bad)
		{
			TextBlock? line = FindSecondary(row);
			if (line == null && row.Children[0] is StackPanel words)
			{
				row.Height = RowH2;
				words.Children.Add(line = Secondary(says));
			}
			if (line != null && bad)
			{
				line.Foreground = _pal.Error;
			}
		}
		AutomationProperties.SetName(choose, "Key for " + tool.Name + ": " + (key.Is ? key.ToString() : "none"));
		AutomationProperties.SetName(start, "Start " + tool.Name);
		Register("show." + tool.Id, row);
		return row;
	}

	// The next key that is pressed in this window becomes the tool's. Only this window's own keys are looked at, and only until then.
	private void ShowRecord(ShowAct act, Button choose)
	{
		_showStops?.Invoke();
		_showSaid = null;
		ShowTools.Rest();
		choose.Content = "Press the keys";
		choose.Focus();
		bool done = false;
		void Stop()
		{
			if (!done)
			{
				done = true;
				_showStops = null;
				InputManager.Current.PreProcessInput -= Pressed;
				choose.LostKeyboardFocus -= Gone;
				Deactivated -= Left;
				ShowTools.Follow();
			}
		}
		void Gone(object sender, KeyboardFocusChangedEventArgs e) => Left(sender, EventArgs.Empty);
		void Left(object? sender, EventArgs e)
		{
			Stop();
			choose.Content = ShowTools.KeyOf(act) is { Is: true } k ? k.ToString() : "No key";
		}
		void Pressed(object sender, PreProcessInputEventArgs e)
		{
			if (e.StagingItem.Input is not KeyEventArgs k || k.RoutedEvent != Keyboard.PreviewKeyDownEvent)
			{
				return;
			}
			e.Cancel();
			Key key = k.Key == Key.System ? k.SystemKey : k.Key == Key.ImeProcessed ? k.ImeProcessedKey : k.Key;
			ModifierKeys m = Keyboard.Modifiers;
			if (ShowPressed(act, key, m) is string held)
			{
				choose.Content = held.Length > 0 ? held : "Press the keys";
				return;
			}
			Stop();
			RebuildCurrentPage();
			if (_rowElements.TryGetValue("show." + ShowTools.Of(act).Id, out FrameworkElement? row))
			{
				(row as Grid)?.Children.OfType<StackPanel>().Skip(1).FirstOrDefault()?.Children.OfType<Button>().FirstOrDefault()?.Focus();
			}
		}
		_showStops = Stop;
		InputManager.Current.PreProcessInput += Pressed;
		choose.LostKeyboardFocus += Gone;
		Deactivated += Left;
	}

	// What is to be read on the button while only Ctrl, Alt or Shift are down; null: it is decided.
	internal string? ShowPressed(ShowAct act, Key key, ModifierKeys m)
	{
		uint mods = ((m & ModifierKeys.Control) != 0 ? ShowChord.Ctrl : 0) | ((m & ModifierKeys.Alt) != 0 ? ShowChord.Alt : 0) | ((m & ModifierKeys.Shift) != 0 ? ShowChord.Shift : 0);
		if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
		{
			string with = new ShowChord(mods, 0x31).ToString();
			return with.Length > 1 ? with.Substring(0, with.Length - 1) : "";
		}
		if (m == ModifierKeys.None && key == Key.Escape)
		{
			return null;
		}
		if (m == ModifierKeys.None && key is Key.Back or Key.Delete)
		{
			ShowTools.SetKey(act, default);
			return null;
		}
		if ((m & ModifierKeys.Windows) != 0)
		{
			_showSaid = (act, "The Windows key belongs to Windows and the launcher");
			return null;
		}
		_showSaid = ShowTools.SetKey(act, new ShowChord(mods, (uint)KeyInterop.VirtualKeyFromKey(key))) is string why ? (act, why) : null;
		return null;
	}
}
