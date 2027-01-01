#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;

namespace Win81Layer;

// The person whose desktop this is, when the window runs in the account of an administrator whose password was typed: HKEY_CURRENT_USER,
// the startup folder and the folders for data are then the administrator's, and "For you" would mean somebody else.
internal sealed class AutoPerson
{
	internal readonly string Sid, Name;

	private readonly string _top;

	private readonly Dictionary<string, string> _words = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);   // what %APPDATA% and the like are for them

	private readonly string _startup;

	// read: the text of one value of the registry, empty when it is not there.
	internal AutoPerson(string sid, string name, Func<string, string, string> read)
	{
		(Sid, Name, _top) = (sid, name, AutoLook.Users + "\\" + sid);
		// (Windows keeps them there as long as somebody is signed in, and the desktop is theirs, so they are)
		foreach (string word in new[] { "USERPROFILE", "APPDATA", "LOCALAPPDATA", "USERNAME", "USERDOMAIN", "HOMEDRIVE", "HOMEPATH" })
		{
			if (read(_top + @"\Volatile Environment", word) is { Length: > 0 } is_)
			{
				_words[word] = is_;
			}
		}
		string home = _words.GetValueOrDefault("USERPROFILE") ?? Environment.ExpandEnvironmentVariables(read(AutoLook.Machine + AutoLook.Nt + @"\ProfileList\" + sid, "ProfileImagePath"));
		if (home.Length > 0)
		{
			_words.TryAdd("USERPROFILE", home);
			_words.TryAdd("APPDATA", home + @"\AppData\Roaming");
			_words.TryAdd("LOCALAPPDATA", home + @"\AppData\Local");
		}
		if (_words.TryGetValue("LOCALAPPDATA", out string? local))
		{
			(_words["TEMP"], _words["TMP"]) = (local + @"\Temp", local + @"\Temp");
		}
		string folder = Expand(read(_top + AutoLook.Cv + @"\Explorer\User Shell Folders", "Startup"));
		_startup = folder.Length > 0 || home.Length == 0 ? folder : _words["APPDATA"] + @"\Microsoft\Windows\Start Menu\Programs\Startup";
	}

	internal string Startup => _startup;

	// HKEY_CURRENT_USER\… is their part of HKEY_USERS.
	internal string Key(string key) => key.StartsWith(AutoLook.Me, StringComparison.OrdinalIgnoreCase) && (key.Length == AutoLook.Me.Length || key[AutoLook.Me.Length] == '\\') ? _top + key.Substring(AutoLook.Me.Length) : key;

	internal string Expand(string s)
	{
		if (s.Contains('%'))
		{
			foreach ((string word, string is_) in _words)
			{
				s = s.Replace("%" + word + "%", is_, StringComparison.OrdinalIgnoreCase);
			}
		}
		return Environment.ExpandEnvironmentVariables(s);
	}

	private static AutoPerson? _now;

	// Null: this window runs in the account of the one who looks at it.
	internal static AutoPerson? Now => ToolRun.For is not { } who ? null : _now ??= new AutoPerson(who.Value, ToolRun.NameOf(who), static (key, name) => RegKeys.Value(key, name, out _) is { } v && RegText.IsText(v.Type) ? RegText.Str(v.Data).Trim() : "");
}

// What lies where, as far as it matters for putting it back.
[Flags]
internal enum AutoSpot
{
	Own = 0,
	Open = 1,      // any program of the user could have written it, and this window has more rights than they have
	Another = 2,   // it is the place of the account the window runs in, which is not the one whose desktop this is
	Closed = 4     // it can be read here, and only an administrator can take it away
}

// Copies that are found again from every account: what was changed for the whole PC by somebody who typed the password of an administrator
// would otherwise lie in the profile of that one. Everybody reads there and only administrators write, because what is put back from there
// is put back with their rights. It lies straight below ProgramData, where nobody else can take it away and put another one in its place.
internal static class AutoShared
{
	internal static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Win81Layer-starts");

	internal const string Everyone = @"all\";

	private static readonly SecurityIdentifier Admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), Itself = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), Users = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null),
		Installer = new SecurityIdentifier("S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464");

	internal static DirectorySecurity Rules()
	{
		DirectorySecurity s = new DirectorySecurity();
		s.SetOwner(Admins);
		s.SetAccessRuleProtection(true, false);   // (ProgramData hands down that everybody may make files)
		foreach ((SecurityIdentifier who, FileSystemRights may) in new[] { (Admins, FileSystemRights.FullControl), (Itself, FileSystemRights.FullControl), (Users, FileSystemRights.ReadAndExecute) })
		{
			s.AddAccessRule(new FileSystemAccessRule(who, may, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
		}
		return s;
	}

	// Somebody else can have made a folder of this name first. What lies in such a one is not looked at.
	internal static bool Safe(DirectorySecurity s)
	{
		const int writes = (int)(FileSystemRights.WriteData | FileSystemRights.AppendData | FileSystemRights.WriteAttributes | FileSystemRights.WriteExtendedAttributes | FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership) | 0x50000000;
		bool High(IdentityReference? who) => who is SecurityIdentifier sid && (sid == Admins || sid == Itself || sid == Installer);
		if (!High(s.GetOwner(typeof(SecurityIdentifier))))
		{
			return false;
		}
		foreach (FileSystemAccessRule r in s.GetAccessRules(true, true, typeof(SecurityIdentifier)))
		{
			if (r.AccessControlType == AccessControlType.Allow && ((int)r.FileSystemRights & writes) != 0 && !High(r.IdentityReference))
			{
				return false;
			}
		}
		return true;
	}

	internal static bool Ready()
	{
		try
		{
			DirectoryInfo d = new DirectoryInfo(Folder);
			if (!d.Exists)
			{
				return false;
			}
			bool safe = (d.Attributes & FileAttributes.ReparsePoint) == 0 && Safe(d.GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner));
			if (!safe && !_told)
			{
				_told = true;
				Logger.Log("What starts: " + Folder + " can be written by others, so it is not used");
			}
			return safe;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SystemException)
		{
			Logger.Log("What starts: " + Folder + ": " + ex.Message);
			return false;
		}
	}

	private static bool _told;

	// True: it is there and can be written from here.
	internal static bool Make()
	{
		if (ToolRun.Testing || !InteractiveProcessLauncher.Elevated)
		{
			return false;
		}
		try
		{
			DirectoryInfo d = new DirectoryInfo(Folder);
			if (!d.Exists)
			{
				d.Create(Rules());   // (with its rules from the first moment on)
			}
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SystemException)
		{
			Logger.Log("What starts: " + Folder + ": " + ex.Message);
		}
		return Ready();
	}

	// Where Windows asks before it gives administrator rights, the programs of an administrator do not have them either.
	internal static bool Asks => RegKeys.Value(AutoLook.Machine + AutoLook.Cv + @"\Policies\System", "EnableLUA", out _) is not { } v || RegText.Number(v) != 0UL;

	// A file that is there as a whole or not at all, also when the power goes in the next moment.
	internal static void Write(string file, byte[] data)
	{
		Directory.CreateDirectory(Path.GetDirectoryName(file)!);
		using (FileStream f = new FileStream(file + ".part", FileMode.Create, FileAccess.Write))
		{
			f.Write(data);
			f.Flush(true);
			QaThrough++;
		}
		File.Move(file + ".part", file, overwrite: true);
	}

	internal static int QaThrough;   // how many were written through to the disk
}
