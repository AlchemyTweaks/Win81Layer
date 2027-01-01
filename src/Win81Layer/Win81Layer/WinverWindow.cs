#nullable enable

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Win81Layer;

// "About Windows" in the manner of the launcher (the command winver): that this Windows wears the launcher, which one and by whom,
// and below it what Windows itself says about its version and its rights.
internal sealed class WinverWindow : SmallApp
{
	internal WinverWindow(StyleKind? kind = null, bool? glass = null, long began = 0) : base("about", "About Windows", Path.Combine(Environment.SystemDirectory, "winver.exe"), 470.0, 452.0, 470.0, 452.0, canEnlarge: false, kind, glass, began) => Dress();

	protected override bool CanShrink => false;

	internal static void Open()
	{
		if (All<WinverWindow>().FirstOrDefault() is WinverWindow there)
		{
			there.Front();
			return;
		}
		new WinverWindow(began: Stopwatch.GetTimestamp()).Present();
	}

	protected override void Fill()
	{
		double edge = Mac ? 20.0 : 18.0;
		DockPanel page = new DockPanel { Margin = new Thickness(edge, Mac ? 4.0 : 14.0, edge, edge - 2.0) };

		// the launcher: its sign in the colour of the theme, as it stands at the Start button
		Color tone = L.Pal.ToggleOnColor;
		Sign sign = new Sign(StartLogo.Tinted(HubPalette.UntilContrast(tone, L.Pal.PageColor, 3.0, darker: !L.Dark), 128)) { Width = 64.0, Height = 64.0, VerticalAlignment = VerticalAlignment.Center };
		TextBlock name = Text(Brand.Name, 25.0, L.Ink, strong: true), what = Text("A mod for Windows 11" + (Brand.Version.Length > 0 ? "  \u00B7  version " + Brand.Version : ""), 12.5, L.Ink2), by = Text("Made by " + Brand.Maker, 12.5, L.Ink);
		what.Margin = new Thickness(0.0, 2.0, 0.0, 0.0);
		by.Margin = new Thickness(0.0, 3.0, 0.0, 0.0);
		StackPanel words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20.0, 0.0, 0.0, 0.0), Children = { name, what, by } };
		DockPanel head = new DockPanel { Margin = new Thickness(20.0, 18.0, 16.0, 18.0) };
		DockPanel.SetDock(sign, Dock.Left);
		head.Children.Add(sign);
		head.Children.Add(words);
		Border card = Pane(head, new Thickness(0.0, 0.0, 0.0, 16.0));
		DockPanel.SetDock(card, Dock.Top);
		page.Children.Add(card);

		DockPanel foot = new DockPanel { LastChildFill = false, Margin = new Thickness(0.0, 10.0, 0.0, 0.0) };
		FilesButton ok = new FilesButton(L, 0, "OK", "Close (Enter)", Close) { On = true, MinWidth = 96.0 }, own = new FilesButton(L, 0, "Windows' own", "The window of Windows itself", delegate { Close(); ShellLaunch.Run(delegate { Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "winver.exe")) { UseShellExecute = true })?.Dispose(); }); }) { Margin = new Thickness(0.0, 0.0, 6.0, 0.0) };
		FilesButton style = new FilesButton(L, 0, "Change the look", "The styles of the launcher", delegate { Close(); (Application.Current as App)?.OpenPcSettings("launcher"); });
		DockPanel.SetDock(ok, Dock.Right);
		DockPanel.SetDock(own, Dock.Right);
		foot.Children.Add(ok);
		foot.Children.Add(own);
		foot.Children.Add(style);
		DockPanel.SetDock(foot, Dock.Bottom);
		page.Children.Add(foot);

		StackPanel windows = new StackPanel { Margin = new Thickness(4.0, 0.0, 4.0, 0.0) };
		TextBlock Line(string s, Brush ink, double above, bool strong = false)
		{
			TextBlock t = Text(s, 12.5, ink, strong);
			(t.TextWrapping, t.TextTrimming, t.Margin, t.LineHeight) = (TextWrapping.Wrap, TextTrimming.None, new Thickness(0.0, above, 0.0, 0.0), 18.0);
			windows.Children.Add(t);
			return t;
		}
		Line(SystemInfo.Edition, L.Ink, 0.0, strong: true);
		Line("Version " + PcSettingsWindow.WindowsVersion(), L.Ink2, 0.0);
		Line("\u00A9 Microsoft Corporation. All rights reserved.", L.Ink2, 0.0);
		Line("Windows and its user interface are protected by trademark and other intellectual property rights in the United States and other countries. " + Brand.Name + " changes how Windows looks and works for this user only; it is not made or supported by Microsoft.", L.Ink2, 10.0);
		Line("This Windows is licensed to  " + Owner(), L.Ink2, 10.0);
		page.Children.Add(windows);
		Host.Children.Add(page);
	}

	internal static string Owner()
	{
		try
		{
			using Microsoft.Win32.RegistryKey? k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
			return k?.GetValue("RegisteredOwner") is string s && s.Trim().Length > 0 ? s.Trim() : Environment.UserName;
		}
		catch
		{
			return Environment.UserName;
		}
	}

	protected override bool Pressed(Key key, bool ctrl, bool shift, bool alt)
	{
		if (key is Key.Enter or Key.Escape)
		{
			Close();
			return true;
		}
		return false;
	}

	private sealed class Sign : FrameworkElement
	{
		private readonly ImageSource _picture;

		internal Sign(ImageSource picture)
		{
			_picture = picture;
			RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
		}

		protected override void OnRender(DrawingContext dc) => dc.DrawImage(_picture, new Rect(RenderSize));
	}
}
