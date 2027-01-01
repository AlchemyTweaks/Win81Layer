#nullable enable

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace Win81Layer;

// The launcher's own file. Windows shows its name in Task Manager and in every list of programs, so it is "AlchemyLauncher.exe".
// The first name stays beside it, the very same file, for the guard and for everything that was registered with it before; a
// folder that holds only one of the two works as well.
internal static class ProgramFile
{
	internal const string Name = "AlchemyLauncher.exe";

	internal const string First = "Win81Layer.exe";

	// A name or a whole path.
	internal static bool Is(string? file)
	{
		ReadOnlySpan<char> name = Path.GetFileName(file.AsSpan());
		return name.Equals(Name, StringComparison.OrdinalIgnoreCase) || name.Equals(First, StringComparison.OrdinalIgnoreCase);
	}

	internal static string In(string folder)
	{
		string named = Path.Combine(folder, Name);
		return File.Exists(named) ? named : Path.Combine(folder, First);
	}

	// What a new shell or supervisor is started with.
	internal static string Here => In(AppContext.BaseDirectory);

	internal static Process[] Running() => Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Name)).Concat(Process.GetProcessesByName(Path.GetFileNameWithoutExtension(First))).ToArray();
}
