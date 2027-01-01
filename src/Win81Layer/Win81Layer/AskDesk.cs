#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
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

	void Open(string link, bool inApp);

	AskKept Keep();

	// The number of the clipboard's content once it is there; 0 when another program did not let go of the clipboard.
	uint Put(string? words, string[]? files);

	// Only while the clipboard still has what was put there.
	bool GiveBack(AskKept kept, uint still);

	uint Now();
}

// What was on the clipboard: the kinds that can be given back. Lost: there was something else on it, or too much.
internal sealed record AskKept(List<(uint Kind, byte[] Bytes)> All, bool Lost, bool Secret)
{
	internal bool Empty => All.Count == 0;
}

internal sealed class AskDesk : IAskDesk
{
	internal static IAskDesk? Qa;

	internal static readonly AskDesk Real = new AskDesk();

	internal static IAskDesk Here => Qa ?? Real;

	private static bool Still => SettingsStore.ReadOnlyDiagnostics && !VmDiagnostics.Running;

	public bool HasApp(AskView.Service s) => s.App.Length > 0 && AskView.HasApp(s.App);

	public int Most(bool inApp) => inApp || Browsers.Default() == null ? AskWho.ShellMost : AskWho.LinkMost;

	public void Open(string link, bool inApp)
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
			if (!AppLauncher.TryLaunch(link, null, null, false, out string? error))
			{
				Logger.Log("Ask: the assistant's own program did not open, the browser does: " + error);
				Browsers.Open(Browsers.Default(), AskPlan.Web(link));
			}
		});
	}

	// ----- the clipboard

	private const int PatienceMs = 2000;

	// More than this is not kept in memory for the sake of a question.
	private const long KeptMost = 64L << 20;

	private const uint Words = 13, Files = 15;

	private static readonly uint Secret1 = RegisterClipboardFormatW("ExcludeClipboardContentFromMonitorProcessing"), Effect = RegisterClipboardFormatW("Preferred DropEffect"), Name = RegisterClipboardFormatW("FileNameW"), History = RegisterClipboardFormatW("CanIncludeInClipboardHistory");

	// Kinds that are plain memory and say all there is: text, formatted text, pictures, files. Windows makes the others from them.
	private static readonly uint[] Kinds = new uint[] { Words, 17, 8, Files, Effect, Name, RegisterClipboardFormatW("HTML Format"), RegisterClipboardFormatW("Rich Text Format"), RegisterClipboardFormatW("PNG"), RegisterClipboardFormatW("CanUploadToCloudClipboard"), History };

	public uint Now() => GetClipboardSequenceNumber();

	public AskKept Keep()
	{
		List<(uint, byte[])> all = new List<(uint, byte[])>();
		if (Still)
		{
			return new AskKept(all, false, false);
		}
		bool lost = false, secret = false;
		bool open = Opened(delegate
		{
			List<uint> there = new List<uint>();
			for (uint k = EnumClipboardFormats(0); k != 0 && there.Count < 200; k = EnumClipboardFormats(k))
			{
				there.Add(k);
			}
			if (there.Count == 0)
			{
				return true;
			}
			// A password manager marks what it copies, and takes it away again after a moment: it would be wrong to bring that back.
			if (secret = there.Contains(Secret1) || there.Contains(History) && Bytes(History) is { Length: >= 4 } h && BitConverter.ToInt32(h, 0) == 0)
			{
				return true;
			}
			long sum = 0;
			// (a picture is there in two or three ways: the first one that says everything is enough)
			bool picture = false;
			foreach (uint k in there.Where(k => Kinds.Contains(k)))
			{
				if (k is 8 or 17 && picture)
				{
					continue;
				}
				if (Bytes(k) is not { } b)
				{
					continue;
				}
				sum += b.Length;
				if (sum > KeptMost)
				{
					all.Clear();
					break;
				}
				picture |= k is 8 or 17;
				all.Add((k, b));
			}
			lost = all.Count == 0;
			return true;
		});
		return new AskKept(all, lost || !open, secret);
	}

	public uint Put(string? words, string[]? files)
	{
		if (Still)
		{
			return 0;
		}
		List<(uint, byte[])> all = new List<(uint, byte[])>();
		if (files != null)
		{
			byte[] list = Encoding.Unicode.GetBytes(string.Join('\0', files) + "\0\0"), drop = new byte[20 + list.Length];   // DROPFILES: where the list starts, and that it is Unicode
			(drop[0], drop[16]) = (20, 1);
			list.CopyTo(drop, 20);
			all.Add((Effect, BitConverter.GetBytes(5)));
			all.Add((Files, drop));
		}
		else
		{
			all.Add((Words, Encoding.Unicode.GetBytes((words ?? "") + "\0")));
		}
		return Opened(() => Written(all)) ? Now() : 0;
	}

	public bool GiveBack(AskKept kept, uint still) => !Still && !kept.Empty && Opened(() => Now() == still && Written(kept.All));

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
	private static bool Opened(Func<bool> act)
	{
		using FileShell.ClipboardWindow window = new FileShell.ClipboardWindow();
		Stopwatch watch = Stopwatch.StartNew();
		while (!OpenClipboard(window.Handle))
		{
			if (watch.ElapsedMilliseconds > PatienceMs)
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
