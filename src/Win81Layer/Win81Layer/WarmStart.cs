#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Win81Layer;

// --warm: brings the shell's files into memory while Windows is still starting, before anyone can sign in. WarmTask runs it
// from a boot trigger, in the services' session: no window, no settings, no registry, nothing started, and it ends by itself.
// At sign-in the first opening of every file waits for the antivirus and for the disk, and the shell used to spend three of its
// five seconds there while the machine had been idle for the seven before. Everything read here stays in the system's file
// cache; when the machine needs the memory for something else it simply takes it back.
//
// Like EarlyShell it stands apart from App, so that no WPF is loaded for it. The list is boot\preload.txt, which the stub reads
// too, plus the lines only this knows (BootCover.WarmLines): "wi|" a program file, "wf|" any other file, "wo|" the files of a
// folder, "wd|" those of its subfolders too.
//
// A program file is kept in memory twice, once as the loader maps it and once as plain contents, and one does not fill the
// other. .NET looks at the start of each of its files as plain contents before it loads them, and the start of the others' last
// part is read that way too (the resources). On a real sign-in with only the first kind in memory those small reads were 1.5 of
// the 5.2 seconds the shell needed, each behind everything else that was waiting for the disk. The other second went to the
// shell's own small files and folders.
internal static unsafe class WarmStart
{
	internal const string Switch = "--warm";

	internal const string LogName = "warm.log";

	internal const int Done = 0, NoList = 10;

	private const int BoundMs = 30000, SlowestLogged = 6, MostFolderFiles = 3000, FolderDepth = 6;

	private const long LogLimit = 64L * 1024, LargestOwnFile = 32L * 1024 * 1024, Whole = 1024L * 1024, Head = 64L * 1024, Tail = 512L * 1024;

	private sealed class Item
	{
		internal string Path = "";

		internal bool Image;

		// Of a large file only the first part: a picture in a folder is looked at, not shown.
		internal bool HeadOnly;

		internal long Bytes, Ms;

		internal bool Ok;
	}

	// dir: the folder with the list, where the log goes too.
	internal static int Run(string dir)
	{
		long began = Environment.TickCount64;
		List<Item> items;
		try
		{
			items = ReadList(dir);
		}
		catch
		{
			return NoList;
		}
		if (items.Count == 0)
		{
			return NoList;
		}
		int next = -1;
		Thread[] threads = new Thread[Hardware.Readers(Hardware.Spins(dir), Environment.ProcessorCount)];
		for (int i = 0; i < threads.Length; i++)
		{
			threads[i] = new Thread(() =>
			{
				byte[] buffer = new byte[256 * 1024];
				for (int n = Interlocked.Increment(ref next); n < items.Count && Environment.TickCount64 - began < BoundMs; n = Interlocked.Increment(ref next))
				{
					One(items[n], buffer);
				}
			})
			{
				IsBackground = true   // a file that never answers must not keep the process
			};
			threads[i].Start();
		}
		foreach (Thread t in threads)
		{
			t.Join((int)Math.Max(1L, BoundMs - (Environment.TickCount64 - began)));
		}
		Report(dir, items, Environment.TickCount64 - began, threads.Length);
		return Done;
	}

	private static List<Item> ReadList(string dir)
	{
		List<Item> items = new List<Item>(400);
		HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		void Add(string path, bool image, bool headOnly = false)
		{
			if (path.Length > 0 && seen.Add(path))
			{
				items.Add(new Item { Path = path, Image = image, HeadOnly = headOnly });
			}
		}
		List<(string Path, bool Deep)> folders = new List<(string, bool)>();
		foreach (string line in File.ReadAllLines(System.IO.Path.Combine(dir, "preload.txt")))
		{
			int bar = line.IndexOf('|');
			if (bar < 1 || bar > 2)
			{
				continue;
			}
			switch (line.Substring(0, bar))
			{
				case "i":
				case "wi":
					Add(line.Substring(bar + 1), true);
					break;
				case "f":
				case "wf":
					Add(line.Substring(bar + 1), false);
					break;
				case "wo":
				case "wd":
					folders.Add((line.Substring(bar + 1), line[1] == 'd'));
					break;
			}
		}
		if (items.Count == 0)
		{
			return items;
		}
		// The cover's own: the stub, its pictures and its configuration, the very first things a sign-in asks for.
		string? parent = System.IO.Path.GetDirectoryName(dir.TrimEnd('\\'));
		if (parent != null && File.Exists(System.IO.Path.Combine(parent, BootCover.StubFileName)))
		{
			Add(System.IO.Path.Combine(parent, BootCover.StubFileName), true);
		}
		foreach (string file in Directory.GetFiles(dir))
		{
			if (!file.EndsWith(".log", StringComparison.OrdinalIgnoreCase) && new FileInfo(file).Length <= LargestOwnFile)
			{
				Add(file, false);
			}
		}
		int most = items.Count + MostFolderFiles;
		foreach ((string path, bool deep) in folders)
		{
			try
			{
				EnumerationOptions how = new EnumerationOptions { RecurseSubdirectories = deep, MaxRecursionDepth = FolderDepth, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
				foreach (string file in Directory.EnumerateFiles(path, "*", how))
				{
					if (items.Count >= most)
					{
						break;
					}
					string name = System.IO.Path.GetFileName(file);
					if (!name.EndsWith(".log", StringComparison.OrdinalIgnoreCase) && !name.StartsWith("log.txt", StringComparison.OrdinalIgnoreCase))
					{
						Add(file, false, headOnly: true);
					}
				}
			}
			catch
			{
			}
		}
		return items;
	}

	private static void One(Item item, byte[] buffer)
	{
		long began = Environment.TickCount64;
		try
		{
			bool image = item.Image && Image(item);
			item.Ok = image;
			item.Ok = Plain(item, buffer, image || item.HeadOnly, image ? Tail : 0L);
		}
		catch
		{
		}
		item.Ms = Environment.TickCount64 - began;
	}

	// parts: of a file larger than Whole only the first Head bytes and the last tail bytes.
	private static bool Plain(Item item, byte[] buffer, bool parts, long tail)
	{
		using FileStream file = new FileStream(item.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
		parts &= file.Length > Whole;
		Read(file, buffer, parts ? Head : long.MaxValue, item);
		if (parts && tail > 0L)
		{
			file.Position = Math.Max(Head, file.Length - tail);
			Read(file, buffer, tail, item);
		}
		return true;
	}

	private static void Read(FileStream file, byte[] buffer, long most, Item item)
	{
		while (most > 0L)
		{
			int n = file.Read(buffer, 0, (int)Math.Min(buffer.Length, most));
			if (n <= 0)
			{
				return;
			}
			most -= n;
			item.Bytes += n;
		}
	}

	// The loader's own view of a program file, which a plain read does not fill (the stub does the same, Win81Boot.c).
	private static bool Image(Item item)
	{
		nint file = CreateFileW(item.Path, GENERIC_READ | GENERIC_EXECUTE, 7u, 0, OPEN_EXISTING, 0u, 0);
		if (file == -1)
		{
			return false;
		}
		nint section = CreateFileMappingW(file, 0, PAGE_EXECUTE_READ | SEC_IMAGE, 0u, 0u, 0);
		bool ok = false;
		if (section != 0)
		{
			byte* view = (byte*)MapViewOfFile(section, FILE_MAP_READ, 0u, 0u, 0);
			if (view != null)
			{
				RANGE range = new RANGE { Address = (nint)view, Bytes = *(uint*)(view + *(int*)(view + 0x3C) + 0x50) };   // SizeOfImage
				PrefetchVirtualMemory(-1, 1, &range, 0u);
				item.Bytes = (long)range.Bytes;
				UnmapViewOfFile((nint)view);
				ok = true;
			}
			CloseHandle(section);
		}
		CloseHandle(file);
		return ok;
	}

	private static void Report(string dir, List<Item> items, long ms, int threads)
	{
		try
		{
			long bytes = 0L;
			int read = 0;
			foreach (Item item in items)
			{
				bytes += item.Bytes;
				read += item.Ok ? 1 : 0;
			}
			GetProcessTimes(-1, out long created, out _, out _, out _);
			GetSystemTimePreciseAsFileTime(out long now);
			uint session = 0u;
			ProcessIdToSessionId(GetCurrentProcessId(), &session);
			CultureInfo c = CultureInfo.InvariantCulture;
			StringBuilder text = new StringBuilder(1024);
			text.Append(c, $"=== {DateTime.FromFileTime(created).ToString("yyyy-MM-dd HH:mm:ss.fff", c)} session={session} ===\r\n");
			text.Append(c, $"{read} of {items.Count} files, {bytes / 1048576L} MB, {ms} ms with {threads} threads; ended {(now - created) / 10000L} ms after creation\r\n");
			List<Item> slow = new List<Item>(items);
			slow.Sort((a, b) => b.Ms.CompareTo(a.Ms));
			for (int i = 0; i < Math.Min(SlowestLogged, slow.Count); i++)
			{
				text.Append(c, $"  {slow[i].Ms} ms {System.IO.Path.GetFileName(slow[i].Path)} {slow[i].Bytes / 1024L} KB{(slow[i].Ok ? "" : " not read")}\r\n");
			}
			string log = System.IO.Path.Combine(dir, LogName);
			if (File.Exists(log) && new FileInfo(log).Length > LogLimit)
			{
				File.Delete(log);
			}
			File.AppendAllText(log, text.ToString());
		}
		catch
		{
		}
	}

	private const uint GENERIC_READ = 0x80000000, GENERIC_EXECUTE = 0x20000000, OPEN_EXISTING = 3, PAGE_EXECUTE_READ = 0x20, SEC_IMAGE = 0x01000000, FILE_MAP_READ = 4;

	[StructLayout(LayoutKind.Sequential)]
	private struct RANGE
	{
		public nint Address;
		public nuint Bytes;
	}

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern nint CreateFileW(string path, uint access, uint share, nint security, uint disposition, uint flags, nint template);

	[DllImport("kernel32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern nint CreateFileMappingW(nint file, nint security, uint protect, uint high, uint low, nint name);

	[DllImport("kernel32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern nint MapViewOfFile(nint section, uint access, uint high, uint low, nuint bytes);

	[DllImport("kernel32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern int UnmapViewOfFile(nint view);

	[DllImport("kernel32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern int PrefetchVirtualMemory(nint process, nuint count, RANGE* ranges, uint flags);

	[DllImport("kernel32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern int CloseHandle(nint handle);

	[DllImport("kernel32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern uint GetCurrentProcessId();

	[DllImport("kernel32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern int ProcessIdToSessionId(uint pid, uint* session);

	[DllImport("kernel32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern int GetProcessTimes(nint process, out long creation, out long exit, out long kernel, out long user);

	[DllImport("kernel32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern void GetSystemTimePreciseAsFileTime(out long fileTime);
}
