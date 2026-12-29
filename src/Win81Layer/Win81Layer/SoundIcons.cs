using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Path = System.Windows.Shapes.Path;

namespace Win81Layer;

// A small drawing for every kind of sound device, so that speakers, headphones and microphones are told apart at a glance.
// The kind comes from what Windows says about the device (its plug, its bus) and from its name; the user can choose another
// one, or a picture of their own. All are vectors on a grid of 24 with one line, a soft body and full details.
internal static class SoundIcons
{
	internal sealed record Kind(string Id, string Name, bool Input = false);

	internal static readonly Kind[] All =
	{
		new("speakers", "Speakers"), new("set21", "Speakers with a subwoofer"), new("s351", "Edifier S351DB"), new("soundbar", "Soundbar"),
		new("portable", "Portable speaker"), new("smart", "Smart speaker"), new("laptop", "Laptop"),
		new("headphones", "Headphones"), new("max", "AirPods Max"), new("headset", "Headset"), new("blackshark", "Razer BlackShark V2"),
		new("buds", "Earbuds"), new("stems", "AirPods"), new("wiredbuds", "Earphones with a cable"),
		new("monitor", "Monitor"), new("tv", "TV"), new("optical", "Optical output"), new("receiver", "Amplifier"), new("interface", "Audio interface"),
		new("phone", "Phone"), new("vr", "VR headset"), new("pad", "Controller"), new("virtual", "Virtual device"),
		new("mic", "Microphone", true), new("deskmic", "Desk microphone", true), new("seiren", "Razer Seiren Mini", true), new("studio", "Studio microphone", true),
		new("broadcast", "Broadcast microphone", true), new("handheld", "Hand microphone", true), new("webcam", "Webcam", true), new("jack", "Line in", true), new("laptopmic", "Laptop microphone", true),
	};

	// ----- which one

	// What of a name says what the thing is. The first that fits counts, so the closer ones stand first.
	private static readonly (string Words, string Kind)[] Names =
	{
		("s351db", "s351"), ("blackshark", "blackshark"), ("seiren mini|seiren v2 mini|seiren v3 mini", "seiren"),
		("airpods max", "max"), ("airpods", "stems"), ("homepod|echo dot|google home|nest mini|nest audio", "smart"),
		("stereo mix|what u hear|voicemeeter|vb-audio|cable input|cable output|virtual|steam streaming|sonar|krisp|blackhole|voicemod|nvidia broadcast", "virtual"),
		("oculus|quest|valve index|vive|rift|pimax", "vr"), ("dualsense|dualshock|wireless controller|xbox controller|gamepad", "pad"),
		("webcam|camera|c920|c922|c930|brio|facecam|kiyo|streamcam|lifecam", "webcam"),
		("soundbar|sound bar|sonos beam|sonos arc|sound blasterx katana", "soundbar"),
		("buds|earbuds|wf-1000|tws", "buds"), ("jbl flip|jbl charge|jbl go|jbl xtreme|soundlink|soundcore|megaboom|wonderboom|ue boom", "portable"),
		("scarlett|focusrite|goxlr|umc|audient|motu|volt 1|volt 2|steinberg|presonus|rodecaster|minifuse|ssl 2", "interface"),
		("receiver|avr-|denon|marantz|onkyo|yamaha rx|amplifier|topping|fiio|schiit|smsl", "receiver"),
		("bravia|qled|oled tv|smart tv|samsung tv|lg tv|[lg]", "tv"),
	};

	private static readonly (string Words, string Kind)[] Microphones =
	{
		("line in|line-in|εισοδος γραμμ|είσοδος γραμμ", "jack"), ("sm7|mv7|podmic|procaster|podcaster|re20", "broadcast"),
		("rode nt|at2020|at2035|wave:1|wave:3|wave 3|c414|c214|u87", "studio"),
		("yeti|snowball|seiren|quadcast|solocast|fifine|ampligame|gxt 232", "deskmic"),
		("headset|hands-free|handsfree|headphone|earphone|ακουστικ", "headset"),
	};

	// The plug, as Windows numbers it.
	private const int Plug_Speakers = 1, Plug_Line = 2, Plug_Headphones = 3, Plug_Headset = 5, Plug_Handset = 6, Plug_Optical = 8, Plug_Display = 9;

	internal static string Guess(string? name, int plug, string? bus, bool input, bool laptop)
	{
		string n = (name ?? "").ToLowerInvariant();
		static string? In(string n, (string Words, string Kind)[] list) => list.FirstOrDefault(l => l.Words.Split('|').Any(w => n.Contains(w, StringComparison.Ordinal))).Kind;
		if (In(n, Names) is string known)
		{
			return known;
		}
		if (input)
		{
			return In(n, Microphones) ?? (plug == Plug_Line ? "jack" : plug == Plug_Headset ? "headset" : laptop && (n.Contains("array") || bus is "INTELAUDIO" or "HDAUDIO") ? "laptopmic" : bus == "USB" ? "deskmic" : "mic");
		}
		bool blue = bus != null && bus.StartsWith("BTH", StringComparison.OrdinalIgnoreCase);
		if (plug == Plug_Headset || n.Contains("headset") || n.Contains("hands-free") || n.Contains("handsfree"))
		{
			return "headset";
		}
		if (plug == Plug_Headphones || n.Contains("headphone") || n.Contains("earphone") || n.Contains("ακουστικ"))
		{
			return "headphones";
		}
		if (plug == Plug_Display || n.Contains("hdmi") || n.Contains("displayport") || n.Contains("nvidia high definition audio") || n.Contains("amd high definition audio"))
		{
			return "monitor";
		}
		if (plug == Plug_Optical || n.Contains("digital output") || n.Contains("spdif") || n.Contains("s/pdif") || n.Contains("optical") || n.Contains("toslink"))
		{
			return "optical";
		}
		return plug == Plug_Handset ? "phone" : plug == Plug_Line ? "receiver" : blue ? "portable" : n.Contains("2.1") || n.Contains("subwoofer") ? "set21" : laptop && bus != "USB" ? "laptop" : "speakers";
	}

	private static bool? _laptop;

	private static bool Laptop => _laptop ??= System.Windows.Forms.SystemInformation.PowerStatus.BatteryChargeStatus is var b && b != System.Windows.Forms.BatteryChargeStatus.NoSystemBattery && b != System.Windows.Forms.BatteryChargeStatus.Unknown;

	internal static string Of(AudioDevice d, bool input) => Chosen(SettingsStore.FastSnapshot.SoundIcons, d.Id) ?? Guess(d.Name, d.Plug, d.Bus, input, Laptop);

	// ----- the user's choices: "device=kind" one after the other, a kind or "file:<picture>"

	internal static string? Chosen(string kept, string id)
	{
		foreach (string one in kept.Split('|'))
		{
			int at = one.IndexOf('=');
			if (at > 0 && one.AsSpan(0, at).Equals(id, StringComparison.OrdinalIgnoreCase))
			{
				string kind = one[(at + 1)..];
				return kind.StartsWith("file:", StringComparison.Ordinal) ? (File.Exists(kind[5..]) ? kind : null) : All.Any(k => k.Id == kind) ? kind : null;
			}
		}
		return null;
	}

	// null: the choice is taken back
	internal static string With(string kept, string id, string? kind)
	{
		IEnumerable<string> rest = kept.Split('|', StringSplitOptions.RemoveEmptyEntries).Where(o => !o.StartsWith(id + "=", StringComparison.OrdinalIgnoreCase));
		return string.Join("|", kind == null || kind.Contains('|') ? rest : rest.Append(id + "=" + kind));
	}

	internal static void Choose(string id, string? kind)
	{
		SettingsStore.Update(s => s.SoundIcons = With(s.SoundIcons, id, kind));
		SoundNow.Read();   // (the sign in the bar goes with it)
	}

	internal static string NameOf(string kind) => All.FirstOrDefault(k => k.Id == kind)?.Name ?? "Own picture";

	// From a maintenance command: part of the device's name and the kind ("auto": as Windows says).
	internal static string FromOutside(string part, string kind)
	{
		if (kind != "auto" && All.All(k => k.Id != kind))
		{
			return "no icon is called " + kind;
		}
		List<AudioDevice> them = AudioDevices.Enumerate(capture: false).Concat(AudioDevices.Enumerate(capture: true)).Where(d => d.Name.Contains(part, StringComparison.OrdinalIgnoreCase)).ToList();
		if (them.Count != 1)
		{
			return them.Count + " devices fit " + part;
		}
		Choose(them[0].Id, kind == "auto" ? null : kind);
		return them[0].Name + ": " + kind;
	}

	// ----- the drawings

	private readonly record struct Layer(string Data, double Fill, double Line, double Ink, bool Green);

	private static string N(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

	private static string E(double x, double y, double rx, double ry) => $"M{N(x - rx)},{N(y)} A{N(rx)},{N(ry)} 0 1 0 {N(x + rx)},{N(y)} A{N(rx)},{N(ry)} 0 1 0 {N(x - rx)},{N(y)} Z ";

	private static string C(double x, double y, double r) => E(x, y, r, r);

	private static string R(double x, double y, double w, double h, double r) => $"M{N(x + r)},{N(y)} H{N(x + w - r)} A{N(r)},{N(r)} 0 0 1 {N(x + w)},{N(y + r)} V{N(y + h - r)} A{N(r)},{N(r)} 0 0 1 {N(x + w - r)},{N(y + h)} H{N(x + r)} A{N(r)},{N(r)} 0 0 1 {N(x)},{N(y + h - r)} V{N(y + r)} A{N(r)},{N(r)} 0 0 1 {N(x + r)},{N(y)} Z ";

	private static Layer Full(string d, double ink = 1.0) => new(d, ink, 0.0, 0.0, false);

	private static Layer Line(string d, double w = 1.0, double ink = 1.0) => new(d, 0.0, w, ink, false);

	private static Layer Body(string d, double soft = 0.2) => new(d, soft, 1.0, 1.0, false);

	private static Layer Green(string d, double w) => new(d, 0.0, w, 1.0, true);

	private const string Sounding = "M8.6,9.5 L10,9.5 L11.8,7.9 L11.8,13.1 L10,11.5 L8.6,11.5 Z", Wave = "M13.7,9 C14.5,10 14.5,11 13.7,12", Band = "M4.5,14 L4.5,11.5 C4.5,7.2 7.9,4 12,4 C16.1,4 19.5,7.2 19.5,11.5 L19.5,14";

	private static Layer[] Layers(string kind) => kind switch
	{
		"set21" => new[]
		{
			Body(R(7.5, 9.5, 9, 10, 1.5) + R(1.5, 5.5, 4, 9, 1) + R(18.5, 5.5, 4, 9, 1)), Line(C(12, 14.5, 2.7)),
			Full(C(12, 14.5, 1) + C(3.5, 8, 0.7) + C(3.5, 11.6, 1.1) + C(20.5, 8, 0.7) + C(20.5, 11.6, 1.1)),
		},
		// from the front: the large square woofer with its silver middle, and a small box with two round drivers on each side
		"s351" => new[]
		{
			Body(R(7.5, 6.5, 9, 11, 0.6) + R(1.5, 9.5, 4, 8, 0.6) + R(18.5, 9.5, 4, 8, 0.6), 0.26),
			Line(C(12, 11.6, 3.4), 1.0, 0.95), Full(C(12, 11.6, 2.6), 0.3), Full(C(12, 11.6, 1.2)), Line("M11.2,16.3 L12.8,16.3", 0.7, 0.7),
			Full(C(3.5, 11.7, 1.1) + C(20.5, 11.7, 1.1), 0.45), Full(C(3.5, 11.7, 0.5) + C(20.5, 11.7, 0.5)), Line(C(3.5, 14.9, 1.2) + C(20.5, 14.9, 1.2), 0.6, 0.95), Full(C(3.5, 14.9, 0.6) + C(20.5, 14.9, 0.6)),
		},
		"soundbar" => new[] { Body(R(1.5, 9.5, 21, 5, 2)), Full(C(5.5, 12, 1.2) + C(18.5, 12, 1.2)), Line("M9.5,11.1 L14.5,11.1 M9.5,12.9 L14.5,12.9", 0.9, 0.8), Line("M4.5,16.5 L6.5,16.5 M17.5,16.5 L19.5,16.5") },
		"portable" => new[] { Body(R(2.5, 7.5, 19, 9, 4.5)), Line(C(6.9, 12, 2.1)), Full(C(6.9, 12, 0.8) + string.Concat(from y in new[] { 10.2, 12.0, 13.8 } from x in new[] { 11.5, 13.6, 15.7, 17.8 } select C(x, y, 0.55)), 0.9) },
		"smart" => new[] { Body("M4.5,12.2 C4.5,8 7.6,5.5 12,5.5 C16.4,5.5 19.5,8 19.5,12.2 C19.5,16.8 16.6,19.5 12,19.5 C7.4,19.5 4.5,16.8 4.5,12.2 Z"), Full(E(12, 7.4, 3.4, 1.1)), Line("M4.8,11.4 C8.4,14 15.6,14 19.2,11.4 M5.2,14.8 C8.6,17.2 15.4,17.2 18.8,14.8", 0.8, 0.6) },
		"laptop" => new[] { Body(R(4.5, 5.5, 15, 10, 1.2)), Line("M2.5,18.5 L21.5,18.5", 1.4), Full(Sounding), Line(Wave) },
		"laptopmic" => new[] { Body(R(4.5, 5.5, 15, 10, 1.2)), Line("M2.5,18.5 L21.5,18.5", 1.4), Full(R(11, 7, 2, 4, 1)), Line("M9.6,9.8 C9.6,13 14.4,13 14.4,9.8 M12,12.3 L12,13.8") },
		"headphones" => new[] { Line(Band, 1.4), Full(R(2.5, 12.5, 4.5, 7.5, 1.8) + R(17, 12.5, 4.5, 7.5, 1.8)) },
		"headset" => new[] { Line(Band.Replace("M4.5", "M4.5"), 1.4), Full(R(2.5, 11.5, 4.5, 7.5, 1.8) + R(17, 11.5, 4.5, 7.5, 1.8)), Line("M4.8,19 C4.9,21 6.6,21.6 9.4,21.4", 1.2), Full(E(11.1, 21.3, 1.8, 1.2)) },
		"max" => new[] { Line("M5.5,10.5 L5.5,8.5 C5.5,5 8.5,3.5 12,3.5 C15.5,3.5 18.5,5 18.5,8.5 L18.5,10.5", 1.3), Line("M7.4,7.6 C9,6 15,6 16.6,7.6", 1.0, 0.55), Body(R(2.5, 10.5, 6, 10, 2.6) + R(15.5, 10.5, 6, 10, 2.6), 0.3), Line("M8.5,12.8 L8.5,18.2 M15.5,12.8 L15.5,18.2", 1.6) },
		// thick padded band, thin wires that hold round bars at the outside of the ear cups, a foam ball on the arm, green cable
		"blackshark" => new[]
		{
			Line("M6.4,8 C7,4.7 9.1,3 12,3 C14.9,3 17,4.7 17.6,8", 2.5), Full(R(4.8, 7.4, 2.6, 2.6, 0.5) + R(16.6, 7.4, 2.6, 2.6, 0.5)),
			Line("M4.9,8.4 L2.6,9.8 L2.6,11 M19.1,8.4 L21.4,9.8 L21.4,11", 0.8), Line("M2.6,11 L2.6,15.6 M21.4,11 L21.4,15.6", 1.5),
			Body(R(4, 11, 3.9, 8.6, 1.9) + R(16.1, 11, 3.9, 8.6, 1.9), 0.4), Full(R(7.6, 11.3, 2, 8, 1) + R(14.4, 11.3, 2, 8, 1)),
			Line("M5.6,19.6 C5.7,21.6 7.2,22.1 9,21.8"), Full(E(11, 21.5, 2.1, 1.6)), Green("M7.8,9.4 C8.6,9.6 8.6,10.4 8,11 M16.2,9.4 C15.4,9.6 15.4,10.4 16,11", 0.9),
		},
		"buds" => new[] { Full(E(8.2, 5.6, 2.5, 3) + E(15.8, 5.6, 2.5, 3)), Body(R(3.5, 9.5, 17, 11, 4.5), 0.25), Line("M3.6,13.5 L20.4,13.5", 1.0, 0.8), Full(C(12, 16.6, 0.9)) },
		"stems" => new[] { Full(E(7.6, 7.4, 3.3, 3) + R(4.9, 7.4, 2.6, 12, 1.3) + E(16.4, 7.4, 3.3, 3) + R(16.5, 7.4, 2.6, 12, 1.3)) },
		"wiredbuds" => new[] { Full(C(6.5, 5.8, 2.4) + C(17.5, 5.8, 2.4)), Line("M6.8,7.5 L7.6,11.4 M17.2,7.5 L16.4,11.4", 1.8), Line("M7.7,11.8 C8.1,15.4 12,14.4 12,17.6 L12,22 M16.3,11.8 C15.9,15.4 12,14.4 12,17.6", 0.9) },
		"monitor" => new[] { Body(R(2.5, 4.5, 19, 12, 1.2)), Line("M12,16.5 L12,19.5 M8,19.5 L16,19.5", 1.2), Full(Sounding), Line(Wave) },
		"tv" => new[] { Body(R(1.5, 4.5, 21, 13, 0.7)), Line("M6.4,17.8 L5,20 M17.6,17.8 L19,20", 1.3), Full(Sounding), Line(Wave) },
		"optical" => new[] { Body("M6.5,5.5 L17.5,5.5 L20.5,8.5 L20.5,18.5 L3.5,18.5 L3.5,8.5 Z"), Line(C(12, 12.3, 3.2)), Full(C(12, 12.3, 1.4)) },
		"receiver" => new[] { Body(R(1.5, 7.5, 21, 9, 1)), Line(C(17.5, 12, 2.5)), Line("M17.5,12 L18.9,10.6"), Full(R(4.5, 9.4, 8.5, 2.4, 0.4), 0.85), Line("M5,14.3 L6.4,14.3 M8,14.3 L9.4,14.3 M11,14.3 L12.4,14.3"), Line("M4,18 L6,18 M18,18 L20,18", 1.2) },
		"interface" => new[] { Body(R(2.5, 6.5, 19, 11, 1.5)), Line(C(6.6, 12, 1.9) + C(11.6, 12, 1.9)), Full(C(6.6, 12, 0.7) + C(11.6, 12, 0.7) + C(17.4, 12, 2.2)) },
		"phone" => new[] { Body(R(7.5, 2.5, 9, 19, 2)), Line("M10.8,4.9 L13.2,4.9"), Line("M10.4,10.4 C11.5,11.5 11.5,13.5 10.4,14.6 M12.6,8.9 C14.4,10.9 14.4,14.1 12.6,16.1") },
		"vr" => new[] { Body("M3.5,9.5 C3.5,8 4.5,7.5 6,7.5 L18,7.5 C19.5,7.5 20.5,8 20.5,9.5 L20.5,14.5 C20.5,16 19.5,16.5 18,16.5 L15,16.5 C13.8,16.5 13.4,14.8 12,14.8 C10.6,14.8 10.2,16.5 9,16.5 L6,16.5 C4.5,16.5 3.5,16 3.5,14.5 Z", 0.35), Line("M3.4,10.4 L1.4,9.4 M20.6,10.4 L22.6,9.4", 1.4), Line("M6.5,10.5 L9.5,10.5", 1.0, 0.8) },
		"pad" => new[] { Body("M7.5,7.5 L16.5,7.5 C19.5,7.5 20.6,10 21.3,13.6 C21.9,16.6 21.2,18.3 19.6,18.3 C17.6,18.3 17,15.6 15.2,15.6 L8.8,15.6 C7,15.6 6.4,18.3 4.4,18.3 C2.8,18.3 2.1,16.6 2.7,13.6 C3.4,10 4.5,7.5 7.5,7.5 Z"), Line("M8,10 L8,13 M6.5,11.5 L9.5,11.5", 1.2), Full(C(15.2, 12.5, 0.9) + C(17.3, 10.6, 0.9)) },
		"virtual" => new[] { Line("M4.5,10.5 L4.5,13.5 M8.2,7.5 L8.2,16.5 M12,4.5 L12,19.5 M15.8,8.5 L15.8,15.5 M19.5,10.5 L19.5,13.5", 1.7) },
		"mic" => new[] { Body(R(8.5, 2.5, 7, 12, 3.5), 0.3), Line("M5.5,11 C5.5,15 8,17.5 12,17.5 C16,17.5 18.5,15 18.5,11 M12,17.5 L12,20.5 M8.5,20.5 L15.5,20.5", 1.2) },
		"deskmic" => new[] { Body(R(8.5, 2.5, 7, 12, 2.2)), Line("M10,5 L14,5 M10,7 L14,7 M10,9 L14,9", 0.9, 0.85), Line("M12,14.5 L12,19", 1.8), Line("M7.5,20.2 L16.5,20.2", 2.0) },
		// a capsule, its upper half all fine holes and its lower half smooth, on a thin leg with a joint and a flat round foot
		"seiren" => new[]
		{
			Body(R(8, 0.6, 8, 14, 4), 0.14), Full("M8,7.8 L16,7.8 L16,10.6 C16,12.8 14.2,14.6 12,14.6 C9.8,14.6 8,12.8 8,10.6 Z", 0.9),
			Full(string.Concat(from r in new[] { (Y: 2.4, X: new[] { 10.9, 13.1 }), (Y: 4.0, X: new[] { 9.8, 11.27, 12.73, 14.2 }), (Y: 5.7, X: new[] { 9.8, 11.27, 12.73, 14.2 }) } from x in r.X select C(x, r.Y, 0.48)), 0.95),
			Full(R(11, 14.6, 2, 3.2, 0.3), 0.75), Full(R(10.4, 17.9, 3.2, 1.7, 0.5)), Body(E(12, 21.2, 6.4, 1.8), 0.45),
		},
		"studio" => new[] { Body(R(12.5, 3.5, 7, 13, 2.6)), Line("M13,8.5 L19,8.5"), Line("M14.7,5.8 L14.7,7 M17.3,5.8 L17.3,7", 0.9, 0.8), Line("M12.3,12.5 L8.8,12.5 L4.2,20.4", 1.4), Line("M2,20.5 L7,20.5", 1.8) },
		"broadcast" => new[] { Body(R(9.5, 6.5, 12, 6, 1)), Full(R(2.5, 5.8, 8.5, 7.4, 3)), Line("M16,12.5 L16,16 L12,20", 1.4), Line("M8.5,20.5 L15.5,20.5", 1.8) },
		"handheld" => new[] { Body(C(16.2, 7.4, 4.3), 0.3), Line("M13.4,4.8 L19,10.4 M15.4,3.6 L20,8.2 M12.4,7 L16.6,11.2", 0.7, 0.7), Full("M11.7,9.4 L14.3,12 L6.8,20.1 C5.4,21.4 2.7,18.8 4,17.4 Z") },
		"webcam" => new[] { Body(R(4.5, 4.5, 15, 10, 5)), Line(C(12, 9.5, 3)), Full(C(12, 9.5, 1.3) + C(16.9, 9.5, 0.6)), Line("M12,14.5 L12,17 M7.5,19.5 C8,17.7 10,17 12,17 C14,17 16,17.7 16.5,19.5 Z", 1.2) },
		"jack" => new[] { Full(R(10.9, 2, 2.2, 2.4, 1.1) + R(10.7, 5, 2.6, 2, 0.2) + R(10.7, 7.6, 2.6, 3.6, 0.2)), Body(R(8.5, 11.5, 7, 6, 1.2), 0.3), Line("M12,17.8 L12,22", 1.7) },
		_ => new[] { Body(R(3.5, 4.5, 7, 15, 1.5) + R(13.5, 4.5, 7, 15, 1.5)), Full(C(7, 8, 1.2) + C(17, 8, 1.2)), Line(C(7, 14, 2.4) + C(17, 14, 2.4)), Full(C(7, 14, 0.8) + C(17, 14, 0.8)) },
	};

	private static readonly Dictionary<string, (Geometry Shape, Layer Of)[]> Ready = new();

	private static readonly Brush Lime = Frozen(Color.FromRgb(0x44, 0xD6, 0x2C));

	private static Brush Frozen(Color c)
	{
		SolidColorBrush b = new SolidColorBrush(c);
		b.Freeze();
		return b;
	}

	// ink: a brush, or the name of one in the resources of where it will stand (then it follows a change of the look).
	internal static FrameworkElement Draw(string kind, double size, object ink)
	{
		if (kind.StartsWith("file:", StringComparison.Ordinal))
		{
			if (Picture(kind[5..]) is ImageSource own)
			{
				Image image = new Image { Source = own, Width = size, Height = size, Stretch = Stretch.Uniform, IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
				RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
				return image;
			}
			kind = "speakers";
		}
		if (!Ready.TryGetValue(kind, out (Geometry Shape, Layer Of)[]? layers))
		{
			Ready[kind] = layers = Layers(kind).Select(l =>
			{
				Geometry g = Geometry.Parse(l.Data);
				if (l.Fill > 0.0 && g is StreamGeometry s)
				{
					s = s.Clone();
					s.FillRule = FillRule.Nonzero;   // (parts that lie on each other are one)
					g = s;
				}
				g.Freeze();
				return (g, l);
			}).ToArray();
		}
		Canvas canvas = new Canvas { Width = 24.0, Height = 24.0 };
		foreach ((Geometry shape, Layer l) in layers)
		{
			if (l.Fill > 0.0)
			{
				canvas.Children.Add(Inked(new Path { Data = shape, Opacity = l.Fill }, Shape.FillProperty, ink));
			}
			if (l.Line > 0.0)
			{
				Path line = new Path { Data = shape, Opacity = l.Ink, StrokeThickness = l.Line, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
				canvas.Children.Add(l.Green ? Inked(line, Shape.StrokeProperty, Lime) : Inked(line, Shape.StrokeProperty, ink));
			}
		}
		return new Viewbox { Width = size, Height = size, Stretch = Stretch.Uniform, IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, UseLayoutRounding = true, Child = canvas };
	}

	private static Path Inked(Path p, DependencyProperty what, object ink)
	{
		if (ink is string name)
		{
			p.SetResourceReference(what, name);
		}
		else
		{
			p.SetValue(what, ink);
		}
		return p;
	}

	private static (string File, ImageSource? Image) _picture;

	private static ImageSource? Picture(string file)
	{
		if (_picture.File == file)
		{
			return _picture.Image;
		}
		ImageSource? image = null;
		try
		{
			BitmapImage b = new BitmapImage();
			b.BeginInit();
			b.CacheOption = BitmapCacheOption.OnLoad;
			b.DecodePixelHeight = 64;
			b.UriSource = new Uri(file);
			b.EndInit();
			b.Freeze();
			image = b;
		}
		catch (Exception ex)
		{
			Logger.Log("Sound icon: " + ex.Message);
		}
		_picture = (file, image);
		return image;
	}
}
