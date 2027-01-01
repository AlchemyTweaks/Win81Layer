#nullable enable

using System;
using System.Diagnostics;

namespace Win81Layer;

// The one place that opens a web address: in the browser Windows opens links with. Other addresses (ms-settings:,
// search-ms:, files) do not come here; callers ask IsWeb first.
public static class WebOpen
{
	public static bool IsWeb(string? url)
	{
		return !string.IsNullOrWhiteSpace(url)
			&& (url!.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
				|| url.StartsWith("https://", StringComparison.OrdinalIgnoreCase));
	}

	// Never throws.
	public static void Url(string url)
	{
		if (!IsWeb(url))
		{
			return;
		}
		try
		{
			Process.Start(new ProcessStartInfo(url)
			{
				UseShellExecute = true
			});
		}
		catch (Exception ex)
		{
			Logger.Log("WebOpen: not opened: " + Kind(ex));
		}
	}

	// For the log: the text of such an error has the whole address in it, and with it what the user typed.
	internal static string Kind(Exception ex) => ex is System.ComponentModel.Win32Exception w ? "error " + w.NativeErrorCode : ex.GetType().Name;
}
