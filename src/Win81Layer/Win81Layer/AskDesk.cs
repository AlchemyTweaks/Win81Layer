#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace Win81Layer;

// What "Ask ..." does outside of its own windows: an address is opened, and something waits on the clipboard. The tests put one
// of their own here; the real one does nothing in a test.
internal interface IAskDesk
{
	bool HasApp(AskView.Service s);

	// The longest address that can be opened.
	int Most(bool inApp);

	// failed: the assistant's own program did not open. On any thread.
	void Open(string link, bool inApp, Action? failed = null);

	AskKept Keep();

	// The number of the clipboard's content once it is there; 0 when another program did not let go of the clipboard.
	uint Put(string? words, string[]? files);

	// Only while the clipboard still has what was put there. False: it is not back.
	bool GiveBack(AskKept kept, uint still, int patienceMs = AskDesk.PatienceMs);

	uint Now();
}

// What was on the clipboard: the kinds that can be given back. Lost: there was something else on it, or too much. Busy: it could
// not be read just now, so it must not be replaced. Part: it was more than what is kept of it.
internal sealed record AskKept(List<(uint Kind, byte[] Bytes)> All, bool Lost, bool Secret, bool Busy = false, bool Part = false)
{
	internal bool Empty => All.Count == 0;
}

// What was put on the clipboard, to know it again there. (Only its sum is kept, not the words.)
internal sealed record AskLaid(uint Kind, int Length, byte[] Sum)
{
	internal static AskLaid Of(uint kind, byte[] bytes) => new AskLaid(kind, bytes.Length, SHA256.HashData(bytes));

	// (Windows may give back a little more than was put there: it rounds up)
	internal bool Is(byte[]? there) => there != null && there.Length >= Length && SHA256.HashData(there.AsSpan(0, Length)).AsSpan().SequenceEqual(Sum);
}

internal sealed class AskDesk : IAskDesk
{
	internal static IAskDesk? Qa;

	internal static readonly AskDesk Real = new AskDesk();

	internal static IAskDesk Here => Qa ?? Real;

	private static bool Still => SettingsStore.ReadOnlyDiagnostics && !VmDiagnostics.Running;

	public bool HasApp(AskView.Service s) => s.App.Length > 0 && AskView.HasApp(s.App);

	public int Most(bool inApp) => inApp || Browsers.Default() == null ? AskWho.ShellMost : AskWho.LinkMost;

	public void Open(string link, bool inApp, Action? failed = null)
	{
		if (SettingsStore.ReadOnlyDiagnostics)
		{
			return;
		}
		if (!inApp)
		{
			Browsers.Open(Browsers.Default(), link);   // (the browser itself: a long address does not get through Windows' own way)
			return;
		}
		ShellLaunch.Run(delegate
		{
			try
			{
				Process.Start(new ProcessStartInfo(link) { UseShellExecute = true })?.Dispose();
			}
			catch (Exception ex)
			{
				// (only the kind: the words of such an error have the whole address in them, and with it the user's)
				Logger.Log("Ask: the assistant's own program did not open, the browser does: " + WebOpen.Kind(ex));
				failed?.Invoke();
			}
		});
	}

	// ----- the clipboard

	internal const int PatienceMs = 2000;

	// How long the program that has copied may take to say that it is there at all.
	private const int OwnerMs = 500;

	// More than this is not kept in memory for the sake of a question.
	private const long KeptMost = 64L << 20;

	private const uint Words = 13, Files = 15;

	private static readonly uint Secret1 = RegisterClipboardFormatW("ExcludeClipboardContentFromMonitorProcessing"), Effect = RegisterClipboardFormatW("Preferred DropEffect"), Name = RegisterClipboardFormatW("FileNameW"), History = RegisterClipboardFormatW("CanIncludeInClipboardHistory"), Cloud = RegisterClipboardFormatW("CanUploadToCloudClipboard");

	// Kinds that are plain memory and say all there is: text, formatted text, pictures, files. Windows makes the others from them.
	private static readonly uint[] Kinds = new uint[] { Words, 17, 8, Files, RegisterClipboardFormatW("HTML Format"), RegisterClipboardFormatW("Rich Text Format"), RegisterClipboardFormatW("PNG") };

	// What only says something about them: kept beside them, and nothing by itself.
	private static readonly uint[] Marks = new uint[] { Effect, Name, Cloud, History };

	// What was put there last.
	private AskLaid? _laid;

	public uint Now() => GetClipboardSequenceNumber();

	public AskKept Keep()
	{
		AskKept kept = new AskKept(new List<(uint, byte[])>(), false, false);
		if (Still)
		{
			return kept;
		}
		kept = kept with { Busy = true };
		Opened(PatienceMs, delegate
		{
			List<(uint, string)> there = new List<(uint, string)>();
			for (uint k = EnumClipboardFormats(0); k != 0 && there.Count < 200; k = EnumClipboardFormats(k))
			{
				there.Add((k, Named(k)));
			}
			// What its program has not made yet Windows asks it for now, and waits without an end, with the clipboard closed to
			// everybody else. So a program that does not answer is not asked.
			nint owner = GetClipboardOwner();
			if (there.Count > 0 && owner != 0 && !ForegroundBroker.IsResponsive(owner, OwnerMs))
			{
				return false;
			}
			Stopwatch watch = Stopwatch.StartNew();
			kept = Taken(there, Bytes, () => watch.ElapsedMilliseconds > PatienceMs);
			return true;
		});
		return kept;
	}

	// there: every kind on the clipboard, in its order. late: it takes too long, no more of it is asked for.
	internal static AskKept Taken(IReadOnlyList<(uint Kind, string Name)> there, Func<uint, byte[]?> bytes, Func<bool> late)
	{
		List<(uint Kind, byte[] Bytes)> all = new List<(uint, byte[])>();
		if (there.Count == 0)
		{
			return new AskKept(all, false, false);
		}
		// A password manager marks what it copies, and takes it away again after a moment: it would be wrong to bring that back.
		if (there.Any(k => k.Kind == Secret1) || there.Any(k => k.Kind == History) && bytes(History) is { Length: >= 4 } h && BitConverter.ToInt32(h, 0) == 0)
		{
			return new AskKept(all, false, true);
		}
		long sum = 0;
		// (a picture is there in two or three ways: the first one that says everything is enough)
		bool picture = false, whole = true;
		foreach (uint k in there.Select(k => k.Kind).Where(k => Kinds.Contains(k) || Marks.Contains(k)))
		{
			if (k is 8 or 17 && picture)
			{
				continue;
			}
			if (late())
			{
				whole = false;
				break;
			}
			if (bytes(k) is not { } b)
			{
				continue;
			}
			sum += b.Length;
			if (sum > KeptMost)
			{
				whole = false;
				break;
			}
			picture |= k is 8 or 17;
			all.Add((k, b));
		}
		if (!whole || !all.Any(a => Kinds.Contains(a.Kind)))
		{
			all.Clear();
			return new AskKept(all, true, false);
		}
		bool files = all.Any(a => a.Kind == Files);
		return new AskKept(all, false, false, Part: there.Any(k => Fuller(k.Name, files)));
	}

	// Kinds that say more than text or a picture of it: files that are nowhere yet (in a ZIP file, in a mail), and the cells, shapes
	// and slides of Office.
	private static bool Fuller(string name, bool files) => name == "FileContents" ? !files : name == "XML Spreadsheet" || name.StartsWith("Biff", StringComparison.Ordinal) || name.StartsWith("Art::", StringComparison.Ordinal) || name.StartsWith("PowerPoint ", StringComparison.Ordinal);

	internal static uint KindOf(string name) => RegisterClipboardFormatW(name);

	private static string Named(uint kind)
	{
		StringBuilder name = new StringBuilder(128);
		return kind >= 0xC000 && GetClipboardFormatNameW(kind, name, name.Capacity) > 0 ? name.ToString() : "";
	}

	public uint Put(string? words, string[]? files)
	{
		if (Still)
		{
			return 0;
		}
		List<(uint Kind, byte[] Bytes)> all = new List<(uint, byte[])>();
		if (files != null)
		{
			byte[] list = Encoding.Unicode.GetBytes(string.Join('\0', files) + "\0\0"), drop = new byte[20 + list.Length];   // DROPFILES: where the list starts, and that it is Unicode
			(drop[0], drop[16]) = (20, 1);
			list.CopyTo(drop, 20);
			all.Add((Files, drop));
			all.Add((Effect, BitConverter.GetBytes(5)));
		}
		else
		{
			all.Add((Words, Encoding.Unicode.GetBytes((words ?? "") + "\0")));
			// (where Windows brings the clipboard to the user's other devices, it would send the words off at once: this says no)
			all.Add((Cloud, BitConverter.GetBytes(0)));
		}
		_laid = AskLaid.Of(all[0].Kind, all[0].Bytes);
		// (the number only after it is closed: Windows adds kinds of its own then, and counts on)
		return Opened(PatienceMs, () => Written(all)) ? Now() : 0;
	}

	// (the number alone is not enough: another program may have copied in the moment before it was read)
	public bool GiveBack(AskKept kept, uint still, int patienceMs = PatienceMs) => !Still && !kept.Empty && Opened(patienceMs, () => Now() == still && _laid is { } laid && laid.Is(Bytes(laid.Kind)) && Written(kept.All));

	private static bool Written(List<(uint Kind, byte[] Bytes)> all)
	{
		EmptyClipboard();
		bool good = true;
		foreach ((uint kind, byte[] bytes) in all)
		{
			nint memory = GlobalAlloc(2u, (nuint)Math.Max(1, bytes.Length)), at = memory == 0 ? 0 : GlobalLock(memory);
			if (at == 0)
			{
				good = false;
				continue;
			}
			Marshal.Copy(bytes, 0, at, bytes.Length);
			GlobalUnlock(memory);
			if (SetClipboardData(kind, memory) == 0)   // (otherwise Windows owns the memory now)
			{
				GlobalFree(memory);
				good = false;
			}
		}
		return good;
	}

	private static byte[]? Bytes(uint kind)
	{
		nint memory = GetClipboardData(kind), at = memory == 0 ? 0 : GlobalLock(memory);
		if (at == 0)
		{
			return null;
		}
		try
		{
			ulong size = GlobalSize(memory);
			if (size > (ulong)KeptMost)
			{
				return new byte[KeptMost + 1];   // (too much: the sum says so)
			}
			byte[] b = new byte[(int)size];
			Marshal.Copy(at, b, 0, b.Length);
			return b;
		}
		finally
		{
			GlobalUnlock(memory);
		}
	}

	// Another program may hold the clipboard, mostly for some milliseconds.
	private static bool Opened(int patienceMs, Func<bool> act)
	{
		using FileShell.ClipboardWindow window = new FileShell.ClipboardWindow();
		Stopwatch watch = Stopwatch.StartNew();
		while (!OpenClipboard(window.Handle))
		{
			if (watch.ElapsedMilliseconds > patienceMs)
			{
				return false;
			}
			Thread.Sleep(5);
		}
		try
		{
			return act();
		}
		finally
		{
			CloseClipboard();
		}
	}

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern uint RegisterClipboardFormatW(string name);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern int GetClipboardFormatNameW(uint kind, StringBuilder name, int most);

	[DllImport("user32.dll")]
	private static extern nint GetClipboardOwner();

	[DllImport("user32.dll")]
	private static extern uint GetClipboardSequenceNumber();

	[DllImport("user32.dll")]
	private static extern uint EnumClipboardFormats(uint after);

	[DllImport("user32.dll", SetLastError = true)]
	private static extern bool OpenClipboard(nint owner);

	[DllImport("user32.dll")]
	private static extern bool CloseClipboard();

	[DllImport("user32.dll")]
	private static extern bool EmptyClipboard();

	[DllImport("user32.dll")]
	private static extern nint GetClipboardData(uint kind);

	[DllImport("user32.dll")]
	private static extern nint SetClipboardData(uint kind, nint memory);

	[DllImport("kernel32.dll")]
	private static extern nint GlobalAlloc(uint flags, nuint bytes);

	[DllImport("kernel32.dll")]
	private static extern nint GlobalLock(nint memory);

	[DllImport("kernel32.dll")]
	private static extern bool GlobalUnlock(nint memory);

	[DllImport("kernel32.dll")]
	private static extern nint GlobalFree(nint memory);

	[DllImport("kernel32.dll")]
	private static extern nuint GlobalSize(nint memory);
}
