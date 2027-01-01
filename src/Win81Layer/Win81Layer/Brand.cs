#nullable enable

using System;
using System.IO;

namespace Win81Layer;

internal static class Brand
{
	internal const string Name = "Alchemy Launcher";

	private static string? _maker;

	// Who made it: the line in maker.txt beside the program, when its maker has put one there.
	internal static string Maker => _maker ??= Read(Path.Combine(AppContext.BaseDirectory, "maker.txt")) ?? "AlchemyTweaks";

	internal static string? Read(string file)
	{
		try
		{
			string line = File.Exists(file) ? File.ReadAllText(file).Split('\n')[0].Trim() : "";
			return line.Length is > 0 and <= 60 ? line : null;
		}
		catch
		{
			return null;
		}
	}

	internal static string Version
	{
		get
		{
			try
			{
				string v = System.Diagnostics.FileVersionInfo.GetVersionInfo(Environment.ProcessPath!).ProductVersion ?? "";
				int plus = v.IndexOf('+');
				return plus > 0 ? v[..plus] : v;
			}
			catch
			{
				return "";
			}
		}
	}
}
