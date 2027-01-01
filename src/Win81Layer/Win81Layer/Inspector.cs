#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Win81Layer;

// A look inside other programs: what they have loaded, what they hold open, their environment, their threads. It is done by
// a short-lived helper (this program with --inspect, without any window): a question about a pipe somebody waits on can hang
// for good, and what was borrowed from the other program has to be given back whatever happens. Both end with the helper.
internal static class Inspector
{
	internal const string Switch = "--inspect";

	// ---- asking

	// The lines the helper wrote, each split at its tabs. Empty when it could not look, or took too long.
	internal static Task<List<string[]>> Ask(int limitMs, params string[] what) => Ask(limitMs, CancellationToken.None, what);

	// stop: nobody waits for the answer any more. The helper ends then.
	internal static async Task<List<string[]>> Ask(int limitMs, CancellationToken stop, params string[] what)
	{
		List<string[]> lines = new List<string[]>();
		await AskEach(limitMs, lines.Add, stop, what).ConfigureAwait(false);
		return lines;
	}

	// The same, line by line as they come, on a thread of the pool. False: it did not get to the end.
	internal static async Task<bool> AskEach(int limitMs, Action<string[]> each, CancellationToken stop, params string[] what)
	{
		if (stop.IsCancellationRequested)
		{
			return false;
		}
		string? exe = Environment.ProcessPath;
		if (exe == null || !ProgramFile.Is(exe))
		{
			return false;
		}
		ProcessStartInfo info = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8, WorkingDirectory = AppContext.BaseDirectory };
		info.ArgumentList.Add(Switch);
		foreach (string w in what)
		{
			info.ArgumentList.Add(w);
		}
		try
		{
			using Process p = Process.Start(info)!;
			using CancellationTokenSource late = CancellationTokenSource.CreateLinkedTokenSource(stop);
			late.CancelAfter(limitMs);
			try
			{
				while (await p.StandardOutput.ReadLineAsync(late.Token).ConfigureAwait(false) is string line)
				{
					each(line.Split('\t'));
				}
				return true;
			}
			catch (OperationCanceledException)
			{
				p.Kill();   // (this one process, by its handle)
				if (!stop.IsCancellationRequested)
				{
					Logger.Log("Inspect: " + what[0] + " took too long");
				}
			}
		}
		catch (Exception ex)
		{
			Logger.Log("Inspect: " + ex.Message);
		}
		return false;
	}

	// ---- the helper. It never starts the shell: every way through it ends here.

	private static StreamWriter _out = StreamWriter.Null;

	internal static int Run(string[] args)
	{
		int at = Array.IndexOf(args, Switch);
		string what = at + 1 < args.Length ? args[at + 1] : "", first = at + 2 < args.Length ? args[at + 2] : "";
		uint.TryParse(first, out uint pid);
		try { Process.EnterDebugMode(); } catch { }   // (services of Windows; without administrator rights it goes on without)
		using StreamWriter o = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false), 65536);
		_out = o;
		try
		{
			switch (what)
			{
				case "modules": Modules(pid); return 0;
				case "handles": Handles(pid); return 0;
				case "environment": Surroundings(pid); return 0;
				case "threads": Threads(pid); return 0;
				case "find": Find(first); return 0;
				case "objects": Objects(); return 0;
				case "dump": return at + 4 < args.Length && uint.TryParse(args[at + 3], out uint kind) ? Dump(pid, kind, args[at + 4]) : 2;
				case "close": return at + 4 < args.Length && ulong.TryParse(args[at + 3], out ulong handle) ? Close(pid, handle, args[at + 4]) : 2;
				default: return 2;
			}
		}
		catch (Exception ex)
		{
			Say("!", ex.Message);
			return 1;
		}
		finally
		{
			o.Flush();
			_out = StreamWriter.Null;
		}
	}

	private static void Say(params string?[] cells)
	{
		for (int i = 0; i < cells.Length; i++)
		{
			if (i > 0)
			{
				_out.Write('\t');
			}
			foreach (char c in cells[i] ?? "")
			{
				_out.Write(c < ' ' ? ' ' : c);
			}
		}
		_out.Write('\n');
	}

	private static List<(string Path, ulong Base, uint Size)> ModulesOf(uint pid)
	{
		List<(string, ulong, uint)> list = new List<(string, ulong, uint)>();
		try
		{
			using Process p = Process.GetProcessById((int)pid);
			foreach (ProcessModule m in p.Modules)
			{
				list.Add((m.FileName ?? m.ModuleName ?? "", (ulong)m.BaseAddress, (uint)m.ModuleMemorySize));
			}
		}
		catch
		{
		}
		return list;
	}

	private static void Modules(uint pid)
	{
		foreach ((string path, ulong at, uint size) in ModulesOf(pid))
		{
			FileVersionInfo? v = null;
			try { v = FileVersionInfo.GetVersionInfo(path); } catch { }
			Say(Path.GetFileName(path), v?.FileDescription, v?.CompanyName, v?.FileVersion, size.ToString(), "0x" + at.ToString("X"), path);
		}
	}

	private static void Threads(uint pid)
	{
		List<(string Path, ulong Base, uint Size)> modules = ModulesOf(pid);
		using SystemProcessSnapshot snap = new SystemProcessSnapshot();
		List<SystemProcessSnapshot.ThreadInfo> threads = new List<SystemProcessSnapshot.ThreadInfo>();
		if (!snap.Refresh() || !snap.ThreadsOf(pid, threads))
		{
			return;
		}
		foreach (SystemProcessSnapshot.ThreadInfo t in threads)
		{
			nint h = OpenThread(0x0040u, false, t.Tid);
			if (h == 0)
			{
				h = OpenThread(0x0800u, false, t.Tid);
			}
			ulong start = 0uL;
			string name = "";
			if (h != 0)
			{
				NtQueryInformationThread(h, 9, ref start, 8, 0);
				if (GetThreadDescription(h, out nint text) >= 0 && text != 0)
				{
					name = Marshal.PtrToStringUni(text) ?? "";
					LocalFree(text);
				}
				CloseHandle(h);
			}
			(string Path, ulong Base, uint Size) home = modules.FirstOrDefault(m => start >= m.Base && start < m.Base + m.Size);
			Say(t.Tid.ToString(), name, start == 0uL ? "" : home.Path != null ? Path.GetFileName(home.Path) + "+0x" + (start - home.Base).ToString("X") : "0x" + start.ToString("X"));
		}
	}

	private static unsafe void Surroundings(uint pid)
	{
		nint h = Guard(pid) ? 0 : OpenProcess(0x0410u, false, pid);   // ask and read
		if (h == 0)
		{
			return;
		}
		try
		{
			byte* basic = stackalloc byte[48];
			if (NtQueryInformationProcess(h, 0, basic, 48, 0) != 0)
			{
				return;
			}
			ulong peb = *(ulong*)(basic + 8), parameters = 0uL, block = 0uL, size = 0uL;
			if (!Peek(h, peb + 0x20, &parameters, 8) || !Peek(h, parameters + 0x80, &block, 8) || !Peek(h, parameters + 0x3F0, &size, 8) || size == 0uL || size > 4194304uL)
			{
				return;
			}
			ushort length = 0;
			ulong dir = 0uL;
			if (Peek(h, parameters + 0x38, &length, 2) && Peek(h, parameters + 0x40, &dir, 8) && length is > 0 and < 65000)
			{
				char[] folder = new char[length / 2];
				fixed (char* f = folder)
				{
					if (Peek(h, dir, f, length))
					{
						Say("dir", new string(folder));
					}
				}
			}
			char[] all = new char[size / 2];
			fixed (char* a = all)
			{
				if (!Peek(h, block, a, (int)size))
				{
					return;
				}
			}
			foreach (string line in new string(all).Split('\0'))
			{
				if (line.Length == 0)
				{
					break;
				}
				int eq = line.IndexOf('=', 1);
				if (eq > 0 && line[0] != '=')
				{
					Say("env", line.Substring(0, eq), line.Substring(eq + 1));
				}
			}
		}
		finally
		{
			CloseHandle(h);
		}
	}

	private static unsafe bool Peek(nint process, ulong at, void* into, int bytes) => ReadProcessMemory(process, (nint)at, into, bytes, out nint got) && got == bytes;

	// ---- what is held open

	private static unsafe Dictionary<int, string> Types()
	{
		Dictionary<int, string> d = new Dictionary<int, string>();
		int size = 1 << 17;
		byte* b = (byte*)NativeMemory.Alloc((nuint)size);
		try
		{
			if (NtQueryObject(0, 3, b, size, out _) == 0)
			{
				int count = *(int*)b;
				byte* p = b + 8;
				for (int i = 0; i < count && p + 104 <= b + size; i++)
				{
					ushort length = *(ushort*)p, room = *(ushort*)(p + 2);
					byte* text = *(byte**)(p + 8);
					d[p[90]] = new string((char*)text, 0, length / 2);
					p = b + ((text - b + room + 7) & ~7L);
				}
			}
		}
		finally
		{
			NativeMemory.Free(b);
		}
		return d;
	}

	private static readonly KernelNames Words = new KernelNames();

	// The name of a borrowed handle. A file's is asked by another thread, because a pipe may never answer; that thread is
	// then left behind (it ends with this helper).
	private sealed class Namer
	{
		private readonly AutoResetEvent _ask = new AutoResetEvent(false), _told = new AutoResetEvent(false);

		private nint _handle;

		private string _name = "";

		private int _left;

		private Thread? _thread;

		internal string? Name(nint handle)
		{
			if (_left > 300)
			{
				return null;
			}
			if (_thread == null)
			{
				_thread = new Thread(Work, 131072) { IsBackground = true };
				_thread.Start();
			}
			_handle = handle;
			_ask.Set();
			return _told.WaitOne(25) ? _name : null;
		}

		private void Work()
		{
			while (true)
			{
				_ask.WaitOne();
				_name = NameOf(_handle);
				_told.Set();
			}
		}

		internal int Left { get => _left; set => _left = value; }
	}

	private static Namer _namer = new Namer();

	private static string? FileNameOf(nint handle)
	{
		string? name = _namer.Name(handle);
		if (name == null)
		{
			_namer = new Namer { Left = _namer.Left + 1 };
		}
		return name;
	}

	private static unsafe string NameOf(nint handle)
	{
		const int size = 4096;
		byte* b = stackalloc byte[size];
		if (NtQueryObject(handle, 1, b, size, out int need) == 0)
		{
			return Text(b);
		}
		if (need is > size and < 131072)
		{
			byte[] more = new byte[need];
			fixed (byte* m = more)
			{
				return NtQueryObject(handle, 1, m, need, out _) == 0 ? Text(m) : "";
			}
		}
		return "";
		static string Text(byte* p) => *(nint*)(p + 8) == 0 ? "" : new string(*(char**)(p + 8), 0, *(ushort*)p / 2);
	}

	// Null: it did not answer.
	private static string? Told(nint borrowed, string type)
	{
		switch (type)
		{
			case "File":
				return FileNameOf(borrowed) is string f ? Words.File(f) : null;
			case "Key":
				return Words.Key(NameOf(borrowed));
			case "Process":
				return Who(GetProcessId(borrowed));
			case "Thread":
				return Who(GetProcessIdOfThread(borrowed)) + ", thread " + GetThreadId(borrowed);
			case "EtwRegistration":
			case "EtwConsumer":
			case "WaitCompletionPacket":
			case "IRTimer":
			case "TpWorkerFactory":
			case "IoCompletion":
				return "";
			default:
				return NameOf(borrowed);
		}
	}

	// The antivirus refuses to be looked into, and writes down who tried.
	private static bool Guard(uint pid) => SlipstreamEase.Guard(Path.GetFileNameWithoutExtension(ProcessPaths.Ask(pid) ?? ""));

	private static readonly Dictionary<uint, string> Programs = new Dictionary<uint, string>();

	private static string Who(uint pid)
	{
		if (!Programs.TryGetValue(pid, out string? name))
		{
			Programs[pid] = name = Path.GetFileName(ProcessPaths.Ask(pid) ?? "");
		}
		return (name.Length > 0 ? name : "process") + " (" + pid + ")";
	}

	private static unsafe void Handles(uint pid)
	{
		nint h = Guard(pid) ? 0 : OpenProcess(0x0440u, false, pid);   // ask, and borrow handles
		if (h == 0)
		{
			Say("!", "Windows does not let this program be looked into.");
			return;
		}
		Dictionary<int, string> types = Types();
		int size = 1 << 18;
		byte* b = (byte*)NativeMemory.Alloc((nuint)size);
		try
		{
			int r;
			while ((r = NtQueryInformationProcess(h, 51, b, size, 0)) == unchecked((int)0xC0000004) && size < 1 << 27)
			{
				NativeMemory.Free(b);
				size *= 2;
				b = (byte*)NativeMemory.Alloc((nuint)size);
			}
			long count = r == 0 ? *(long*)b : 0L;
			for (long i = 0; i < count; i++)
			{
				byte* e = b + 16 + i * 40;
				nint value = *(nint*)e;
				uint access = *(uint*)(e + 24);
				string type = types.GetValueOrDefault(*(int*)(e + 28), "?");
				string? name = "";
				if (DuplicateHandle(h, value, GetCurrentProcess(), out nint mine, 0u, false, 2u))
				{
					name = Told(mine, type);
					if (name != null)
					{
						CloseHandle(mine);
					}
				}
				Say(type, "0x" + value.ToString("X"), name ?? "(busy)", "0x" + access.ToString("X"));
			}
		}
		finally
		{
			NativeMemory.Free(b);
			CloseHandle(h);
		}
	}

	// False: enough.
	private delegate bool Each(uint pid, ulong at, ulong handle, string type, string name);

	// The handles of these types in every program, with their names. The same open file is often in many programs: it is
	// asked once, which matters most for a pipe that does not answer.
	// False: there was no time for all of them.
	private static unsafe bool ForAll(HashSet<string> wanted, Each each)
	{
		Dictionary<int, string> types = Types();
		int size = 1 << 24;
		byte* b = (byte*)NativeMemory.Alloc((nuint)size);
		Dictionary<uint, nint> open = new Dictionary<uint, nint>();
		uint self = (uint)Environment.ProcessId;
		try
		{
			int status;
			while ((status = NtQuerySystemInformation(64, b, size, out _)) == unchecked((int)0xC0000004) && size < 1 << 29)
			{
				NativeMemory.Free(b);
				size *= 2;
				b = (byte*)NativeMemory.Alloc((nuint)size);
			}
			if (status != 0)
			{
				return false;
			}
			long count = *(long*)b, told = 0L;
			Stopwatch sw = Stopwatch.StartNew();
			Dictionary<ulong, string> names = new Dictionary<ulong, string>();
			for (long i = 0; i < count; i++)
			{
				if (sw.ElapsedMilliseconds > 12000)
				{
					return false;
				}
				if (sw.ElapsedMilliseconds - told > 500)
				{
					told = sw.ElapsedMilliseconds;
					_out.Flush();   // what was found is not lost if it takes too long
				}
				byte* e = b + 16 + i * 40;
				string type = types.GetValueOrDefault(*(ushort*)(e + 30), "");
				uint pid = (uint)*(ulong*)(e + 8);
				if (pid is 0u or 4u || pid == self || !wanted.Contains(type))
				{
					continue;
				}
				ulong at = *(ulong*)e, value = *(ulong*)(e + 16);
				if (at != 0uL && names.TryGetValue(at, out string? had))
				{
					if (!each(pid, at, value, type, had))
					{
						return true;
					}
					continue;
				}
				if (!open.TryGetValue(pid, out nint h))
				{
					open[pid] = h = Guard(pid) ? 0 : OpenProcess(0x0040u, false, pid);
				}
				if (h != 0 && DuplicateHandle(h, (nint)value, GetCurrentProcess(), out nint mine, 0u, false, 2u))
				{
					string? name = type == "File" ? FileNameOf(mine) : NameOf(mine);
					if (name != null)
					{
						CloseHandle(mine);
					}
					names[at] = name ?? "";
					if (!each(pid, at, value, type, name ?? ""))
					{
						return true;
					}
				}
			}
			return true;
		}
		finally
		{
			NativeMemory.Free(b);
		}
	}

	private static void Objects()
	{
		HashSet<ulong> had = new HashSet<ulong>();
		ForAll(new HashSet<string> { "File", "Key" }, delegate(uint pid, ulong at, ulong handle, string type, string name)
		{
			if (at != 0uL && name.Length > 0 && had.Add(at))
			{
				Say(type == "File" ? "F" : "K", at.ToString("X"), name);
			}
			return true;
		});
	}

	internal const int MostFound = 3000;

	// The last line says how it ended: "." and "all", "more" (there are more than anybody reads) or "late" (no time for all).
	private static void Find(string text)
	{
		if (text.Trim().Length < 2)
		{
			return;
		}
		// what is loaded is looked through at the same time as what is open
		System.Collections.Concurrent.ConcurrentBag<(uint Pid, string Path)> loaded = new System.Collections.Concurrent.ConcurrentBag<(uint, string)>();
		System.Threading.Tasks.Task modules = System.Threading.Tasks.Task.Run(delegate
		{
			uint[] pids = Process.GetProcesses().Select(p => { using (p) { return (uint)p.Id; } }).Where(p => p > 4u).ToArray();
			System.Threading.Tasks.Parallel.ForEach(pids, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 3 }, delegate(uint pid)
			{
				foreach ((string path, _, _) in ModulesOf(pid))
				{
					if (path.Contains(text, StringComparison.OrdinalIgnoreCase))
					{
						loaded.Add((pid, path));
					}
				}
			});
		});
		HashSet<(uint, string)> had = new HashSet<(uint, string)>();
		int found = 0;
		bool whole = ForAll(new HashSet<string> { "File", "Key", "Section", "Mutant", "Event", "Semaphore", "Directory", "Job" }, delegate(uint pid, ulong at, ulong handle, string type, string raw)
		{
			string name = type == "File" ? Words.File(raw) : type == "Key" ? Words.Key(raw) : raw;
			if (name.Contains(text, StringComparison.OrdinalIgnoreCase))
			{
				had.Add((pid, name));
				Say(pid.ToString(), type, "0x" + handle.ToString("X"), name);
				found++;
			}
			return found < MostFound;
		});
		whole &= modules.Wait(9000);
		foreach ((uint pid, string path) in loaded)
		{
			if (found < MostFound && had.Add((pid, path)))
			{
				found++;
				Say(pid.ToString(), "Module", "", path);
			}
		}
		Say(".", found >= MostFound ? "more" : whole ? "all" : "late");
	}

	// The launcher cannot write down its own memory while it stands still: this process does it.
	private static int Dump(uint pid, uint kind, string file)
	{
		bool ok = HangDump.Write((int)pid, file, kind, out _, out string error);
		Say(ok ? "ok" : "!", error);
		return ok ? 0 : 1;
	}

	// Takes one handle away from a program, if it still is what the user saw.
	private static int Close(uint pid, ulong handle, string name)
	{
		nint h = OpenProcess(0x0040u, false, pid);
		if (h == 0 || !DuplicateHandle(h, (nint)handle, GetCurrentProcess(), out nint mine, 0u, false, 2u))
		{
			Say("!", "Windows does not allow it.");
			return 1;
		}
		string now = NameOf(mine);
		CloseHandle(mine);
		if (now.Length == 0 || (Words.File(now) != name && Words.Key(now) != name && now != name))
		{
			Say("!", "It has been closed already.");
			return 1;
		}
		if (!DuplicateHandle(h, (nint)handle, 0, out _, 0u, false, 1u))
		{
			Say("!", "Windows does not allow it.");
			return 1;
		}
		Say("ok");
		return 0;
	}

	[DllImport("kernel32.dll")] private static extern nint OpenProcess(uint access, bool inherit, uint pid);
	[DllImport("kernel32.dll")] private static extern nint OpenThread(uint access, bool inherit, uint tid);
	[DllImport("kernel32.dll")] private static extern bool CloseHandle(nint h);
	[DllImport("kernel32.dll")] private static extern nint GetCurrentProcess();
	[DllImport("kernel32.dll")] private static extern uint GetProcessId(nint h);
	[DllImport("kernel32.dll")] private static extern uint GetThreadId(nint h);
	[DllImport("kernel32.dll")] private static extern uint GetProcessIdOfThread(nint h);
	[DllImport("kernel32.dll")] private static extern int GetThreadDescription(nint h, out nint text);
	[DllImport("kernel32.dll")] private static extern nint LocalFree(nint p);
	[DllImport("kernel32.dll")] private static extern bool DuplicateHandle(nint from, nint handle, nint to, out nint mine, uint access, bool inherit, uint options);
	[DllImport("kernel32.dll")] private static extern unsafe bool ReadProcessMemory(nint process, nint at, void* into, nint bytes, out nint got);
	[DllImport("ntdll.dll")] private static extern unsafe int NtQueryInformationProcess(nint process, int what, byte* into, int bytes, nint got);
	[DllImport("ntdll.dll")] private static extern int NtQueryInformationThread(nint thread, int what, ref ulong into, int bytes, nint got);
	[DllImport("ntdll.dll")] private static extern unsafe int NtQueryObject(nint handle, int what, byte* into, int bytes, out int got);
	[DllImport("ntdll.dll")] private static extern unsafe int NtQuerySystemInformation(int what, byte* into, int bytes, out int got);
}

// The kernel's names for files and registry keys in the words everybody knows: C:\... and HKLM\...
internal sealed class KernelNames
{
	private readonly (string Device, string Letter)[] _drives = Drives();

	private readonly string _me = @"\REGISTRY\USER\" + (System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value ?? "-");

	private readonly string _classes;

	internal KernelNames() => _classes = _me + "_Classes";

	private static bool Put(string head, ReadOnlySpan<char> rest, Span<char> into, out int n)
	{
		n = head.Length + rest.Length;
		if (n > into.Length)
		{
			return false;
		}
		head.CopyTo(into);
		rest.CopyTo(into.Slice(head.Length));
		return true;
	}

	// The same two without a new string: false when it does not fit.
	internal bool File(ReadOnlySpan<char> name, Span<char> into, out int n)
	{
		foreach ((string device, string letter) in _drives)
		{
			if (name.Length > device.Length && name[device.Length] == '\\' && name.StartsWith(device, StringComparison.OrdinalIgnoreCase))
			{
				return Put(letter, name.Slice(device.Length), into, out n);
			}
		}
		n = 0;
		return name.StartsWith(@"\Device\", StringComparison.OrdinalIgnoreCase) ? false : Put("", name, into, out n);
	}

	internal bool Key(ReadOnlySpan<char> name, Span<char> into, out int n)
	{
		(string head, int skip) = KeyHead(name);
		return Put(head, name.Slice(skip), into, out n);
	}

	private (string Head, int Skip) KeyHead(ReadOnlySpan<char> name) =>
		name.StartsWith(@"\REGISTRY\MACHINE", StringComparison.OrdinalIgnoreCase) ? ("HKLM", 17)
		: name.StartsWith(_classes, StringComparison.OrdinalIgnoreCase) ? (@"HKCU\Software\Classes", _classes.Length)
		: name.StartsWith(_me, StringComparison.OrdinalIgnoreCase) ? ("HKCU", _me.Length)
		: name.StartsWith(@"\REGISTRY\USER", StringComparison.OrdinalIgnoreCase) ? ("HKU", 14) : ("", 0);

	internal string File(ReadOnlySpan<char> name)
	{
		foreach ((string device, string letter) in _drives)
		{
			if (name.Length >= device.Length && (name.Length == device.Length || name[device.Length] == '\\') && name.StartsWith(device, StringComparison.OrdinalIgnoreCase))
			{
				return string.Concat(letter, name.Length == device.Length ? "\\" : name.Slice(device.Length));
			}
		}
		return name.StartsWith(@"\Device\Mup\", StringComparison.OrdinalIgnoreCase) ? string.Concat(@"\", name.Slice(11)) : name.ToString();
	}

	internal string Key(string name)
	{
		(string head, int skip) = KeyHead(name);
		return skip == 0 ? name : string.Concat(head, name.AsSpan(skip));
	}

	private static (string, string)[] Drives()
	{
		List<(string, string)> list = new List<(string, string)>();
		char[] b = new char[512];
		for (char c = 'A'; c <= 'Z'; c++)
		{
			if (QueryDosDevice(c + ":", b, b.Length) > 2)
			{
				string target = new string(b, 0, Math.Max(0, Array.IndexOf(b, '\0')));
				if (target.StartsWith(@"\Device\", StringComparison.OrdinalIgnoreCase))
				{
					list.Add((target, c + ":"));
				}
			}
		}
		return list.ToArray();
	}

	[DllImport("kernel32.dll", EntryPoint = "QueryDosDeviceW", CharSet = CharSet.Unicode, SetLastError = true)] private static extern int QueryDosDevice(string name, [Out] char[] target, int size);
}
