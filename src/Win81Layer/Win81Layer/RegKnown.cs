#nullable enable

using System;
using System.Collections.Generic;

namespace Win81Layer;

// What the keys are for that one comes across again and again: one plain sentence each.
internal static class RegKnown
{
	private const string Cv = @"SOFTWARE\Microsoft\Windows\CurrentVersion\", Nt = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\", Ccs = @"SYSTEM\CurrentControlSet\";

	// Without the root: what stands in both HKLM and HKCU is for everyone in one and for you in the other.
	private static readonly Dictionary<string, string> Both = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
	{
		[Cv + "Run"] = "These programs start when {who} in.", [Cv + "RunOnce"] = "These start once, the next time {who} in, and are then taken out of here.", [Cv + "Uninstall"] = "The installed programs, as the list for removing them shows them.",
		[Cv + "Policies"] = "Rules for Windows. Better changed in Policies, where each one is explained.", ["SOFTWARE\\Policies"] = "Rules for Windows and programs. Better changed in Policies, where each one is explained.", [Cv + "App Paths"] = "The short names of programs, as they can be typed into Run.",
		["SOFTWARE\\Classes"] = "Which program opens which kind of file, and what stands in their menus.", [Cv + "Explorer"] = "How folders, the taskbar and Start behave.", [Cv + "Explorer\\Advanced"] = "The options of folders and the taskbar: hidden files, file endings and more.",
		[Cv + "Explorer\\Shell Folders"] = "Where the folders of {whose} are. Only a copy: change \"User Shell Folders\" instead.", [Cv + "Explorer\\User Shell Folders"] = "Where Desktop, Documents, Downloads and the others really are.", [Cv + "Explorer\\StartupApproved"] = "Which of the programs that start by themselves were switched off.",
		[Cv + "Explorer\\FileExts"] = "Which program was chosen for each kind of file.", [Cv + "Internet Settings"] = "The proxy and the security zones of Windows.", [Cv + "Shell Extensions"] = "Parts of programs that live inside Explorer.", [Nt + "AppCompatFlags"] = "How old programs are made to work, and what was set under Compatibility.",
		[Nt + "AppCompatFlags\\Layers"] = "What was set on the page Compatibility of each program.", ["Environment"] = "The variables of your account, PATH among them.", ["Software\\Microsoft\\Windows\\DWM"] = "Colours and glass of the windows.", [Nt + "Windows"] = "Old settings of Windows; \"Load\" and \"Run\" in it start programs too."
	};

	private static readonly Dictionary<string, string> Machine = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
	{
		[Nt + "Winlogon"] = "What happens when somebody signs in. A wrong \"Shell\" or \"Userinit\" leaves an empty screen.", [Nt + "Image File Execution Options"] = "Settings for single programs by the name of their file. \"Debugger\" starts something else in their place.",
		[Nt.TrimEnd('\\')] = "The version of Windows and much of its inner setup.", [Nt + "ProfileList"] = "The accounts that have a folder on this PC, and where it is.", [Nt + "Fonts"] = "The installed fonts and their files.", [Nt + "Svchost"] = "Which services share a process.", [Nt + "Schedule"] = "The book of the scheduled tasks. Better changed in Tasks.",
		[Nt + "NetworkList"] = "The networks this PC has been in.", [Nt + "Multimedia\\SystemProfile"] = "How much of the processor sound and games get before the rest.", [Nt + "Perflib"] = "The counters of Windows' performance monitor.",
		[Ccs.TrimEnd('\\')] = "The setup Windows runs with now.", [Ccs + "Services"] = "Every service and driver has a key here. Better changed in Services.", [Ccs + "Control"] = "How Windows starts and works inside.", [Ccs + "Enum"] = "Every device this PC has ever had. Windows keeps it by itself.",
		[Ccs + "Control\\Session Manager"] = "What Windows does first when it starts.", [Ccs + "Control\\Session Manager\\Environment"] = "The variables for everyone, PATH among them.", [Ccs + "Control\\Session Manager\\Memory Management"] = "The page file and how memory is used.", [Ccs + "Control\\Session Manager\\Power"] = "Fast startup and sleep.",
		[Ccs + "Control\\Class"] = "The kinds of devices and the drivers that stand before or behind them.", [Ccs + "Control\\Lsa"] = "How signing in is checked. A wrong value here can lock everyone out.", [Ccs + "Control\\Terminal Server"] = "Remote desktop: whether others may connect.", [Ccs + "Control\\SafeBoot"] = "What is started in safe mode.",
		[Ccs + "Control\\GraphicsDrivers"] = "How Windows works with the graphics card.", [Ccs + "Control\\Power"] = "Energy plans and sleep.", [Ccs + "Control\\PriorityControl"] = "How the processor is shared between what is in front and the rest.", [Ccs + "Control\\Keyboard Layout"] = "Which key does what; \"Scancode Map\" swaps them.",
		[Ccs + "Control\\TimeZoneInformation"] = "The time zone.", [Ccs + "Control\\ComputerName"] = "The name of this PC. Better changed in settings.", [Ccs + "Services\\Tcpip\\Parameters"] = "The setup of the network: name, DNS and more.", ["SYSTEM\\Setup"] = "Notes of the setup of Windows.", ["SYSTEM\\MountedDevices"] = "Which drive has which letter.",
		["SYSTEM\\Select"] = "Which of the numbered control sets is used.", ["HARDWARE"] = "What Windows found when it started. It is made anew at every start.", ["SAM"] = "The accounts of this PC. Windows alone reads and writes here.", ["SECURITY"] = "Secrets and rights of this PC. Windows alone reads and writes here.",
		["SOFTWARE\\WOW6432Node"] = "The same as SOFTWARE, for programs of 32 bits.", ["SOFTWARE\\Microsoft\\Windows Defender"] = "The protection of Windows. It is changed in Windows Security.", ["SOFTWARE\\RegisteredApplications"] = "The programs that can be chosen as a default.",
		[Cv + "Authentication\\LogonUI"] = "What the page for signing in shows.", [Cv + "WindowsUpdate"] = "How updates come. Better changed in settings or Policies.", [Cv + "Appx"] = "The apps from the Store, for everyone."
	};

	private static readonly Dictionary<string, string> Own = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
	{
		["Control Panel"] = "Your settings of mouse, keyboard, sound, colours and language.", ["Control Panel\\Desktop"] = "The desktop picture, the screen saver and how fast menus open.", ["Control Panel\\Mouse"] = "Speed, double click and buttons of the mouse.", ["Control Panel\\Keyboard"] = "How fast keys repeat.", ["Control Panel\\Cursors"] = "The pointers of the mouse.",
		["Control Panel\\International"] = "How dates, times and numbers are written.", ["Control Panel\\Accessibility"] = "Help for seeing, hearing and typing.", ["Keyboard Layout"] = "The keyboards of your languages.", ["Software"] = "The settings programs keep for you, mostly one key for each maker.", ["Network"] = "Your network drives.", ["Printers"] = "Your printers.", ["Volatile Environment"] = "Variables that are gone when you sign out."
	};

	private static readonly Dictionary<string, string> Roots = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
	{
		["HKEY_CLASSES_ROOT"] = "Kinds of files and parts of programs: those for everyone and yours, laid over each other.", ["HKEY_CURRENT_USER"] = "Your own settings. The same as your part of HKEY_USERS.", ["HKEY_LOCAL_MACHINE"] = "The settings of this PC, for everyone.", ["HKEY_USERS"] = "The settings of all who are signed in, and of Windows itself.", ["HKEY_CURRENT_CONFIG"] = "The hardware setup in use now."
	};

	// What stands directly below these is always of one kind.
	private static readonly (string Above, string Words)[] Below =
	{
		(Ccs + "Services", "One service or driver. Better changed in Services."), (Cv + "Uninstall", "One installed program."), (Nt + "Image File Execution Options", "Settings for every program with this file name."), (Nt + "ProfileList", "One account on this PC."), (Cv + "App Paths", "One program that Run knows by this name."), (Ccs + "Control\\Class", "One kind of device.")
	};

	internal static int Count => Both.Count + Machine.Count + Own.Count + Roots.Count;

	internal static IEnumerable<string> All
	{
		get
		{
			foreach (string k in Roots.Keys) { yield return k; }
			foreach (string k in Machine.Keys) { yield return "HKEY_LOCAL_MACHINE\\" + k; }
			foreach (string k in Own.Keys) { yield return "HKEY_CURRENT_USER\\" + k; }
			foreach (string k in Both.Keys) { yield return "HKEY_LOCAL_MACHINE\\" + k; yield return "HKEY_CURRENT_USER\\" + k; }
		}
	}

	// Null: nothing is known of it.
	internal static string? Of(string path)
	{
		int cut = path.IndexOf('\\');
		if (cut < 0)
		{
			return Roots.GetValueOrDefault(path);
		}
		string root = path.Substring(0, cut), rest = path.Substring(cut + 1);
		if (root.Equals("HKEY_USERS", StringComparison.OrdinalIgnoreCase))
		{
			// (the settings of one account stand there as they do in its own HKEY_CURRENT_USER)
			int next = rest.IndexOf('\\');
			if (next < 0)
			{
				return rest.EndsWith("_Classes", StringComparison.OrdinalIgnoreCase) ? "Kinds of files of one account." : rest switch { ".DEFAULT" or "S-1-5-18" => "The settings Windows itself uses, also before anyone signs in.", "S-1-5-19" or "S-1-5-20" => "The settings of services with few rights.", _ => rest.StartsWith("S-1-", StringComparison.OrdinalIgnoreCase) ? "The settings of one account." : null };
			}
			(root, rest) = ("HKEY_CURRENT_USER", rest.Substring(next + 1));
		}
		bool machine = root.Equals("HKEY_LOCAL_MACHINE", StringComparison.OrdinalIgnoreCase), user = root.Equals("HKEY_CURRENT_USER", StringComparison.OrdinalIgnoreCase);
		if (!machine && !user)
		{
			return null;
		}
		const string narrow = "SOFTWARE\\WOW6432Node\\";
		bool thin = rest.StartsWith(narrow, StringComparison.OrdinalIgnoreCase);
		if (thin)
		{
			rest = "SOFTWARE\\" + rest.Substring(narrow.Length);
		}
		if (rest.StartsWith("SYSTEM\\ControlSet00", StringComparison.OrdinalIgnoreCase) && rest.Length > 20)
		{
			rest = "SYSTEM\\CurrentControlSet" + rest.Substring(20);
		}
		string? words = (machine ? Machine : Own).GetValueOrDefault(rest) ?? Both.GetValueOrDefault(rest)?.Replace("{who}", machine ? "anyone signs" : "you sign").Replace("{whose}", machine ? "everyone" : "your account");
		if (words == null)
		{
			int last = rest.LastIndexOf('\\');
			foreach ((string above, string say) in Below)
			{
				if (last == above.Length && rest.StartsWith(above, StringComparison.OrdinalIgnoreCase))
				{
					words = say;
				}
			}
		}
		return words != null && thin ? words + " (For programs of 32 bits.)" : words;
	}
}
