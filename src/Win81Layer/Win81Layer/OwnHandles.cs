#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace Win81Layer;

// What this process holds open, by kind. A number that only grows is a leak, and after a day of use the number alone does not
// say whose. Written with the idle trims, and only when there are many more than the last time.
internal static unsafe class OwnHandles
{
	private const uint Step = 250u;

	private static uint _told;

	// null: nothing new to say.
	internal static string? News()
	{
		if (!GetProcessHandleCount(-1, out uint n) || n < _told + Step)
		{
			return null;
		}
		bool first = _told == 0u;
		_told = n;
		return (first ? "holds " : "holds now ") + n + " handles: " + string.Join(", ", ByKind().OrderByDescending(k => k.Value).Take(7).Select(k => k.Key + " " + k.Value));
	}

	internal static Dictionary<string, int> ByKind()
	{
		Dictionary<string, int> kinds = new Dictionary<string, int>();
		uint size = 262144u;
		for (int i = 0; i < 4; i++)
		{
			byte[] room = new byte[size];
			fixed (byte* p = room)
			{
				int status = NtQueryInformationProcess(-1, 51, p, size, out uint need);
				if (status == unchecked((int)0xC0000004))
				{
					size = Math.Max(need, size) + 65536u;
					continue;
				}
				if (status != 0)
				{
					break;
				}
				// PROCESS_HANDLE_SNAPSHOT_INFORMATION: a count, a reserve, then 40 bytes for each handle
				long count = *(long*)p;
				Dictionary<uint, int> byType = new Dictionary<uint, int>();
				Dictionary<uint, List<nint>> some = new Dictionary<uint, List<nint>>();
				for (long k = 0L; k < count && 16L + (k + 1L) * 40L <= size; k++)
				{
					byte* row = p + 16 + k * 40L;
					uint type = *(uint*)(row + 28);
					byType[type] = byType.GetValueOrDefault(type) + 1;
					if (!some.TryGetValue(type, out List<nint>? list))
					{
						some[type] = list = new List<nint>();
					}
					if (list.Count < 6)
					{
						list.Add(*(nint*)row);
					}
				}
				byte* name = stackalloc byte[1024];
				foreach ((uint type, int many) in byType)
				{
					// the kind's name only, never the object's: asking a pipe for its name can wait for ever
					// one of them may have been closed since the list was made: then the next one says what they are
					int said = -1;
					foreach (nint h in some[type])
					{
						if ((said = NtQueryObject(h, 2, name, 1024u, out _)) == 0)
						{
							break;
						}
					}
					if (said == unchecked((int)0xC0000008) && many == 1)
					{
						continue;
					}
					string kind = said == 0 ? new string((char*)*(nint*)(name + 8), 0, *(ushort*)name / 2) : "?" + type;
					kinds[kind] = kinds.GetValueOrDefault(kind) + many;
				}
				break;
			}
		}
		return kinds;
	}

	[DllImport("kernel32.dll")] private static extern bool GetProcessHandleCount(nint process, out uint count);

	[DllImport("ntdll.dll")] private static extern int NtQueryInformationProcess(nint process, int what, void* into, uint size, out uint need);

	[DllImport("ntdll.dll")] private static extern int NtQueryObject(nint handle, int what, void* into, uint size, out uint need);
}
