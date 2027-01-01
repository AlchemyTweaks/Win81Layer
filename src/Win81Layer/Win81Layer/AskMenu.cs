#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Controls;

namespace Win81Layer;

// The one row "Ask Claude" in the menus. It is not there at all until an assistant is chosen in PC settings.
internal static class AskMenu
{
	internal static string Word => "Ask " + (AskWho.Now?.Name ?? "an assistant");

	// For a menu that is kept: the row takes the name and the sign of the assistant that is chosen now. False: no row.
	internal static bool Dress(MenuItem row, IReadOnlyList<string> files)
	{
		if (AskWho.Now is not { } who || !files.Any(AskWho.Fits))
		{
			return false;
		}
		if (row.Tag as string != who.Id)
		{
			(row.Header, row.Icon, row.Tag) = ("Ask " + who.Name, new AskSign(who.Id), who.Id);
		}
		return true;
	}

	internal static MenuItem? Files(IReadOnlyList<string> files)
	{
		MenuItem row = TaskbarContextMenu.Leaf(Word, () => AskSend.Files(files));
		return Dress(row, files) ? row : null;
	}

	// The words that are picked in a text. They are taken on the click, and not for a menu that is only looked at.
	internal static MenuItem? Words(Func<string?> picked)
	{
		if (AskWho.Now is not { } who)
		{
			return null;
		}
		MenuItem row = TaskbarContextMenu.Leaf("Ask " + who.Name, () => AskSend.Words(picked() ?? ""));
		row.Icon = new AskSign(who.Id);
		return row;
	}
}
