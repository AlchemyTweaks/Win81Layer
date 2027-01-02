using System;
using System.Collections.Generic;
using System.Linq;

#nullable enable annotations

namespace Win81Layer;

internal enum HubRowKind
{
	Toggle,
	Choice,
	Slider,
	Segmented,
	DeviceList,
	DrillIn,
	Link,
	Info,
	Button,
	Custom
}

// A page of PC Settings: its sidebar entry (group, glyph, mini-tile colour) and its names. Group 0 = not in the sidebar
// (the account page has its own row, drill-in pages belong to their parent).
internal sealed record HubPage(string Id, string Title, string TitleEl, int Group, char Glyph, string Tile, string Keywords, string? Parent = null)
{
	// Short names the page is known by ("Power", "Οθόνη", "Taskbar"): ranked as names, never shown.
	internal string[] Aliases { get; init; } = Array.Empty<string>();
}

// One row of a page: what search, Favourites and the journal know about it. Link: the Windows page or applet the row
// opens (a link row), or the Windows page that holds the same setting (search folds that page's index hit into the row).
internal sealed record HubRow(string Id, string Page, string Card, string Title, string TitleEl, string Keywords, HubRowKind Kind, LinkSpec? Link = null)
{
	// Other names the setting is known by ("Mouse speed", "Ταχύτητα ποντικιού"): ranked as names, never shown.
	internal string[] Aliases { get; init; } = Array.Empty<string>();
}

// The one catalog of PC Settings, built the first time a window opens and kept (about 60 KB, nothing in it runs). It feeds
// the sidebar, the page builders (titles), search and the old-name aliases. Windows' own pages are not copied in: they
// come from SystemSearchIndex.
internal static class HubCatalog
{
	private static IReadOnlyList<HubPage>? _pages;

	private static IReadOnlyList<HubRow>? _rows;

	private static Dictionary<string, HubPage>? _pageById;

	private static Dictionary<string, HubRow>? _rowById;

	internal static IReadOnlyList<HubPage> Pages
	{
		get
		{
			Ensure();
			return _pages!;
		}
	}

	internal static IReadOnlyList<HubRow> Rows
	{
		get
		{
			Ensure();
			return _rows!;
		}
	}

	internal static HubPage? Page(string id)
	{
		Ensure();
		return id != null && _pageById!.TryGetValue(id, out HubPage? p) ? p : null;
	}

	internal static HubRow? Row(string id)
	{
		Ensure();
		return id != null && _rowById!.TryGetValue(id, out HubRow? r) ? r : null;
	}

	// The row's title (the id itself when it is not catalogued, which QA reports).
	internal static string Title(string rowId) => ShellStyle.Words(Row(rowId)?.Title ?? rowId);

	private static readonly object Gate = new object();

	private static void Ensure()
	{
		if (_rows != null)
		{
			return;
		}
		lock (Gate)
		{
			if (_rows != null)
			{
				return;
			}
			List<HubPage> pages = BuildPages().Select(WithPageAliases).ToList();
			List<HubRow> rows = BuildRows().Select(WithAliases).ToList();
			_pageById = pages.ToDictionary((HubPage p) => p.Id, StringComparer.OrdinalIgnoreCase);
			_rowById = rows.ToDictionary((HubRow r) => r.Id, StringComparer.OrdinalIgnoreCase);
			_pages = pages;
			_rows = rows;
		}
	}

	// ---- Old names --------------------------------------------------------------------------------------------------

	// Every category and sub-page name of the earlier PC Settings, so OpenCategory/Nav callers and old QA keep working.
	private static readonly Dictionary<string, string> Aliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
	{
		["PC & devices"] = "home",
		["Launcher"] = "launcher",
		["Desktop composition"] = "appearance/frames",
		["Accounts"] = "account",
		["OneDrive"] = "home",
		["Search and apps"] = "apps",
		["Privacy"] = "privacy",
		["Network"] = "network",
		["Time and language"] = "time",
		["Ease of Access"] = "accessibility",
		["Update and recovery"] = "about",
		["Control Panel"] = "tools",
		["Performance tools"] = "tools",
		["Experiments"] = "launcher/experiments",
		["Display"] = "displays",
		["Power & sleep"] = "power",
		["PC info"] = "about",
		["Lock screen"] = "appearance",
		["Start screen"] = "start",
		["Account picture"] = "account",
		["Notifications"] = "notifications",
		["Appearance"] = "appearance",
		["Pointers"] = "appearance/pointers"
	};

	// An old name, a page id ("mouse", "appearance/pointers") or a row id ("mouse.speed": its page) -> a page id; null
	// when it names nothing.
	internal static string? Resolve(string? name)
	{
		if (string.IsNullOrWhiteSpace(name))
		{
			return null;
		}
		Ensure();
		string n = name.Trim();
		if (Aliases.TryGetValue(n, out string? alias))
		{
			return alias;
		}
		if (_pageById!.ContainsKey(n))
		{
			return _pageById[n].Id;
		}
		if (_rowById!.TryGetValue(n, out HubRow? row))
		{
			return row.Page;
		}
		return null;
	}

	internal static IEnumerable<string> AliasNames => Aliases.Keys;

	internal static string AliasTarget(string name) => Aliases[name];

	// "win81:pcsettings?page=mouse&row=mouse.speed" -> ("mouse", "mouse.speed"); unknown values are dropped.
	internal static (string? Page, string? Row) ParseUri(string? uri)
	{
		if (string.IsNullOrEmpty(uri))
		{
			return (null, null);
		}
		int q = uri.IndexOf('?');
		if (q < 0)
		{
			return (null, null);
		}
		string? page = null;
		string? row = null;
		foreach (string part in uri.Substring(q + 1).Split('&', StringSplitOptions.RemoveEmptyEntries))
		{
			int eq = part.IndexOf('=');
			if (eq <= 0)
			{
				continue;
			}
			string key = part.Substring(0, eq).Trim();
			string value = Uri.UnescapeDataString(part.Substring(eq + 1).Trim());
			if (key.Equals("page", StringComparison.OrdinalIgnoreCase))
			{
				page = Resolve(value);
			}
			else if (key.Equals("row", StringComparison.OrdinalIgnoreCase) && Row(value) != null)
			{
				row = Row(value)!.Id;
			}
		}
		if (row != null && page == null)
		{
			page = Row(row)!.Page;
		}
		return (page, row);
	}

	// ---- Pages ------------------------------------------------------------------------------------------------------

	internal const string LauncherTile = "accent";

	private static List<HubPage> BuildPages()
	{
		return new List<HubPage>
		{
			new HubPage("account", "Account", "Λογαριασμός", 0, '', "#0072C6", "user account picture sign in profile|χρήστης λογαριασμός εικόνα σύνδεση προφίλ"),
			new HubPage("home", "Home", "Αρχική", 1, '', "#0072C6", "start overview quick|αρχική επισκόπηση γρήγορα"),
			new HubPage("recent", "Recent changes", "Πρόσφατες αλλαγές", 1, '', "#5A5A5A", "history undo changes|ιστορικό αναίρεση αλλαγές"),
			new HubPage("network", "Wi-Fi & network", "Wi-Fi και δίκτυο", 2, '', "#0086B3", "internet ethernet wireless lan connection ip|ίντερνετ διαδίκτυο ασύρματο σύνδεση δίκτυο"),
			new HubPage("devices", "Bluetooth & devices", "Bluetooth και συσκευές", 2, '', "#7436D6", "printers usb hardware peripherals|εκτυπωτές συσκευές υλικό περιφερειακά"),
			new HubPage("sound", "Sound", "Ήχος", 3, '', "#D24726", "audio volume speakers headphones microphone|ήχος ένταση ηχεία ακουστικά μικρόφωνο"),
			new HubPage("sound/apps", "App volume", "Ένταση εφαρμογών", 0, '', "#D24726", "mixer per app volume|μίκτης ένταση εφαρμογής", "sound"),
			new HubPage("displays", "Displays", "Οθόνες", 3, '', "#007EE5", "monitor screen brightness resolution|οθόνη φωτεινότητα ανάλυση"),
			new HubPage("displays/evening", "Evening light", "Βραδινό φως", 0, '\uE706', "#007EE5", "warm screen blue light flux night colour temperature kelvin sunset|ζεστή οθόνη μπλε φως νύχτα ηλιοβασίλεμα", "displays"),
			new HubPage("power", "Power & sleep", "Παροχή ενέργειας και αναστολή", 3, '', "#00A300", "battery energy timeout shutdown|μπαταρία ενέργεια τερματισμός αναστολή"),
			new HubPage("power/plans", "Power plans", "Σχέδια παροχής ενέργειας", 0, '', "#00A300", "all plans schemes|όλα τα σχέδια", "power"),
			new HubPage("mouse", "Mouse", "Ποντίκι", 3, '', "#3A5FC4", "pointer cursor click wheel scroll|δείκτης κέρσορας κλικ ροδέλα κύλιση"),
			new HubPage("keyboard", "Keyboard", "Πληκτρολόγιο", 3, '', "#6430D2", "typing keys repeat layout language|πληκτρολόγηση πλήκτρα επανάληψη διάταξη γλώσσα"),
			new HubPage("touchpad", "Touchpad & pen", "Επιφάνεια αφής και πένα", 3, '', "#3A5FC4", "trackpad touch pen stylus|αφή πένα γραφίδα"),
			new HubPage("appearance", "Appearance", "Εμφάνιση", 4, '', "#C72382", "theme colour color look accent wallpaper dark light|θέμα χρώμα εμφάνιση ταπετσαρία σκούρο φωτεινό"),
			new HubPage("appearance/pictures", "Desktop pictures", "Εικόνες επιφάνειας εργασίας", 0, '', "#C72382", "wallpaper background gallery picture art|ταπετσαρία φόντο εικόνα συλλογή", "appearance"),
			new HubPage("appearance/pointers", "Pointers", "Δείκτες", 0, '', "#C72382", "cursor pointer scheme alchemy|δείκτης κέρσορας", "appearance"),
			new HubPage("appearance/frames", "Window frames", "Πλαίσια παραθύρων", 0, '', "#C72382", "composition aero glass transparency shadows|σύνθεση διαφάνεια σκιές", "appearance"),
			new HubPage("appearance/colors", "Colours and ready looks", "Χρώματα και έτοιμα στυλ", 0, '\uE790', "#C72382", "colour color theme preset palette graphite midnight alchemy forest burgundy plum steel minimal|χρώματα θέμα παλέτα έτοιμα στυλ", "appearance"),
			new HubPage("appearance/rest", "Dark rest options", "Επιλογές σκοτεινής ξεκούρασης", 0, '', "#C72382", "dark rest night calm dim wallpaper|σκοτεινή ξεκούραση νύχτα ήρεμο θαμπό ταπετσαρία", "appearance"),
			new HubPage("taskbar", "Desktop & taskbar", "Επιφάνεια εργασίας και γραμμή εργασιών", 4, '', "#008299", "taskbar corners edges hot corners charms|γραμμή εργασιών γωνίες άκρες", null),
			new HubPage("start", "Start & search", "Έναρξη και αναζήτηση", 4, '', "#00897B", "start menu tiles live tiles search weather|μενού έναρξη πλακίδια αναζήτηση καιρός"),
			new HubPage("files", "Files", "Αρχεία", 4, '\uE8B7', "#2F6FA8", "file explorer folders finder windows own native tabs explorer|αρχεία φάκελοι εξερεύνηση αρχείων παράθυρα καρτέλες"),
			new HubPage("programs", "Built-in programs", "Ενσωματωμένα προγράμματα", 4, '\uE7B8', "#4C6A92", "own apps notepad calculator photos media player registry group policy run winver task manager tools|δικά μας προγράμματα σημειωματάριο αριθμομηχανή φωτογραφίες αναπαραγωγή μητρώο πολιτικές εκτέλεση εργαλεία"),
			new HubPage("programs/show", "For presentations", "Για παρουσιάσεις", 0, '\uE786', "#4C6A92", "presentation zoom magnify draw annotate pen arrow screen break timer countdown whiteboard board spotlight zoomit|παρουσίαση μεγέθυνση σχεδίαση στην οθόνη διάλειμμα χρονόμετρο πίνακας", "programs"),
			new HubPage("habits", "Adapts to you", "Προσαρμογή σε εσάς", 4, '\uE945', "#8A5A2B", "learn habits usage suggestions arrange pins by use personal smart|συνήθειες χρήση προτάσεις τακτοποίηση μαθαίνει προσαρμογή"),
			new HubPage("modes", "Focus and modes", "Συγκέντρωση και λειτουργίες", 4, '\uE7B3', "#6852C4", "focus study pomodoro sleep bedtime wind down recording do not disturb dim timer|συγκέντρωση μελέτη διάβασμα ύπνος εγγραφή μην ενοχλείτε χρονόμετρο"),
			new HubPage("slipstream", Slipstream.Name, Slipstream.Name, 4, '\uE7FC', "#3F6B4F", "game mode gaming fps performance speed ram memory light lite battery task manager activity|παιχνίδια παιχνίδι απόδοση ταχύτητα μνήμη ελαφρύ μπαταρία διαχείριση εργασιών"),
			new HubPage("taskbar/icons", "App icons beside the clock", "Εικονίδια δίπλα στο ρολόι", 0, '\uE71D', "#008299", "tray notification area icons hidden arrow|εικονίδια ειδοποίηση περιοχή βέλος", "taskbar"),
			new HubPage("notifications", "Notifications", "Ειδοποιήσεις", 5, '', "#CF2056", "notification toast banners alerts do not disturb quiet list own|ειδοποιήσεις μηνύματα μην ενοχλείτε ησυχία λίστα δικές μας"),
			new HubPage("notifications/programs", "Programs that notify", "Προγράμματα που ειδοποιούν", 0, '\uEA8F', "#CF2056", "per app banner list off sound hide words|ανά εφαρμογή λίστα ήχος απόκρυψη", "notifications"),
			new HubPage("notifications/through", "Always let through", "Περνούν πάντα", 0, '\uEA8F', "#CF2056", "important priority people quiet|σημαντικά προτεραιότητα άτομα ησυχία", "notifications"),
			new HubPage("notifications/more", "More about notifications", "Περισσότερα για ειδοποιήσεις", 0, '\uEA8F', "#CF2056", "codes together hide words muted count|κωδικοί μαζί απόκρυψη σίγαση αριθμός", "notifications"),
			new HubPage("accessibility", "Accessibility", "Προσβασιμότητα", 5, '', "#0063B1", "ease of access narrator magnifier contrast|ευκολία πρόσβασης αφηγητής μεγεθυντικός αντίθεση"),
			new HubPage("time", "Time & language", "Ώρα και γλώσσα", 5, '', "#1E7145", "clock date region format language|ρολόι ημερομηνία περιοχή μορφή γλώσσα"),
			new HubPage("apps", "Apps", "Εφαρμογές", 5, '', "#A20025", "programs default apps startup uninstall|προγράμματα προεπιλεγμένες εκκίνηση απεγκατάσταση"),
			new HubPage("privacy", "Privacy & security", "Απόρρητο και ασφάλεια", 5, '', "#2E3B4E", "permissions camera microphone location|απόρρητο ασφάλεια δικαιώματα κάμερα"),
			new HubPage("privacy/defender", "Defender", "Defender", 0, '\uE83D', "#2E3B4E", "antivirus exclusions left out checks virus guard|εξαιρέσεις αντιικό ιοί", "privacy"),
			new HubPage("about", "About this PC", "Πληροφορίες υπολογιστή", 5, '', "#4A5459", "system specs storage update recovery|σύστημα προδιαγραφές αποθήκευση ενημέρωση ανάκτηση"),
			new HubPage("launcher", "Launcher", "Εκκινητής", 6, '', LauncherTile, "alchemy shell launcher startup profile|κέλυφος εκκίνηση προφίλ"),
			new HubPage("launcher/experiments", "Experiments", "Πειράματα", 0, '', LauncherTile, "experimental allowlist|πειραματικά", "launcher"),
			new HubPage("launcher/safety", "Safety", "Ασφάλεια και διάσωση", 0, '', LauncherTile, "rescue black screen recovery restore point safe mode winre|διάσωση μαύρη οθόνη ανάκτηση σημείο επαναφοράς ασφάλεια", "launcher"),
			new HubPage("launcher/diagnostics", "Diagnostics", "Διαγνωστικά", 0, '', LauncherTile, "dwm telemetry status|διαγνωστικά κατάσταση", "launcher"),
			new HubPage("tools", "Control Panel & tools", "Πίνακας Ελέγχου και εργαλεία", 6, '', "#5A5A5A", "control panel administrative tools performance|πίνακας ελέγχου εργαλεία διαχείρισης απόδοση"),
			// Fix a problem: drill-ins of Home, named the way people describe the problem (search lists them in a group of
			// their own, after the top hit).
			new HubPage("fix/sound", "No sound", "Δεν ακούγεται ήχος", 0, '', "#D24726", "no sound silent muted speakers not working audio problem|χωρίς ήχο σίγαση ηχεία δεν δουλεύει πρόβλημα ήχου", "home"),
			new HubPage("fix/mouse", "Mouse too fast or slow", "Το ποντίκι κινείται πολύ γρήγορα ή αργά", 0, '', "#3A5FC4", "pointer sensitivity acceleration gaming problem|ευαισθησία επιτάχυνση παιχνίδια πρόβλημα", "home"),
			new HubPage("fix/doubleclick", "Double-click not working", "Δεν πιάνει το διπλό πάτημα", 0, '', "#3A5FC4", "double click opens slow fast problem|διπλό κλικ δεν ανοίγει πρόβλημα", "home"),
			new HubPage("fix/typing", "Wrong language or doubled letters", "Λάθος γλώσσα ή διπλά γράμματα", 0, '', "#6430D2", "typing wrong layout greek english repeated keys letters problem|πληκτρολόγηση διάταξη ελληνικά αγγλικά επαναλαμβανόμενα πλήκτρα πρόβλημα", "home"),
			new HubPage("fix/screen", "Screen too bright or eyes tired", "Πολύ φωτεινή οθόνη ή κουρασμένα μάτια", 0, '', "#007EE5", "brightness glare eye strain night dark problem|φωτεινότητα θάμπωμα μάτια νύχτα σκοτεινό πρόβλημα", "home"),
			new HubPage("fix/timeout", "Screen turns off too soon", "Η οθόνη σβήνει πολύ νωρίς", 0, '', "#00A300", "screen timeout display off sleep problem|λήξη χρόνου οθόνη σβήνει αναστολή πρόβλημα", "home")
		};
	}

	// Rows the Windows 7 Start menu lists in its PC settings group: a row with a control of its own (toggle, choice,
	// slider, segments, device list), not the Quick card's copies on Home, and not one that needs hardware or a page this
	// PC may not have (left out while the capabilities are not known).
	internal static bool StartSearchable(HubRow r, HubCaps? caps)
	{
		if (r.Kind is not (HubRowKind.Toggle or HubRowKind.Choice or HubRowKind.Slider or HubRowKind.Segmented or HubRowKind.DeviceList))
		{
			return false;
		}
		if (r.Page is "home" or "recent" or "touchpad" || r.Page.StartsWith("fix/", StringComparison.Ordinal))
		{
			return false;
		}
		return RowAvailable(r, caps, needControl: true);
	}

	// Whether a row is on its page on this PC: rows that need hardware (Wi-Fi, Bluetooth, radios, a battery, sleep, the
	// power buttons, a digitizer) only with that hardware, the power rows only while their Windows page or Control Panel
	// item can be reached. One predicate for the page builders' gating, hub search, the Windows 7 Start menu's PC settings
	// group and Setups. While the capabilities are not known, rows that need hardware are left out (as the pages do).
	// needControl: the row must have its own control (Sleep after is an info row on a PC without sleep).
	internal static bool RowAvailable(HubRow r, HubCaps? caps, bool needControl = false)
	{
		bool power = caps == null || caps.PageAvailable("powersleep") || caps.CplAllowed("powercfg.cpl");
		return r.Id switch
		{
			// on their page only at times: the search leads to the row they come under
			"modes.today" or "modes.work" or "modes.rest" or "modes.rounds" or "modes.longrest" or "modes.sound" or "modes.all" or "modes.from" or "modes.until" or "evening.off" or "evening.from" or "evening.to" or "programs.askapp" or "defender.all" or "notifications.quietend" or "notifications.hoursfrom" or "notifications.hoursto" => false,
			"notifications.state" or "notifications.center" => !PcSettingsWindow.NoticesOurs,   // (only while Windows shows them)
			"home.wifi" or "network.wifitoggle" => caps?.HasWifi == true,
			"network.wifi" => caps == null || caps.HasWifi,
			"network.allwireless" => caps?.HasRadios == true,
			"devices.bttoggle" or "devices.paired" or "devices.bluetooth" => caps?.HasBluetooth == true,
			"devices.pen" => caps?.Digitizer == true,
			"power.screen" => power,
			"power.screen.dc" => power && caps?.HasBattery == true,
			"power.sleep" => power && (!needControl || caps?.SleepAllowed == true),
			"power.sleep.dc" => power && caps?.HasBattery == true && caps.SleepAllowed,
			"power.button" => power && caps?.PowerButtonPresent == true,
			"power.sleepbutton" => power && caps?.SleepButtonPresent == true,
			"power.lid" => power && caps?.LidPresent == true,
			"taskbar.body" or "taskbar.floats" or "appearance.glass" or "appearance.windowglass" or "appearance.colors" or "colors.ready" or "colors.tones" => Look.Premium,
			"appearance.design" => Look.Premium && ShellStyle.Mac,
			"colors.putback" => !string.IsNullOrEmpty(SettingsStore.FastSnapshot.LookBefore),
			"colors.hue" or "colors.tint" or "colors.accenthue" or "colors.accent" => Look.Premium && ColorThemes.IdOf(SettingsStore.FastSnapshot.ColorTheme) is ColorThemes.OwnId or ColorThemes.PictureId,
			_ => true
		};
	}

	// The Quick card's copies on Home and the row they copy: search lists the row itself when both match.
	internal static readonly IReadOnlyDictionary<string, string> QuickCopies = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
	{
		["home.brightness"] = "displays.brightness",
		["home.screen"] = "power.screen",
		["home.wifi"] = "network.wifitoggle",
		["home.look"] = "appearance.look"
	};

	// Launcher rows whose control changes how (or whether) the shell starts, recovers or draws: search never puts their
	// live control on the results page (one click there could take the shell away); they open their page instead.
	internal static readonly HashSet<string> NoLiveTopHit = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"launcher.logon", "launcher.bootcover", "launcher.runkey", "launcher.dominant", "launcher.taskbar", "launcher.suspend", "launcher.replacestart",
		"launcher.lightrender", "launcher.softwarerender", "launcher.windowscard", "launcher.autorecover", "launcher.forcereboot"
	};

	// Short names of the pages, ranked as names ("power", "οθόνη", "γραμμή εργασιών" find the page first).
	private static readonly Dictionary<string, string[]> PageAliases = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
	{
		["network"] = new[] { "Network", "Wi-Fi", "Internet", "Δίκτυο" },
		["devices"] = new[] { "Bluetooth", "Devices", "Συσκευές" },
		["sound"] = new[] { "Audio" },
		["displays"] = new[] { "Display", "Screen", "Monitor", "Οθόνη" },
		["power"] = new[] { "Power", "Ενέργεια", "Τροφοδοσία" },
		["appearance"] = new[] { "Personalization", "Personalisation", "Εξατομίκευση" },
		["taskbar"] = new[] { "Taskbar", "Γραμμή εργασιών" },
		["start"] = new[] { "Start", "Start menu", "Έναρξη", "Μενού Έναρξη" },
		["accessibility"] = new[] { "Ease of Access", "Ευκολία πρόσβασης" },
		["time"] = new[] { "Time", "Language", "Region", "Ώρα", "Γλώσσα", "Περιοχή" },
		["apps"] = new[] { "Programs", "Προγράμματα" },
		["about"] = new[] { "System", "About", "Σύστημα" }
	};

	private static HubPage WithPageAliases(HubPage p)
	{
		return PageAliases.TryGetValue(p.Id, out string[]? a) ? p with { Aliases = a } : p;
	}

	// The fix pages, in the order Home shows them.
	internal static IEnumerable<HubPage> FixPages => Pages.Where((HubPage p) => p.Id.StartsWith("fix/", StringComparison.Ordinal));

	// ---- Rows -------------------------------------------------------------------------------------------------------

	private static HubRow R(string id, string card, string title, string titleEl, string keywords, HubRowKind kind, LinkSpec? link = null)
	{
		int dot = id.IndexOf('.');
		string page = dot > 0 ? id.Substring(0, dot) : id;
		page = page switch
		{
			"pointers" => "appearance/pointers",
			"frames" => "appearance/frames",
			"colors" => "appearance/colors",
			"experiments" => "launcher/experiments",
			"diag" => "launcher/diagnostics",
			"safety" => "launcher/safety",
			"defender" => "privacy/defender",
			"evening" => "displays/evening",
			"show" => "programs/show",
			"notices" => "notifications/more",
			"access" => "accessibility",
			_ => page
		};
		if (SubPageRows.TryGetValue(id, out string? sub))
		{
			page = sub;
		}
		return new HubRow(id, page, card, title, titleEl, keywords, kind, link);
	}

	// Rows of Appearance that live on its drill-ins (the Dark rest options).
	private static readonly Dictionary<string, string> SubPageRows = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
	{
		["taskbar.trayicons"] = "taskbar/icons",
		["appearance.restwallpaper"] = "appearance/rest",
		["appearance.restpicture"] = "appearance/rest",
		["appearance.restpointers"] = "appearance/rest",
		["appearance.restcalm"] = "appearance/rest",
		["appearance.restdim"] = "appearance/rest",
		["appearance.nightlight"] = "appearance/rest"
	};

	// Alternative names of the settings people search for in other words.
	private static readonly Dictionary<string, string[]> RowAliases = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
	{
		["mouse.speed"] = new[] { "Mouse speed", "Mouse pointer speed", "Ταχύτητα ποντικιού", "Ταχύτητα δείκτη ποντικιού" },
		["mouse.doubleclick"] = new[] { "Double click speed", "Ταχύτητα διπλού κλικ ποντικιού" },
		["mouse.precision"] = new[] { "Mouse acceleration", "Επιτάχυνση ποντικιού" },
		["mouse.primary"] = new[] { "Swap mouse buttons", "Left-handed mouse", "Εναλλαγή κουμπιών ποντικιού" },
		["mouse.lines"] = new[] { "Scroll speed", "Ταχύτητα κύλισης" },
		["keyboard.delay"] = new[] { "Keyboard repeat delay", "Key repeat delay", "Καθυστέρηση επανάληψης πλήκτρων" },
		["keyboard.rate"] = new[] { "Keyboard repeat rate", "Key repeat rate", "Ρυθμός επανάληψης πλήκτρων" },
		["keyboard.blink"] = new[] { "Caret blink rate" },
		["power.plan"] = new[] { "Power scheme", "Σχέδιο ενέργειας" },
		["power.screen"] = new[] { "Screen timeout", "Display timeout", "Λήξη χρόνου οθόνης" },
		["displays.brightness"] = new[] { "Screen brightness", "Φωτεινότητα οθόνης" },
		["sound.settings"] = new[] { "Volume", "Ένταση ήχου" },
		["appearance.background"] = new[] { "Wallpaper", "Ταπετσαρία", "Background" }
	};

	private static HubRow WithAliases(HubRow r)
	{
		return RowAliases.TryGetValue(r.Id, out string[]? a) ? r with { Aliases = a } : r;
	}

	private static LinkSpec P(string uri, string? file = null, string? args = null, string? parent = null) => LinkSpec.Page(uri, file, args, parent);

	private static LinkSpec C(string file, string? args = null) => LinkSpec.Cmd(file, args);

	private static List<HubRow> BuildRows()
	{
		const HubRowKind Tg = HubRowKind.Toggle;
		const HubRowKind Ch = HubRowKind.Choice;
		const HubRowKind Sl = HubRowKind.Slider;
		const HubRowKind Sg = HubRowKind.Segmented;
		const HubRowKind Dr = HubRowKind.DrillIn;
		const HubRowKind Ln = HubRowKind.Link;
		const HubRowKind In = HubRowKind.Info;
		const HubRowKind Bt = HubRowKind.Button;
		const HubRowKind Cu = HubRowKind.Custom;
		return new List<HubRow>
		{
			// ---- Home
			R("home.brightness", "Quick", "Brightness", "Φωτεινότητα", "screen display dim bright|οθόνη σκοτεινό φωτεινό", Sl),
			R("home.look", "Quick", "Look", "Όψη", "theme light dark mode rest night|θέμα φωτεινό σκούρο σκοτεινή ξεκούραση", Sg),
			R("home.screen", "Quick", "Turn off screen after", "Απενεργοποίηση οθόνης μετά από", "display timeout monitor sleep|οθόνη χρόνος λήξης", Ch),
			R("home.wifi", "Quick", "Wi-Fi", "Wi-Fi", "wireless network|ασύρματο δίκτυο", Tg, P("ms-settings:network-wifi")),
			R("home.favorites", "Favourites", "Favourites", "Αγαπημένα", "star starred pinned favourite favorite ctrl+d|αστέρι καρφιτσωμένα αγαπημένο", HubRowKind.Custom),
			R("home.setups", "Setups", "Setups", "Σύνολα ρυθμίσεων", "setup preset gaming desk presentation profile|σύνολο ρυθμίσεων παιχνίδια γραφείο παρουσίαση", HubRowKind.Custom),
			R("home.fix", "Fix a problem", "Fix a problem", "Επίλυση προβλήματος", "troubleshoot problem help not working|αντιμετώπιση προβλημάτων βοήθεια δεν λειτουργεί", HubRowKind.Custom),
			R("home.windows", "More", "Windows Settings", "Ρυθμίσεις των Windows", "settings app|εφαρμογή ρυθμίσεις", Ln, P("ms-settings:")),
			R("home.controlpanel", "More", "Control Panel", "Πίνακας Ελέγχου", "classic control panel|κλασικός πίνακας ελέγχου", Ln, C("control.exe")),

			// ---- Account
			R("account.picture", "Account", "Change account picture", "Αλλαγή εικόνας λογαριασμού", "avatar photo user|άβαταρ φωτογραφία χρήστης", Ln, P("ms-settings:yourinfo", "control.exe", "userpasswords")),
			R("account.yourinfo", "Account", "Your info", "Τα στοιχεία σας", "name profile|όνομα προφίλ", Ln, P("ms-settings:yourinfo")),
			R("account.signin", "Account", "Sign-in options", "Επιλογές σύνδεσης", "password pin windows hello|κωδικός πρόσβασης pin", Ln, P("ms-settings:signinoptions")),
			R("account.otherusers", "Account", "Other users", "Άλλοι χρήστες", "family accounts add user|οικογένεια λογαριασμοί προσθήκη χρήστη", Ln, P("ms-settings:otherusers")),
			R("account.netplwiz", "Account", "Advanced user accounts", "Σύνθετοι λογαριασμοί χρηστών", "netplwiz users groups autologon|χρήστες ομάδες", Ln, C("netplwiz.exe")),
			R("account.msa", "Account", "Manage my Microsoft account", "Διαχείριση λογαριασμού Microsoft", "online account|λογαριασμός online", Ln, P("https://account.microsoft.com")),

			// ---- Network
			R("network.status", "Status", "Connection", "Σύνδεση", "network status connected internet|κατάσταση δικτύου συνδεδεμένο", In, P("ms-settings:network-status", "control.exe", "/name Microsoft.NetworkAndSharingCenter")),
			R("network.ip", "Status", "IP address", "Διεύθυνση IP", "ipv4 gateway dns copy|πύλη αντιγραφή", In),
			R("network.metered", "Status", "Metered connection", "Μετρούμενη σύνδεση", "data limit metered cost|όριο δεδομένων", In),
			R("network.wifitoggle", "Wireless", "Wi-Fi", "Wi-Fi", "wireless on off wlan|ασύρματο ενεργό ανενεργό", Tg),
			R("network.allwireless", "Wireless", "Turn off all wireless", "Απενεργοποίηση όλων των ασύρματων", "radios off flight plane|ασύρματα πτήση", Tg),
			R("network.wifi", "Wireless", "Wi-Fi settings", "Ρυθμίσεις Wi-Fi", "wireless wlan known networks|ασύρματο", Ln, P("ms-settings:network-wifi")),
			R("network.ethernet", "More", "Ethernet", "Ethernet", "wired cable lan|ενσύρματο καλώδιο", Ln, P("ms-settings:network-ethernet")),
			R("network.proxy", "More", "Proxy", "Διακομιστής μεσολάβησης", "proxy server internet options|διακομιστής μεσολάβησης", Ln, P("ms-settings:network-proxy", "control.exe", "inetcpl.cpl,,4")),
			R("network.vpn", "More", "VPN", "VPN", "virtual private network|εικονικό ιδιωτικό δίκτυο", Ln, P("ms-settings:network-vpn")),
			R("network.advanced", "More", "Advanced network settings", "Σύνθετες ρυθμίσεις δικτύου", "adapters sharing reset|προσαρμογείς κοινή χρήση επαναφορά", Ln, P("ms-settings:network-advancedsettings", "ncpa.cpl")),
			R("network.adapters", "More", "Network adapters", "Προσαρμογείς δικτύου", "ncpa connections adapter|συνδέσεις προσαρμογέας", Ln, C("control.exe", "ncpa.cpl")),
			R("network.datausage", "More", "Data usage", "Χρήση δεδομένων", "traffic data limit|δεδομένα όριο", Ln, P("ms-settings:datausage", parent: "ms-settings:network-status")),

			// ---- Bluetooth & devices
			R("devices.bttoggle", "Bluetooth", "Bluetooth", "Bluetooth", "bluetooth on off radio|bluetooth ενεργό ανενεργό", Tg),
			R("devices.paired", "Bluetooth", "Paired devices", "Συζευγμένες συσκευές", "headset mouse keyboard paired|ακουστικά συζευγμένες", In),
			R("devices.bluetooth", "Bluetooth", "Bluetooth & other devices", "Bluetooth και άλλες συσκευές", "pair wireless headset add device|σύζευξη ασύρματο προσθήκη συσκευής", Ln, P("ms-settings:bluetooth")),
			R("devices.printers", "Devices", "Printers & scanners", "Εκτυπωτές και σαρωτές", "print scan|εκτύπωση σάρωση", Ln, P("ms-settings:printers", "control.exe", "printers")),
			R("devices.autoplay", "Devices", "AutoPlay", "Αυτόματη αναπαραγωγή", "usb drive media|μέσα δίσκος", Ln, P("ms-settings:autoplay", "control.exe", "/name Microsoft.AutoPlay")),
			R("devices.usb", "Devices", "USB", "USB", "usb notifications power|ειδοποιήσεις usb", Ln, P("ms-settings:usb")),
			R("devices.manager", "Devices", "Device Manager", "Διαχείριση συσκευών", "drivers hardware devmgmt|προγράμματα οδήγησης υλικό", Ln, C("devmgmt.msc")),
			R("devices.devicesprinters", "Devices", "Devices and Printers", "Συσκευές και εκτυπωτές", "control panel devices|πίνακας ελέγχου συσκευές", Ln, C("control.exe", "printers")),
			R("devices.pen", "Pen & touch", "Pen & Windows Ink", "Πένα και Windows Ink", "stylus digitizer touch|γραφίδα αφή", Ln, P("ms-settings:pen")),

			// ---- Sound
			R("sound.output", "Output", "Output device", "Συσκευή εξόδου", "speakers headphones default playback device|ηχεία ακουστικά προεπιλεγμένη συσκευή αναπαραγωγής", HubRowKind.DeviceList),
			R("sound.calls", "Output", "Also use for calls", "Χρήση και για κλήσεις", "communications device calls voip|συσκευή επικοινωνίας κλήσεις", Tg),
			R("sound.volume", "Output", "Output volume", "Ένταση εξόδου", "volume level mute loudness|ένταση σίγαση", Sl),
			R("sound.mute", "Output", "Mute", "Σίγαση", "mute silence speakers off|σίγαση σιωπή", Tg),
			R("sound.test", "Output", "Play test sound", "Δοκιμαστικός ήχος", "test speakers|δοκιμή ηχείων", Bt),
			R("sound.speakers", "Speaker profiles", "Speaker profiles", "Προφίλ για τα ηχεία", "music video movies films format 44.1 48 khz 24 bit enhancements|μουσική βίντεο ταινίες προφίλ ήχου ηχεία μορφή ενισχύσεις", Tg),
			R("sound.speakerlanguage", "Speaker profiles", "Language of the profiles", "Γλώσσα των προφίλ", "english greek|αγγλικά ελληνικά", Sg),
			R("sound.speakermusic", "Speaker profiles", "Reminder for music and video", "Υπενθύμιση για μουσική και βίντεο", "treble bass knobs speakers|πρίμα μπάσα κουμπιά ηχεία", Cu),
			R("sound.speakermovies", "Speaker profiles", "Reminder for movies", "Υπενθύμιση για ταινίες", "treble bass knobs speakers|πρίμα μπάσα κουμπιά ηχεία", Cu),
			R("sound.input", "Input", "Input device", "Συσκευή εισόδου", "microphone default recording device|μικρόφωνο προεπιλεγμένη συσκευή εγγραφής", HubRowKind.DeviceList),
			R("sound.inputvolume", "Input", "Input volume", "Ένταση εισόδου", "microphone level gain mute|μικρόφωνο στάθμη σίγαση", Sl),
			R("sound.meter", "Input", "Input level", "Στάθμη εισόδου", "microphone meter test|μετρητής μικροφώνου", Cu),
			R("sound.appvolume", "Apps", "App volume", "Ένταση εφαρμογών", "mixer per app volume|μίκτης ένταση εφαρμογής", Cu),
			R("sound.allapps", "Apps", "All apps", "Όλες οι εφαρμογές", "mixer all apps|μίκτης όλες", Dr),
			R("sound.settings", "Output", "Sound settings", "Ρυθμίσεις ήχου", "output device volume speakers|συσκευή εξόδου ένταση ηχεία", Ln, P("ms-settings:sound", "mmsys.cpl")),
			R("sound.devices", "Output", "Sound devices", "Συσκευές ήχου", "playback recording enable disable|αναπαραγωγή εγγραφή", Ln, P("ms-settings:sound-devices", parent: "ms-settings:sound")),
			R("sound.playback", "Output", "Playback devices", "Συσκευές αναπαραγωγής", "speakers headphones default device|ηχεία ακουστικά προεπιλεγμένη", Ln, C("control.exe", "mmsys.cpl,,0")),
			R("sound.recording", "Input", "Recording devices", "Συσκευές εγγραφής", "microphone input level|μικρόφωνο είσοδος", Ln, C("control.exe", "mmsys.cpl,,1")),
			R("sound.apps", "Apps", "App volume and device preferences", "Ένταση εφαρμογών και προτιμήσεις συσκευών", "mixer per app volume|μίκτης ένταση εφαρμογής", Ln, P("ms-settings:apps-volume", parent: "ms-settings:sound")),
			R("sound.set", "Sounds", "Sounds", "Ήχοι", "sound scheme system sounds mac macos apple windows 8.1 original|ηχητικό σχέδιο ήχοι συστήματος αρχικοί", Sg),
			R("sound.system", "Sounds", "System sounds", "Ήχοι συστήματος", "sound scheme events beep|ηχητικό σχέδιο συμβάντα", Ln, C("control.exe", "mmsys.cpl,,2")),
			R("sound.panel", "More", "Sound Control Panel", "Πίνακας Ελέγχου ήχου", "mmsys classic sound|κλασικός ήχος", Ln, C("control.exe", "mmsys.cpl")),
			R("sound.comms", "More", "Communications", "Επικοινωνίες", "ducking calls reduce volume|κλήσεις μείωση έντασης", Ln, C("control.exe", "mmsys.cpl,,3")),
			R("sound.mono", "More", "Mono audio", "Μονοφωνικός ήχος", "mono stereo accessibility|μονοφωνικό στερεοφωνικό", Ln, P("ms-settings:easeofaccess-audio")),

			// ---- Displays
			R("displays.monitor", "Monitors", "Display", "Οθόνη", "resolution refresh rate hz monitor|ανάλυση ρυθμός ανανέωσης", In),
			R("displays.brightness", "Monitors", "Brightness", "Φωτεινότητα", "screen dim bright ddc|οθόνη σκοτεινό φωτεινό", Sl),
			R("displays.settings", "Arrangement", "Arrangement, resolution and scale", "Διάταξη, ανάλυση και κλίμακα", "multiple displays scale resolution orientation|πολλαπλές οθόνες κλίμακα ανάλυση προσανατολισμός", Ln, P("ms-settings:display")),
			R("displays.nightlight", "Arrangement", "Night light", "Νυχτερινός φωτισμός", "blue light warm evening|μπλε φως ζεστό βράδυ", Ln, P("ms-settings:nightlight", parent: "ms-settings:display")),
			R("displays.advanced", "More", "Advanced display", "Σύνθετες ρυθμίσεις οθόνης", "refresh rate hz|ρυθμός ανανέωσης", Ln, P("ms-settings:display-advanced", parent: "ms-settings:display")),
			R("displays.graphics", "More", "Graphics", "Γραφικά", "gpu preference performance|κάρτα γραφικών προτίμηση", Ln, P("ms-settings:display-advancedgraphics", parent: "ms-settings:display")),
			R("displays.textsize", "More", "Text size", "Μέγεθος κειμένου", "font size larger text|μέγεθος γραμματοσειράς", Ln, P("ms-settings:easeofaccess-display")),
			R("displays.cleartype", "More", "ClearType text", "Κείμενο ClearType", "font smoothing sharp text|εξομάλυνση γραμματοσειράς", Ln, C("cttune.exe")),
			R("displays.color", "More", "Colour management", "Διαχείριση χρωμάτων", "color profile icc calibration|προφίλ χρώματος βαθμονόμηση", Ln, C("colorcpl.exe")),

			// ---- Power
			R("power.plan", "Plan", "Power plan", "Σχέδιο παροχής ενέργειας", "balanced high performance power saver ultimate|ισορροπημένο υψηλή απόδοση εξοικονόμηση", Ch, C("control.exe", "powercfg.cpl")),
			R("power.allplans", "Plan", "All plans", "Όλα τα σχέδια", "custom plans list|προσαρμοσμένα σχέδια", Dr),
			R("power.screen", "Screen & sleep", "Turn off screen after", "Απενεργοποίηση οθόνης μετά από", "display timeout monitor off|οθόνη χρόνος λήξης", Ch, P("ms-settings:powersleep", "control.exe", "powercfg.cpl")),
			R("power.screen.dc", "Screen & sleep", "On battery, turn off screen after", "Με μπαταρία, απενεργοποίηση οθόνης μετά από", "battery display timeout|μπαταρία οθόνη", Ch, P("ms-settings:powersleep", "control.exe", "powercfg.cpl")),
			R("power.sleep", "Screen & sleep", "Sleep after", "Αναστολή λειτουργίας μετά από", "standby sleep timeout|αναμονή αναστολή", Ch, P("ms-settings:powersleep", "control.exe", "powercfg.cpl")),
			R("power.sleep.dc", "Screen & sleep", "On battery, sleep after", "Με μπαταρία, αναστολή μετά από", "battery standby timeout|μπαταρία αναμονή", Ch, P("ms-settings:powersleep", "control.exe", "powercfg.cpl")),
			R("power.button", "Buttons", "Power button", "Κουμπί λειτουργίας", "power button action shut down|ενέργεια κουμπιού τερματισμός", Ch, C("control.exe", "/name Microsoft.PowerOptions /page pageGlobalSettings")),
			R("power.sleepbutton", "Buttons", "Sleep button", "Κουμπί αναστολής", "sleep button action|ενέργεια κουμπιού αναστολής", Ch, C("control.exe", "/name Microsoft.PowerOptions /page pageGlobalSettings")),
			R("power.lid", "Buttons", "Closing the lid", "Κλείσιμο καπακιού", "lid close laptop|καπάκι φορητός", Ch, C("control.exe", "/name Microsoft.PowerOptions /page pageGlobalSettings")),
			R("power.autolock", "Launcher", "Lock after inactivity", "Κλείδωμα μετά από αδράνεια", "auto lock idle|αυτόματο κλείδωμα αδράνεια", Ch),
			R("power.faststartup", "Info", "Fast startup", "Γρήγορη εκκίνηση", "hiberboot boot|εκκίνηση", In),
			R("power.hibernate", "Info", "Hibernate", "Αδρανοποίηση", "hibernation|αδρανοποίηση", In),
			R("power.options", "More", "Power Options", "Επιλογές παροχής ενέργειας", "power plans control panel|σχέδια ενέργειας", Ln, C("control.exe", "powercfg.cpl")),
			R("power.buttons", "More", "Choose what the power buttons do", "Επιλέξτε τι κάνουν τα κουμπιά λειτουργίας", "power button lid sleep button|κουμπί λειτουργίας καπάκι", Ln, C("control.exe", "/name Microsoft.PowerOptions /page pageGlobalSettings")),
			R("power.planedit", "More", "Edit plan settings", "Επεξεργασία ρυθμίσεων σχεδίου", "advanced power settings|σύνθετες ρυθμίσεις ενέργειας", Ln, C("control.exe", "/name Microsoft.PowerOptions /page pagePlanSettings")),

			// ---- Mouse
			R("mouse.speed", "Pointer", "Pointer speed", "Ταχύτητα δείκτη", "mouse cursor sensitivity fast slow|ποντίκι κέρσορας ευαισθησία γρήγορα αργά", Sl, C("control.exe", "main.cpl,,2")),
			R("mouse.precision", "Pointer", "Enhance pointer precision", "Βελτίωση ακρίβειας δείκτη", "acceleration mouse gaming|επιτάχυνση ποντίκι", Tg, C("control.exe", "main.cpl,,2")),
			R("mouse.primary", "Pointer", "Primary button", "Κύριο κουμπί", "left handed right swap buttons|αριστερόχειρας δεξί εναλλαγή κουμπιών", Sg, C("control.exe", "main.cpl,,0")),
			R("mouse.doubleclick", "Clicking", "Double-click speed", "Ταχύτητα διπλού κλικ", "double click delay|διπλό κλικ καθυστέρηση", Sl, C("control.exe", "main.cpl,,0")),
			R("mouse.clicklock", "Clicking", "ClickLock", "ClickLock", "drag without holding|σύρσιμο χωρίς κράτημα", Tg, C("control.exe", "main.cpl,,0")),
			R("mouse.clicklocktime", "Clicking", "ClickLock time", "Χρόνος ClickLock", "hold time lock|χρόνος κράτησης", Sl, C("control.exe", "main.cpl,,0")),
			R("mouse.wheel", "Scrolling", "Roll the wheel to scroll", "Κύλιση με τη ροδέλα", "scroll wheel lines screen|κύλιση ροδέλα γραμμές", Ch, C("control.exe", "main.cpl,,3")),
			R("mouse.lines", "Scrolling", "Lines per notch", "Γραμμές ανά βήμα", "scroll lines wheel|κύλιση γραμμές ροδέλα", Sl, C("control.exe", "main.cpl,,3")),
			R("mouse.hchars", "Scrolling", "Horizontal scrolling", "Οριζόντια κύλιση", "characters tilt wheel|χαρακτήρες", Sl, C("control.exe", "main.cpl,,3")),
			R("mouse.inactive", "Scrolling", "Scroll inactive windows", "Κύλιση ανενεργών παραθύρων", "hover scroll background windows|κύλιση ανενεργά παράθυρα", Ln, P("ms-settings:mousetouchpad", "control.exe", "main.cpl")),
			R("mouse.ctrl", "Visibility", "Show location with Ctrl", "Εμφάνιση θέσης με Ctrl", "find pointer ctrl key|εύρεση δείκτη", Tg, C("control.exe", "main.cpl,,2")),
			R("mouse.hidetyping", "Visibility", "Hide pointer while typing", "Απόκρυψη δείκτη κατά την πληκτρολόγηση", "hide cursor typing|απόκρυψη κέρσορα", Tg, C("control.exe", "main.cpl,,2")),
			R("mouse.trails", "Visibility", "Pointer trails", "Ίχνη δείκτη", "mouse trails|ίχνη ποντικιού", Ch, C("control.exe", "main.cpl,,2")),
			R("mouse.snap", "Visibility", "Snap to default button", "Μετάβαση στο προεπιλεγμένο κουμπί", "snap to dialog button|κουμπί παραθύρου", Tg, C("control.exe", "main.cpl,,2")),
			R("mouse.style", "Style", "Pointer style", "Στυλ δείκτη", "cursor scheme alchemy windows 8.1 pointers|σχήμα δείκτη κέρσορες", Dr),
			R("mouse.properties", "More", "Mouse Properties", "Ιδιότητες ποντικιού", "main.cpl classic mouse|κλασικό ποντίκι", Ln, C("control.exe", "main.cpl")),
			R("mouse.size", "More", "Pointer size and colour", "Μέγεθος και χρώμα δείκτη", "large cursor color accessibility|μεγάλος κέρσορας χρώμα", Ln, P("ms-settings:easeofaccess-mousepointer", "control.exe", "main.cpl,,1")),
			R("mouse.keys", "More", "Mouse Keys", "Πλήκτρα ποντικιού", "numeric keypad move pointer|αριθμητικό πληκτρολόγιο", Ln, P("ms-settings:easeofaccess-mouse", "control.exe", "/name Microsoft.EaseOfAccessCenter /page pageEasierToUseMouse")),

			// ---- Keyboard
			R("keyboard.delay", "Repeat", "Repeat delay", "Καθυστέρηση επανάληψης", "keyboard key repeat delay hold|πληκτρολόγιο επανάληψη πλήκτρου κράτημα", Sl, C("control.exe", "keyboard")),
			R("keyboard.rate", "Repeat", "Repeat rate", "Ρυθμός επανάληψης", "keyboard key repeat speed|πληκτρολόγιο ταχύτητα επανάληψης πλήκτρου", Sl, C("control.exe", "keyboard")),
			R("keyboard.caretwidth", "Text cursor", "Text cursor width", "Πλάτος δρομέα κειμένου", "caret thickness|πάχος δρομέα", Sl, P("ms-settings:easeofaccess-cursor", "control.exe", "keyboard")),
			R("keyboard.blink", "Text cursor", "Cursor blink rate", "Ρυθμός αναβοσβησίματος δρομέα", "caret blink|αναβόσβημα δρομέα", In, C("control.exe", "keyboard")),
			R("keyboard.languages", "Input languages", "Input languages", "Γλώσσες εισαγωγής", "layout greek english keyboard layout|διάταξη ελληνικά αγγλικά", In, P("ms-settings:regionlanguage", "control.exe", "intl.cpl")),
			R("keyboard.switch", "Input languages", "Switch input language", "Εναλλαγή γλώσσας εισαγωγής", "alt shift ctrl shift hotkey|συντόμευση εναλλαγής", In, P("ms-settings:typing")),
			R("keyboard.access", "Assistance", "Underline access keys", "Υπογράμμιση πλήκτρων πρόσβασης", "menu underline alt|υπογράμμιση μενού", Tg, P("ms-settings:easeofaccess-keyboard")),
			R("keyboard.sticky", "Assistance", "Sticky, Filter and Toggle Keys", "Ασύγχρονα, φιλτραρίσματος και εναλλαγής πλήκτρα", "accessibility keys|πλήκτρα προσβασιμότητας", Dr),
			R("keyboard.appcards", "Assistance", "Alt+Tab as on a Mac", "Alt+Tab όπως στο Mac", "alt tab app switcher cmd tab icons windows macos|εναλλαγή εφαρμογών παραθύρων εικονίδια", Tg),
			R("keyboard.quicklook", "Assistance", "Quick Look with Space", "Γρήγορη προβολή με το Space", "quick look preview peek file space macos|προεπισκόπηση αρχείου πλήκτρο διαστήματος", Tg),
			R("keyboard.osk", "Assistance", "On-screen keyboard", "Πληκτρολόγιο οθόνης", "osk virtual keyboard|εικονικό πληκτρολόγιο", Bt),
			R("keyboard.typing", "More", "Typing", "Πληκτρολόγηση", "autocorrect suggestions|αυτόματη διόρθωση προτάσεις", Ln, P("ms-settings:typing")),
			R("keyboard.properties", "More", "Keyboard Properties", "Ιδιότητες πληκτρολογίου", "classic keyboard repeat|κλασικό πληκτρολόγιο", Ln, C("control.exe", "keyboard")),
			R("keyboard.region", "More", "Language & keyboards", "Γλώσσα και πληκτρολόγια", "add keyboard layout language|προσθήκη διάταξης γλώσσα", Ln, P("ms-settings:regionlanguage", "control.exe", "intl.cpl")),

			// ---- Touchpad
			R("touchpad.settings", "Touchpad", "Touchpad", "Επιφάνεια αφής", "trackpad gestures|χειρονομίες", Ln, P("ms-settings:devices-touchpad")),
			R("touchpad.pen", "Touchpad", "Pen & Windows Ink", "Πένα και Windows Ink", "stylus|γραφίδα", Ln, P("ms-settings:pen")),

			// ---- Appearance
			R("appearance.style", "Look", "Style", "Στυλ", "macos mac apple windows 8.1 windows 7 native original preset|στυλ εμφάνιση προφίλ", Dr),
			R("appearance.colors", "Look", "Colours and ready looks", "Χρώματα και έτοιμα στυλ", "colour color theme preset palette brown|χρώμα θέμα παλέτα καφέ", Dr),
			R("colors.ready", "Ready looks", "Ready looks", "Έτοιμα στυλ", "preset one click studio minimal alchemy midnight velvet grove|έτοιμο στυλ ένα κλικ", Cu),
			R("colors.putback", "Ready looks", "Put my look back", "Επαναφορά του δικού μου στυλ", "undo preset restore|αναίρεση επαναφορά", Bt),
			R("colors.tones", "Colours", "Colours of the launcher", "Χρώματα του launcher", "warm graphite alchemy midnight steel forest burgundy plum picture own|ζεστό γραφίτης χρώμα από εικόνα δικό μου", Cu),
			R("colors.hue", "Colours", "Tone", "Τόνος", "hue surface background|απόχρωση φόντο", Sl),
			R("colors.tint", "Colours", "How much of it", "Πόσο έντονος", "saturation strength|κορεσμός ένταση", Sl),
			R("colors.accenthue", "Colours", "Accent", "Χρώμα έμφασης", "accent hue highlight|έμφαση απόχρωση", Sl),
			R("colors.accent", "Colours", "How strong the accent is", "Πόσο έντονη η έμφαση", "accent strength|ένταση έμφασης", Sl),
			R("appearance.look", "Look", "Look", "Όψη", "light dark mode rest night theme|φωτεινό σκούρο σκοτεινή ξεκούραση θέμα", Cu),
			R("appearance.shelllook", "Look", "Corners", "Γωνίες", "premium rounded modern classic windows 8.1 square flat style design restart|στρογγυλεμένο μοντέρνο κλασικό επίπεδο σχεδίαση επανεκκίνηση", Sg),
			R("appearance.design", "Look", "Design", "Σχεδίαση", "new before old previous macos mac design version back|νέα πριν παλιά προηγούμενη σχεδίαση έκδοση επιστροφή", Sg),
			R("appearance.rest", "Look", "Dark rest options", "Επιλογές σκοτεινής ξεκούρασης", "dark rest wallpaper calm dim night light|σκοτεινή ξεκούραση ταπετσαρία ήρεμο θαμπό", Dr),
			R("appearance.restwallpaper", "Dark rest", "Dark rest desktop wallpaper", "Ταπετσαρία σκοτεινής ξεκούρασης", "dark wallpaper|σκοτεινή ταπετσαρία", Tg),
			R("appearance.restpicture", "Dark rest", "Dark rest desktop picture", "Εικόνα σκοτεινής ξεκούρασης", "custom picture|εικόνα", Ln),
			R("appearance.restcalm", "Dark rest", "Calmer animations", "Πιο ήρεμες κινήσεις", "reduced motion calm|μειωμένη κίνηση", Tg),
			R("appearance.restpointers", "Dark rest", "Pointers in its colours", "Δείκτες στα χρώματά της", "cursor dark style|κέρσορας σκούρο στυλ", Tg),
			R("appearance.restdim", "Dark rest", "Dim Start tiles", "Θαμπά πλακίδια Έναρξης", "dim tiles glare|θάμπωμα πλακιδίων", Tg),
			R("appearance.nightlight", "Dark rest", "Night light", "Νυχτερινός φωτισμός", "blue light warm|μπλε φως", Ln, P("ms-settings:nightlight", parent: "ms-settings:display")),
			R("appearance.accent", "Colour", "Accent colour", "Χρώμα έμφασης", "accent colour color tile|χρώμα έμφασης πλακίδια", Cu),
			R("appearance.frameaccent", "Colour", "Use a different colour for window frames", "Διαφορετικό χρώμα για τα πλαίσια παραθύρων", "window border caption colour|περίγραμμα παραθύρου", Tg),
			R("appearance.pictures", "Pictures", "Desktop pictures", "Εικόνες επιφάνειας εργασίας", "wallpaper gallery background art|ταπετσαρία φόντο εικόνες συλλογή", Dr),
			R("appearance.background", "Pictures", "Desktop background", "Φόντο επιφάνειας εργασίας", "wallpaper background picture desktop slideshow|ταπετσαρία φόντο εικόνα επιφάνεια εργασίας", Ln, P("ms-settings:personalization-background", "control.exe", "/name Microsoft.Personalization /page pageWallpaper")),
			R("appearance.windowglass", "Look", "Glass of windows", "Γυαλί παραθύρων", "files explorer activity window glass transparent always inactive background|αρχεία παράθυρο γυαλί διαφάνεια πάντα ανενεργό", Ch),
			R("appearance.glass", "Look", "Start, menus and panels", "Start, μενού και πάνελ", "glass transparent transparency blur acrylic frosted see through macos solid opaque|γυαλί διαφάνεια διάφανο θόλωμα συμπαγές", Ch),
			R("appearance.picturefit", "Pictures", "How the picture fills the screen", "Πώς γεμίζει η εικόνα την οθόνη", "wallpaper fill fit stretch center tile span black bars position|ταπετσαρία γέμισμα τέντωμα κέντρο μαύρες λωρίδες θέση", Ch),
			R("appearance.wallpaper81", "Pictures", "Windows 8.1 desktop picture", "Εικόνα επιφάνειας εργασίας Windows 8.1", "wallpaper background|ταπετσαρία φόντο", Tg),
			R("appearance.lockscreen", "Pictures", "Lock screen", "Οθόνη κλειδώματος", "lock screen picture background|εικόνα οθόνης κλειδώματος", Cu, P("ms-settings:lockscreen")),
			R("appearance.accountpicture", "Pictures", "Account picture", "Εικόνα λογαριασμού", "avatar user picture|άβαταρ", Ln, P("ms-settings:yourinfo", "control.exe", "userpasswords")),
			R("appearance.pointers", "Pointers", "Pointers", "Δείκτες", "cursor scheme alchemy|σχήμα δείκτη κέρσορας", Dr),
			R("appearance.icons", "Icons & sounds", "Icons", "Εικονίδια", "icon set mac macos apple finder folder original windows 8.1|σετ εικονιδίων φάκελοι αρχικά", Sg),
			R("appearance.iconshape", "Icons & sounds", "Same shape for all programs", "Ίδιο σχήμα για όλα τα προγράμματα", "icon shape rounded tile squircle mac app icons|σχήμα εικονιδίων στρογγυλεμένο πλακίδιο εφαρμογές", Tg),
			R("appearance.deskfolders", "Icons & sounds", "Icons on desktop folders", "Εικονίδια στους φακέλους της επιφάνειας", "desktop folder preview yellow blue|φάκελοι επιφάνεια εργασίας προεπισκόπηση κίτρινοι", Tg),
			R("appearance.iconfolder", "Icons & sounds", "Your own icon sets", "Δικά σας σετ εικονιδίων", "icons folder png ico|φάκελος εικονίδια", Bt),
			R("appearance.shellicons", "Icons & sounds", "Windows 8.1 shell icons", "Εικονίδια κελύφους Windows 8.1", "this pc recycle bin icons|εικονίδια κάδος", Tg),
			R("appearance.appicons", "Icons & sounds", "Windows 8.1 app icons", "Εικονίδια εφαρμογών Windows 8.1", "office 2013 tile icons|εικονίδια πλακιδίων", Tg),
			R("appearance.sounds", "Icons & sounds", "Sounds", "Ήχοι", "sound scheme set mac macos apple windows 8.1 original notification|ηχητικό σχέδιο σετ ήχων ειδοποίηση αρχικοί", Sg),
			R("appearance.soundfolder", "Icons & sounds", "Your own sound sets", "Δικά σας σετ ήχων", "sounds folder wav|φάκελος ήχοι", Bt),
			R("appearance.motion", "Motion", "Motion", "Κίνηση", "animations speed reduced off|κινήσεις ταχύτητα μειωμένη", Ch),
			R("appearance.frames", "Window frames", "Window frames", "Πλαίσια παραθύρων", "composition aero glass transparency|σύνθεση διαφάνεια", Dr),
			R("appearance.wincolors", "More", "Windows colours", "Χρώματα των Windows", "dark mode light mode accent|σκοτεινή φωτεινή λειτουργία", Ln, P("ms-settings:colors")),
			R("appearance.themes", "More", "Themes", "Θέματα", "desktop themes|θέματα επιφάνειας εργασίας", Ln, P("ms-settings:themes", "control.exe", "/name Microsoft.Personalization")),
			R("pointers.size", "Pointers", "Pointer size", "Μέγεθος δείκτη", "cursor size small medium large resolution screen 4k|μέγεθος κέρσορα μικρό μεσαίο μεγάλο οθόνη ανάλυση", Ch),
			R("pointers.folder", "Pointers", "Your own pointer sets", "Δικά σας σετ δεικτών", "pointers folder cur ani cursor|φάκελος δείκτες κέρσορες", Bt),
			R("pointers.scheme", "Pointers", "Pointer style", "Στυλ δείκτη", "cursor scheme alchemy windows 8.1|σχήμα κέρσορα", Ch),
			R("frames.mode", "Mode", "Composition mode", "Λειτουργία σύνθεσης", "aero glass flat native|γυαλί επίπεδο", Cu),
			R("frames.others", "Windows of other programs", "Other programs follow the style", "Και τα άλλα προγράμματα στο στυλ", "title bars borders corners dwm glass mica acrylic all windows frame colour|γραμμές τίτλου πλαίσια γωνίες γυαλί όλα τα παράθυρα", Tg),
			R("frames.leave", "Windows of other programs", "Programs left alone", "Προγράμματα που μένουν ως έχουν", "except exclude title bars|εξαιρέσεις γραμμές τίτλου", Bt),
			R("frames.desktop", "Desktop", "The frame on the desktop follows the style", "Το πλαίσιο επιλογής στο χρώμα του στυλ", "selection rectangle marquee highlight colour blue icons|πλαίσιο επιλογής επιφάνεια εργασίας χρώμα μπλε εικονίδια", Tg),
			R("frames.buttons", "Options", "Close, minimize and enlarge", "Κλείσιμο, ελαχιστοποίηση και μεγέθυνση", "window buttons traffic lights left right side mac|κουμπιά παραθύρων δεξιά αριστερά θέση", Ch),
			R("frames.buttonsize", "Options", "Size of the window buttons", "Μέγεθος των κουμπιών των παραθύρων", "close minimize enlarge larger bigger traffic lights mac|κλείσιμο ελαχιστοποίηση μεγαλύτερα κουμπιά", Ch),
			R("frames.transparency", "Options", "Transparency effects", "Εφέ διαφάνειας", "glass translucent|διαφάνεια", Tg),
			R("frames.shadows", "Options", "Window shadows", "Σκιές παραθύρων", "drop shadow|σκιά", Tg),
			R("frames.optimize", "Options", "Optimize for performance", "Βελτιστοποίηση για απόδοση", "reduce effects|λιγότερα εφέ", Tg),
			R("frames.blur", "Options", "Shell tint opacity", "Αδιαφάνεια απόχρωσης", "blur intensity tint|θόλωμα", Sl),
			R("frames.caption", "Options", "White title bars", "Λευκές γραμμές τίτλου", "title bar white caption windows 8.1 light|γραμμή τίτλου", Tg),

			// ---- Desktop & taskbar
			R("taskbar.position", "Taskbar", "Taskbar position", "Θέση γραμμής εργασιών", "bottom top left right|κάτω πάνω αριστερά δεξιά", Ch),
			R("taskbar.size", "Taskbar", "Taskbar size", "Μέγεθος γραμμής εργασιών", "small medium large|μικρό μεσαίο μεγάλο", Ch),
			R("taskbar.menubar", "Taskbar", "Menu bar and dock", "Γραμμή μενού και dock", "macos mac top bar two bars dock menu|πάνω γραμμή μενού dock δύο γραμμές", Tg),
			R("taskbar.joined", "Taskbar", "One bar for everything", "Μία μπάρα για όλα", "single island join menu bar dock together macos position|ενιαία μπάρα ένωση γραμμή μενού dock μαζί νησί", Tg),
			R("taskbar.makeroom", "Taskbar", "Maximized windows get the whole screen", "Τα μεγιστοποιημένα παράθυρα παίρνουν όλη την οθόνη", "hide menu bar dock maximize macos room|απόκρυψη μπάρα γραμμή μενού μεγιστοποίηση", Tg),
			R("taskbar.menubarstays", "Taskbar", "Always show the menu bar", "Η πάνω μπάρα μένει μόνιμα", "keep pin top bar menu bar permanent macos|μόνιμη πάνω μπάρα γραμμή μενού σταθερή", Tg),
			R("taskbar.magnify", "Taskbar", "Icons grow under the mouse", "Τα εικονίδια μεγαλώνουν κάτω από το ποντίκι", "magnification zoom dock macos hover|μεγέθυνση ζουμ", Tg),
			R("taskbar.hop", "Taskbar", "Icons hop while a program starts", "Τα εικονίδια χοροπηδούν όσο ανοίγει ένα πρόγραμμα", "bounce dock launch animation macos|αναπήδηση εκκίνηση", Tg),
			R("taskbar.minimize", "Taskbar", "Minimizing a window", "Ελαχιστοποίηση παραθύρου", "genie scale effect minimize animation dock macos|εφέ ελαχιστοποίηση τζίνι κίνηση παράθυρο", Ch),
			R("taskbar.logo", "Taskbar", "Start logo", "Λογότυπο Έναρξης", "start button logo icon sign apple macos windows flag orb|κουμπί έναρξης εικονίδιο σήμα μήλο λογότυπο", Ch),
			R("taskbar.logofolder", "Taskbar", "Your own Start logos", "Δικά σας λογότυπα Έναρξης", "logos folder svg png picture|φάκελος λογότυπα εικόνα", Bt),
			R("taskbar.alignment", "Taskbar", "Taskbar alignment", "Στοίχιση γραμμής εργασιών", "center left icons|κέντρο αριστερά", Ch),
			R("taskbar.combine", "Taskbar", "Group windows of the same app", "Ομαδοποίηση παραθύρων ίδιας εφαρμογής", "combine taskbar buttons group buttons labels|ομαδοποίηση κουμπιών", Ch),
			R("taskbar.color", "Taskbar", "Taskbar colour", "Χρώμα γραμμής εργασιών", "transparent wallpaper colour|διάφανη χρώμα", Ch),
			R("taskbar.body", "Taskbar", "Taskbar background", "Φόντο γραμμής εργασιών", "transparent clear glass see through island minimal icons only|διάφανο γυαλί νησί μόνο εικονίδια", Ch),
			R("taskbar.autohide", "Taskbar", "Auto-hide the taskbar", "Αυτόματη απόκρυψη", "hide taskbar|απόκρυψη γραμμής εργασιών", Tg),
			R("taskbar.floats", "Taskbar", "Float over the windows", "Αιωρείται πάνω από τα παράθυρα", "dock transparent around no strip space overlay floating|διάφανο γύρω χώρος λωρίδα dock αιώρηση", Tg),
			R("taskbar.lock", "Taskbar", "Lock the taskbar", "Κλείδωμα γραμμής εργασιών", "lock move resize|κλείδωμα μετακίνηση", Tg),
			R("taskbar.perfmon", "Taskbar", "Show CPU and memory", "Εμφάνιση επεξεργαστή και μνήμης", "performance monitor cpu ram network meter|επεξεργαστής μνήμη δίκτυο", Tg),
			R("taskbar.alldisplays", "Taskbar", "Same taskbar on all displays", "Ίδια γραμμή σε όλες τις οθόνες", "multiple monitors taskbar|πολλαπλές οθόνες", Tg),
			R("taskbar.searchbtn", "Buttons", "Search button", "Κουμπί αναζήτησης", "show search button field dock menu bar spotlight|κουμπί πεδίο αναζήτησης", Ch),
			R("taskbar.taskviewbtn", "Buttons", "Show Task view button", "Κουμπί προβολής εργασιών", "task view|προβολή εργασιών", Tg),
			R("taskbar.acbtn", "Buttons", "Show Action center button", "Κουμπί κέντρου ενεργειών", "action center quick settings|κέντρο ενεργειών", Tg),
			R("taskbar.acextra", "Buttons", "Maps and Connect in the Action center", "Χάρτες και Σύνδεση στο κέντρο ενεργειών", "action center tiles cast wireless display|πλακίδια ασύρματη οθόνη", Tg),
			R("taskbar.acpos", "Buttons", "Action center position", "Θέση κέντρου ενεργειών", "clock action center|ρολόι", Ch),
			R("taskbar.symbols", "Clock & icons", "Network and sound symbols", "Σύμβολα δικτύου και ήχου", "tray icons thin line windows 8.1 volume wifi|εικονίδια λεπτά γραμμή ένταση", Ch),
			R("taskbar.clockdate", "Clock & icons", "Show the date under the clock", "Ημερομηνία κάτω από το ρολόι", "clock date time only|ρολόι ημερομηνία μόνο ώρα", Tg),
			R("taskbar.publicaddress", "Clock & icons", "Ask for the public address in the network panel", "Ερώτηση για τη δημόσια διεύθυνση στο πλαίσιο δικτύου", "public ip address ipify privacy network panel|δημόσια διεύθυνση ip ιδιωτικότητα δίκτυο", Tg),
			R("taskbar.trayicons", "App icons beside the clock", "Apps you have not set", "Εικονίδια εφαρμογών δίπλα στο ρολόι", "app icons beside the clock tray notification area choose which show hidden arrow overflow|διάλεξε ποια εικονίδια φαίνονται περιοχή ειδοποιήσεων κρυφά βέλος μπάρα", Ch),
			R("taskbar.hotcorners", "Corners & edges", "Open things from the screen corners", "Άνοιγμα από τις γωνίες της οθόνης", "hot corners charms start corner|γωνίες", Tg),
			R("taskbar.edgecharms", "Corners & edges", "Pull in from the right edge for the charms", "Τράβηγμα από τη δεξιά άκρη για τα charms", "charms edge swipe|charms άκρη", Tg),
			R("taskbar.switcheredge", "Corners & edges", "Open the app switcher with the mouse", "Άνοιγμα της εναλλαγής εφαρμογών με το ποντίκι", "left edge switcher side panel open windows turn off|αριστερή άκρη πλαϊνό πάνελ ανοιχτά παράθυρα απενεργοποίηση", Tg),
			R("taskbar.switchermode", "Corners & edges", "How the mouse opens the app switcher", "Πώς ανοίγει η εναλλαγή εφαρμογών με το ποντίκι", "left corner slide down edge switcher side panel|αριστερή γωνία άκρη πλαϊνό πάνελ", Ch),
			R("taskbar.screenshot", "Corners & edges", "Screenshot app", "Εφαρμογή στιγμιότυπων", "share charm screenshot|στιγμιότυπο οθόνης", Ln),
			R("taskbar.windows", "More", "Windows taskbar settings", "Ρυθμίσεις γραμμής εργασιών των Windows", "native taskbar|εγγενής γραμμή εργασιών", Ln, P("ms-settings:taskbar")),

			R("taskbar.icons", "Clock & icons", "App icons beside the clock", "Εικονίδια εφαρμογών δίπλα στο ρολόι", "tray icons choose show hide arrow|εικονίδια επιλογή εμφάνιση απόκρυψη", Dr),
			R("taskbar.widgets", "Widgets", "Show widgets on the desktop", "Widgets στην επιφάνεια εργασίας", "widgets desktop cards gadgets clock calendar weather music notes photo web search bar macos|γραφικά στοιχεία κάρτες ρολόι ημερολόγιο καιρός μουσική σημειώσεις φωτογραφία", Tg),
			R("taskbar.widgetadd", "Widgets", "Add widgets", "Προσθήκη widgets", "widget gallery choose add size|επιλογή προσθήκη μέγεθος", Bt),
			R("taskbar.snap", "Windows", "Help me arrange windows", "Βοήθεια στη στοίχιση παραθύρων", "snap layouts assist halves thirds quarters edges side by side win z|στοίχιση παράθυρα μισά τέταρτα άκρες δίπλα δίπλα", Tg),

			// ---- Files
			R("files.on", "Windows", "Open folders in the launcher's own windows", "Άνοιγμα φακέλων στα παράθυρα του launcher", "file explorer finder custom own native win+e|εξερεύνηση αρχείων φάκελοι δικά μας παράθυρα", Tg),
			R("files.only", "Windows", "Folders on the desktop and in other programs", "Φάκελοι της επιφάνειας εργασίας και άλλων προγραμμάτων", "default file manager only this pc double click desktop|προεπιλογή μόνο ο δικός μας αυτός ο υπολογιστής διπλό κλικ", Tg),
			R("files.pick", "Windows", "Choose files in the launcher's own window", "Επιλογή αρχείων στο παράθυρο του launcher", "open save dialog file picker browse upload attach other programs|άνοιγμα αποθήκευση διάλογος επισύναψη άλλα προγράμματα", Tg),
			R("files.pickleave", "Windows", "Programs that keep Windows' dialog", "Προγράμματα που κρατούν τον διάλογο των Windows", "except exclude open save dialog|εξαιρέσεις άνοιγμα αποθήκευση", Bt),
			R("files.style", "Windows", "Style of file windows", "Στυλ των παραθύρων αρχείων", "mac finder windows 11 8.1 7 look preset|στυλ μορφή προφίλ", Ch),
			R("files.begin", "Windows", "New windows begin with", "Τα νέα παράθυρα ξεκινούν από", "start folder this pc downloads|αρχικός φάκελος λήψεις", Ch),
			R("files.tabs", "Windows", "Row of tabs", "Σειρά καρτελών", "tabs strip always second several windows in one|καρτέλες πάντα πολλά παράθυρα σε ένα", Ch),
			R("files.elsewhere", "Windows", "Folders opened from elsewhere", "Φάκελοι που ανοίγουν από αλλού", "new tab new window show in folder|νέα καρτέλα νέο παράθυρο εμφάνιση στον φάκελο", Ch),
			R("files.way", "Windows", "Path as text", "Διαδρομή ως κείμενο", "path address bar full copy breadcrumb|διαδρομή γραμμή διευθύνσεων πλήρης αντιγραφή", Tg),
			R("files.same", "Folders", "The same view in every folder", "Η ίδια προβολή σε κάθε φάκελο", "global all folders view everywhere remember|καθολική όλοι οι φάκελοι παντού θυμάται", Tg),
			R("files.signs", "Windows", "Icons at the side", "Εικονίδια στο πλάι", "sidebar signs symbols pictures finder favourites|πλαϊνή στήλη σύμβολα εικόνες αγαπημένα", Ch),
			R("files.close", "Folders", "Rows closer together", "Πιο κοντά οι γραμμές", "compact view dense spacing|συμπαγής προβολή πυκνά διάστημα", Tg),
			R("files.open", "Windows", "File window", "Παράθυρο αρχείων", "open files folders|άνοιγμα αρχεία φάκελοι", Bt),
			R("files.view", "Folders", "How folders show", "Πώς φαίνονται οι φάκελοι", "view list icons columns tiles details|προβολή λίστα εικονίδια στήλες πλακίδια", Ch),
			R("files.first", "Folders", "Folders before files", "Οι φάκελοι πριν από τα αρχεία", "sort folders first mixed|ταξινόμηση πρώτα φάκελοι", Tg),
			R("files.ends", "Folders", "Show the endings of names", "Εμφάνιση των επεκτάσεων", "file name extensions|επεκτάσεις ονομάτων αρχείων", Tg),
			R("files.hidden", "Folders", "Show hidden files", "Εμφάνιση κρυφών αρχείων", "hidden files folders|κρυφά αρχεία φάκελοι", Tg),
			R("files.forget", "Folders", "Views and orders of single folders", "Προβολές και σειρές μεμονωμένων φακέλων", "reset folder views|επαναφορά προβολών φακέλων", Bt),
			R("files.native", "Windows' File Explorer", "File Explorer of Windows", "Εξερεύνηση αρχείων των Windows", "native explorer|εγγενής εξερεύνηση", Bt),
			R("files.options", "Windows' File Explorer", "Folder Options of Windows", "Επιλογές φακέλων των Windows", "folder options|επιλογές φακέλων", Bt),

			// ---- Adapts to you
			R("habits.on", "Learning", "Adapt to how I use the PC", "Προσαρμογή στον τρόπο που χρησιμοποιώ τον υπολογιστή", "learn habits track usage privacy|μαθαίνει συνήθειες χρήση απόρρητο", Tg),
			R("habits.pins", "Learning", "Pins on the taskbar and in Start", "Καρφιτσωμένα στη γραμμή εργασιών και στην Έναρξη", "suggest automatic pins|προτάσεις αυτόματα καρφιτσώματα", Ch),
			R("habits.arrange", "Arrange", "Arrange everything by use", "Τακτοποίηση όλων με βάση τη χρήση", "order pins most used|σειρά πιο συχνά", Bt),
			R("habits.forget", "What it knows", "Forget what it learned", "Διαγραφή όσων έμαθε", "delete habits history clear|διαγραφή ιστορικό", Bt),

			// ---- Focus and modes
			R("modes.focus", "Modes", "Focus", "Συγκέντρωση", "concentrate one window dim|εστίαση ένα παράθυρο", Bt),
			R("modes.study", "Modes", "Study", "Μελέτη", "pomodoro timer rounds 25 5|διάβασμα χρονόμετρο γύροι", Bt),
			R("modes.winddown", "Modes", "Wind down", "Χαλάρωση πριν τον ύπνο", "bedtime sleep night relax|ύπνος βράδυ", Bt),
			R("modes.recording", "Modes", "Recording", "Εγγραφή", "record video presentation screen share obs|παρουσίαση βίντεο", Bt),
			R("modes.today", "Modes", "Work today", "Εργασία σήμερα", "minutes focus today|λεπτά σήμερα", In),
			R("modes.which", "What it does", "Mode", "Λειτουργία", "change mode|αλλαγή λειτουργίας", Ch),
			R("modes.work", "What it does", "A round of work", "Ένας γύρος εργασίας", "pomodoro length minutes|διάρκεια λεπτά", Ch),
			R("modes.rest", "What it does", "The rest after it", "Το διάλειμμα μετά", "break pause minutes|παύση λεπτά", Ch),
			R("modes.rounds", "What it does", "Rounds", "Γύροι", "how many rounds|πόσοι γύροι", Ch),
			R("modes.longrest", "What it does", "The longer rest", "Το μεγάλο διάλειμμα", "long break|μεγάλη παύση", Ch),
			R("modes.sound", "What it does", "A sound when a round is over", "Ήχος στο τέλος κάθε γύρου", "bell chime|κουδούνι", Tg),
			R("modes.dim", "What it does", "Everything but the window in use gets darker", "Σκουραίνουν όλα εκτός από το παράθυρο που χρησιμοποιείται", "dim background spotlight|σκίαση φόντο", Sl),
			R("modes.all", "What it does", "On the other screens too", "Και στις άλλες οθόνες", "second monitor dim|δεύτερη οθόνη", Tg),
			R("modes.quiet", "What it does", "Do not disturb", "Μην ενοχλείτε", "notifications silent focus assist|ειδοποιήσεις σίγαση", Tg),
			R("modes.nocards", "What it does", "Put the widgets away", "Απόκρυψη των widgets", "desktop cards clean|καθαρή επιφάνεια εργασίας", Tg),
			R("modes.warm", "What it does", "Light of the screens", "Φως των οθονών", "warm blue light|ζεστό μπλε φως", Ch),
			R("modes.pause", "What it does", "Pause what plays when it begins", "Παύση όσων παίζουν στην αρχή", "music video stop|μουσική βίντεο", Tg),
			R("modes.awake", "What it does", "Keep the screens and the computer on", "Οθόνες και υπολογιστής μένουν αναμμένοι", "awake no sleep caffeine|χωρίς αναστολή", Tg),
			R("modes.ends", "What it does", "It ends", "Τελειώνει", "duration length timer|διάρκεια", Ch),
			R("modes.sleep", "What it does", "The computer", "Ο υπολογιστής", "sleep timer turn off after|χρονοδιακόπτης ύπνου", Ch),
			R("modes.hours", "By itself", "Begin by itself", "Ξεκινά μόνη της", "schedule automatic every day|πρόγραμμα αυτόματα κάθε μέρα", Tg),
			R("modes.from", "By itself", "From", "Από", "start time|ώρα έναρξης", Ch),
			R("modes.until", "By itself", "Until", "Έως", "end time|ώρα λήξης", Ch),
			R("modes.card", "More", "Say when it begins and ends", "Ενημέρωση στην αρχή και στο τέλος", "message card|μήνυμα", Tg),
			R("modes.evening", "More", "Evening light", "Βραδινό φως", "warm screen|ζεστή οθόνη", Dr),
			R("modes.reset", "More", "Put this mode back", "Επαναφορά αυτής της λειτουργίας", "reset default|προεπιλογή", Bt),

			// ---- Evening light
			R("displays.evening", "Arrangement", "Evening light", "Βραδινό φως", "warm blue light night flux|ζεστό μπλε φως νύχτα", Dr),
			R("evening.on", "Evening light", "Warmer screens in the evening", "Πιο ζεστές οθόνες το βράδυ", "blue light flux night light|μπλε φως νυχτερινός φωτισμός", Tg),
			R("evening.off", "Evening light", "For tonight", "Για απόψε", "pause turn off until morning|παύση ως το πρωί", Bt),
			R("evening.when", "Evening light", "When", "Πότε", "sunset sunrise hours schedule|ηλιοβασίλεμα ώρες πρόγραμμα", Ch),
			R("evening.from", "Evening light", "From", "Από", "start time|ώρα έναρξης", Ch),
			R("evening.to", "Evening light", "Until", "Έως", "end time|ώρα λήξης", Ch),
			R("evening.warmth", "Evening light", "How warm", "Πόσο ζεστό", "colour temperature kelvin|θερμοκρασία χρώματος", Sl),
			R("evening.dim", "Evening light", "Darker as well", "Και πιο σκούρο", "brightness dim|φωτεινότητα", Sl),
			R("evening.games", "Where the colours must be right", "Not while a game is in front", "Όχι όσο παίζει παιχνίδι", "games colours|παιχνίδια χρώματα", Tg),
			R("evening.not", "Where the colours must be right", "Not with a program", "Όχι με ένα πρόγραμμα", "photoshop video design exclude|εξαίρεση προγράμματος", Bt),

			// ---- Slipstream
			R("slipstream.on", "While you play", "Get out of the way of games", "Παραμερισμός για τα παιχνίδια", "slipstream game mode gaming performance fps mouse|παιχνίδια απόδοση ποντίκι", Tg),
			R("slipstream.ease", "While you play", "Other programs step back", "Τα άλλα προγράμματα κάνουν πίσω", "background programs efficiency mode priority memory ram|πρόγραμμα παρασκήνιο προτεραιότητα μνήμη", Tg),
			R("slipstream.winkey", "While you play", "The Windows key does nothing", "Το πλήκτρο Windows δεν κάνει τίποτα", "disable windows key game|απενεργοποίηση πλήκτρο windows παιχνίδι", Tg),
			R("slipstream.close", "Close for a game", "Programs to close when a game starts", "Προγράμματα που κλείνουν όταν ξεκινά παιχνίδι", "free memory ram close background|ελευθέρωση μνήμη κλείσιμο", Bt),
			R("slipstream.reopen", "Close for a game", "Open them again after the game", "Άνοιγμα ξανά μετά το παιχνίδι", "reopen programs|άνοιγμα ξανά", Tg),
			R("slipstream.games", "Games", "Add a game", "Προσθήκη παιχνιδιού", "game not found detect|παιχνίδι δεν βρέθηκε", Bt),
			R("slipstream.minimized", "Out of sight", "Minimized programs take less", "Τα ελαχιστοποιημένα προγράμματα παίρνουν λιγότερα", "minimized background efficiency mode battery memory quiet|ελαχιστοποίηση παρασκήνιο μπαταρία μνήμη", Tg),
			R("slipstream.savers", "Memory", "Windows' own memory savers", "Εξοικονόμηση μνήμης των Windows", "sysmain superfetch compression page combining ram memory less|συμπίεση μνήμης ram λιγότερη", Bt),
			R("slipstream.lite", "Light mode", "Light mode", "Ελαφριά λειτουργία", "lite battery laptop weak slow pc memory|μπαταρία φορητός αδύναμος υπολογιστής μνήμη", Ch),
			R("slipstream.activity", "Activity", "Activity", "Δραστηριότητα", "task manager processes memory cpu startup apps end program autostart autoruns starts by itself|διαχείριση εργασιών διεργασίες μνήμη εκκίνηση τερματισμός αυτόματη εκκίνηση", Bt),
			R("slipstream.taskmgr", "Activity", "Open Activity as the Task Manager", "Η Δραστηριότητα ως Διαχείριση Εργασιών", "ctrl shift esc task manager|διαχείριση εργασιών", Tg),

			// ---- Built-in programs
			R("programs.notes", "For every day", "Notes, the notepad", "Σημειώσεις, το σημειωματάριο", "notepad text editor txt notepad++ tabs|σημειωματάριο κείμενο επεξεργαστής", Ch),
			R("programs.photos", "For every day", "Photos", "Φωτογραφίες", "picture viewer image jpg png crop rotate slide show|εικόνες προβολή φωτογραφιών", Ch),
			R("programs.play", "For every day", "Player, for films and music", "Αναπαραγωγή ταινιών και μουσικής", "media player video music mp4 mp3 subtitles|βίντεο μουσική υπότιτλοι αναπαραγωγή", Ch),
			R("programs.calc", "For every day", "Calculator", "Αριθμομηχανή", "calc calculate scientific|υπολογισμοί αριθμομηχανή", Tg),
			R("programs.run", "For the PC", "Run", "Εκτέλεση", "win+r run dialog command open program|εκτέλεση εντολή άνοιγμα προγράμματος", Tg),
			R("programs.about", "For the PC", "About Windows", "Πληροφορίες για τα Windows", "winver version about build|έκδοση πληροφορίες", Tg),
			R("programs.activity", "For the PC", "Activity, the task manager", "Δραστηριότητα, η διαχείριση εργασιών", "task manager services drivers serviwin processes autoruns autostart startup starts by itself run keys context menu handlers add-ins|διαχείριση εργασιών υπηρεσίες οδηγοί αυτόματη εκκίνηση τι ξεκινά μόνο του πρόσθετα", Bt),
			R("programs.seek", "For the PC", "Find files", "Εύρεση αρχείων", "everything voidtools search all files folders name size date duplicates drives|αναζήτηση αρχείων φακέλων όνομα μέγεθος διπλά δίσκοι", Tg),
			R("programs.ask", "Ask an assistant", "Ask about a file or picked words", "Ερώτηση για αρχείο ή επιλεγμένο κείμενο", "ask claude chatgpt gemini perplexity copilot ai assistant right click context menu|ερώτηση τεχνητή νοημοσύνη βοηθός δεξί κλικ", Ch),
			R("programs.askapp", "Ask an assistant", "In its own program", "Στο δικό του πρόγραμμα", "claude app desktop browser assistant|εφαρμογή claude βοηθός περιηγητής", Tg),
			R("programs.show", "For the PC", "For presentations", "Για παρουσιάσεις", "presentation zoom magnify draw annotate break timer board zoomit|παρουσίαση μεγέθυνση σχεδίαση διάλειμμα πίνακας", Dr),
			R("programs.reg", "Advanced", "Registry", "Μητρώο", "regedit registry editor keys values export import undo replace|μητρώο κλειδιά τιμές αντικατάσταση", Tg),
			R("programs.pol", "Advanced", "Policies", "Πολιτικές ομάδας", "gpedit group policy local policies admx replace|πολιτική ομάδας πολιτικές αντικατάσταση", Tg),
			R("programs.svc", "Advanced", "Services", "Υπηρεσίες", "services.msc windows services start stop automatic disabled replace|υπηρεσίες εκκίνηση διακοπή αντικατάσταση", Tg),
			R("programs.tsk", "Advanced", "Scheduled tasks", "Προγραμματισμένες εργασίες", "taskschd.msc task scheduler startup triggers replace|χρονοδιάγραμμα εργασιών προγραμματισμένες εργασίες αντικατάσταση", Tg),
			R("programs.outside", "Outside the launcher", "Ours there too", "Τα δικά μας και εκτός launcher", "edit with notepad default replace system wide calculator key|επεξεργασία με σημειωματάριο αντικατάσταση παντού", Tg),
			R("programs.notepad", "Outside the launcher", "Every Notepad", "Κάθε Σημειωματάριο", "notepad.exe replace other programs editor system wide|αντικατάσταση notepad σε όλα τα προγράμματα", Tg),
			R("programs.kinds", "Outside the launcher", "What opens a kind of file", "Τι ανοίγει κάθε είδος αρχείου", "default apps file types associations txt jpg mp4|προεπιλεγμένες εφαρμογές τύποι αρχείων", Bt),
			R("show.on", "For presentations", "Tools for presentations", "Εργαλεία παρουσίασης", "presentation keys hotkeys shortcuts switch on|παρουσίαση πλήκτρα συντομεύσεις", Tg),
			R("show.zoom", "Tools and keys", "Zoom", "Μεγέθυνση", "magnify larger screen presentation key|μεγέθυνση οθόνης πλήκτρο", Cu),
			R("show.draw", "Tools and keys", "Draw on the screen", "Σχεδίαση στην οθόνη", "annotate pen arrow marker highlight text blur|σημειώσεις βέλος μαρκαδόρος κείμενο θόλωμα", Cu),
			R("show.timer", "Tools and keys", "Break timer", "Χρονόμετρο διαλείμματος", "countdown pause minutes|αντίστροφη μέτρηση διάλειμμα", Cu),
			R("show.live", "Tools and keys", "Live zoom", "Ζωντανή μεγέθυνση", "magnifier magnify live|μεγεθυντικός φακός", Cu),
			R("show.board", "Tools and keys", "Board", "Πίνακας", "whiteboard blackboard draw|λευκός πίνακας μαυροπίνακας", Cu),
			R("show.level", "How they begin", "Zoom begins at", "Αρχική μεγέθυνση", "zoom level size factor|επίπεδο μεγέθυνσης", Ch),
			R("show.minutes", "How they begin", "A break takes", "Διάρκεια διαλείμματος", "break timer minutes length|λεπτά διαλείμματος", Ch),
			R("show.sound", "How they begin", "Sound at the end of a break", "Ήχος στο τέλος του διαλείμματος", "ring bell break timer|ήχος κουδούνι διάλειμμα", Tg),

			// ---- Start & search
			R("start.style", "Start", "Start style", "Στυλ Έναρξης", "windows 7 menu start screen metro|μενού windows 7 οθόνη έναρξης", Ch),
			R("start.boot", "Start", "Open Start at launch", "Άνοιγμα Έναρξης κατά την εκκίνηση", "boot to start|εκκίνηση", Tg),
			R("start.tiles", "Start", "Tile size", "Μέγεθος πλακιδίων", "tile density compact comfortable|πυκνότητα πλακιδίων", Ch),
			R("start.packed", "Start", "Packed grid", "Πυκνό πλέγμα", "auto arrange tiles gaps|αυτόματη τακτοποίηση", Tg),
			R("start.background", "Background", "Start background", "Φόντο Έναρξης", "start wallpaper picture pattern|φόντο εικόνα μοτίβο", Cu),
			R("start.bgcolor", "Background", "Background colour", "Χρώμα φόντου", "start colour|χρώμα έναρξης", Cu),
			R("start.weathercity", "Weather & news", "Weather city", "Πόλη για τον καιρό", "live tiles weather tile location city|καιρός πόλη τοποθεσία", Cu),
			R("start.weatherunits", "Weather & news", "Temperature unit", "Μονάδα θερμοκρασίας", "celsius fahrenheit|κελσίου φαρενάιτ", Ch),
			R("start.news", "Weather & news", "News source", "Πηγή ειδήσεων", "rss atom feed news|ειδήσεις", Ch),
			R("start.newsfeed", "Weather & news", "Feed address", "Διεύθυνση ροής", "rss atom feed url address news|διεύθυνση ροής ειδήσεις", Cu),
			R("start.newsapp", "Weather & news", "News app", "Εφαρμογή ειδήσεων", "open news pin tile|άνοιγμα ειδήσεων καρφίτσωμα", Bt),
			R("start.google", "Weather & news", "Google (Mail & Agenda)", "Google (Αλληλογραφία και Ημερολόγιο)", "gmail calendar sign in|ημερολόγιο σύνδεση", Bt),
			R("start.searchstyle", "Search", "What Search opens", "Τι ανοίγει η αναζήτηση", "quick search window pane spotlight everything win+s|παράθυρο αναζήτησης", Ch),
			R("start.searchfiles", "Search", "Find files by name", "Εύρεση αρχείων με το όνομα", "everything instant file search index names|άμεση αναζήτηση αρχείων ευρετήριο", Tg),
			R("start.searchengine", "Search", "Web search engine", "Μηχανή αναζήτησης", "bing google|αναζήτηση", Ch),
			R("start.explore", "Search", "Explore a place", "Εξερεύνηση τοποθεσίας", "maps places|χάρτες τοποθεσίες", Bt),
			R("start.windows", "More", "Windows Start settings", "Ρυθμίσεις Έναρξης των Windows", "start menu native|εγγενές μενού", Ln, P("ms-settings:personalization-start")),

			// ---- Notifications
			R("notifications.owner", "Who shows them", "Notifications shown by", "Ποιος δείχνει τις ειδοποιήσεις", "own native windows toast banner restore back alchemy|επαναφορά δικές μας μηνύματα", Sg),
			R("notifications.sample", "Who shows them", "Show a sample", "Εμφάνιση δείγματος", "test preview try|δοκιμή", Bt),
			R("notifications.quiet", "When it is quiet", "Do not disturb", "Μην ενοχλείτε", "silent quiet focus how long until tomorrow|σίγαση ησυχία πόση ώρα μέχρι αύριο", Tg),
			R("notifications.quietend", "When it is quiet", "How long", "Για πόση ώρα", "until hour tomorrow|μέχρι ώρα αύριο", Ch),
			R("notifications.hours", "When it is quiet", "Quiet hours", "Ώρες ησυχίας", "night schedule every day from until|νύχτα ώρες πρόγραμμα ησυχία από έως", Tg),
			R("notifications.hoursfrom", "When it is quiet", "Quiet from", "Ησυχία από", "begin start hour|έναρξη ώρα", Ch),
			R("notifications.hoursto", "When it is quiet", "Quiet until", "Ησυχία έως", "end hour morning|λήξη ώρα πρωί", Ch),
			R("notifications.through", "When it is quiet", "Always let through", "Περνούν πάντα", "important priority people|σημαντικά προτεραιότητα άτομα", Dr),
			R("notifications.programs", "How they come", "Programs", "Προγράμματα", "apps per app mute banner|εφαρμογές σίγαση", Dr),
			R("notifications.duration", "How they come", "Show notifications for", "Εμφάνιση ειδοποιήσεων για", "notification duration seconds|διάρκεια ειδοποίησης", Dr),
			R("notifications.sound", "How they come", "Notification sound", "Ήχος ειδοποιήσεων", "sound ring silent|ήχος", Tg),
			R("notifications.recordings", "How they come", "Show in recordings and screenshots", "Εμφάνιση σε εγγραφές και στιγμιότυπα", "obs capture share privacy|εγγραφή οθόνη κοινή χρήση", Tg),
			R("notifications.more", "How they come", "More", "Περισσότερα", "codes hide words missed count|κωδικοί απόκρυψη αριθμός", Dr),
			R("notifications.state", "In Windows", "Windows notifications", "Ειδοποιήσεις των Windows", "toast banners on off|μηνύματα", In, P("ms-settings:notifications")),
			R("notifications.center", "In Windows", "Open notification centre", "Άνοιγμα κέντρου ειδοποιήσεων", "win+n notification center|κέντρο ειδοποιήσεων", Bt),
			R("notifications.settings", "In Windows", "Windows' notification settings", "Ρυθμίσεις ειδοποιήσεων των Windows", "do not disturb apps senders|μην ενοχλείτε", Ln, P("ms-settings:notifications")),
			R("notices.codes", "On the cards", "Button to copy one-time codes", "Κουμπί αντιγραφής κωδικών μιας χρήσης", "otp 2fa login code sms|κωδικός σύνδεσης", Tg),
			R("notices.together", "On the cards", "Keep together what belongs together", "Μαζί όσα ανήκουν μαζί", "chat group same conversation|συνομιλία ομάδα", Tg),
			R("notices.hide", "On the cards", "Hide the words", "Απόκρυψη των λέξεων", "privacy private screen share content|απόρρητο περιεχόμενο", Ch),
			R("notices.autoquiet", "Quiet by itself", "Quiet in games", "Ησυχία στα παιχνίδια", "full screen recording presentation game|πλήρης οθόνη εγγραφή παρουσίαση", Tg),
			R("notices.quietwindows", "Quiet by itself", "Quiet for Windows' ones too", "Ησυχία και για όσα δείχνουν τα Windows", "focus modes do not disturb|λειτουργίες συγκέντρωσης", Tg),
			R("notices.missed", "Quiet by itself", "Tell me what I missed", "Τι έχασα όσο έλειπα", "away summary back|απουσία σύνοψη", Tg),
			R("notices.count", "At the clock", "Count at the clock", "Αριθμός δίπλα στο ρολόι", "badge number unread bar|αδιάβαστα αριθμός γραμμή", Tg),

			// ---- Accessibility
			R("access.textsize", "Vision", "Text size", "Μέγεθος κειμένου", "bigger text font|μεγαλύτερο κείμενο", Ln, P("ms-settings:easeofaccess-display")),
			R("access.colorfilters", "Vision", "Colour filters", "Φίλτρα χρώματος", "color blind grayscale|αχρωματοψία κλίμακα του γκρι", Ln, P("ms-settings:easeofaccess-colorfilter")),
			R("access.highcontrast", "Vision", "High contrast", "Υψηλή αντίθεση", "contrast themes|θέματα αντίθεσης", Ln, P("ms-settings:easeofaccess-highcontrast", "control.exe", "/name Microsoft.EaseOfAccessCenter")),
			R("access.magnifier", "Vision", "Magnifier", "Μεγεθυντικός φακός", "zoom magnify|μεγέθυνση", Bt),
			R("access.animations", "Vision", "Animation effects", "Εφέ κίνησης", "windows animations motion|κινήσεις", Tg, P("ms-settings:easeofaccess-visualeffects", parent: "ms-settings:easeofaccess-display")),
			R("access.reducemotion", "Vision", "Reduce motion everywhere", "Μείωση κίνησης παντού", "reduce animations calm launcher windows|λιγότερες κινήσεις", Tg),
			R("access.mono", "Hearing", "Mono audio", "Μονοφωνικός ήχος", "mono|μονοφωνικό", Ln, P("ms-settings:easeofaccess-audio")),
			R("access.duration", "Hearing", "Show notifications for", "Εμφάνιση ειδοποιήσεων για", "notification duration message|διάρκεια ειδοποίησης", Ch, P("ms-settings:easeofaccess-visualeffects", parent: "ms-settings:easeofaccess-display")),
			R("access.sticky", "Interaction", "Sticky Keys", "Ασύγχρονα πλήκτρα", "shortcuts one key at a time|συντομεύσεις ένα πλήκτρο", Tg, P("ms-settings:easeofaccess-keyboard")),
			R("access.filter", "Interaction", "Filter Keys", "Πλήκτρα φιλτραρίσματος", "ignore brief repeated keystrokes|αγνόηση επαναλήψεων", Tg, P("ms-settings:easeofaccess-keyboard")),
			R("access.toggle", "Interaction", "Toggle Keys", "Πλήκτρα εναλλαγής", "caps lock tone|τόνος caps lock", Tg, P("ms-settings:easeofaccess-keyboard")),
			R("access.caret", "Interaction", "Text cursor width", "Πλάτος δρομέα κειμένου", "caret|δρομέας", Dr),
			R("access.narrator", "Interaction", "Narrator", "Αφηγητής", "screen reader read aloud|ανάγνωση οθόνης", Bt),
			R("access.center", "More", "Ease of Access Center", "Κέντρο Ευκολίας Πρόσβασης", "accessibility control panel|πίνακας ελέγχου", Ln, C("control.exe", "/name Microsoft.EaseOfAccessCenter")),

			// ---- Time & language
			R("time.now", "Clock", "Date and time", "Ημερομηνία και ώρα", "clock today|ρολόι σήμερα", In, P("ms-settings:dateandtime", "control.exe", "timedate.cpl")),
			R("time.24h", "Clock", "24-hour clock", "Ρολόι 24 ωρών", "time format am pm|μορφή ώρας", Tg, P("ms-settings:regionformatting", "control.exe", "intl.cpl")),
			R("time.shortdate", "Clock", "Short date", "Σύντομη ημερομηνία", "date format|μορφή ημερομηνίας", Ch, P("ms-settings:regionformatting", "control.exe", "intl.cpl")),
			R("time.firstday", "Clock", "First day of week", "Πρώτη ημέρα της εβδομάδας", "monday sunday week|δευτέρα κυριακή εβδομάδα", Ch, P("ms-settings:regionformatting", "control.exe", "intl.cpl")),
			R("time.measure", "Clock", "Measurement system", "Σύστημα μέτρησης", "metric us units|μετρικό μονάδες", Ch, P("ms-settings:regionformatting", "control.exe", "intl.cpl")),
			R("time.zone", "Time zone", "Time zone", "Ζώνη ώρας", "utc gmt timezone|ζώνη ώρας", In, P("ms-settings:dateandtime", "control.exe", "timedate.cpl")),
			R("time.clocks", "Time zone", "Additional clocks", "Πρόσθετα ρολόγια", "second clock world clock|δεύτερο ρολόι", Ln, C("control.exe", "timedate.cpl,,1")),
			R("time.display", "Language", "Windows display language", "Γλώσσα εμφάνισης των Windows", "ui language english greek|γλώσσα εμφάνισης", In),
			R("time.region", "Language", "Language & region", "Γλώσσα και περιοχή", "region country formats|περιοχή χώρα μορφές", Ln, P("ms-settings:regionlanguage", "control.exe", "intl.cpl")),
			R("time.admin", "Language", "Administrative language settings", "Ρυθμίσεις γλώσσας διαχείρισης", "non-unicode programs system locale|μη unicode προγράμματα", Ln, C("control.exe", "intl.cpl,,2")),
			R("time.speech", "Language", "Speech", "Ομιλία", "voice recognition|αναγνώριση φωνής", Ln, P("ms-settings:speech")),

			// ---- Apps
			R("apps.defaults", "Default apps", "Default apps", "Προεπιλεγμένες εφαρμογές", "browser email pdf photos music video default|πρόγραμμα περιήγησης email προεπιλογή", Ln, P("ms-settings:defaultapps")),
			R("apps.default.browser", "Default apps", "Web browser", "Πρόγραμμα περιήγησης", "default browser http|προεπιλεγμένο πρόγραμμα περιήγησης", In, P("ms-settings:defaultapps")),
			R("apps.default.email", "Default apps", "Email", "Email", "default mail mailto|προεπιλεγμένο ηλεκτρονικό ταχυδρομείο", In, P("ms-settings:defaultapps")),
			R("apps.default.pdf", "Default apps", "PDF", "PDF", "pdf reader|πρόγραμμα ανάγνωσης pdf", In, P("ms-settings:defaultapps")),
			R("apps.default.photos", "Default apps", "Photos", "Φωτογραφίες", "image viewer jpg|προβολή εικόνων", In, P("ms-settings:defaultapps")),
			R("apps.default.music", "Default apps", "Music", "Μουσική", "music player mp3|αναπαραγωγή μουσικής", In, P("ms-settings:defaultapps")),
			R("apps.default.video", "Default apps", "Video", "Βίντεο", "video player mp4|αναπαραγωγή βίντεο", In, P("ms-settings:defaultapps")),
			R("apps.defaultprograms", "Default apps", "Default Programs", "Προεπιλεγμένα προγράμματα", "file associations|συσχετίσεις αρχείων", Ln, C("control.exe", "/name Microsoft.DefaultPrograms")),
			R("apps.startuplist", "Startup", "Apps that start with Windows", "Εφαρμογές που ξεκινούν με τα Windows", "startup run registry folder|εκκίνηση μητρώο φάκελος", In),
			R("apps.startup", "Startup", "Startup apps", "Εφαρμογές εκκίνησης", "run at sign in autostart|αυτόματη εκκίνηση", Ln, P("ms-settings:startupapps", "taskmgr.exe", "/0 /startup")),
			R("apps.installed", "Apps", "Installed apps", "Εγκατεστημένες εφαρμογές", "uninstall programs features|απεγκατάσταση προγράμματα", Ln, P("ms-settings:installed-apps", "control.exe", "appwiz.cpl")),
			R("apps.optional", "Apps", "Optional features", "Προαιρετικές δυνατότητες", "windows features add|δυνατότητες windows", Ln, P("ms-settings:optionalfeatures")),
			R("apps.extensions", "Files & Explorer", "Show file extensions", "Εμφάνιση επεκτάσεων αρχείων", "file name extensions explorer|επεκτάσεις ονομάτων", Tg, C("control.exe", "folders")),
			R("apps.hidden", "Files & Explorer", "Show hidden files", "Εμφάνιση κρυφών αρχείων", "hidden files folders explorer|κρυφά αρχεία φάκελοι", Tg, C("control.exe", "folders")),

			// ---- Privacy
			R("privacy.security", "Security", "Windows Security", "Ασφάλεια των Windows", "defender antivirus firewall|antivirus τείχος προστασίας", Ln, P("windowsdefender:")),
			R("privacy.defender", "Security", "Defender", "Εξαιρέσεις του Defender", "defender exclusions left out checks antivirus false alarm|εξαιρέσεις defender αντιικό", Dr),

			// ---- About
			R("about.device", "Device", "Device specifications", "Προδιαγραφές συσκευής", "processor ram memory edition version build|επεξεργαστής μνήμη έκδοση", In, P("ms-settings:about", "msinfo32.exe")),
			R("about.gpu", "Device", "Graphics", "Γραφικά", "gpu graphics card video adapter|κάρτα γραφικών", In),
			R("about.displays", "Device", "Displays", "Οθόνες", "monitors resolution|οθόνες ανάλυση", In),
			R("about.copy", "Device", "Copy specs", "Αντιγραφή προδιαγραφών", "copy system info|αντιγραφή πληροφοριών", Bt),
			R("about.rename", "Device", "Rename this PC", "Μετονομασία υπολογιστή", "computer name hostname|όνομα υπολογιστή", Ln, C("SystemPropertiesComputerName.exe")),
			R("about.storage", "Storage", "Storage", "Αποθήκευση", "disk space drives free|χώρος δίσκου", In, P("ms-settings:storagesense", "cleanmgr.exe")),
			R("about.cleanup", "Storage", "Disk Cleanup", "Εκκαθάριση δίσκου", "free space temporary files|ελεύθερος χώρος", Ln, C("cleanmgr.exe")),
			R("about.recycle", "Storage", "Recycle Bin size", "Μέγεθος Κάδου Ανακύκλωσης", "deleted files trash size|μέγεθος κάδου", In),
			R("about.recyclebin", "Storage", "Open Recycle Bin", "Άνοιγμα Κάδου Ανακύκλωσης", "deleted files trash|διαγραμμένα αρχεία κάδος", Ln, P("shell:RecycleBinFolder")),
			R("about.diskmgmt", "Storage", "Disk Management", "Διαχείριση δίσκων", "partitions volumes|διαμερίσματα", Ln, C("diskmgmt.msc")),
			R("about.update", "Windows Update", "Windows Update", "Windows Update", "updates patches|ενημερώσεις", Ln, P("ms-settings:windowsupdate")),
			R("about.updatehistory", "Windows Update", "Update history", "Ιστορικό ενημερώσεων", "installed updates|εγκατεστημένες ενημερώσεις", Ln, P("ms-settings:windowsupdate-history", parent: "ms-settings:windowsupdate")),
			R("about.recovery", "Recovery", "Recovery options", "Επιλογές αποκατάστασης", "reset this pc advanced startup refresh|επαναφορά σύνθετη εκκίνηση", Ln, P("ms-settings:recovery")),
			R("about.protection", "Recovery", "System protection", "Προστασία συστήματος", "restore point system restore|σημείο επαναφοράς", Ln, C("SystemPropertiesProtection.exe")),
			R("about.activation", "Recovery", "Activation", "Ενεργοποίηση", "product key license|κλειδί προϊόντος άδεια", Ln, P("ms-settings:activation")),

			// ---- Launcher
			R("launcher.profile", "Style", "Style", "Στυλ", "preset ready-made looks experience profile macos mac apple windows 8.1 windows 7 native original|προφίλ έτοιμες εμφανίσεις στυλ εμφάνιση αλλαγή", Cu),
			R("launcher.logon", "Startup", "Start at sign-in", "Έναρξη κατά τη σύνδεση", "autostart logon task|αυτόματη εκκίνηση", Tg),
			R("launcher.bootcover", "Startup", "Hide the Windows desktop while loading", "Απόκρυψη των Windows όσο φορτώνει", "show the desktop instantly at sign-in boot cover startup sign in fast native taskbar preload|εκκίνηση σύνδεση γρήγορα εγγενής γραμμή", Tg),
			R("launcher.runkey", "Startup", "Second way to start at sign-in", "Δεύτερος τρόπος εκκίνησης", "also add a run-key entry registry run autostart|μητρώο", Tg),
			R("launcher.safemode", "Startup", "Safe mode", "Ασφαλής λειτουργία", "safe mode recovery|ασφαλής λειτουργία", In),
			R("launcher.dominant", "Shell", "Replace the Windows taskbar and Start", "Αντικατάσταση γραμμής εργασιών και Έναρξης", "dominant mode takeover shell replace|αντικατάσταση κελύφους", Tg),
			R("launcher.taskbar", "Shell", "Use this taskbar", "Χρήση αυτής της γραμμής εργασιών", "win8.1 taskbar replace taskbar|αντικατάσταση γραμμής", Tg),
			R("launcher.suspend", "Shell", "Put the Windows Start menu to sleep", "Αναστολή της Έναρξης των Windows", "suspend native start host startmenuexperiencehost|αναστολή", Tg),
			R("launcher.replacestart", "Shell", "Windows key opens this Start", "Το πλήκτρο Windows ανοίγει αυτή την Έναρξη", "replace the start button windows key start button|πλήκτρο windows", Tg),
			R("launcher.lightrender", "Performance", "Use less memory on other monitors", "Λιγότερη μνήμη στις άλλες οθόνες", "light rendering on other monitors software rendering memory second monitor|μνήμη δεύτερη οθόνη", Tg),
			R("launcher.softwarerender", "Performance", "Use less memory", "Λιγότερη μνήμη", "lighter rendering software rendering memory gpu graphics card restart lighter|λογισμικό μνήμη κάρτα γραφικών επανεκκίνηση ελαφρύ", Tg),
			R("launcher.windowscard", "Performance", "Smooth windows", "Ομαλά παράθυρα", "smooth scrolling animations graphics card gpu file explorer files settings task manager window|κάρτα γραφικών ομαλή κύλιση κινήσεις παράθυρα αρχεία", Tg),
			R("launcher.fullscreen", "PC settings window", "Open full screen", "Άνοιγμα σε πλήρη οθόνη", "window size full screen|πλήρης οθόνη", Tg),
			R("launcher.allsettingshub", "PC settings window", "All settings opens this window", "Το «Όλες οι ρυθμίσεις» ανοίγει αυτό το παράθυρο", "action center opens pc settings all settings action center quick settings shift|όλες οι ρυθμίσεις κέντρο ενεργειών", Tg),
			R("launcher.autorecover", "Recovery", "Repair the taskbar automatically", "Αυτόματη επιδιόρθωση γραμμής εργασιών", "auto-recover the shell explorer restart|επανεκκίνηση explorer", Tg),
			R("launcher.forcereboot", "Recovery", "Restart the PC if Windows cannot recover", "Επανεκκίνηση υπολογιστή αν δεν ανακάμψουν τα Windows", "force-reboot if explorer can't recover reboot last resort|επανεκκίνηση", Tg),
			R("launcher.safety", "Recovery", "Safety", "Ασφάλεια και διάσωση", "rescue black screen recovery restore point|διάσωση μαύρη οθόνη ανάκτηση σημείο επαναφοράς", Dr),
			R("defender.state", "Microsoft Defender", "Microsoft Defender", "Microsoft Defender", "antivirus defender state virus|αντιικό κατάσταση ιοί", In),
			R("defender.launcher", "The launcher", "Leave the launcher's own folder out", "Εξαίρεση του φακέλου του εκκινητή", "defender exclusion launcher folder false alarm antivirus|εξαίρεση φάκελος εκκινητής αντιικό", Bt),
			R("defender.all", "Left out of its checks", "The whole list", "Ολόκληρη η λίστα", "defender exclusions list left out|εξαιρέσεις λίστα αντιικό", Bt),
			R("safety.rescue", "When the screen shows nothing useful", "Rescue page", "Σελίδα διάσωσης", "black screen blind recovery graphics driver restart safe resolution winre|μαύρη οθόνη διάσωση ανάκτηση οδηγός γραφικών επανεκκίνηση", Bt),
			R("safety.watch", "When the screen shows nothing useful", "Watch for a black screen", "Έλεγχος για μαύρη οθόνη", "black screen detect automatic|μαύρη οθόνη ανίχνευση αυτόματα", Tg),
			R("safety.voice", "When the screen shows nothing useful", "Say the choices aloud", "Οι επιλογές ακούγονται", "voice speak speech|φωνή ομιλία", Tg),
			R("safety.key", "When the screen shows nothing useful", "Keys that work without the launcher", "Πλήκτρα και χωρίς τον εκκινητή", "shortcut hotkey rescue start menu|συντόμευση πλήκτρα", Tg),
			R("safety.recovery", "Before something changes", "Windows recovery", "Ανάκτηση των Windows", "winre recovery environment repair|περιβάλλον ανάκτησης επιδιόρθωση", In),
			R("safety.point", "Before something changes", "Restore point", "Σημείο επαναφοράς", "system restore checkpoint backup driver|επαναφορά συστήματος αντίγραφο οδηγός", Bt),
			R("safety.back", "Before something changes", "Go back to a restore point", "Επιστροφή σε σημείο επαναφοράς", "system restore rstrui|επαναφορά συστήματος", Bt),
			R("launcher.export", "Profiles", "Back up my layout", "Αντίγραφο της διάταξής μου", "portable profile export import backup layout|εξαγωγή εισαγωγή αντίγραφο", Bt),
			R("launcher.mods", "Advanced", "Customize menus and colours", "Προσαρμογή μενού και χρωμάτων", "mods modding theme own commands context menu hide rows|προσαρμογή δικές μου εντολές χρώματα θέμα", Bt),
			R("launcher.experiments", "Advanced", "Experiments", "Πειράματα", "experimental|πειραματικά", Dr),
			R("launcher.diagnostics", "Advanced", "Diagnostics", "Διαγνωστικά", "dwm telemetry composition status|τηλεμετρία", Dr),
			R("launcher.restart", "Advanced", "Restart the launcher", "Επανεκκίνηση εκκινητή", "restart reload|επανεκκίνηση", Bt),
			R("experiments.enable", "Experiments", "Enable allowlisted experiments", "Ενεργοποίηση πειραμάτων", "experiments|πειράματα", Tg),
			R("experiments.audit", "Diagnostics", "Export compatibility audit", "Εξαγωγή ελέγχου συμβατότητας", "audit report|αναφορά", Ln),
			R("experiments.journal", "Diagnostics", "Open experiment journal", "Ημερολόγιο πειραμάτων", "journal rollback|ημερολόγιο", Ln),
			R("diag.dwm", "Diagnostics", "DWM frame-timing telemetry", "Τηλεμετρία χρονισμού DWM", "frame timing capture|χρονισμός καρέ", Tg),
			R("diag.capture", "Diagnostics", "Capture frame timing", "Καταγραφή χρονισμού καρέ", "capture 5 seconds|καταγραφή", Bt),
			R("diag.status", "Status", "Composition status", "Κατάσταση σύνθεσης", "backend status|κατάσταση", In),
			R("diag.profile", "Status", "Experience profile status", "Κατάσταση προφίλ", "active profile slots|ενεργό προφίλ", In),

			// ---- Control Panel & tools
			R("tools.own", "Control Panel", "Open this page as the Control Panel", "Αυτή η σελίδα ως Πίνακας Ελέγχου", "control panel quick own launcher|πίνακας ελέγχου γρήγορα", Tg),
			R("tools.windows", "Control Panel", "Windows' own Control Panel", "Ο Πίνακας Ελέγχου των Windows", "classic control panel explorer native|κλασικός πίνακας ελέγχου", Bt),
			R("tools.controlpanel", "Control Panel", "Control Panel items", "Στοιχεία Πίνακα Ελέγχου", "applets cpl|μικροεφαρμογές", Cu),
			R("tools.admin", "Administrative tools", "Administrative tools", "Εργαλεία διαχείρισης", "services event viewer task scheduler|υπηρεσίες προβολή συμβάντων", Cu),
			R("tools.performance", "Performance tools", "Performance tools", "Εργαλεία απόδοσης", "task manager resource monitor process explorer latencymon|διαχείριση εργασιών", Cu)
		};
	}

	// ---- Search index of the hub rows and pages -------------------------------------------------------------------

	private static SystemSearchIndex? _index;

	// The hub's own small index (about 230 entries), built once and kept: pages are SettingsPage hits ("hub:<page>"),
	// rows Setting hits ("hub:<row>"), both with the English name, the Greek name as alt name and the keywords of both
	// languages, ranked by the same ranker as the Windows 7 Start menu (stems, Greek folding, typos).
	internal static SystemSearchIndex SearchIndex
	{
		get
		{
			if (_index != null)
			{
				return _index;
			}
			lock (Gate)
			{
				if (_index == null)
				{
					SystemSearchData data = new SystemSearchData
					{
						Schema = SystemSearchData.CurrentSchema,
						UiLanguage = "en-US",
						Languages = new[] { "en-US", "el-GR" }
					};
					foreach (HubPage p in Pages)
					{
						if (p.Id == "recent")
						{
							continue;
						}
						data.Hits.Add(new SystemHit
						{
							Id = "hub:" + p.Id,
							Kind = SystemHitKind.SettingsPage,
							Name = p.Title,
							AltNames = new[] { p.TitleEl }.Concat(p.Aliases).ToArray(),
							Keywords = SplitKeywords(p.Keywords),
							Launch = SystemLaunchKind.Uri,
							Target = "win81:pcsettings?page=" + p.Id
						});
					}
					foreach (HubRow r in Rows)
					{
						data.Hits.Add(new SystemHit
						{
							Id = "hub:" + r.Id,
							Kind = SystemHitKind.Setting,
							Name = r.Title,
							AltNames = new[] { r.TitleEl }.Concat(r.Aliases).ToArray(),
							Keywords = SplitKeywords(r.Keywords),
							Launch = SystemLaunchKind.Uri,
							Target = "win81:pcsettings?row=" + r.Id
						});
					}
					_index = SystemSearchIndex.FromData(data, "hub", 0.0, compact: true);
				}
			}
			return _index;
		}
	}

	internal const string Link = "win81:pcsettings?";

	// What the search box of the bar shows of them, best first: pages and rows with a control of their own.
	internal static List<(SystemHit Hit, int Match)> Find(SearchQuery query, HubCaps? caps, int most)
	{
		List<(SystemHit, int)> list = new List<(SystemHit, int)>();
		foreach ((SystemHit h, int m) in SearchIndex.Rank(query).OrderByDescending(x => x.Match).ThenBy(x => x.Hit.Kind == SystemHitKind.SettingsPage ? 0 : 1))
		{
			// (a page also by a word that only describes it, as "wallpaper" does)
			if (list.Count == most || m < (h.Kind == SystemHitKind.SettingsPage ? 150 : SystemSearchIndex.NameFloor))
			{
				if (list.Count == most)
				{
					break;
				}
				continue;
			}
			string id = h.Id.Substring(4);
			if (Row(id) is HubRow r && h.Kind == SystemHitKind.Setting ? StartSearchable(r, caps) : h.Kind == SystemHitKind.SettingsPage && id is not ("home" or "touchpad"))
			{
				list.Add((h, m));
			}
		}
		return list;
	}

	// Under which page of them a setting is, for the line below its name.
	internal static string PageOf(SystemHit h)
	{
		string id = h.Id.Substring(4), page = h.Kind == SystemHitKind.Setting ? Row(id)?.Page ?? "" : id.Contains('/') ? id.Substring(0, id.IndexOf('/')) : "";
		return Pages.FirstOrDefault(p => p.Id == page)?.Title is string t ? "PC settings  \u00B7  " + t : "PC settings";
	}

	private static string[] SplitKeywords(string keywords)
	{
		return keywords.Split(new[] { '|', ' ' }, StringSplitOptions.RemoveEmptyEntries);
	}
}
