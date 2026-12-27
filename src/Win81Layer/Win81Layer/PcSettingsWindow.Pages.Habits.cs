#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Win81Layer;

// "Adapts to you": the switch, the changes it proposes with their reasons, the whole arrangement in one step (shown
// first), the way back, what it has learned, and the button that forgets it.
public partial class PcSettingsWindow
{
	private bool _arrangeOpen;

	private bool _forgetAsked;

	private ScrollViewer HabitsPage()
	{
		Pg pg = new Pg(this, "habits");
		bool on = Habits.On;
		int days = Habits.DaysLearned;
		pg.Header("Learning");
		pg.Add(ToggleRow("habits.on", on, delegate(bool v)
		{
			HubSettings.Update(delegate(AppSettings x) { x.LearnHabits = v ? "On" : "Off"; });
			if (v)
			{
				Habits.ProgramsNeeded?.Invoke();
			}
			RebuildCurrentPage();
		}, "It keeps which programs you use, when and how often, and what you pick for the letters you type in Start. Never window titles, file names or addresses, and nothing leaves this PC.",
			secondary: on ? (days >= Habits.EnoughDays ? "From " + days + " days of use, only on this PC" : "Still learning: " + days + " of " + Habits.EnoughDays + " days") : "Nothing is noted while this is off"));
		string[] modes = { "Ask", "Auto", "Never" };
		FrameworkElement pins = ChoiceRow("habits.pins", new[] { "Suggest changes", "Change by itself", "Leave alone" }, Math.Max(0, Array.IndexOf(modes, SettingsStore.FastSnapshot.HabitPins)), delegate(int i)
		{
			HubSettings.Update(delegate(AppSettings x) { x.HabitPins = modes[i]; });
			RebuildCurrentPage();
		}, "By itself: at most one change a day, while you are away from the PC. The order of the icons is never changed without you.");
		pins.IsEnabled = on;
		pins.Opacity = on ? 1.0 : 0.5;
		pg.Add(pins);
		if (on && days >= Habits.EnoughDays && SettingsStore.FastSnapshot.HabitPins != "Never")
		{
			HabitAdvice.Facts facts = HabitAdvice.QaFacts ?? HabitAdvice.Live();
			List<HabitAdvice.Change> list = HabitAdvice.Suggest(facts);
			if (list.Count > 0)
			{
				pg.Header("Suggestions");
				foreach (HabitAdvice.Change c in list)
				{
					pg.Add(AdviceRow(c));
				}
			}
			pg.Header("Arrange");
			HabitAdvice.Plan plan = HabitAdvice.Arrange(facts);
			pg.Add(ButtonRow("habits.arrange", plan.Any ? (_arrangeOpen ? "Close" : "Show") : "Fine as it is", delegate
			{
				_arrangeOpen = plan.Any && !_arrangeOpen;
				RebuildCurrentPage();
			}, plan.Any ? "You see the changes before anything is moved" : "The taskbar and Start already fit how you use them"));
			if (_arrangeOpen && plan.Any)
			{
				pg.Add(CustomRow("habits.plan", PlanView(plan)));
			}
			if (HabitAdvice.CanPutBack is DateTime at)
			{
				pg.Add(RowShell("Taskbar and Start as they were", at.ToString("d MMMM, t", CultureInfo.CurrentCulture), null, HubButton("Put back", delegate
				{
					ShowNote(HabitAdvice.PutBack() ? "The pins are as they were" : "That did not work, nothing was changed");
					RebuildCurrentPage();
				}), out _));
			}
		}
		else if (!on || days < Habits.EnoughDays)
		{
			_arrangeOpen = false;
		}
		if (days > 0)
		{
			pg.Header("What it knows");
			foreach (FrameworkElement row in KnownRows())
			{
				pg.Add(row);
			}
			pg.Add(ButtonRow("habits.forget", _forgetAsked ? "Yes, forget" : "Forget", delegate
			{
				if (!_forgetAsked)
				{
					_forgetAsked = true;
					RebuildCurrentPage();
					return;
				}
				_forgetAsked = false;
				Habits.Forget();
				RebuildCurrentPage();
			}, _forgetAsked ? "This cannot be undone. Your pins stay as they are" : "Everything learned so far"));
		}
		return pg.Done();
	}

	private static string Says(HabitAdvice.Change c) => c.Move switch
	{
		HabitAdvice.Move.ToBar => "Put " + c.Name + " on the taskbar",
		HabitAdvice.Move.OffBar => "Take " + c.Name + " off the taskbar",
		HabitAdvice.Move.ToStart => "Pin " + c.Name + " to Start",
		_ => "Unpin " + c.Name + " from Start"
	};

	private FrameworkElement AdviceRow(HabitAdvice.Change c)
	{
		StackPanel both = new StackPanel { Orientation = Orientation.Horizontal };
		Button no = HubButton("Not now", delegate
		{
			HabitAdvice.NotNow(c);
			RebuildCurrentPage();
		});
		no.Margin = new Thickness(0.0, 0.0, 8.0, 0.0);
		both.Children.Add(no);
		both.Children.Add(HubButton("Do it", delegate
		{
			if (HabitAdvice.Apply(c))
			{
				ShowNote(Says(c) + ": done", "Undo", delegate
				{
					HabitAdvice.PutBack();
					RebuildCurrentPage();
				});
			}
			RebuildCurrentPage();
		}, accent: true));
		return RowShell(Says(c), c.Why, null, both, out _);
	}

	private FrameworkElement PlanView(HabitAdvice.Plan plan)
	{
		StackPanel p = new StackPanel();
		void Line(string head, string text)
		{
			p.Children.Add(new TextBlock { Text = head, FontFamily = SegoeUiSemibold, FontSize = 12.0, Foreground = _pal.Ink2, Margin = new Thickness(0.0, p.Children.Count == 0 ? 0.0 : 10.0, 0.0, 2.0) });
			p.Children.Add(new TextBlock { Text = text, FontFamily = SegoeUi, FontSize = 13.5, Foreground = _pal.Ink, TextWrapping = TextWrapping.Wrap });
		}
		string Names(HabitAdvice.Move m) => string.Join(", ", plan.Changes.Where(c => c.Move == m).Select(c => c.Name));
		Line("The taskbar, in this order", string.Join(", ", plan.Bar.Select(b => b.Name)));
		foreach ((HabitAdvice.Move m, string head) in new[] { (HabitAdvice.Move.ToBar, "New on the taskbar"), (HabitAdvice.Move.OffBar, "From the taskbar to Start"), (HabitAdvice.Move.ToStart, "New in Start"), (HabitAdvice.Move.OffStart, "Unpinned from Start") })
		{
			if (Names(m) is { Length: > 0 } names)
			{
				Line(head, names);
			}
		}
		Button go = HubButton("Arrange", delegate
		{
			_arrangeOpen = false;
			bool done = HabitAdvice.Apply(plan);
			ShowNote(done ? "Arranged by how you use them" : "That did not work, nothing was changed", done ? "Undo" : null, delegate
			{
				HabitAdvice.PutBack();
				RebuildCurrentPage();
			});
			RebuildCurrentPage();
		}, accent: true);
		go.HorizontalAlignment = HorizontalAlignment.Left;
		go.Margin = new Thickness(0.0, 14.0, 0.0, 2.0);
		p.Children.Add(go);
		return p;
	}

	// The programs used on most days, each with a small picture of the day: eight parts of three hours, taller where it is
	// used more often.
	private IEnumerable<FrameworkElement> KnownRows()
	{
		List<(string Name, double Share, double[] Parts)> top = Habits.Ask(b => b.Apps.OrderByDescending(a => a.Value.Used).ThenByDescending(a => a.Value.Turns).Take(6).Select(a =>
		{
			double[] parts = new double[8];
			for (int i = 0; i < 8; i++)
			{
				double all = b.Days[i] + b.Days[i + 8];
				parts[i] = all < 0.5 ? 0.0 : Math.Min(1.0, (a.Value.Days[i] + a.Value.Days[i + 8]) / all);
			}
			string name = Habits.Programs.ByKey.TryGetValue(a.Key, out AppEntry? app) ? app.Name : a.Value.Name;
			return (name, Math.Min(1.0, a.Value.Used / Math.Max(1.0, b.Used)), parts);
		}).ToList());
		foreach ((string name, double share, double[] parts) in top)
		{
			StackPanel strip = new StackPanel { Orientation = Orientation.Horizontal, Height = 20.0 };
			for (int i = 0; i < 8; i++)
			{
				strip.Children.Add(new Border
				{
					Width = 8.0,
					Height = 3.0 + 17.0 * parts[i],
					CornerRadius = Look.Premium ? new CornerRadius(2.0) : default,
					Margin = new Thickness(i == 0 ? 0.0 : 3.0, 0.0, 0.0, 0.0),
					VerticalAlignment = VerticalAlignment.Bottom,
					Background = parts[i] > 0.0 ? _pal.SliderFill : _pal.Separator,
					ToolTip = $"{i * 3:00}:00 - {i * 3 + 3:00}:00"
				});
			}
			int tenths = (int)Math.Round(share * 10.0);
			Grid row = RowShell(name, tenths >= 10 ? "Every day" : tenths <= 0 ? "Now and then" : "On " + tenths + " of 10 days", null, strip, out _);
			AutomationProperties.SetName(strip, name + ", through the day");
			yield return row;
		}
	}
}
