#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;

namespace Win81Layer;

// --appstest <folder> slice [pace]: Start in the new design of the macOS style, from the press to the program that starts.
internal static class StartSliceDiagnostics
{
	internal static void Run(AppsDiagnostics.Test t)
	{
		App.ApplyProcessRenderMode(new AppSettings { ProcessSoftwareRender = true });
		PaceDiagnostics.Dress(ShellProfileIds.MacOS, dark: !t.More.Contains("light"));
		System.Windows.Forms.Screen screen = System.Windows.Forms.Screen.PrimaryScreen!;
		int hz = PaceDiagnostics.Rate(screen.DeviceName);
		List<string> table = new List<string>();
		for (int i = 0; i < 3; i++)
		{
			PaceDiagnostics.Measure(t, PaceDiagnostics.Make(t, "start", screen.Bounds), hz, table);
		}
	}
}
