#nullable enable

using System;
using System.IO;
using System.Threading;

namespace Win81Layer;

// Which state of a file on the disk a note was read from: when it changes, somebody else has written the file.
internal readonly record struct NotesStamp(long Ticks, long Length)
{
	internal static NotesStamp Of(string path)
	{
		try
		{
			FileInfo f = new FileInfo(path);
			return f.Exists ? new NotesStamp(f.LastWriteTimeUtc.Ticks, f.Length) : default;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
		{
			return default;
		}
	}

	internal bool There => Ticks != 0L;
}

internal enum NotesAnswer { Done, Changed, ReadOnly, Denied, InUse, Full, NoFolder, Failed, Missing, Folder, TooLarge }

// Reads and writes files. Nothing here knows the window; everything may run on any thread.
internal static class NotesDisk
{
	internal const long Most = 400L << 20;

	internal sealed record Loaded(NotesAnswer Answer, NotesText? Text, NotesStamp Stamp, long Size);

	internal static Loaded Load(string path, NotesCoding? asked = null, int ansi = 0, Action<double>? progress = null, CancellationToken stop = default)
	{
		try
		{
			if (Directory.Exists(path))
			{
				return new Loaded(NotesAnswer.Folder, null, default, 0L);
			}
			for (int again = 0; ; again++)
			{
				using FileStream f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
				NotesStamp stamp = new NotesStamp(File.GetLastWriteTimeUtc(f.SafeFileHandle).Ticks, f.Length);
				if (f.Length > Most)
				{
					return new Loaded(NotesAnswer.TooLarge, null, stamp, f.Length);
				}
				byte[] all = new byte[Math.Max(16, (int)f.Length + 1)];
				int n = 0, got;
				while ((got = f.Read(all, n, Math.Min(all.Length - n, 1 << 22))) > 0)
				{
					stop.ThrowIfCancellationRequested();
					n += got;
					progress?.Invoke(0.6 * n / all.Length);
					if (n == all.Length)
					{
						if (n > Most)
						{
							return new Loaded(NotesAnswer.TooLarge, null, stamp, n);
						}
						Array.Resize(ref all, n + Math.Max(1 << 16, n / 4));   // (it grows while it is read)
					}
				}
				if (again < 3 && File.GetLastWriteTimeUtc(f.SafeFileHandle).Ticks != stamp.Ticks)
				{
					continue;   // (written while it was read: half the old one and half the new one)
				}
				NotesText text = NotesCoding.Read(all, n, asked, ansi);
				progress?.Invoke(0.75);
				return new Loaded(NotesAnswer.Done, text, stamp, n);
			}
		}
		catch (OperationCanceledException)
		{
			throw;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException)
		{
			return new Loaded(Of(ex), null, default, 0L);
		}
	}

	private static NotesAnswer Of(Exception ex) => ex switch
	{
		UnauthorizedAccessException or System.Security.SecurityException => NotesAnswer.Denied,
		FileNotFoundException => NotesAnswer.Missing,
		DirectoryNotFoundException or DriveNotFoundException => NotesAnswer.NoFolder,
		_ => (ex.HResult & 0xFFFF) switch { 5 or 19 => NotesAnswer.Denied, 32 or 33 => NotesAnswer.InUse, 39 or 112 => NotesAnswer.Full, 2 => NotesAnswer.Missing, 3 or 53 or 67 => NotesAnswer.NoFolder, _ => NotesAnswer.Failed }
	};

	// What went wrong, for the user.
	internal static string Words(NotesAnswer a, string name, bool saving) => a switch
	{
		NotesAnswer.ReadOnly => $"{name} is read-only, so it was not changed.",
		NotesAnswer.Denied => saving ? $"Windows does not allow changes to {name} here." : $"Windows does not allow {name} to be read.",
		NotesAnswer.InUse => $"{name} is held by another program.",
		NotesAnswer.Full => $"There is no room on the disk for {name}.",
		NotesAnswer.NoFolder => $"The folder of {name} cannot be reached.",
		NotesAnswer.Missing => $"{name} is not there.",
		NotesAnswer.Folder => $"{name} is a folder.",
		_ => saving ? $"{name} could not be written." : $"{name} could not be read."
	};

	// The new text is written beside the file first and then takes its place, so that at every moment one whole file is there.
	// File.Replace leaves the rights, the streams and the day it was made as they are. Where that is not allowed (the file is held
	// open by another program, or nothing new may be made in the folder) the finished text is copied into the file itself.
	internal static NotesAnswer Save(string path, Func<TextReader> text, NotesCoding coding, byte[] tail, NotesStamp? expected, string spare, out NotesStamp stamp)
	{
		stamp = default;
		string? part = null;
		bool keepPart = false;
		try
		{
			string real = Real(path);
			if (Directory.Exists(real))
			{
				return NotesAnswer.Folder;
			}
			NotesStamp now = NotesStamp.Of(real);
			if (expected is { } was && now.There && now != was)
			{
				return NotesAnswer.Changed;
			}
			if (now.There && File.GetAttributes(real).HasFlag(FileAttributes.ReadOnly))
			{
				return NotesAnswer.ReadOnly;
			}
			if (now.There)
			{
				Writable(real);
			}
			try
			{
				part = Written(real);
			}
			catch (UnauthorizedAccessException) when (now.There)
			{
				Directory.CreateDirectory(spare);
				part = Written(Path.Combine(spare, Path.GetFileName(real)));
				keepPart = true;
				Into(part, real);
				keepPart = false;
				stamp = NotesStamp.Of(real);
				return NotesAnswer.Done;
			}
			if (!now.There)
			{
				File.Move(part, real);
				part = null;
			}
			else
			{
				for (int i = 0; ; i++)
				{
					try
					{
						File.Replace(part, real, null, ignoreMetadataErrors: true);
						part = null;
						break;
					}
					catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
					{
						if (i < 4 && File.Exists(part) && File.Exists(real))
						{
							Thread.Sleep(30);   // (a scanner or the search index is just reading it)
							continue;
						}
						if (!File.Exists(part))
						{
							throw;
						}
						keepPart = true;
						if (File.Exists(real))
						{
							Into(part, real);
						}
						else
						{
							File.Move(part, real);
							part = null;
						}
						keepPart = false;
						break;
					}
				}
			}
			stamp = NotesStamp.Of(real);
			return NotesAnswer.Done;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException)
		{
			Logger.Log($"Notes: saving: {ex.GetType().Name} 0x{ex.HResult:X8}");
			return Of(ex) == NotesAnswer.Missing ? NotesAnswer.Failed : Of(ex);
		}
		finally
		{
			if (part != null && !keepPart)
			{
				try
				{
					File.Delete(part);
				}
				catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
				{
				}
			}
		}

		string Written(string beside)
		{
			for (int i = 0; ; i++)
			{
				string name = beside + (i == 0 ? ".part" : "." + i + ".part");
				try
				{
					using FileStream f = new FileStream(name, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16);
					try
					{
						using TextReader r = text();
						coding.Write(f, r, tail);
						f.Flush(flushToDisk: true);
						return name;
					}
					catch
					{
						f.Dispose();
						File.Delete(name);
						throw;
					}
				}
				catch (IOException) when (i < 20 && File.Exists(name))
				{
					// (a file of that name is there already and is not ours: another name)
				}
			}
		}
	}

	// Whoever may change the folder could put a new file in the place of one he may not write to. That is not what the rights of
	// the file mean: it has to let itself be opened for writing.
	private static void Writable(string real)
	{
		for (int i = 0; ; i++)
		{
			try
			{
				using FileStream f = new FileStream(real, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete, 1);
				return;
			}
			catch (IOException ex) when (i < 5 && (ex.HResult & 0xFFFF) is 32 or 33)
			{
				Thread.Sleep(30);
			}
		}
	}

	private static void Into(string part, string real)
	{
		using FileStream from = new FileStream(part, FileMode.Open, FileAccess.Read, FileShare.Read);
		using FileStream to = new FileStream(real, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
		from.CopyTo(to, 1 << 16);
		to.SetLength(from.Length);
		to.Flush(flushToDisk: true);
	}

	// Behind a link is the file that is meant; the link stays a link.
	private static string Real(string path)
	{
		string full = Path.GetFullPath(path);
		try
		{
			if (File.Exists(full) && File.GetAttributes(full).HasFlag(FileAttributes.ReparsePoint) && File.ResolveLinkTarget(full, returnFinalTarget: true) is { } to)
			{
				return to.FullName;
			}
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
		}
		return full;
	}
}
