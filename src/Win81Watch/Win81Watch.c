// Win81Watch: the small guard of the launcher. The supervisor (Win81Layer.exe --supervisor) starts the launcher and stays with
// it until it has proved stable; then it starts this program and leaves, which gives back the 20 MB a .NET process keeps for
// itself. This one waits for two things and does nothing else: the launcher's process ends, or its heartbeat stands still.
// Either way it starts the supervisor again, says what it saw, and ends: every decision (is it a hang, how often to retry, safe
// mode, giving the screen back to Windows) stays where it was.
//
//   Win81Watch.exe <launcher pid> <name> <clean exit marker>
//
// name is "v1" for the real launcher. Any other name is a test: it uses objects of its own (Local\Win81Layer.*.<name>) and
// starts after-watch-test.exe beside it instead of the launcher, so a test can never start a second real one.
// Exit codes: 0 the supervisor was started, 2 a guard is already there, 3 nothing to guard, 4 the supervisor could not be started,
// 5 bad arguments.
#include <windows.h>
#include <stdio.h>

#define POLL_MS 5000        // the launcher's heartbeat moves at least every 5 s, also with the screen off
#define STILL_POLLS 3       // so 15 to 20 s without one is a hang. Time asleep does not count: the wait below stands still too
#define MARKER_MS 3000
#define BEAT_MAGIC 0x57384248u

typedef struct { DWORD magic; LONG version; LONG pid; LONG reserved; volatile LONG64 ticks; } BEAT;   // Heartbeat.cs

static WCHAR g_dir[MAX_PATH];

static void Name(WCHAR *to, int size, const WCHAR *what, const WCHAR *name)
{
    swprintf_s(to, size, L"Local\\Win81Layer.%s.%s", what, name);
}

// The person closed the launcher on purpose since this program looks after it: it stays closed.
static BOOL ClosedOnPurpose(const WCHAR *marker, const FILETIME *since)
{
    WIN32_FILE_ATTRIBUTE_DATA d;
    return GetFileAttributesExW(marker, GetFileExInfoStandard, &d) && CompareFileTime(&d.ftLastWriteTime, since) >= 0;
}

static BOOL SessionEnding(void)
{
    return GetSystemMetrics(SM_SHUTTINGDOWN) != 0;
}

// Slow and cheap: this program has nothing to hurry for, and Windows may round its timers as it likes.
static void Quiet(BOOL on)
{
    PROCESS_POWER_THROTTLING_STATE s;
    s.Version = PROCESS_POWER_THROTTLING_CURRENT_VERSION;
    s.ControlMask = PROCESS_POWER_THROTTLING_EXECUTION_SPEED | PROCESS_POWER_THROTTLING_IGNORE_TIMER_RESOLUTION;
    s.StateMask = on ? s.ControlMask : 0;
    SetProcessInformation(GetCurrentProcess(), ProcessPowerThrottling, &s, sizeof s);
}

static BOOL StartSupervisor(BOOL real, DWORD pid, DWORD code, const FILETIME *born, const FILETIME *ended)
{
    WCHAR exe[MAX_PATH], line[MAX_PATH + 160];
    STARTUPINFOW si;
    PROCESS_INFORMATION pi;
    ULARGE_INTEGER b, e;
    b.LowPart = born->dwLowDateTime; b.HighPart = born->dwHighDateTime;
    e.LowPart = ended->dwLowDateTime; e.HighPart = ended->dwHighDateTime;
    swprintf_s(exe, MAX_PATH, L"%s\\%s", g_dir, real ? L"Win81Layer.exe" : L"after-watch-test.exe");
    swprintf_s(line, ARRAYSIZE(line), L"\"%s\" --supervisor --after-watch %lu %lu %llu %llu", exe, pid, code, b.QuadPart, e.QuadPart);
    ZeroMemory(&si, sizeof si);
    si.cb = sizeof si;
    // The priority the logon task gives the supervisor: a child of this program would get the plain one.
    if (!CreateProcessW(exe, line, NULL, NULL, FALSE, ABOVE_NORMAL_PRIORITY_CLASS, NULL, g_dir, &si, &pi))
        return FALSE;
    CloseHandle(pi.hThread);
    CloseHandle(pi.hProcess);
    return TRUE;
}

int WINAPI wWinMain(HINSTANCE instance, HINSTANCE before, LPWSTR command, int show)
{
    WCHAR name[128], *slash;
    const WCHAR *tag, *marker;
    DWORD pid, code = STILL_ACTIVE;
    FILETIME since, born = { 0, 0 }, ended = { 0, 0 }, a, b;
    HANDLE one, shell, section, ready;
    const BEAT *beat;
    LONG64 last = 0;
    int still = 0, tries;
    BOOL real;
    (void)instance; (void)before; (void)command; (void)show;

    if (__argc < 4) return 5;
    pid = wcstoul(__wargv[1], NULL, 10);
    tag = __wargv[2];
    marker = __wargv[3];
    if (!pid || !tag[0] || wcslen(tag) > 40) return 5;
    real = wcscmp(tag, L"v1") == 0;
    if (!GetModuleFileNameW(NULL, g_dir, MAX_PATH) || (slash = wcsrchr(g_dir, L'\\')) == NULL) return 5;
    *slash = 0;
    SetErrorMode(SEM_FAILCRITICALERRORS | SEM_NOGPFAULTERRORBOX | SEM_NOOPENFILEERRORBOX);
    GetSystemTimeAsFileTime(&since);

    Name(name, ARRAYSIZE(name), L"Watch", tag);
    one = CreateMutexW(NULL, FALSE, name);
    if (one == NULL || GetLastError() == ERROR_ALREADY_EXISTS) return 2;

    shell = OpenProcess(SYNCHRONIZE | PROCESS_QUERY_LIMITED_INFORMATION, FALSE, pid);
    if (shell == NULL) return 3;
    Name(name, ARRAYSIZE(name), L"Heartbeat", tag);
    section = OpenFileMappingW(FILE_MAP_READ, FALSE, name);
    beat = section ? (const BEAT *)MapViewOfFile(section, FILE_MAP_READ, 0, 0, 32) : NULL;
    if (beat == NULL || beat->magic != BEAT_MAGIC || beat->version != 1 || beat->pid != (LONG)pid) return 3;
    GetProcessTimes(shell, &born, &ended, &a, &b);
    last = beat->ticks;

    Name(name, ARRAYSIZE(name), L"WatchReady", tag);
    ready = OpenEventW(EVENT_MODIFY_STATE, FALSE, name);
    if (ready == NULL) return 3;   // nobody waits for this program
    SetEvent(ready);
    CloseHandle(ready);
    Quiet(TRUE);
    SetProcessWorkingSetSize(GetCurrentProcess(), (SIZE_T)-1, (SIZE_T)-1);

    for (;;) {
        LONG64 now;
        if (WaitForSingleObject(shell, POLL_MS) != WAIT_TIMEOUT) {
            GetExitCodeProcess(shell, &code);
            GetProcessTimes(shell, &born, &ended, &a, &b);
            break;
        }
        now = beat->ticks;
        if (now != last || SessionEnding()) {
            last = now;
            still = 0;
        }
        else if (++still >= STILL_POLLS) {
            GetSystemTimeAsFileTime(&ended);
            break;
        }
    }

    // Closed handles let the next launcher make a heartbeat of its own.
    UnmapViewOfFile(beat);
    CloseHandle(section);
    CloseHandle(shell);
    while (ClosedOnPurpose(marker, &since) || SessionEnding())
        Sleep(MARKER_MS);
    Quiet(FALSE);
    for (tries = 0; tries < 24; tries++) {
        if (StartSupervisor(real, pid, code, &born, &ended)) return 0;
        Sleep(5000);
    }
    return 4;
}
