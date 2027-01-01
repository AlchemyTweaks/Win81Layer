#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Win81Layer;

// "Ask Claude" on the right click: which assistant (one choice in PC settings), and how what was picked gets there. What each of
// them takes today:
//   Claude       its own program takes words with claude://claude.ai/new?q= (documented; it fills them in and never sends). The
//                website takes them too, which is written down nowhere, and the words would stay in the browser's history.
//   ChatGPT      https://chatgpt.com/?q= fills them in (not documented)
//   Perplexity   its search address; it answers at once
//   Gemini, Copilot   no words with an address any more
// None of them takes a file with an address. What does not go there waits on the clipboard.
internal static class AskWho
{
	// Longer words never go into an address.
	internal const int WordsMost = 1500;

	// An address this long still gets through everywhere: every letter that is not Latin takes six characters or more in it.
	internal const int LinkMost = 8000;

	// Windows' own way of opening an address ends at about 2,080.
	internal const int ShellMost = 2000;

	internal static readonly AskView.Service[] All = new[] { "claude", "chatgpt", "gemini", "perplexity" }.Select(id => AskView.Services.First(s => s.Id == id))
		.Append(new AskView.Service("copilot", "Copilot", "", "https://copilot.microsoft.com/", Array.Empty<(string, int, string)>())).ToArray();

	internal static AskView.Service? Of(string? id) => string.IsNullOrEmpty(id) ? null : All.FirstOrDefault(s => s.Id == id);

	internal static AskView.Service? Now => Of(SettingsStore.FastSnapshot.AskWho);

	// Programs, shortcuts and disc images are nothing to ask about, and none of the assistants takes them.
	private static readonly HashSet<string> Not = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		".lnk", ".url", ".exe", ".com", ".scr", ".dll", ".sys", ".ocx", ".cpl", ".msi", ".msix", ".msixbundle", ".appx", ".appxbundle", ".iso", ".img", ".vhd", ".vhdx", ".cat", ".cab"
	};

	internal static bool Fits(string path) => path.Length > 0 && !path.StartsWith("::", StringComparison.Ordinal) && !path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) && Path.GetFileName(path).Length > 0 && !Not.Contains(Path.GetExtension(path));
}

// What will happen: the address, what waits on the clipboard, and what has to be copied a second time.
internal sealed record AskPlan(AskView.Service Who, string Link, bool InApp, string? Words = null, string[]? Files = null, string? Later = null)
{
	internal bool Waits => Words != null || Files != null;

	private bool Filled => Link != Who.Home && Link != Own(Who.Home);

	// (words in an address have left the PC as soon as it opens: it is said that way)
	internal string Says => Files != null ? Filled ? "Opens a new chat with your question. Press Ctrl+V there for the " + (Files.Length == 1 ? "file." : "files.") : Paste
		: Words != null ? Paste
		: !Filled ? "Opens a new chat."
		: Who.Id == "perplexity" ? "Opens Perplexity with this in it. It answers at once."
		: InApp ? "Opens the " + Who.Name + " program with this in it. Enter there sends it."
		: "Opens " + Who.Name + " in the browser with this in it.";

	private const string Paste = "Opens a new chat. Press Ctrl+V there. Until then nothing leaves this PC.";

	// The same address for the assistant's own program.
	internal static string Own(string link) => link.StartsWith("https://claude.ai/", StringComparison.Ordinal) ? "claude://" + link.Substring(8) : link;

	internal static string Web(string link) => link.StartsWith("claude://", StringComparison.Ordinal) ? "https://" + link.Substring(9) : link;

	// inApp: it has a program of its own here and the user wants that one. most: the longest address that can be opened.
	internal static AskPlan Make(AskView.Service who, bool inApp, string question, string words, IReadOnlyList<string> files, int most)
	{
		inApp &= who.App.Length > 0;
		question = question.Trim();
		string home = inApp ? Own(who.Home) : who.Home;
		string? Filled(string text)
		{
			if (text.Length == 0 || text.Length > AskWho.WordsMost)
			{
				return null;
			}
			string begin = who.Id == "claude" ? (inApp ? Own(who.Home) : who.Home) + "?q=" : who.Ask;
			string link = begin + Uri.EscapeDataString(text);
			return begin.Length > 0 && link.Length <= most ? link : null;
		}
		if (files.Count > 0)
		{
			// The files have to be pasted in any case; the question goes ahead of them where that is possible and does not send it
			// off without them.
			string? with = who.Id == "perplexity" ? null : Filled(question);
			return new AskPlan(who, with ?? home, inApp, null, files.ToArray(), with == null && question.Length > 0 ? question : null);
		}
		string all = question.Length == 0 ? words.Trim('\r', '\n') : words.Trim().Length == 0 ? question : question + "\n\n" + words.Trim('\r', '\n');
		// Claude's website may stop to warn about words that came with an address, and they would stay in the browser's history:
		// pasting them is one act as well.
		string? link = who.Id == "claude" && !inApp ? null : Filled(all);
		return link != null ? new AskPlan(who, link, inApp) : all.Trim().Length == 0 ? new AskPlan(who, home, inApp) : new AskPlan(who, home, inApp, all.Replace("\r\n", "\n").Replace("\n", "\r\n"));
	}
}
