#nullable enable

using System;

namespace Win81Layer;

// A line to type: a name, an address, a key. It looks like the preset (AskWindow).
internal static class TextPrompt
{
	// select: how many characters are selected at first (a file name without its ending); -1 = all.
	internal static string? Show(string title, string initial, string? caption = null, int select = -1, bool secret = false)
	{
		bool same = caption == null || string.Equals(caption, title, StringComparison.Ordinal);
		return AskWindow.Type(caption ?? title, same ? "" : title, same ? title : "", initial, select, secret);
	}
}
