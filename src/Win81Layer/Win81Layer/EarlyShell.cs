#nullable enable

using System;
using System.IO;
using System.Runtime.InteropServices;

namespace Win81Layer;

// The sign-in shortcut: the supervisor starts the shell as its very first act. At sign-in every file a process opens for the
// first time waits up to half a second (the antivirus looks at it while everything else starts too), so this class stands
// apart from App on purpose: naming App loads the whole of WPF first, which cost 2.2 to 2.4 s before the launch call on real
// sign-ins. It uses the system's own calls and nothing that brings another assembly in. App.RunSupervisor takes over the
// process started here and watches it like any other. Whatever is unusual (a shell already up, recent failed starts, no
// Explorer yet after 4 s) is left to the supervisor loop.
internal static unsafe class EarlyShell
{
	internal static int Pid;

	internal static nint Handle;

	internal static DateTime StartedUtc;

	// Why nothing was started, when that is worth a line in the log.
	internal static string? Note;

	internal static void Start()
	{
		try
		{
			nint other = OpenMutexW(SYNCHRONIZE, 0, "Local\\Win81Layer.Supervisor.v2");
			if (other != 0)
			{
				CloseHandle(other);
				return;   // another supervisor already looks after the shell
			}
			if (CountOthers(ProgramFile.Name, GetCurrentProcessId()) > 0 || CountOthers(ProgramFile.First, GetCurrentProcessId()) > 0 || File.GetLastWriteTimeUtc(UnhealthyStamp()) > DateTime.UtcNow.AddMinutes(-15.0))
			{
				return;   // a shell is up, or a recent start failed: the loop decides, with safe mode if needed
			}
			BootTimeline.Mark("early checks done");
			Launch(ProgramFile.Here, "--autostart --managed");
		}
		catch (Exception ex)
		{
			Note = ex.Message;
		}
	}

	// Starts the program with the signed-in user's own rights, as Explorer has them, also when this process is elevated.
	internal static bool Launch(string executable, string arguments)
	{
		DateTime at = DateTime.UtcNow;
		char[] command = ("\"" + executable + "\" " + arguments + "\0").ToCharArray();
		PROCESS_INFORMATION made = default;
		if (!IsElevated())
		{
			STARTUPINFO plain = new STARTUPINFO { cb = sizeof(STARTUPINFO) };
			fixed (char* line = command)
			{
				if (CreateProcessW(executable, line, 0, 0, 0, CREATE_NO_WINDOW, 0, AppContext.BaseDirectory, &plain, &made) == 0)
				{
					Note = "the shell could not be created";
					return false;
				}
			}
		}
		else
		{
			nint token = 0;
			for (int attempt = 0; attempt < 160 && token == 0; attempt++)
			{
				// A task without a delay can be earlier than Explorer.
				token = ExplorerToken();
				if (token == 0)
				{
					Sleep(25u);
				}
			}
			if (token == 0)
			{
				Note = "no Explorer to take the user's rights from";
				return false;
			}
			BootTimeline.Mark("early token ready");
			nint environment = 0;
			if (CreateEnvironmentBlock(&environment, token, 0) == 0)
			{
				environment = 0;
			}
			int ok;
			fixed (char* line = command)
			fixed (char* desktop = "winsta0\\default")
			{
				STARTUPINFO startup = new STARTUPINFO { cb = sizeof(STARTUPINFO), lpDesktop = desktop };
				ok = CreateProcessWithTokenW(token, 0u, executable, line, CREATE_UNICODE_ENVIRONMENT | ABOVE_NORMAL_PRIORITY_CLASS, environment, AppContext.BaseDirectory, &startup, &made);
			}
			if (environment != 0)
			{
				DestroyEnvironmentBlock(environment);
			}
			CloseHandle(token);
			if (ok == 0)
			{
				Note = "the shell could not be created with the user's rights";
				return false;
			}
		}
		CloseHandle(made.hThread);
		StartedUtc = at;
		Handle = made.hProcess;
		Pid = (int)made.dwProcessId;
		BootTimeline.Mark("shell started ahead");
		return true;
	}

	private static string UnhealthyStamp()
	{
		return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer", "unhealthy-boots.txt");
	}

	// The same question as WindowsPrincipal.IsInRole(Administrator): is the administrators group switched on in this token.
	// TokenElevation would say yes for every process when UAC is off, a restricted one included.
	private static bool IsElevated()
	{
		byte* sid = stackalloc byte[68];
		uint size = 68u;
		int member = 0;
		return CreateWellKnownSid(WinBuiltinAdministratorsSid, 0, sid, &size) != 0 && CheckTokenMembership(0, sid, &member) != 0 && member != 0;
	}

	// In this session only: WarmStart may still be reading in the services' session, and another user's shell is not ours.
	private static int CountOthers(string name, uint me)
	{
		int n = 0;
		uint mine = 0u;
		ProcessIdToSessionId(me, &mine);
		uint session = mine;
		Walk(name, pid =>
		{
			uint its = 0u;
			if (pid != me && (ProcessIdToSessionId(pid, &its) == 0 || its == session) && !IsHelper(pid))
			{
				n++;
			}
			return false;
		});
		return n;
	}

	// As ToolRun.Is, without making the runtime load more: the rescue page, a helper or a window with its own rights is no shell.
	private static bool IsHelper(uint pid)
	{
		nint sign = OpenMutexW(SYNCHRONIZE, 0, ToolRun.Sign + pid);
		if (sign != 0)
		{
			CloseHandle(sign);
			return true;
		}
		return Marshal.GetLastSystemError() == 5;   // (there, with more rights than this one)
	}

	private static nint ExplorerToken()
	{
		uint mine = 0u;
		ProcessIdToSessionId(GetCurrentProcessId(), &mine);
		uint session = mine;
		nint found = 0;
		Walk("explorer.exe", pid =>
		{
			uint its = 0u;
			if (ProcessIdToSessionId(pid, &its) == 0 || its != session)
			{
				return false;
			}
			nint process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, 0, pid);
			if (process == 0)
			{
				return false;
			}
			nint token = 0;
			nint primary = 0;
			if (OpenProcessToken(process, TOKEN_ASSIGN_PRIMARY | TOKEN_DUPLICATE | TOKEN_QUERY, &token) != 0)
			{
				DuplicateTokenEx(token, MAXIMUM_ALLOWED, 0, 2, 1, &primary);
				CloseHandle(token);
			}
			CloseHandle(process);
			found = primary;
			return primary != 0;
		});
		return found;
	}

	private delegate bool Visit(uint pid);

	// Calls visit for every process of that name until it says stop.
	private static void Walk(string name, Visit visit)
	{
		nint list = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0u);
		if (list == -1)
		{
			return;
		}
		PROCESSENTRY32W entry = default;
		entry.dwSize = (uint)sizeof(PROCESSENTRY32W);
		for (int more = Process32FirstW(list, &entry); more != 0; more = Process32NextW(list, &entry))
		{
			if (new string(entry.szExeFile).Equals(name, StringComparison.OrdinalIgnoreCase) && visit(entry.th32ProcessID))
			{
				break;
			}
		}
		CloseHandle(list);
	}

	private const uint SYNCHRONIZE = 0x00100000, PROCESS_QUERY_LIMITED_INFORMATION = 0x1000, TOKEN_ASSIGN_PRIMARY = 1, TOKEN_DUPLICATE = 2, TOKEN_QUERY = 8,
		MAXIMUM_ALLOWED = 0x02000000, CREATE_UNICODE_ENVIRONMENT = 0x400, ABOVE_NORMAL_PRIORITY_CLASS = 0x8000, CREATE_NO_WINDOW = 0x08000000, TH32CS_SNAPPROCESS = 2;

	private const int WinBuiltinAdministratorsSid = 26;

	[StructLayout(LayoutKind.Sequential)]
	private struct STARTUPINFO
	{
		public int cb;
		public char* lpReserved, lpDesktop, lpTitle;
		public uint dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
		public short wShowWindow, cbReserved2;
		public nint lpReserved2, hStdInput, hStdOutput, hStdError;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct PROCESS_INFORMATION
	{
		public nint hProcess, hThread;
		public uint dwProcessId, dwThreadId;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct PROCESSENTRY32W
	{
		public uint dwSize, cntUsage, th32ProcessID;
		public nint th32DefaultHeapID;
		public uint th32ModuleID, cntThreads, th32ParentProcessID;
		public int pcPriClassBase;
		public uint dwFlags;
		public fixed char szExeFile[260];
	}

	[DllImport("kernel32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern nint GetCurrentProcess();

	[DllImport("kernel32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern uint GetCurrentProcessId();

	[DllImport("kernel32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern int ProcessIdToSessionId(uint pid, uint* session);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern nint OpenMutexW(uint access, int inherit, string name);

	[DllImport("kernel32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern int CloseHandle(nint handle);

	[DllImport("kernel32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern void Sleep(uint ms);

	[DllImport("kernel32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern nint OpenProcess(uint access, int inherit, uint pid);

	[DllImport("kernel32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern nint CreateToolhelp32Snapshot(uint flags, uint pid);

	[DllImport("kernel32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern int Process32FirstW(nint list, PROCESSENTRY32W* entry);

	[DllImport("kernel32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern int Process32NextW(nint list, PROCESSENTRY32W* entry);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern int CreateProcessW(string application, char* commandLine, nint processAttributes, nint threadAttributes, int inherit, uint flags, nint environment, string directory, STARTUPINFO* startup, PROCESS_INFORMATION* made);

	[DllImport("advapi32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern int OpenProcessToken(nint process, uint access, nint* token);

	[DllImport("advapi32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern int CreateWellKnownSid(int kind, nint domain, byte* sid, uint* size);

	[DllImport("advapi32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern int CheckTokenMembership(nint token, byte* sid, int* member);

	[DllImport("advapi32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern int DuplicateTokenEx(nint token, uint access, nint attributes, int level, int type, nint* made);

	[DllImport("advapi32.dll", CharSet = CharSet.Unicode), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern int CreateProcessWithTokenW(nint token, uint logon, string application, char* commandLine, uint flags, nint environment, string directory, STARTUPINFO* startup, PROCESS_INFORMATION* made);

	[DllImport("userenv.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern int CreateEnvironmentBlock(nint* environment, nint token, int inherit);

	[DllImport("userenv.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern int DestroyEnvironmentBlock(nint environment);
}
