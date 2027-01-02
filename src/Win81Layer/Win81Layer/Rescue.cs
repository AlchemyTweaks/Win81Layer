#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using Timer = System.Threading.Timer;

namespace Win81Layer;

// The way out when the screen shows nothing useful: --rescue [black]. A process of its own, so it comes also when the launcher
// hangs or is gone; plain windows of Windows drawn by the processor, so a sick graphics driver does not matter; on every screen,
// since one of them may still work; and it says every choice aloud, so that it can be used without seeing anything.
// Ctrl+Alt+Shift+R opens it: the launcher's own key, and with the launcher gone the key of its shortcut in the Start menu.
internal static class Rescue
{
	internal const string Switch = "--rescue";

	internal const string Keys = "Ctrl+Alt+Shift+R";

	private const string OneName = "Local\\Win81Layer.Rescue", AskRestart = "Local\\Win81Layer.Rescue.Restart", AskNative = "Local\\Win81Layer.Rescue.Native";

	// How long a black screen gets before the one harmless step is tried by itself.
	internal const int AloneSeconds = 25;

	internal sealed record Choice(char Key, string Name, string About, string Said, bool Sure = false);

	internal static readonly Choice[] Choices =
	{
		new('1', "Restart the picture", "Starts the graphics driver again. Nothing is closed.", "Restarting the graphics driver. The screen goes dark for a moment."),
		new('2', "A safe resolution", "1024 x 768 at 60 Hz on every screen, until you press 2 again or restart.", "Changing the resolution."),
		new('3', "Restart the launcher", "The bars, Start and the desktop come back in a few seconds.", "Restarting the launcher."),
		new('4', "Windows' own desktop", "The launcher leaves until the next sign-in.", "Going back to the desktop of Windows."),
		new('5', "Task Manager", "To end a program that covers everything.", "Opening Task Manager."),
		new('6', "Restart the PC", "Your open programs are closed.", "Restarting the PC.", Sure: true),
		new('7', "Windows recovery", "Restarts into the blue menu: repair, go back, safe mode.", "Restarting into Windows recovery. Wait about one minute.", Sure: true)
	};

	// ----- the side of the launcher

	internal static void Open(string why = "")
	{
		if (SettingsStore.ReadOnlyDiagnostics || Environment.ProcessPath is not string exe)
		{
			return;
		}
		ThreadPool.QueueUserWorkItem(delegate
		{
			try
			{
				using Process? p = Process.Start(new ProcessStartInfo(exe, (Switch + " " + why).Trim()) { UseShellExecute = false, WorkingDirectory = AppContext.BaseDirectory });
				if (p != null)
				{
					AllowSetForegroundWindow(p.Id);
				}
				Logger.Log("Rescue: opened" + (why.Length > 0 ? " (" + why + ")" : ""));
			}
			catch (Exception ex)
			{
				Logger.Log("Rescue: " + ex.Message);
			}
		});
	}

	// The launcher hears what the rescue asks for; no thread of its own waits.
	internal static void Listen(Action restart, Action native)
	{
		foreach ((string name, Action act) in new[] { (AskRestart, restart), (AskNative, native) })
		{
			try
			{
				EventWaitHandle asked = new EventWaitHandle(false, EventResetMode.AutoReset, name);
				Asked_.Add(asked);
				ThreadPool.RegisterWaitForSingleObject(asked, delegate { act(); }, null, Timeout.Infinite, executeOnlyOnce: false);
			}
			catch (Exception ex)
			{
				Logger.Log("Rescue, listening: " + ex.Message);
			}
		}
	}

	// Some time after the start, when nobody waits for anything.
	internal static void KeepShortcutLater()
	{
		Timer? once = null;
		once = new Timer(delegate
		{
			once?.Dispose();
			Thread t = new Thread(() => KeepShortcut(SettingsStore.FastSnapshot.RescueKey)) { IsBackground = true };
			t.SetApartmentState(ApartmentState.STA);
			t.Start();
		}, null, 45000, Timeout.Infinite);
	}

	private static readonly List<EventWaitHandle> Asked_ = new List<EventWaitHandle>();

	internal static string ShortcutPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Alchemy Rescue.lnk");

	// Windows itself opens a shortcut of the Start menu with its key, so the key works also without the launcher.
	internal static void KeepShortcut(bool on)
	{
		if (SettingsStore.ReadOnlyDiagnostics || Environment.ProcessPath is not string exe)
		{
			return;
		}
		try
		{
			if (!on)
			{
				File.Delete(ShortcutPath);
			}
			else if (!File.Exists(ShortcutPath) || !string.Equals(ShellLinkFile.Target(ShortcutPath), exe, StringComparison.OrdinalIgnoreCase))
			{
				ShellLinkFile.Create(ShortcutPath, exe, Switch, "A way out when the screen shows nothing useful", (short)(0x0700 | 'R'));
				Logger.Log("Rescue: shortcut with " + Keys + " in the Start menu");
			}
		}
		catch (Exception ex)
		{
			Logger.Log("Rescue, shortcut: " + ex.Message);
		}
	}

	// ----- the process of its own

	private sealed class State
	{
		internal int At;

		internal char Sure;         // the choice that waits for its second press

		internal bool Voice = true;

		internal bool Safe;         // the safe resolution is on

		internal string Line = "";  // what happens now

		internal bool Black;        // opened by itself

		internal int Left;          // seconds until the picture is restarted by itself
	}

	private static State _s = new State();

	private static readonly List<nint> Windows_ = new List<nint>();

	private static Speaker? _speaker;

	private static WndProc? _proc;

	private static bool _over;

	internal static int Run(string[] args)
	{
		using Mutex one = new Mutex(true, OneName, out bool first);
		if (!first)
		{
			nint there = FindWindowW("Win81Layer.Rescue", null);
			if (there != 0)
			{
				SetForegroundWindow(there);
			}
			return 0;
		}
		Thread t = new Thread(() => Stand(args)) { IsBackground = false };
		t.SetApartmentState(ApartmentState.STA);
		t.Start();
		t.Join();
		return 0;
	}

	private static void Stand(string[] args)
	{
		_s = new State { Black = args.Contains("black"), Voice = VoiceWanted() };
		_s.Left = _s.Black ? AloneSeconds : 0;
		_proc = Hear;
		WNDCLASSW c = new WNDCLASSW { lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_proc), hInstance = GetModuleHandleW(null), hCursor = LoadCursorW(0, 32512), lpszClassName = "Win81Layer.Rescue" };
		RegisterClassW(ref c);
		Cover();
		Forward();
		if (_s.Voice)
		{
			_speaker = new Speaker();
			_speaker.Say(Greeting());
		}
		while (!_over && GetMessageW(out MSG m, 0, 0, 0) > 0)
		{
			TranslateMessage(ref m);
			DispatchMessageW(ref m);
		}
		_speaker?.Dispose();
	}

	private static bool VoiceWanted()
	{
		try
		{
			return SettingsStore.Load().RescueVoice;
		}
		catch
		{
			return true;   // (a broken settings file is no reason to be silent)
		}
	}

	internal static string Greeting() => "Alchemy rescue. " + string.Join(" ", Choices.Select(c => "Press " + c.Key + ": " + c.Name + ".")) + " Escape: back to where you were. H: say this again. M: no voice.";

	// One window on every screen.
	private static void Cover()
	{
		foreach (nint w in Windows_.ToArray())
		{
			DestroyWindow(w);
		}
		Windows_.Clear();
		List<RECT> all = new List<RECT>();
		EnumDisplayMonitors(0, 0, (nint _, nint _, ref RECT r, nint _) => { all.Add(r); return true; }, 0);
		foreach (RECT r in all.Count > 0 ? all : new List<RECT> { new RECT { right = 1024, bottom = 768 } })
		{
			nint w = CreateWindowExW(0x00000008 | 0x00000080, "Win81Layer.Rescue", "Alchemy rescue", 0x80000000, r.left, r.top, r.right - r.left, r.bottom - r.top, 0, 0, GetModuleHandleW(null), 0);
			if (w != 0)
			{
				Windows_.Add(w);
				ShowWindow(w, 5);
				SetWindowPos(w, -1, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0040);
			}
		}
		if (Windows_.Count > 0)
		{
			SetTimer(Windows_[0], 1, 1000, 0);
		}
	}

	// The keys must come here, whatever is in front.
	private static void Forward()
	{
		if (Windows_.Count == 0)
		{
			return;
		}
		nint w = Windows_[0];
		SetForegroundWindow(w);
		if (GetForegroundWindow() != w)
		{
			keybd_event(0x12, 0, 0, 0);   // (Windows lets a program that was just given a key come to the front)
			keybd_event(0x12, 0, 2, 0);
			SetForegroundWindow(w);
			BringWindowToTop(w);
		}
		SetFocus(w);
	}

	private static nint Hear(nint w, uint msg, nint a, nint b)
	{
		switch (msg)
		{
		case 0x000F:   // paint
		{
			nint dc = BeginPaint(w, out PAINTSTRUCT ps);
			GetClientRect(w, out RECT r);
			using (Bitmap page = Page(new Size(Math.Max(1, r.right), Math.Max(1, r.bottom)), _s.At, _s.Sure, _s.Line, _s.Black ? _s.Left : 0, _s.Voice, _s.Safe))
			using (Graphics g = Graphics.FromHdc(dc))
			{
				g.DrawImageUnscaled(page, 0, 0);
			}
			EndPaint(w, ref ps);
			return 0;
		}
		case 0x0014:
			return 1;
		case 0x0100 or 0x0104:
			if (((long)b & 0x40000000L) == 0L || a is 0x26 or 0x28)   // (a key that is held down counts once: it must not answer "once more" by itself)
			{
				Key((int)a);
			}
			return 0;
		case 0x0200:   // the pointer
		{
			GetClientRect(w, out RECT r);
			int at = At(new Size(r.right, r.bottom), (short)(b & 0xFFFF), (short)((b >> 16) & 0xFFFF));
			if (at >= 0 && at != _s.At)
			{
				_s.At = at;
				Again();
			}
			return 0;
		}
		case 0x0201:
		{
			GetClientRect(w, out RECT r);
			int at = At(new Size(r.right, r.bottom), (short)(b & 0xFFFF), (short)((b >> 16) & 0xFFFF));
			if (at >= 0)
			{
				Take(at);
			}
			return 0;
		}
		case 0x007E:   // other screens
			SetTimer(w, 2, 700, 0);
			return 0;
		case 0x0113 when a == 2:
			KillTimer(w, 2);
			Cover();
			Forward();
			return 0;
		case 0x0113 when a == 1:
			Second();
			return 0;
		case 0x0010:
			_over = true;
			PostQuitMessage(0);
			return 0;
		}
		return DefWindowProcW(w, msg, a, b);
	}

	private static void Second()
	{
		if (!_s.Black || _s.Left <= 0)
		{
			return;
		}
		if (--_s.Left == 0)
		{
			_s.Black = false;
			Logger.Log("Rescue: nobody answered, the picture is restarted");
			Take(0);
		}
		else
		{
			Again();
		}
	}

	private static void Key(int key)
	{
		_s.Black = false;   // somebody is there
		int digit = key is >= 0x31 and <= 0x39 ? key - 0x31 : key is >= 0x61 and <= 0x69 ? key - 0x61 : -1;
		if (digit >= 0 && digit < Choices.Length)
		{
			Take(digit);
			return;
		}
		switch (key)
		{
		case 0x1B:
			if (_s.Sure != 0)
			{
				_s.Sure = (char)0;
				_s.Line = "";
				_speaker?.Say("Not done.");
				Again();
				return;
			}
			_over = true;
			PostQuitMessage(0);
			return;
		case 0x26 or 0x28:
			_s.At = (_s.At + (key == 0x28 ? 1 : Choices.Length - 1)) % Choices.Length;
			_s.Sure = (char)0;
			_speaker?.Say(Choices[_s.At].Name + ". " + Choices[_s.At].About);
			break;
		case 0x0D or 0x20:
			Take(_s.At);
			return;
		case 'H':
			_speaker ??= new Speaker();
			_speaker.Say(Greeting());
			break;
		case 'M':
			_s.Voice = !_s.Voice;
			if (_s.Voice)
			{
				_speaker ??= new Speaker();
				_speaker.Say("Voice on.");
			}
			else
			{
				_speaker?.Dispose();
				_speaker = null;
			}
			break;
		default:
			return;
		}
		Again();
	}

	private static void Take(int at)
	{
		_s.Black = false;
		_s.At = at;
		Choice c = Choices[at];
		if (c.Sure && _s.Sure != c.Key)
		{
			_s.Sure = c.Key;
			_s.Line = "Press " + c.Key + " once more: " + c.Name + ". What is not saved is lost. Esc: no.";
			_speaker?.Say("Press " + c.Key + " once more for: " + c.Name + ". What is not saved is lost. Escape for no.");
			Again();
			return;
		}
		_s.Sure = (char)0;
		_s.Line = c.Said;
		_speaker?.Say(c.Said);
		Again();
		foreach (nint w in Windows_)
		{
			UpdateWindow(w);
		}
		Logger.Log("Rescue: " + c.Name);
		try
		{
			Do(c.Key);
		}
		catch (Exception ex)
		{
			_s.Line = ex.Message;
			_speaker?.Say("That did not work.");
			Logger.Log("Rescue, " + c.Name + ": " + ex.Message);
			Again();
		}
	}

	private static void Do(char key)
	{
		switch (key)
		{
		case '1':
			RestartPicture();
			_s.Line = "The graphics driver was started again. Esc when the picture is back.";
			break;
		case '2':
			int screens = SafeResolution(!_s.Safe);
			_s.Safe = !_s.Safe && screens > 0;
			_s.Line = _s.Safe ? "Safe resolution on " + screens + (screens == 1 ? " screen" : " screens") + ". Press 2 again for your own." : screens < 0 ? "Your own resolution is back." : "This screen offers no other resolution. Nothing was changed.";
			_speaker?.Say(_s.Line);
			break;
		case '3':
			RestartLauncher();
			Leave();
			return;
		case '4':
			NativeDesktop();
			Leave();
			return;
		case '5':
			Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "taskmgr.exe")) { UseShellExecute = true })?.Dispose();
			Leave();
			return;
		case '6':
			Shutdown("/r /t 0");
			break;
		case '7':
			Shutdown("/r /o /t 0");
			break;
		}
		Again();
	}

	private static void Leave()
	{
		_speaker?.Wait(3500);
		_over = true;
		PostQuitMessage(0);
	}

	private static void Shutdown(string how)
	{
		using Process p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "shutdown.exe"), how) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true })!;
		string said = p.StandardError.ReadToEnd().Trim();
		p.WaitForExit(5000);
		if (p.HasExited && p.ExitCode != 0)
		{
			throw new InvalidOperationException(said.Length > 0 ? said : "Windows refused (" + p.ExitCode + ")");
		}
	}

	// Windows' own key for it: Win+Ctrl+Shift+B.
	internal static void RestartPicture()
	{
		byte[] keys = { 0x5B, 0x11, 0x10, 0x42 };
		foreach (byte k in keys)
		{
			keybd_event(k, 0, 0, 0);
		}
		foreach (byte k in keys.Reverse())
		{
			keybd_event(k, 0, 2, 0);
		}
	}

	// Only for now: nothing is written, a restart or the same key again brings the user's own resolution.
	private static int SafeResolution(bool on)
	{
		int done = 0;
		DISPLAY_DEVICEW d = new DISPLAY_DEVICEW { cb = Marshal.SizeOf<DISPLAY_DEVICEW>() };
		if (!on)
		{
			ChangeDisplaySettingsExW(null, 0, 0, 0, 0);
			return -1;
		}
		for (uint i = 0; EnumDisplayDevicesW(null, i, ref d, 0); i++)
		{
			if ((d.StateFlags & 1) != 0)
			{
				foreach ((uint wide, uint high, uint hz) in new[] { (1024u, 768u, 60u), (1280u, 720u, 60u), (800u, 600u, 60u), (1024u, 768u, 0u) })
				{
					DEVMODEW m = new DEVMODEW { dmSize = (ushort)Marshal.SizeOf<DEVMODEW>(), dmPelsWidth = wide, dmPelsHeight = high, dmDisplayFrequency = hz, dmBitsPerPel = 32, dmFields = 0x80000 | 0x100000 | (hz > 0 ? 0x400000u : 0u) | 0x40000 };
					if (ChangeDisplaySettingsExW(d.DeviceName, ref m, 0, 0, 0) == 0)
					{
						done++;
						break;
					}
				}
			}
		}
		return done;
	}

	// First asked, then ended: the supervisor or the small guard starts it again by itself.
	private static void RestartLauncher()
	{
		int pid = Heartbeat.ReadSectionPid();
		if (pid != 0 && Ask(AskRestart) && Gone(pid, 6000))
		{
			return;
		}
		pid = Heartbeat.ReadSectionPid();
		if (pid != 0)
		{
			End(pid);
			for (int i = 0; i < 40; i++)
			{
				Thread.Sleep(250);
				int now = Heartbeat.ReadSectionPid();
				if (now != 0 && now != pid)
				{
					return;
				}
			}
		}
		if (Heartbeat.ReadSectionPid() == 0)
		{
			if (Ask(App.SupervisorAgain))
			{
				return;   // a supervisor is there and stands aside (it gave up, or the launcher was closed on purpose): it begins again
			}
			Process.Start(new ProcessStartInfo(ProgramFile.Here, "--supervisor") { UseShellExecute = false, WorkingDirectory = AppContext.BaseDirectory })?.Dispose();
		}
	}

	private static void NativeDesktop()
	{
		int pid = Heartbeat.ReadSectionPid();
		if (pid != 0 && Ask(AskNative) && Gone(pid, 8000))
		{
			return;
		}
		// it does not answer: the note that it is closed on purpose, so that nobody starts it again, and what it took from Windows back
		NoticesSwitch.Back();
		File.WriteAllText(App.CleanExitNote, DateTime.Now.ToString("o"));
		if (pid != 0)
		{
			End(pid);
			NoticesSwitch.BackAfter();   // (one that only half stood still can have taken a program again meanwhile)
		}
		NativeShell.ResumeAll();
		AppBar.ShowNativeTaskbar();
		SnapNative.Follow(false);
		try
		{
			DesktopFrame.PutBack();
		}
		catch (Exception ex)
		{
			Logger.Log("frame on the desktop: " + ex.Message);
		}
		if (FindWindowW("Progman", null) == 0)
		{
			Process.Start(new ProcessStartInfo("explorer.exe") { UseShellExecute = true })?.Dispose();
		}
	}

	private static bool Ask(string name)
	{
		EventWaitHandle? asked;
		try
		{
			if (!EventWaitHandle.TryOpenExisting(name, out asked))
			{
				return false;
			}
		}
		catch (UnauthorizedAccessException)
		{
			return false;   // (it belongs to a process with more rights)
		}
		using (asked)
		{
			asked.Set();
		}
		return true;
	}

	private static bool Gone(int pid, int ms)
	{
		try
		{
			using Process p = Process.GetProcessById(pid);
			return p.WaitForExit(ms);
		}
		catch (ArgumentException)
		{
			return true;
		}
	}

	// Only the launcher itself, by the number in its own heartbeat and only if it is the same program.
	private static void End(int pid)
	{
		using Process p = Process.GetProcessById(pid);
		if (ProgramFile.Is(p.MainModule?.ModuleName) && pid != Environment.ProcessId)
		{
			p.Kill();
			p.WaitForExit(3000);
		}
	}

	private static void Again()
	{
		foreach (nint w in Windows_)
		{
			InvalidateRect(w, 0, false);
		}
	}

	// ----- the page

	private static (float K, float X, float Y, float Wide, float Row) Plan(Size size)
	{
		float k = Math.Min(size.Width / 1280f, size.Height / 800f), wide = Math.Min(size.Width - 48f * k, 860f * k), row = 66f * k;
		return (k, (size.Width - wide) / 2f, Math.Max(150f * k, (size.Height - Choices.Length * row) / 2f + 30f * k), wide, row);
	}

	internal static int At(Size size, int x, int y)
	{
		(float _, float x0, float y0, float wide, float row) = Plan(size);
		int at = (int)Math.Floor((y - y0) / row);
		return x >= x0 && x < x0 + wide && at >= 0 && at < Choices.Length ? at : -1;
	}

	internal static Bitmap Page(Size size, int at, char sure, string line, int left, bool voice, bool safe)
	{
		Bitmap b = new Bitmap(size.Width, size.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
		using Graphics g = Graphics.FromImage(b);
		g.SmoothingMode = SmoothingMode.AntiAlias;
		g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
		g.Clear(Color.FromArgb(0x16, 0x13, 0x11));
		(float k, float x, float y, float wide, float row) = Plan(size);
		using Font big = new Font("Segoe UI Semibold", 34f * k, GraphicsUnit.Pixel), name = new Font("Segoe UI Semibold", 20f * k, GraphicsUnit.Pixel), small = new Font("Segoe UI", 15f * k, GraphicsUnit.Pixel);
		using SolidBrush ink = new SolidBrush(Color.FromArgb(0xF6, 0xF0, 0xEA)), quiet = new SolidBrush(Color.FromArgb(0xB9, 0xAF, 0xA6)), on = new SolidBrush(Color.FromArgb(0x33, 0x2A, 0x24)), accent = new SolidBrush(Color.FromArgb(0xE2, 0xA2, 0x66)), dark = new SolidBrush(Color.FromArgb(0x1B, 0x15, 0x11));
		using StringFormat mid = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
		g.DrawString("What do you need?", big, ink, x, y - 112f * k);
		string under = left > 0 ? "The screen looked black. The picture restarts by itself in " + left + " s, unless you press a key." : "Press a number, or click. Esc takes you back.";
		g.DrawString(under, small, left > 0 ? accent : quiet, x + 3f * k, y - 58f * k);
		for (int i = 0; i < Choices.Length; i++)
		{
			Choice c = Choices[i];
			float top = y + i * row;
			if (i == at)
			{
				using GraphicsPath p = Round(x, top + 2f * k, wide, row - 4f * k, 12f * k);
				g.FillPath(on, p);
			}
			using (GraphicsPath p = Round(x + 14f * k, top + (row - 36f * k) / 2f, 36f * k, 36f * k, 9f * k))
			{
				g.FillPath(sure == c.Key || i == at ? accent : on, p);
			}
			g.DrawString(c.Key.ToString(), name, sure == c.Key || i == at ? dark : ink, new RectangleF(x + 14f * k, top + (row - 36f * k) / 2f + k, 36f * k, 36f * k), mid);
			g.DrawString(c.Key == '2' && safe ? "My own resolution again" : c.Name, name, ink, x + 64f * k, top + 8f * k);
			g.DrawString(c.Key == '2' && safe ? "As it was before, on every screen." : c.About, small, quiet, x + 65f * k, top + 35f * k);
		}
		float foot = y + Choices.Length * row + 16f * k;
		if (line.Length > 0)
		{
			g.DrawString(line, name, accent, new RectangleF(x + 3f * k, foot, wide, 60f * k));
		}
		g.DrawString("H  say it again      M  " + (voice ? "no voice" : "voice") + "      " + Keys + "  opens this page any time", small, quiet, x + 3f * k, Math.Min(size.Height - 34f * k, foot + 62f * k));
		return b;
	}

	private static GraphicsPath Round(float x, float y, float w, float h, float r)
	{
		GraphicsPath p = new GraphicsPath();
		p.AddArc(x, y, 2f * r, 2f * r, 180f, 90f);
		p.AddArc(x + w - 2f * r, y, 2f * r, 2f * r, 270f, 90f);
		p.AddArc(x + w - 2f * r, y + h - 2f * r, 2f * r, 2f * r, 0f, 90f);
		p.AddArc(x, y + h - 2f * r, 2f * r, 2f * r, 90f, 90f);
		p.CloseFigure();
		return p;
	}

	// The voice of Windows (SAPI), without a library.
	private sealed class Speaker : IDisposable
	{
		private object? _voice;

		internal Speaker()
		{
			try
			{
				Type? t = Type.GetTypeFromProgID("SAPI.SpVoice");
				_voice = t == null ? null : Activator.CreateInstance(t);
			}
			catch (Exception ex)
			{
				Logger.Log("Rescue, voice: " + ex.Message);
			}
		}

		internal void Say(string text) => Call("Speak", text, 1 | 2);   // (at once, and what was being said stops)

		internal void Wait(int ms) => Call("WaitUntilDone", ms);

		private void Call(string what, params object[] with)
		{
			try
			{
				_voice?.GetType().InvokeMember(what, BindingFlags.InvokeMethod, null, _voice, with);
			}
			catch (Exception ex)
			{
				Logger.Log("Rescue, voice: " + (ex.InnerException ?? ex).Message);
				_voice = null;
			}
		}

		public void Dispose()
		{
			if (_voice != null)
			{
				Call("Speak", "", 1 | 2);
				if (_voice != null)
				{
					Marshal.FinalReleaseComObject(_voice);
				}
				_voice = null;
			}
		}
	}

	// ----- Windows

	private delegate nint WndProc(nint w, uint msg, nint a, nint b);

	private delegate bool MonitorProc(nint monitor, nint dc, ref RECT r, nint data);

	[StructLayout(LayoutKind.Sequential)]
	private struct RECT { public int left, top, right, bottom; }

	[StructLayout(LayoutKind.Sequential)]
	private struct MSG { public nint hwnd; public uint message; public nint wParam, lParam; public uint time; public int x, y; public uint extra; }

	[StructLayout(LayoutKind.Sequential)]
	private unsafe struct PAINTSTRUCT { public nint hdc; public int fErase; public RECT rc; public int fRestore, fIncUpdate; public fixed byte reserved[32]; }

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct WNDCLASSW { public uint style; public nint lpfnWndProc; public int cbClsExtra, cbWndExtra; public nint hInstance, hIcon, hCursor, hbrBackground; public string? lpszMenuName; public string lpszClassName; }

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct DISPLAY_DEVICEW
	{
		public int cb;
		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
		public uint StateFlags;
		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
	}

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct DEVMODEW
	{
		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
		public ushort dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
		public uint dmFields;
		public int dmPositionX, dmPositionY;
		public uint dmDisplayOrientation, dmDisplayFixedOutput;
		public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
		public ushort dmLogPixels;
		public uint dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency, dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
	}

	[DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern ushort RegisterClassW(ref WNDCLASSW c);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint CreateWindowExW(uint ex, string cls, string title, uint style, int x, int y, int w, int h, nint parent, nint menu, nint inst, nint param);

	[DllImport("user32.dll")] private static extern bool DestroyWindow(nint w);

	[DllImport("user32.dll")] private static extern bool ShowWindow(nint w, int how);

	[DllImport("user32.dll")] private static extern bool UpdateWindow(nint w);

	[DllImport("user32.dll")] private static extern bool SetWindowPos(nint w, nint after, int x, int y, int cx, int cy, uint flags);

	[DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint w);

	[DllImport("user32.dll")] private static extern bool BringWindowToTop(nint w);

	[DllImport("user32.dll")] private static extern nint SetFocus(nint w);

	[DllImport("user32.dll")] private static extern nint GetForegroundWindow();

	[DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int pid);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindowW(string? cls, string? title);

	[DllImport("user32.dll")] private static extern int GetMessageW(out MSG m, nint w, uint from, uint to);

	[DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG m);

	[DllImport("user32.dll")] private static extern nint DispatchMessageW(ref MSG m);

	[DllImport("user32.dll")] private static extern void PostQuitMessage(int code);

	[DllImport("user32.dll")] private static extern nint DefWindowProcW(nint w, uint msg, nint a, nint b);

	[DllImport("user32.dll")] private static extern nint BeginPaint(nint w, out PAINTSTRUCT ps);

	[DllImport("user32.dll")] private static extern bool EndPaint(nint w, ref PAINTSTRUCT ps);

	[DllImport("user32.dll")] private static extern bool InvalidateRect(nint w, nint r, bool erase);

	[DllImport("user32.dll")] private static extern bool GetClientRect(nint w, out RECT r);

	[DllImport("user32.dll")] private static extern nint SetTimer(nint w, nint id, uint ms, nint proc);

	[DllImport("user32.dll")] private static extern bool KillTimer(nint w, nint id);

	[DllImport("user32.dll")] private static extern nint LoadCursorW(nint inst, nint name);

	[DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(nint dc, nint clip, MonitorProc proc, nint data);

	[DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, nint extra);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool EnumDisplayDevicesW(string? device, uint i, ref DISPLAY_DEVICEW d, uint flags);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int ChangeDisplaySettingsExW(string? device, ref DEVMODEW m, nint w, uint flags, nint param);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int ChangeDisplaySettingsExW(string? device, nint m, nint w, uint flags, nint param);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandleW(string? name);
}
