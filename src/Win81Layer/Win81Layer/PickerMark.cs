#nullable enable

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;

namespace Win81Layer;

// A file dialog of another program that is not seen because our window stands in its place (Picker) carries a mark: a property on the
// window itself, with the process that put it there. Whoever finds a mark of a process that is gone makes the dialog seen again: the
// supervisor as its first act and whenever the shell has ended, the next shell, and the command that puts everything back. Without that
// a program would wait for a dialog nobody can see.
// This class stands apart from Picker on purpose: the supervisor calls it before anything of WPF is loaded.
internal static unsafe class PickerMark
{
	internal const string Name = "AlchemyLauncher.Picker";

	private const int Style2 = -20, Layered = 0x00080000;

	private static long _me;

	// This process: its number, and when it began (a number is given again one day).
	private static long Me
	{
		get
		{
			if (_me == 0L)
			{
				_me = Stamp(GetCurrentProcessId());
			}
			return _me;
		}
	}

	private static long Stamp(uint pid)
	{
		nint p = OpenProcess(0x1000u, 0, pid);   // (only to ask when it began)
		if (p == 0)
		{
			return 0L;
		}
		long began = 0L, a = 0L, b = 0L, c = 0L;
		int ok = GetProcessTimes(p, &began, &a, &b, &c);
		int lives = 0;
		GetExitCodeProcess(p, &lives);
		CloseHandle(p);
		return ok != 0 && lives == 259 ? pid | (began >> 16 & 0x7FFFFFFFL) << 32 : 0L;
	}

	internal static bool Has(nint h) => GetPropW(h, Name) != 0;

	// In the place of the mark while a dialog is being given back: no process has this number. Who finds it finishes the work.
	private const nint Back = 1;

	private static readonly HashSet<nint> Hiding = new HashSet<nint>();

	// Marked first, hidden then: should this process end in between, the mark alone does no harm. May wait for the other program
	// (Windows tells it that its style changes), so never from the UI thread. False: it is seen.
	internal static bool Hide(nint h)
	{
		lock (Hiding)
		{
			if (Me == 0L || (GetWindowLongW(h, Style2) & Layered) != 0 || !SetPropW(h, Name, (nint)Me))
			{
				return false;
			}
			Hiding.Add(h);
		}
		try
		{
			SetWindowLongW(h, Style2, GetWindowLongW(h, Style2) | Layered);
			if (SetLayeredWindowAttributes(h, 0, 0, 2u) && GetPropW(h, Name) == (nint)Me)
			{
				return true;
			}
		}
		finally
		{
			lock (Hiding)
			{
				Hiding.Remove(h);
			}
		}
		// The other program kept this waiting, and meanwhile somebody gave the dialog back: it may not go away after all.
		SetPropW(h, Name, Back);
		Show(h);
		return false;
	}

	// Seen again, as it was. In this order: the first half asks the other program nothing, so it helps also when that one hangs.
	internal static void Show(nint h)
	{
		if (Seen(h))
		{
			Tidy(h);
		}
	}

	// The half that counts: seen from now on, at once. True: the rest (Tidy) is still to be done.
	internal static bool Seen(nint h)
	{
		if (GetPropW(h, Name) == 0)
		{
			return false;
		}
		SetPropW(h, Name, Back);   // (before it is looked at: who is hiding it at this moment looks at this afterwards)
		if ((GetWindowLongW(h, Style2) & Layered) != 0)
		{
			SetLayeredWindowAttributes(h, 0, 255, 2u);
		}
		return true;
	}

	// The style it had, and no mark. Waits for the other program.
	internal static void Tidy(nint h)
	{
		if ((GetWindowLongW(h, Style2) & Layered) != 0)
		{
			SetWindowLongW(h, Style2, GetWindowLongW(h, Style2) & ~Layered);
			RedrawWindow(h, 0, 0, 0x0485u);   // RDW_INVALIDATE | RDW_ERASE | RDW_ALLCHILDREN | RDW_FRAME
		}
		lock (Hiding)
		{
			if (!Hiding.Contains(h))   // (the mark stays until whoever hides it has looked: should this process end now, the next one finds it)
			{
				RemovePropW(h, Name);
			}
		}
	}

	private static List<nint> _found = new List<nint>();

	private static bool _all;

	// Every dialog with the mark of a process that is gone, or (all) every one with a mark. Any process. First all of them are seen, and
	// only then each gets its style back: a program that hangs holds up neither the dialogs of others nor, for long, the one who asks.
	internal static int PutBack(bool all = false)
	{
		List<nint> found;
		lock (Name)
		{
			(_found, _all) = (new List<nint>(), all);
			EnumWindows(&Each, 0);
			found = _found;
		}
		found.RemoveAll(h => !Seen(h));
		if (found.Count > 0)
		{
			Thread rest = new Thread(() => found.ForEach(Tidy)) { IsBackground = true };
			rest.Start();
			rest.Join(1500);
		}
		return found.Count;
	}

	// The same where nobody may wait at all.
	internal static void PutBackSoon()
	{
		try
		{
			new Thread(() => PutBack()) { IsBackground = true }.Start();
		}
		catch (Exception)
		{
			// (the next one who looks finds it)
		}
	}

	[UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
	private static int Each(nint h, nint _)
	{
		long by = GetPropW(h, Name);
		if (by != 0L && (_all || Stamp((uint)by) != by))
		{
			_found.Add(h);
		}
		return 1;
	}

	[DllImport("user32.dll")]
	private static extern int EnumWindows(delegate* unmanaged[Stdcall]<nint, nint, int> each, nint l);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern nint GetPropW(nint h, string name);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern bool SetPropW(nint h, string name, nint value);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern nint RemovePropW(nint h, string name);

	[DllImport("user32.dll")]
	private static extern int GetWindowLongW(nint h, int i);

	[DllImport("user32.dll")]
	private static extern int SetWindowLongW(nint h, int i, int value);

	[DllImport("user32.dll")]
	private static extern bool SetLayeredWindowAttributes(nint h, uint key, byte alpha, uint flags);

	[DllImport("user32.dll")]
	private static extern bool RedrawWindow(nint h, nint part, nint region, uint flags);

	[DllImport("kernel32.dll")]
	private static extern uint GetCurrentProcessId();

	[DllImport("kernel32.dll")]
	private static extern nint OpenProcess(uint rights, int inherit, uint pid);

	[DllImport("kernel32.dll")]
	private static extern int GetProcessTimes(nint process, long* began, long* ended, long* kernel, long* user);

	[DllImport("kernel32.dll")]
	private static extern int GetExitCodeProcess(nint process, int* code);

	[DllImport("kernel32.dll")]
	private static extern bool CloseHandle(nint h);
}
