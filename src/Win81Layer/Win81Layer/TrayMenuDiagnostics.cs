#nullable enable

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace Win81Layer;

// --appstest <folder> traymenu: the launcher's own tray menu in every style, light and dark, drawn and not opened.
internal static class TrayMenuDiagnostics
{
	internal static void Run(AppsDiagnostics.Test t)
	{
		bool dark = ShellTheme.IsDark;
		StyleKind? style = ShellStyle.ForTest;
		List<Bitmap> all = new List<Bitmap>();
		try
		{
			foreach (bool d in new[] { true, false })
			{
				ShellTheme.ForceForTest(d);
				foreach (StyleKind kind in Enum.GetValues<StyleKind>())
				{
					ShellStyle.ForTest = kind;
					string what = $"{kind} {(d ? "dark" : "light")}";
					t.Check(what + ": soft everywhere but in the style of Windows 8.1", SoftTray.Now == null == (kind == StyleKind.Windows81 || !Look.Premium));
					double read = Contrast(TrayMetro.Fg, TrayMetro.Bg), over = Contrast(TrayMetro.KbFg, TrayMetro.KbBg), side = Contrast(TrayMetro.Gesture, TrayMetro.Bg);
					t.Check(what + ": everything can be read", read >= 4.5 && over >= 4.5 && side >= 4.5, $"{read:0.0} {over:0.0} {side:0.0}");
					all.Add(Draw(t, what));
				}
			}
		}
		finally
		{
			ShellTheme.ForceForTest(dark);
			ShellStyle.ForTest = style;
		}
		int per = all.Count / 2, w = all.Max(static b => b.Width) + 16, h = all.Max(static b => b.Height) + 16;
		using Bitmap sheet = new Bitmap(w * per, h * 2);
		using (Graphics g = Graphics.FromImage(sheet))
		{
			g.Clear(Color.FromArgb(0x70, 0x78, 0x70));
			for (int i = 0; i < all.Count; i++)
			{
				g.DrawImageUnscaled(all[i], i % per * w + 8, i / per * h + 8);
			}
		}
		sheet.Save(Path.Combine(t.Out, "tray menu.png"), ImageFormat.Png);
		all.ForEach(static b => b.Dispose());
	}

	private static Bitmap Draw(AppsDiagnostics.Test t, string what)
	{
		using ContextMenuStrip menu = new ContextMenuStrip { Renderer = new Win81TrayMenuRenderer(), ShowImageMargin = true };
		ToolStripMenuItem style = new ToolStripMenuItem("Style"), chosen = new ToolStripMenuItem("macOS style") { Checked = true };
		TrayMenuMetrics.MarkRadio(chosen);
		style.DropDownItems.Add(chosen);
		menu.Items.AddRange(new ToolStripItem[]
		{
			new ToolStripMenuItem("Open Start") { ShortcutKeyDisplayString = "Win" }, new ToolStripMenuItem("Launcher settings") { Checked = true }, style,
			new ToolStripMenuItem("Not now") { Enabled = false }, new ToolStripSeparator(), new ToolStripMenuItem("Exit (back to the Windows taskbar)")
		});
		TrayMenuMetrics.Apply(menu);
		menu.Size = menu.GetPreferredSize(Size.Empty);
		menu.PerformLayout();
		style.Select();
		Bitmap b = new Bitmap(menu.Width, menu.Height);
		menu.DrawToBitmap(b, new Rectangle(0, 0, b.Width, b.Height));
		int row = TrayMenuMetrics.Scale(TrayMenuMetrics.RowHeight, TrayMenuMetrics.DpiOf(menu));
		t.Check(what + ": its rows are as high as in the other menus", menu.Items.OfType<ToolStripMenuItem>().All(i => i.Bounds.Height == row), string.Join(" ", menu.Items.OfType<ToolStripMenuItem>().Select(static i => i.Bounds.Height)));
		int room = SoftTray.Now == null ? 0 : TrayMenuMetrics.Scale(3, TrayMenuMetrics.DpiOf(menu)), above = menu.Items[0].Bounds.Top, below = menu.Height - menu.Items[^1].Bounds.Bottom;
		t.Check(what + ": room above the first row and below the last", above == 2 + room && below == 2 + room, $"{above} {below}");
		Color at = b.GetPixel(menu.Width / 2, style.Bounds.Top + 3);
		t.Check(what + ": the row that is pointed at is marked", at.ToArgb() == TrayMetro.Hover.ToArgb() && at.ToArgb() != TrayMetro.Bg.ToArgb(), at.ToString());
		return b;
	}

	private static double Contrast(Color a, Color b) => FlyoutPalette.Contrast(System.Windows.Media.Color.FromRgb(a.R, a.G, a.B), System.Windows.Media.Color.FromRgb(b.R, b.G, b.B));
}
