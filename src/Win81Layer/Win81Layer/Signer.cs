#nullable enable

using System;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace Win81Layer;

// Who signed a program, and whether the signature still fits the file. Windows' own files are signed in its catalogs.
// Nothing is asked over the network.
internal static unsafe class Signer
{
	private static readonly ConcurrentDictionary<string, string> Known = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);

	private static readonly Guid Generic = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

	// "Microsoft Windows", "Not signed", or what is wrong with it. Reads the whole file: not for the UI thread.
	internal static string Of(string path) => Known.GetOrAdd(ProcessFacts.Stamp(path), static (_, p) => Fresh(p), path);

	// Asked anew, and not kept: what is kept belongs to a name, a length and a time, and all three can be given to another file.
	internal static string Fresh(string path)
	{
		try { return Ask(path); }
		catch { return ""; }
	}

	private static string Ask(string path)
	{
		fixed (char* file = path)
		{
			byte* info = stackalloc byte[32];   // the file itself
			new Span<byte>(info, 32).Clear();
			*(uint*)info = 32u;
			*(char**)(info + 8) = file;
			uint r = Verify(1u, info, out string who);
			if (r == 0u)
			{
				return who.Length > 0 ? who : "Signed";
			}
			if (r is not (0x800B0100u or 0x800B0003u or 0x800B0001u))
			{
				return (who.Length > 0 ? who + ", but " : "") + (r switch { 0x80096010u => "the file was changed after it was signed", 0x800B0109u => "the signer is not known to Windows", 0x800B010Cu => "the signature was taken back", 0x800B0101u => "the signature has run out", _ => "the signature is not valid (0x" + r.ToString("X") + ")" });
			}
		}
		return Catalog(path) ?? "Not signed";
	}

	// A file can be named in several catalogs, and the ones of older drivers name their files only by the older number. ask: for one of the
	// numbers, whether there is one more catalog that names the file by it, and who signed that one, null when it does not hold.
	internal static string? Any(Func<string, (Func<bool> Next, Func<string?> Who)> ask)
	{
		foreach (string number in new[] { "SHA256", "SHA1" })
		{
			(Func<bool> next, Func<string?> who) = ask(number);
			for (int n = 0; n < 32 && next(); n++)
			{
				if (who() is string one)
				{
					return one;
				}
			}
		}
		return null;
	}

	private static string? Catalog(string path)
	{
		nint h = CreateFile(path, 0x80000000u, 5u, 0, 3u, 0u, 0);
		if (h == -1)
		{
			return null;
		}
		Catalogs? c = null;
		try
		{
			return Any(number =>
			{
				c?.Dispose();
				c = new Catalogs(path, h, number);
				return (c.Next, c.Who);
			});
		}
		finally
		{
			c?.Dispose();
			CloseHandle(h);
		}
	}

	// The catalogs that name one file by one kind of number, one after the other.
	private sealed class Catalogs : IDisposable
	{
		private readonly string _path;

		private readonly nint _file, _admin;

		private readonly byte[] _number = Array.Empty<byte>();

		private nint _at;

		internal Catalogs(string path, nint file, string kind)
		{
			(_path, _file) = (path, file);
			if (!CryptCATAdminAcquireContext2(out _admin, 0, kind, 0, 0u))
			{
				_admin = 0;
				return;
			}
			uint size = 64u;
			byte* number = stackalloc byte[64];
			if (CryptCATAdminCalcHashFromFileHandle2(_admin, file, ref size, number, 0u))
			{
				_number = new ReadOnlySpan<byte>(number, (int)size).ToArray();
			}
		}

		internal bool Next()
		{
			if (_number.Length == 0)
			{
				return false;
			}
			nint last = _at;
			fixed (byte* number = _number)
			{
				_at = CryptCATAdminEnumCatalogFromHash(_admin, number, (uint)_number.Length, 0u, last == 0 ? null : &last);   // (it lets go of the last one itself)
			}
			return _at != 0;
		}

		internal string? Who()
		{
			byte* name = stackalloc byte[4 + 520];
			new Span<byte>(name, 524).Clear();
			*(uint*)name = 524u;
			if (!CryptCATCatalogInfoFromContext(_at, name, 0u))
			{
				return null;
			}
			fixed (char* member = Convert.ToHexString(_number))
			fixed (char* file = _path)
			fixed (byte* number = _number)
			{
				byte* info = stackalloc byte[72];
				new Span<byte>(info, 72).Clear();
				*(uint*)info = 72u;
				*(char**)(info + 8) = (char*)(name + 4);
				*(char**)(info + 16) = member;
				*(char**)(info + 24) = file;
				*(nint*)(info + 32) = _file;
				*(byte**)(info + 40) = number;
				*(int*)(info + 48) = _number.Length;
				*(nint*)(info + 64) = _admin;
				return Verify(2u, info, out string who) == 0u ? (who.Length > 0 ? who : "Signed") : null;
			}
		}

		public void Dispose()
		{
			if (_at != 0)
			{
				CryptCATAdminReleaseCatalogContext(_admin, _at, 0u);
			}
			if (_admin != 0)
			{
				CryptCATAdminReleaseContext(_admin, 0u);
			}
			_at = 0;
		}
	}

	private static uint Verify(uint choice, byte* info, out string who)
	{
		who = "";
		byte* d = stackalloc byte[88];
		new Span<byte>(d, 88).Clear();
		*(uint*)d = 88u;
		*(uint*)(d + 24) = 2u;           // no windows
		*(uint*)(d + 32) = choice;
		*(byte**)(d + 40) = info;
		*(uint*)(d + 48) = 1u;           // keep the answer
		*(uint*)(d + 72) = 0x1010u;      // nothing over the network
		Guid g = Generic;
		uint r = WinVerifyTrust(-1, &g, d);
		nint state = *(nint*)(d + 56), data = state == 0 ? 0 : WTHelperProvDataFromStateData(state), signer = data == 0 ? 0 : WTHelperGetProvSignerFromChain(data, 0u, false, 0u);
		if (signer != 0)
		{
			// CRYPT_PROVIDER_SGNR: size, time (8), certificates, the first of them
			uint count = *(uint*)(signer + 12);
			nint certs = *(nint*)(signer + 16);
			if (count > 0u && certs != 0)
			{
				char* name = stackalloc char[256];
				if (CertGetNameString(*(nint*)(certs + 8), 4u, 0u, 0, name, 256u) > 1u)
				{
					who = new string(name);
				}
			}
		}
		*(uint*)(d + 48) = 2u;
		WinVerifyTrust(-1, &g, d);
		return r;
	}

	[DllImport("wintrust.dll")] private static extern uint WinVerifyTrust(nint window, Guid* action, byte* data);
	[DllImport("wintrust.dll")] private static extern nint WTHelperProvDataFromStateData(nint state);
	[DllImport("wintrust.dll")] private static extern nint WTHelperGetProvSignerFromChain(nint data, uint signer, bool counter, uint index);
	[DllImport("wintrust.dll", CharSet = CharSet.Unicode)] private static extern bool CryptCATAdminAcquireContext2(out nint admin, nint subsystem, string algorithm, nint policy, uint flags);
	[DllImport("wintrust.dll")] private static extern bool CryptCATAdminCalcHashFromFileHandle2(nint admin, nint file, ref uint size, byte* hash, uint flags);
	[DllImport("wintrust.dll")] private static extern nint CryptCATAdminEnumCatalogFromHash(nint admin, byte* hash, uint size, uint flags, nint* last);
	[DllImport("wintrust.dll")] private static extern bool CryptCATCatalogInfoFromContext(nint catalog, byte* info, uint flags);
	[DllImport("wintrust.dll")] private static extern bool CryptCATAdminReleaseCatalogContext(nint admin, nint catalog, uint flags);
	[DllImport("wintrust.dll")] private static extern bool CryptCATAdminReleaseContext(nint admin, uint flags);
	[DllImport("crypt32.dll", EntryPoint = "CertGetNameStringW")] private static extern uint CertGetNameString(nint cert, uint type, uint flags, nint para, char* name, uint size);
	[DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode)] private static extern nint CreateFile(string path, uint access, uint share, nint security, uint how, uint flags, nint template);
	[DllImport("kernel32.dll")] private static extern bool CloseHandle(nint h);
}
