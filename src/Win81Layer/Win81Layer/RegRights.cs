#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;

namespace Win81Layer;

// Who may do what with a key, in plain words. It is only shown: giving rights and taking a key over are left to Windows' own editor.
internal static class RegRights
{
	internal sealed record Entry(string Who, string May, string Where, string From, bool No, bool Change)
	{
		internal string Id => Who + "\0" + May + "\0" + Where + "\0" + No;
	}

	// Open: it has no list at all, so everybody may do everything. A list in which nobody stands lets nobody in.
	internal sealed record Now(string Owner, List<Entry> All, bool Read, bool Change, bool Alone, bool Open, string? Error);

	private const int Set = 2, Make = 4, See = 0x19, Full = 0xF003F;

	internal static Now Of(string path)
	{
		bool read = May(path, See), change = May(path, Set | Make);
		byte[]? d = RegKeys.Guarded(path, out int error);
		if (d == null)
		{
			return new Now("", new List<Entry>(), read, change, false, false, RegKeys.Why(error));
		}
		return Of(new RawSecurityDescriptor(d, 0), read, change);
	}

	internal static Now Of(RawSecurityDescriptor s, bool read, bool change)
	{
		List<(string Who, int Mask, bool Here, bool Under, bool Given, bool No)> all = new List<(string, int, bool, bool, bool, bool)>();
		foreach (GenericAce a in s.DiscretionaryAcl ?? new RawAcl(2, 0))
		{
			if (a is CommonAce { AceQualifier: AceQualifier.AccessAllowed or AceQualifier.AccessDenied } c)
			{
				all.Add((NameOf(c.SecurityIdentifier), Plain(c.AccessMask), (c.AceFlags & AceFlags.InheritOnly) == 0, (c.AceFlags & AceFlags.ContainerInherit) != 0, c.IsInherited, c.AceQualifier == AceQualifier.AccessDenied));
			}
		}
		// (Windows often writes the same twice, once for the key and once for those below it)
		List<Entry> told = all.GroupBy(a => (a.Who, a.Mask, a.Given, a.No)).Select(g => new Entry(g.Key.Who, Word(g.Key.Mask, g.Key.No), g.Any(a => a.Here) ? g.Any(a => a.Under) ? "Here and below" : "Only here" : "Only below", g.Key.Given ? "The key above" : "This key", g.Key.No, (g.Key.Mask & (Set | Make)) != 0)).ToList();
		return new Now(s.Owner == null ? "" : NameOf(s.Owner), told, read, change, (s.ControlFlags & ControlFlags.DiscretionaryAclProtected) != 0, s.DiscretionaryAcl == null, null);
	}

	private static bool May(string path, int rights)
	{
		if (RegKeys.Open(path, rights, out nint key) != 0)
		{
			return false;
		}
		RegKeys.Close(key);
		return true;
	}

	private static int Plain(int mask) => (mask & 0x10000000) != 0 ? Full : ((mask & unchecked((int)0x80000000)) != 0 ? See | 0x20000 : 0) | ((mask & 0x40000000) != 0 ? Set | Make | 0x20000 : 0) | mask & Full;

	private static string Word(int mask, bool no)
	{
		string w = (mask & Full) == Full ? "everything" : (mask & (Set | Make)) == (Set | Make) ? (mask & 0x10000) != 0 ? "read, change and delete" : (mask & 0x8) != 0 ? "read and change" : "change" : (mask & Set) != 0 ? "read and change values" : (mask & Make) != 0 ? "read and make keys" : (mask & See) == See ? "read" : (mask & 0x40000) != 0 ? "change the rights" : (mask & 1) != 0 ? "read values" : "little";
		return no ? "Not: " + w : char.ToUpper(w[0]) + w.Substring(1);
	}

	internal static string NameOf(SecurityIdentifier sid)
	{
		switch (sid.Value)
		{
			case "S-1-5-18": return "Windows itself (SYSTEM)";
			case "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464": return "Windows' installer (TrustedInstaller)";
			case "S-1-5-32-544": return "Administrators";
			case "S-1-5-32-545": return "Everyone with an account (Users)";
			case "S-1-1-0": return "Everyone";
			case "S-1-3-0": return "Whoever made the key";
			case "S-1-5-4": return "Whoever sits at this PC";
			case "S-1-5-11": return "Everyone who is signed in";
			case "S-1-5-12": return "Programs with limited rights";
			case "S-1-5-19": return "Local service";
			case "S-1-5-20": return "Network service";
			case "S-1-15-2-1": return "All apps from the Store";
			case "S-1-15-2-2": return "Apps with few rights";
		}
		if (sid.Value.StartsWith("S-1-15-3-", StringComparison.Ordinal))
		{
			return "Apps with a certain permission";
		}
		try
		{
			using WindowsIdentity me = WindowsIdentity.GetCurrent();
			string name = ((NTAccount)sid.Translate(typeof(NTAccount))).Value;
			name = name.StartsWith("NT SERVICE\\", StringComparison.OrdinalIgnoreCase) ? "The service " + name.Substring(11) : name.Substring(name.IndexOf('\\') + 1);
			return me.User == sid ? "You (" + name + ")" : name;
		}
		catch (Exception ex) when (ex is IdentityNotMappedException or SystemException)
		{
			return sid.Value;   // (an account that is not there any more)
		}
	}
}
