#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Win81Layer;

// The parts of the PC, each with its curve of the last two minutes and what there is to know about it.
internal sealed class PerformancePage : ActivityPage
{
	private sealed class Part
	{
		internal string Id = "", Name = "";
		internal Button Button = null!;
		internal TextBlock Title = null!, Value = null!;
		internal ActivityLine Small = null!;
		// the last two minutes: what its large curves show
		internal readonly Dictionary<string, (float[] Past, float[]? Second)> Curves = new Dictionary<string, (float[], float[]?)>();
		internal int Count;
	}

	private sealed class Curve
	{
		internal ActivityLine Line = null!;
		internal TextBlock Name = null!, Top = null!;
		internal string Id = "";
		internal Func<double, string>? Scale;   // the words at the upper edge, when it moves
	}

	private PcMeter? _pc;

	private readonly List<Part> _parts = new List<Part>();

	private readonly StackPanel _left = new StackPanel();

	private readonly Grid _right = new Grid { Margin = new Thickness(12.0, 0.0, 4.0, 0.0) };

	private readonly TextBlock _title, _model;

	private readonly UniformGrid _curves = new UniformGrid { Margin = new Thickness(-4.0, 0.0, -4.0, 0.0) };

	private readonly WrapPanel _big = new WrapPanel { Margin = new Thickness(0.0, 10.0, 0.0, 0.0) };

	private readonly StackPanel _small = new StackPanel { Margin = new Thickness(0.0, 10.0, 0.0, 8.0) };

	private readonly ToggleButton _each;

	private readonly MemoryBar _bar;

	private readonly List<Curve> _shown = new List<Curve>();

	private string _on = "cpu", _built = "";

	private int _reads;

	internal PerformancePage(ActivityWindow w) : base(w)
	{
		ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(212.0) });
		ColumnDefinitions.Add(new ColumnDefinition());
		Children.Add(new ScrollViewer { Template = PcSettingsWindow.HubScrollViewerTemplate, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Content = _left });
		_right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(38.0) });
		_right.RowDefinitions.Add(new RowDefinition { MinHeight = 120.0 });
		_right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
		_right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
		_right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
		DockPanel head = new DockPanel();
		_title = W.Text("", 18.0, Pal.Ink, ActivityWindow.Semi);
		DockPanel.SetDock(_title, Dock.Left);
		head.Children.Add(_title);
		_each = W.Chip("Each processor", ActivityWindow.Kept("each") == "1", delegate(bool on) { ActivityWindow.Keep("each", on ? "1" : null); _built = ""; Draw(); });
		_each.Margin = new Thickness(12.0, 0.0, 0.0, 0.0);
		DockPanel.SetDock(_each, Dock.Right);
		head.Children.Add(_each);
		_model = W.Text("", 13.0, Pal.Ink2);
		_model.HorizontalAlignment = HorizontalAlignment.Right;
		_model.Margin = new Thickness(16.0, 0.0, 0.0, 0.0);
		head.Children.Add(_model);
		_right.Children.Add(head);
		SetRow(_curves, 1);
		_right.Children.Add(_curves);
		_bar = new MemoryBar { Height = 26.0, Margin = new Thickness(0.0, 8.0, 0.0, 0.0), Pal = Pal };
		SetRow(_bar, 2);
		_right.Children.Add(_bar);
		SetRow(_big, 3);
		_right.Children.Add(_big);
		SetRow(_small, 4);
		_right.Children.Add(_small);
		SetColumn(_right, 1);
		Children.Add(_right);
	}

	internal override void Enter() => Tick();

	internal override void Tick() => Ask(delegate
	{
		_pc ??= new PcMeter();
		_pc.Read();
		return _pc;
	}, Take);

	private void Take(PcMeter pc)
	{
		_reads++;
		bool known = _reads > 1;   // the first reading only says where the counters stand
		void Put(string id, string name, string value, double small, double top, params (string Id, double Value, double? Second)[] curves)
		{
			Part? p = _parts.FirstOrDefault(x => x.Id == id);
			if (p == null)
			{
				p = Make(id, name, top);
				_parts.Add(p);
				_left.Children.Add(p.Button);
			}
			p.Title.Text = name;
			p.Value.Text = known ? value : "";
			if (!known && id != "memory")
			{
				return;
			}
			p.Count = Math.Min(60, p.Count + 1);
			p.Small.Add(small);
			foreach ((string c, double v, double? second) in curves)
			{
				if (!p.Curves.TryGetValue(c, out (float[] Past, float[]? Second) had))
				{
					p.Curves[c] = had = (new float[60], second != null ? new float[60] : null);
				}
				Array.Copy(had.Past, 1, had.Past, 0, 59);
				had.Past[59] = (float)v;
				if (had.Second != null)
				{
					Array.Copy(had.Second, 1, had.Second, 0, 59);
					had.Second[59] = (float)(second ?? 0.0);
				}
			}
		}
		Put("cpu", "Processor", Pct(pc.Cpu) + (pc.Mhz > 0.0 ? "  ·  " + (pc.Mhz / 1000.0).ToString("0.00") + " GHz" : ""), pc.Cpu, 1.0, new[] { ("all", pc.Cpu, (double?)pc.Kernel) }.Concat(pc.Cores.Select((c, i) => ("core" + i, c, (double?)null))).ToArray());
		double used = pc.All > 0L ? (double)pc.Used / pc.All : 0.0;
		Put("memory", "Memory", Gb(pc.Used) + " of " + Gb(pc.All) + " GB  ·  " + Pct(used), used, 1.0, ("used", used, null));
		if (!known)
		{
			_parts[^1].Value.Text = Gb(pc.Used) + " of " + Gb(pc.All) + " GB";
		}
		foreach (PcMeter.Disk d in pc.Disks)
		{
			Put("disk" + d.Number, "Disk " + d.Number + (d.Letters.Length > 0 ? "  (" + d.Letters + ")" : ""), Pct(d.Busy) + "  ·  " + d.Kind, d.Busy, 1.0, ("busy", d.Busy, null), ("moved", d.ReadRate, d.WriteRate));
		}
		foreach (PcMeter.Wire n in pc.Wires)
		{
			Put("net" + n.Id, n.Name, "↓ " + PerfMonitor.Rate(n.DownRate) + "  ↑ " + PerfMonitor.Rate(n.UpRate), n.DownRate + n.UpRate, 0.0, ("moved", n.DownRate, n.UpRate));
		}
		// what was pulled out, and a card its driver no longer has
		foreach (string gone in _parts.Where(p => p.Id.StartsWith("net", StringComparison.Ordinal) ? pc.Wires.All(n => "net" + n.Id != p.Id) : p.Id.StartsWith("disk", StringComparison.Ordinal) ? pc.Disks.All(d => "disk" + d.Number != p.Id) : p.Id.StartsWith("gpu", StringComparison.Ordinal) && int.TryParse(p.Id.AsSpan(3), out int card) && card >= pc.Gpu.Cards.Count).Select(p => p.Id).ToList())
		{
			Part p = _parts.First(x => x.Id == gone);
			_parts.Remove(p);
			_left.Children.Remove(p.Button);
			_on = _on == gone ? "cpu" : _on;
		}
		for (int i = 0; i < pc.Gpu.Cards.Count; i++)
		{
			GpuMeter.Card g = pc.Gpu.Cards[i];
			Put("gpu" + i, pc.Gpu.Cards.Count == 1 ? "Graphics" : "Graphics " + i, Pct(g.Busy) + (g.Celsius > 0.0 ? "  ·  " + g.Celsius.ToString("0") + " °C" : ""), g.Busy, 1.0,
				new[] { ("busy", g.Busy, (double?)null), ("memory", g.Memory > 0L ? (double)g.Used / g.Memory : 0.0, null) }.Concat(g.Engines.Select(e => ("e:" + e.Key, e.Value, (double?)null))).ToArray());
		}
		Draw();
		W.TellFoot();
	}

	private static string Pct(double v) => (v * 100.0).ToString("0") + " %";

	private static string Gb(long v) => (v / 1073741824.0).ToString("0.0");

	private Part Make(string id, string name, double top)
	{
		Part p = new Part { Id = id, Name = name };
		Grid g = new Grid { Margin = new Thickness(10.0, 8.0, 10.0, 8.0) };
		g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56.0) });
		g.ColumnDefinitions.Add(new ColumnDefinition());
		p.Small = W.Curve(top);
		p.Small.Margin = new Thickness(0.0, 2.0, 10.0, 2.0);
		g.Children.Add(p.Small);
		StackPanel s = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
		p.Title = W.Text(name, 13.5, Pal.Ink);
		p.Value = W.Text("", 11.5, Pal.Ink2);
		s.Children.Add(p.Title);
		s.Children.Add(p.Value);
		SetColumn(s, 1);
		g.Children.Add(s);
		p.Button = W.Soft(g, name, delegate { _wanted = null; _on = id; Draw(); }, wide: true);
		p.Button.Height = 56.0;
		p.Button.Margin = new Thickness(4.0, 0.0, 6.0, 2.0);
		return p;
	}

	internal void Choose(string id)
	{
		_wanted = id;
		Draw();
	}

	private string? _wanted;   // what a tile or a menu asked for, maybe before the first reading; "net" is the first network

	private void Wanted4()
	{
		if (_wanted != null && _parts.Count > 0)
		{
			_on = (_parts.FirstOrDefault(p => p.Id == _wanted) ?? _parts.FirstOrDefault(p => p.Id.StartsWith(_wanted.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9'), StringComparison.Ordinal)))?.Id ?? _on;
			_wanted = null;
		}
	}

	// ---- the part that is chosen

	private void Draw()
	{
		Wanted4();
		Part? p = _parts.FirstOrDefault(x => x.Id == _on) ?? _parts.FirstOrDefault();
		if (p == null || _pc == null)
		{
			return;
		}
		foreach (Part x in _parts)
		{
			x.Button.Background = x == p ? Pal.Pressed : Brushes.Transparent;
		}
		_each.Visibility = p.Id == "cpu" ? Visibility.Visible : Visibility.Collapsed;
		_bar.Visibility = p.Id == "memory" ? Visibility.Visible : Visibility.Collapsed;
		_title.Text = p.Id.StartsWith("disk", StringComparison.Ordinal) || p.Id.StartsWith("net", StringComparison.Ordinal) ? p.Title.Text : p.Name;
		PcMeter pc = _pc;
		string layout = p.Id + (p.Id == "cpu" && _each.IsChecked == true ? "each" + pc.Cores.Length : "") + (p.Id.StartsWith("gpu", StringComparison.Ordinal) ? p.Curves.Count : 0);
		if (layout != _built)
		{
			_built = layout;
			Lay(p);
		}
		foreach (Curve c in _shown)
		{
			if (p.Curves.TryGetValue(c.Id, out (float[] Past, float[]? Second) had))
			{
				c.Line.Show(had.Past, p.Count, had.Second);
				if (c.Scale != null)
				{
					c.Top.Text = c.Scale(c.Line.Upper);
				}
			}
		}
		Facts(p, pc);
	}

	private void Lay(Part p)
	{
		_curves.Children.Clear();
		_shown.Clear();
		void Add(string id, string name, double top, Func<double, string>? scale, string right = "100 %")
		{
			Curve c = new Curve { Id = id, Scale = scale, Line = W.Curve(top) };
			c.Line.Lines = Pal.Separator;
			Grid g = new Grid { Margin = new Thickness(4.0, 0.0, 4.0, 6.0) };
			g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(18.0) });
			g.RowDefinitions.Add(new RowDefinition());
			c.Name = W.Text(name, 11.5, Pal.Ink2);
			g.Children.Add(c.Name);
			c.Top = W.Text(scale == null ? right : "", 11.5, Pal.Ink2);
			c.Top.HorizontalAlignment = HorizontalAlignment.Right;
			g.Children.Add(c.Top);
			Border b = new Border { Background = Pal.Sheet, BorderBrush = Pal.CardBorder, BorderThickness = new Thickness(1.0), CornerRadius = Look.SmallRadius, Child = c.Line, ClipToBounds = true };
			SetRow(b, 1);
			g.Children.Add(b);
			_curves.Children.Add(g);
			_shown.Add(c);
		}
		_curves.Columns = 1;
		_curves.Rows = 0;
		if (p.Id == "cpu")
		{
			if (_each.IsChecked == true)
			{
				int n = _pc?.Cores.Length ?? 0;   // (the curves themselves come with the second reading)
				_curves.Columns = n <= 4 ? 2 : n <= 16 ? 4 : n <= 36 ? 6 : 8;
				for (int i = 0; i < n; i++)
				{
					Add("core" + i, i.ToString(), 1.0, null, "");
				}
			}
			else
			{
				Add("all", "How busy it is  (thin line: Windows itself)", 1.0, null);
			}
		}
		else if (p.Id == "memory")
		{
			Add("used", "In use", 1.0, _ => _pc == null ? "" : Gb(_pc.All) + " GB");
		}
		else if (p.Id.StartsWith("disk", StringComparison.Ordinal))
		{
			_curves.Rows = 2;
			Add("busy", "Time it is busy", 1.0, null);
			Add("moved", "Read  (thin line: written)", 0.0, PerfMonitor.Rate);
		}
		else if (p.Id.StartsWith("net", StringComparison.Ordinal))
		{
			Add("moved", "Received  (thin line: sent)", 0.0, PerfMonitor.Rate);
		}
		else
		{
			// the engines that did something lately, and always 3D, copying and video
			string[] first = { "3D", "Copy", "Compute_0", "VideoDecode", "Video Decode 1", "Video Codec 0", "VideoEncode" };
			List<string> engines = p.Curves.Keys.Where(k => k.StartsWith("e:", StringComparison.Ordinal)).Select(k => k.Substring(2)).ToList();
			List<string> four = engines.OrderBy(e => Array.FindIndex(first, f => Same(f, e)) is int i && i >= 0 ? i : 99).ThenBy(e => e, StringComparer.Ordinal).Take(3).ToList();
			_curves.Columns = 2;
			foreach (string e in four)
			{
				Add("e:" + e, EngineName(e), 1.0, null);
			}
			Add("memory", "Its own memory", 1.0, _ => _pc != null && int.TryParse(p.Id.AsSpan(3), out int i) && i < _pc.Gpu.Cards.Count ? Gb(_pc.Gpu.Cards[i].Memory) + " GB" : "");
		}
	}

	private static bool Same(string a, string b) => a.Replace("_", "").Replace(" ", "").Equals(b.Replace("_", "").Replace(" ", ""), StringComparison.OrdinalIgnoreCase);

	private static string EngineName(string e) => Same(e, "3D") ? "3D" : Same(e, "Copy") ? "Copying" : Same(e, "Compute0") ? "Computing" : e.Contains("Decode", StringComparison.OrdinalIgnoreCase) ? "Video, playing" : e.Contains("Encode", StringComparison.OrdinalIgnoreCase) ? "Video, making" : e.Replace('_', ' ');

	// ---- the numbers below

	private string _factsFor = "";

	private readonly List<TextBlock> _bigValues = new List<TextBlock>();

	private readonly Dictionary<string, TextBlock> _smallValues = new Dictionary<string, TextBlock>();

	private void Facts(Part p, PcMeter pc)
	{
		List<(string, string)> big = new List<(string, string)>(), small = new List<(string, string)>();
		if (p.Id == "cpu")
		{
			_model.Text = pc.CpuName;
			TimeSpan up = TimeSpan.FromMilliseconds(Environment.TickCount64);
			big.AddRange(new[] { ("Busy", _reads > 1 ? Pct(pc.Cpu) : ""), ("Speed", (pc.Mhz / 1000.0).ToString("0.00") + " GHz"), ("Processes", pc.Processes.ToString("N0")), ("Threads", pc.Threads.ToString("N0")), ("Handles", pc.Handles.ToString("N0")), ("On for", up.TotalDays >= 1.0 ? $"{(int)up.TotalDays} d {up.Hours}:{up.Minutes:00}" : $"{up.Hours}:{up.Minutes:00}") });
			small.AddRange(new[] { ("Base speed", (pc.BaseMhz / 1000.0).ToString("0.00") + " GHz"), ("Cores", pc.Physical + (pc.Sockets > 1 ? " in " + pc.Sockets + " sockets" : "") + "  ·  " + pc.Logical + " threads"), ("Cache", "L1 " + Kb(pc.L1) + "  ·  L2 " + Kb(pc.L2) + "  ·  L3 " + Kb(pc.L3)), ("Virtual machines", pc.Virtual) });
		}
		else if (p.Id == "memory")
		{
			_model.Text = Gb(pc.Installed > 0L ? pc.Installed : pc.All) + " GB";
			_bar.Set(pc);
			big.AddRange(new[] { ("In use", Gb(pc.Used) + " GB"), ("Available", Gb(pc.All - pc.Used) + " GB"), ("Promised", Gb(pc.Committed) + " of " + Gb(pc.CommitLimit) + " GB"), ("Kept ready", Gb(pc.Standby + pc.Modified) + " GB") });
			small.AddRange(new[] { ("Modules", pc.Sticks), ("Kept back by hardware", pc.Installed > pc.All ? ActivityModel.Size(pc.Installed - pc.All) : ""), ("Kernel, can be paged", ActivityModel.Size(pc.Paged)), ("Kernel, stays in memory", ActivityModel.Size(pc.NonPaged)) });
		}
		else if (p.Id.StartsWith("disk", StringComparison.Ordinal) && pc.Disks.FirstOrDefault(d => "disk" + d.Number == p.Id) is PcMeter.Disk d)
		{
			_model.Text = d.Name;
			big.AddRange(new[] { ("Busy", Pct(d.Busy)), ("Answers in", d.AnswerMs.ToString(d.AnswerMs < 10.0 ? "0.00" : "0") + " ms"), ("Read", PerfMonitor.Rate(d.ReadRate)), ("Written", PerfMonitor.Rate(d.WriteRate)), ("Waiting", d.Queue.ToString("0")) });
			small.AddRange(new[] { ("Kind", d.Kind), ("Size", (d.Size / 1e9).ToString("N0") + " GB"), ("Drives", d.Letters) });
		}
		else if (p.Id.StartsWith("net", StringComparison.Ordinal) && pc.Wires.FirstOrDefault(n => "net" + n.Id == p.Id) is PcMeter.Wire n)
		{
			_model.Text = n.Card;
			big.AddRange(new[] { ("Received", PerfMonitor.Rate(n.DownRate)), ("Sent", PerfMonitor.Rate(n.UpRate)), ("Received so far", ActivityModel.Size(n.Down)), ("Sent so far", ActivityModel.Size(n.Up)) });
			small.AddRange(new[] { ("Kind", n.Kind), ("Speed of the link", n.Speed <= 0L ? "" : n.Speed >= 1000000000L ? (n.Speed / 1e9).ToString("0.#") + " Gbit/s" : (n.Speed / 1e6).ToString("0") + " Mbit/s"), ("IPv4", n.Address4), ("IPv6", n.Address6) });
		}
		else if (p.Id.StartsWith("gpu", StringComparison.Ordinal) && int.TryParse(p.Id.AsSpan(3), out int at) && at < pc.Gpu.Cards.Count)
		{
			GpuMeter.Card g = pc.Gpu.Cards[at];
			_model.Text = g.Name;
			big.AddRange(new[] { ("Busy", Pct(g.Busy)), ("Its own memory", Gb(g.Used) + " of " + Gb(g.Memory) + " GB"), ("Shared memory", Gb(g.SharedUsed) + " of " + Gb(g.Shared) + " GB"), ("Temperature", g.Celsius > 0.0 ? g.Celsius.ToString("0") + " °C" : "") });
			small.Add(("Driver", g.Driver));
		}
		big.RemoveAll(x => x.Item2.Length == 0);
		small.RemoveAll(x => x.Item2.Length == 0);
		string shape = p.Id + string.Join("|", big.Select(b => b.Item1)) + "#" + string.Join("|", small.Select(s => s.Item1));
		if (shape != _factsFor)
		{
			_factsFor = shape;
			_big.Children.Clear();
			_small.Children.Clear();
			_bigValues.Clear();
			_smallValues.Clear();
			foreach ((string name, _) in big)
			{
				StackPanel s = new StackPanel { Margin = new Thickness(0.0, 0.0, 28.0, 8.0) };
				s.Children.Add(W.Text(name, 11.5, Pal.Ink2));
				TextBlock v = W.Text("", 17.0, Pal.Ink, ActivityWindow.Semi);
				s.Children.Add(v);
				_bigValues.Add(v);
				_big.Children.Add(s);
			}
			foreach ((string name, _) in small)
			{
				DockPanel row = new DockPanel { Margin = new Thickness(0.0, 2.0, 0.0, 2.0) };
				TextBlock t = W.Text(name, 12.5, Pal.Ink2);
				t.Width = 170.0;
				DockPanel.SetDock(t, Dock.Left);
				row.Children.Add(t);
				row.Children.Add(_smallValues[name] = W.Text("", 12.5, Pal.Ink));
				_small.Children.Add(row);
			}
		}
		for (int i = 0; i < big.Count; i++)
		{
			_bigValues[i].Text = big[i].Item2;
		}
		foreach ((string name, string v) in small)
		{
			_smallValues[name].Text = v;
		}
	}

	private static string Kb(int bytes) => bytes >= 1048576 ? (bytes / 1048576.0).ToString("0.#") + " MB" : bytes / 1024 + " KB";

	internal override string Foot => _pc == null ? "" : _pc.Processes.ToString("N0") + " processes  ·  the last two minutes at most";

	internal override void End() => _pc?.Dispose();

	internal string QaOn => _on;

	internal string QaParts => string.Join(" | ", _parts.Select(p => p.Id + "=" + p.Value.Text));

	internal PcMeter? QaMeter => _pc;

	internal int QaCurves => _curves.Children.Count;

	// What the memory holds, from left to right: in use, changed but not written yet, kept ready, free.
	private sealed class MemoryBar : FrameworkElement
	{
		internal HubPalette Pal = null!;

		private double[] _shares = new double[4];

		internal void Set(PcMeter pc)
		{
			double all = Math.Max(1.0, pc.All);
			_shares = new[] { Math.Max(0.0, (pc.Used - pc.Modified) / all), pc.Modified / all, pc.Standby / all, pc.Free / all };
			ToolTip = "In use " + Gb(pc.Used - pc.Modified) + " GB  ·  to be written " + ActivityModel.Size(pc.Modified) + "  ·  kept ready " + Gb(pc.Standby) + " GB  ·  free " + ActivityModel.Size(pc.Free);
			AutomationProperties.SetName(this, (string)ToolTip);
			InvalidateVisual();
		}

		protected override void OnRender(DrawingContext dc)
		{
			double w = ActualWidth - 8.0, h = ActualHeight, r = Look.Premium ? 6.0 : 0.0;
			if (w < 20.0)
			{
				return;
			}
			dc.PushClip(new RectangleGeometry(new Rect(0.0, 0.0, w, h), r, r));
			dc.DrawRectangle(Pal.Card, null, new Rect(0.0, 0.0, w, h));
			Color c = (Pal.SliderFill as SolidColorBrush)?.Color ?? Pal.AccentColor;
			double x = 0.0;
			double[] strong = { 0.85, 0.55, 0.24, 0.0 };
			for (int i = 0; i < 4; i++)
			{
				double part = Math.Min(w - x, _shares[i] * w);
				if (part > 0.0)
				{
					SolidColorBrush b = new SolidColorBrush(c) { Opacity = strong[i] };
					b.Freeze();
					dc.DrawRectangle(b, null, new Rect(x, 0.0, part, h));
					x += part;
				}
			}
			dc.Pop();
		}
	}
}
