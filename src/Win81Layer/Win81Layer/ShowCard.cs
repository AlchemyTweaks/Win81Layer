#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;

namespace Win81Layer;

// What the card for the desktop does: four buttons, and one line while a break runs. How it looks is the card's own matter.
internal static class ShowCard
{
	internal const string Id = "show", Name = ShowTools.Name, About = "Zoom, draw, a break timer and a board, for when you show something.";

	internal const int Glyph = ShowTools.Glyph;

	internal const string Sizes = "SM";     // four in a square, or four in a row

	internal sealed record Act(string Id, string Name, int Glyph, string Hint, Action Do);

	// In this order. They work whether the keys are switched on or not: who puts the card there wants to use it.
	internal static IReadOnlyList<Act> Acts { get; } = new[] { ShowAct.Zoom, ShowAct.Draw, ShowAct.Timer, ShowAct.Board }.Select(a =>
	{
		var tool = ShowTools.Of(a);
		return new Act(tool.Id, a switch { ShowAct.Draw => "Draw", ShowAct.Timer => "Timer", _ => tool.Name }, tool.Glyph, tool.Says, () => ShowTools.Do(a, clicked: true));
	}).ToArray();

	// For its tooltip: what it is, and its key if there is one that works.
	internal static string HintOf(Act a)
	{
		ShowAct act = ShowTools.All.First(t => t.Id == a.Id).Act;
		return ShowTools.On && ShowTools.IsHeld(act) ? a.Hint + "\n" + ShowTools.KeyOf(act) : a.Hint;
	}

	// "4:12" below "Timer" while a break runs, else null. The card asks when it is drawn and once a second while it is not null.
	internal static string? Left => ShowBreak.LeftWords;
}
