// Win81Boot: the first thing the user sees at sign-in. A small native program started by its own scheduled task: it puts
// a picture of the desktop and the launcher's taskbar over every monitor, reads the launcher's files ahead of time, waits
// for the shell's ready event and then fades away and exits. Nothing stays resident. It never touches Explorer's windows,
// never takes focus and can never outlive its deadline: a watchdog thread ends the process even when the UI thread hangs.
//
// No file is touched on the UI thread while a cover is up (the antivirus can hold any file for seconds at sign-in): the
// configuration is read before the first window, the log is written after the last one, everything else runs on workers.
//
// Every time here counts from the creation of the process, not from its first instruction: a stub the system held back has
// used up that much of its deadline, and one held back past LATE_LIMIT_MS shows nothing at all (the user is at the desktop
// by then and a picture appearing over it is worse than the native bar). It still reads the files ahead for the shell.
//
// A cover that ended with no shell (deadline, click, watchdog) counts in boot\timeouts, and the shell deletes that file when
// it signals. Two in a row and there is no cover until a shell has come up once: whatever keeps the shell from coming (its
// task turned off or removed, an older build that does not signal), the cover stops by itself after two sign-ins.
//
// Exit codes (they show as the task's Last Result):
//   0 ready, 1 deadline, 2 click, 3 watchdog, 4 session end, 5 test rect refused, 6 closed by a message, 9 bad arguments,
//   10 disabled, no config or two covers in a row with no shell, 11 shell already ready, 12 started late: no cover.
//
// Real mode takes no arguments. Test flags exist for --bootcovertest only: any flag needs --cfg-dir, --ready-event-name
// and either --dry-run or --test-rect, so a run with flags can never cover a monitor.
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <intrin.h>

#define COVER_CLASS L"Win81BootCover"
#define REAL_READY_EVENT L"Local\\Win81Layer.ShellReady"

#define EXIT_READY 0
#define EXIT_DEADLINE 1
#define EXIT_CLICK 2
#define EXIT_WATCHDOG 3
#define EXIT_SESSION_END 4
#define EXIT_RECT_REFUSED 5
#define EXIT_CLOSED 6
#define EXIT_BAD_ARGS 9
#define EXIT_NO_CONFIG 10
#define EXIT_ALREADY_READY 11
#define EXIT_LATE 12

#define MAX_MON 16
#define MAX_TEST_RECTS 2
#define MAX_RECORDS 1024
#define MAX_LIST_BYTES (1024 * 1024)
#define BMP_HEADER_BYTES 54
#define LOG_CHARS 20000
#define LOG_LIMIT_BYTES (256 * 1024)
#define SLOWEST_LOGGED 15
#define RAISE_TICK_MS 33
#define IMAGE_WAIT_MS 120
#define REBUILD_DEBOUNCE_MS 150
#define TRIPLE_PRESS_MS 1500
#define LATE_LIMIT_MS 8000
#define MIN_DEADLINE_LEFT_MS 200
#define STRIKE_LIMIT 2
#define STRIKE_WAIT_MS 200
#define LATE_POLL_MS 100

// ---- Configuration ----------------------------------------------------------------------------------------------------

typedef struct MonLine
{
	int x, y, w, h, dpi;
	wchar_t file[64];
	DWORD bytes;
	DWORD avg;
	BOOL hasAvg;
	HBITMAP dib;
	void* bits;
	volatile LONG state;    // 0 pending, 1 loaded, 2 failed
	DWORD loadMs;
	const wchar_t* why;
} MonLine;

static MonLine g_lines[MAX_MON];
static int g_lineCount;

static int g_cfgVersion = -1;
static int g_cfgEnabled = -1;
static int g_deadlineMs = 45000;
static int g_clickMs = 15000;
static int g_fadeMs = 150;
static DWORD g_solid = 0x000000;
static int g_preloadWorkers = 4;
static int g_preloadMs = 30000;
static int g_preloadMb = 450;
static wchar_t g_stamp[40] = L"-";

// ---- Arguments --------------------------------------------------------------------------------------------------------

static BOOL g_dryRun;
static BOOL g_testTopmost;
static BOOL g_testHangUi;
static BOOL g_testMonitorChange;
static int g_testLateMs;
static BOOL g_anyFlag;
static RECT g_testRects[MAX_TEST_RECTS];
static int g_testRectCount;
static wchar_t g_eventName[128] = REAL_READY_EVENT;
static wchar_t g_watchClass[64];
static int g_deadlineOverride = -1;
static wchar_t g_dir[520];

// ---- State ------------------------------------------------------------------------------------------------------------

typedef struct Cover
{
	HWND hwnd;
	int x, y, w, h;
	int slot;               // the matched mon line, -1 when none
	BOOL hasImage;
	const wchar_t* why;     // why this monitor shows the solid colour
} Cover;

typedef struct Target
{
	int x, y, w, h;
} Target;

typedef struct Record
{
	const wchar_t* path;
	WORD image;             // 1 image section, 0 plain read
	WORD result;            // 0 not reached, 1 ok, 2 plain fallback, 3 failed
	DWORD openUs;           // open plus section creation (or the whole read for a plain entry)
	DWORD prefetchUs;
	DWORD bytes;
} Record;

static HINSTANCE g_inst;
static LARGE_INTEGER g_freq, g_t0;
static SYSTEMTIME g_localStart;
static DWORD g_pid;
static int g_createdToEntryMs;
static int g_cfgMs;
static const wchar_t* g_readyState = L"none";

static HANDLE g_ready;
static HANDLE g_exitEvent;
static HANDLE g_loaderDone;
static volatile LONG g_stop;
static volatile LONG g_ending;
static int g_strikes;
static volatile LONG g_strikeTaken;

static Target g_targets[MAX_MON];
static int g_targetCount;
static Cover g_covers[MAX_MON];
static Cover g_nextCovers[MAX_MON];
static volatile LONG g_coverCount;
static int g_coverUpMs = -1;
static int g_rebuilds;

static HWINEVENTHOOK g_hook;
static UINT_PTR g_raiseTimer;
static UINT_PTR g_rebuildTimer;
static int g_raises;
static int g_firstRaiseMs = -1;

static int g_clicks;
static ULONG g_press[3];

static Record* g_rec;
static volatile LONG g_recCount;
static volatile LONG g_recNext;
static volatile LONG g_workersLive;
static volatile LONG64 g_bytesDone;
static const wchar_t* volatile g_preloadStop;
static BOOL g_listFound;
static ULONG g_preloadStartMs;
static volatile LONG g_preloadEndMs;
static int g_workersStarted;

static wchar_t* g_log;
static int g_logLen;
static char g_cfgBuf[16384];
static wchar_t g_fmtBuf[1100];

// ---- Small helpers ----------------------------------------------------------------------------------------------------

static ULONGLONG NowUs(void)
{
	LARGE_INTEGER c;
	QueryPerformanceCounter(&c);
	return (ULONGLONG)(c.QuadPart - g_t0.QuadPart) * 1000000ULL / (ULONGLONG)g_freq.QuadPart;
}

static ULONG NowMs(void)
{
	return (ULONG)(NowUs() / 1000ULL);
}

static void* Alloc(SIZE_T bytes)
{
	return HeapAlloc(GetProcessHeap(), HEAP_ZERO_MEMORY, bytes);
}

static int WLen(const wchar_t* s)
{
	int n = 0;
	while (s[n]) n++;
	return n;
}

static BOOL WEq(const wchar_t* a, const wchar_t* b)
{
	while (*a && *a == *b)
	{
		a++;
		b++;
	}
	return *a == *b;
}

static void WCopy(wchar_t* d, int cap, const wchar_t* s)
{
	int i = 0;
	while (s[i] && i < cap - 1)
	{
		d[i] = s[i];
		i++;
	}
	d[i] = 0;
}

// dir + name; FALSE when it does not fit.
static BOOL JoinDir(wchar_t* out, int cap, const wchar_t* name)
{
	int a = WLen(g_dir), b = WLen(name);
	if (a + b + 1 > cap) return FALSE;
	memcpy(out, g_dir, a * sizeof(wchar_t));
	memcpy(out + a, name, (b + 1) * sizeof(wchar_t));
	return TRUE;
}

static const wchar_t* BaseName(const wchar_t* path)
{
	const wchar_t* b = path;
	for (const wchar_t* p = path; *p; p++)
	{
		if (*p == L'\\' || *p == L'/') b = p + 1;
	}
	return b;
}

// Takes the n characters wsprintfW just wrote to g_fmtBuf.
static void LogCommit(int n)
{
	if (!g_log || n < 0 || g_logLen + n + 2 >= LOG_CHARS) return;
	memcpy(g_log + g_logLen, g_fmtBuf, n * sizeof(wchar_t));
	g_logLen += n;
	g_log[g_logLen++] = L'\r';
	g_log[g_logLen++] = L'\n';
}

#define LogAdd(...) LogCommit(wsprintfW(g_fmtBuf, __VA_ARGS__))

// Appends what was collected to boot.log, which starts over past its size limit. Any failure: no log, never an error.
static void LogFlush(void)
{
	wchar_t path[600];
	if (!g_log || !JoinDir(path, 600, L"boot.log")) return;
	int cap = g_logLen * 3 + 1;
	char* utf8 = (char*)Alloc((SIZE_T)cap);
	if (!utf8) return;
	int bytes = WideCharToMultiByte(CP_UTF8, 0, g_log, g_logLen, utf8, cap, 0, 0);
	if (bytes <= 0) return;
	HANDLE f = CreateFileW(path, GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, 0, OPEN_ALWAYS, FILE_ATTRIBUTE_NORMAL, 0);
	if (f != INVALID_HANDLE_VALUE)
	{
		LARGE_INTEGER size;
		LARGE_INTEGER zero;
		zero.QuadPart = 0;
		if (GetFileSizeEx(f, &size))
		{
			if (size.QuadPart > LOG_LIMIT_BYTES)
			{
				SetFilePointerEx(f, zero, 0, FILE_BEGIN);
				SetEndOfFile(f);
			}
			else
			{
				SetFilePointerEx(f, zero, 0, FILE_END);
			}
		}
		DWORD done;
		WriteFile(f, utf8, (DWORD)bytes, &done, 0);
		CloseHandle(f);
	}
	g_logLen = 0;
}

static void LogHeader(const wchar_t* mode)
{
	LogAdd(L"=== %04d-%02d-%02d %02d:%02d:%02d.%03d pid=%lu stamp=%s%s ===", g_localStart.wYear, g_localStart.wMonth, g_localStart.wDay,
		g_localStart.wHour, g_localStart.wMinute, g_localStart.wSecond, g_localStart.wMilliseconds, g_pid, g_stamp, mode);
}

// ---- Arguments --------------------------------------------------------------------------------------------------------

static const wchar_t* NextToken(const wchar_t* p, wchar_t* out, int cap)
{
	int n = 0;
	BOOL quoted = FALSE;
	while (*p == L' ' || *p == L'\t') p++;
	if (!*p) return 0;
	while (*p && (quoted || (*p != L' ' && *p != L'\t')))
	{
		if (*p == L'"') quoted = !quoted;
		else if (n < cap - 1) out[n++] = *p;
		p++;
	}
	out[n] = 0;
	return p;
}

static BOOL ParseIntW(const wchar_t** pp, int* out)
{
	const wchar_t* p = *pp;
	BOOL neg = FALSE;
	int v = 0, digits = 0;
	if (*p == L'-')
	{
		neg = TRUE;
		p++;
	}
	while (*p >= L'0' && *p <= L'9' && digits < 9)
	{
		v = v * 10 + (*p - L'0');
		p++;
		digits++;
	}
	if (!digits) return FALSE;
	*out = neg ? -v : v;
	*pp = p;
	return TRUE;
}

static BOOL ParseRect(const wchar_t* s, RECT* r)
{
	int x, y, w, h;
	if (!ParseIntW(&s, &x) || *s++ != L',') return FALSE;
	if (!ParseIntW(&s, &y) || *s++ != L',') return FALSE;
	if (!ParseIntW(&s, &w) || *s++ != L',') return FALSE;
	if (!ParseIntW(&s, &h) || *s) return FALSE;
	if (w <= 0 || h <= 0 || w > 8192 || h > 8192) return FALSE;
	r->left = x;
	r->top = y;
	r->right = x + w;
	r->bottom = y + h;
	return TRUE;
}

static void SetDirFrom(const wchar_t* path)
{
	WCopy(g_dir, 500, path);
	int n = WLen(g_dir);
	while (n > 0 && (g_dir[n - 1] == L'\\' || g_dir[n - 1] == L'/')) n--;
	g_dir[n++] = L'\\';
	g_dir[n] = 0;
}

// FALSE: bad arguments, exit 9. Real mode has none; every test flag needs its own config folder, its own event and a
// mode that cannot cover a monitor.
static BOOL ParseArgs(const wchar_t* p)
{
	static wchar_t token[1024];
	BOOL haveDir = FALSE, haveEvent = FALSE;
	while (p && (p = NextToken(p, token, 1024)) != 0)
	{
		g_anyFlag = TRUE;
		if (WEq(token, L"--dry-run")) g_dryRun = TRUE;
		else if (WEq(token, L"--test-topmost")) g_testTopmost = TRUE;
		else if (WEq(token, L"--test-hang-ui")) g_testHangUi = TRUE;
		else if (WEq(token, L"--test-monitor-change")) g_testMonitorChange = TRUE;
		else if (WEq(token, L"--test-late-ms"))
		{
			const wchar_t* v;
			if ((p = NextToken(p, token, 1024)) == 0) return FALSE;
			v = token;
			if (!ParseIntW(&v, &g_testLateMs) || *v || g_testLateMs < 0 || g_testLateMs > 60000) return FALSE;
		}
		else if (WEq(token, L"--test-rect"))
		{
			if ((p = NextToken(p, token, 1024)) == 0 || g_testRectCount >= MAX_TEST_RECTS || !ParseRect(token, &g_testRects[g_testRectCount])) return FALSE;
			g_testRectCount++;
		}
		else if (WEq(token, L"--ready-event-name"))
		{
			if ((p = NextToken(p, token, 1024)) == 0 || WLen(token) >= 128 || WEq(token, REAL_READY_EVENT)) return FALSE;
			WCopy(g_eventName, 128, token);
			haveEvent = TRUE;
		}
		else if (WEq(token, L"--deadline-ms"))
		{
			const wchar_t* v;
			if ((p = NextToken(p, token, 1024)) == 0) return FALSE;
			v = token;
			if (!ParseIntW(&v, &g_deadlineOverride) || *v || g_deadlineOverride < 200 || g_deadlineOverride > 90000) return FALSE;
		}
		else if (WEq(token, L"--cfg-dir"))
		{
			if ((p = NextToken(p, token, 1024)) == 0 || WLen(token) >= 500) return FALSE;
			SetDirFrom(token);
			haveDir = TRUE;
		}
		else if (WEq(token, L"--watch-class"))
		{
			if ((p = NextToken(p, token, 1024)) == 0 || WLen(token) >= 64) return FALSE;
			WCopy(g_watchClass, 64, token);
		}
		else return FALSE;
	}
	if (!g_anyFlag) return TRUE;
	if (!haveDir || !haveEvent) return FALSE;
	if (!g_dryRun && g_testRectCount == 0) return FALSE;
	if ((g_testTopmost || g_testHangUi || g_testMonitorChange) && g_testRectCount == 0) return FALSE;
	return TRUE;
}

// A test rect must not touch any monitor.
static BOOL TestRectsOffScreen(void)
{
	for (int i = 0; i < g_testRectCount; i++)
	{
		if (MonitorFromRect(&g_testRects[i], MONITOR_DEFAULTTONULL) != 0) return FALSE;
	}
	return TRUE;
}

// ---- boot.cfg ---------------------------------------------------------------------------------------------------------

static BOOL ParseIntA(const char** pp, const char* end, int* out)
{
	const char* p = *pp;
	BOOL neg = FALSE;
	int v = 0, digits = 0;
	if (p < end && *p == '-')
	{
		neg = TRUE;
		p++;
	}
	while (p < end && *p >= '0' && *p <= '9' && digits < 9)
	{
		v = v * 10 + (*p - '0');
		p++;
		digits++;
	}
	if (!digits) return FALSE;
	*out = neg ? -v : v;
	*pp = p;
	return TRUE;
}

static BOOL ParseHexA(const char* p, const char* end, DWORD* out)
{
	DWORD v = 0;
	int digits = 0;
	while (p < end && digits < 6)
	{
		char c = *p++;
		int d = c >= '0' && c <= '9' ? c - '0' : c >= 'a' && c <= 'f' ? c - 'a' + 10 : c >= 'A' && c <= 'F' ? c - 'A' + 10 : -1;
		if (d < 0) return FALSE;
		v = (v << 4) | (DWORD)d;
		digits++;
	}
	if (digits != 6 || p != end) return FALSE;
	*out = v;
	return TRUE;
}

static int Clamp(int v, int lo, int hi)
{
	return v < lo ? lo : v > hi ? hi : v;
}

// mon=x,y,w,h,dpi,file,bytes,RRGGBB. A malformed line is ignored: that monitor gets the solid colour.
static void ParseMon(const char* p, const char* end)
{
	if (g_lineCount >= MAX_MON) return;
	MonLine* m = &g_lines[g_lineCount];
	int bytes = 0;
	if (!ParseIntA(&p, end, &m->x) || p >= end || *p++ != ',') return;
	if (!ParseIntA(&p, end, &m->y) || p >= end || *p++ != ',') return;
	if (!ParseIntA(&p, end, &m->w) || p >= end || *p++ != ',') return;
	if (!ParseIntA(&p, end, &m->h) || p >= end || *p++ != ',') return;
	if (!ParseIntA(&p, end, &m->dpi) || p >= end || *p++ != ',') return;
	if (m->w <= 0 || m->h <= 0 || m->w > 16384 || m->h > 16384) return;
	const char* f = p;
	while (p < end && *p != ',') p++;
	int n = (p > f && (int)(p - f) < 60) ? MultiByteToWideChar(CP_UTF8, 0, f, (int)(p - f), m->file, 63) : 0;
	m->file[n] = 0;
	if (p >= end || *p++ != ',') return;
	if (!ParseIntA(&p, end, &bytes) || p >= end || *p++ != ',') return;
	m->bytes = (DWORD)bytes;
	m->hasAvg = ParseHexA(p, end, &m->avg);
	g_lineCount++;
}

static BOOL KeyIs(const char* k, const char* kend, const char* name)
{
	while (k < kend && *name && *k == *name)
	{
		k++;
		name++;
	}
	return k == kend && !*name;
}

static void ParseConfig(const char* s, const char* e)
{
	if (e - s >= 3 && (BYTE)s[0] == 0xEF && (BYTE)s[1] == 0xBB && (BYTE)s[2] == 0xBF) s += 3;
	while (s < e)
	{
		const char* le = s;
		while (le < e && *le != '\n' && *le != '\r') le++;
		const char* eq = s;
		while (eq < le && *eq != '=') eq++;
		if (eq < le)
		{
			const char* v = eq + 1;
			int n = 0;
			if (KeyIs(s, eq, "mon")) ParseMon(v, le);
			else if (KeyIs(s, eq, "solid")) ParseHexA(v, le, &g_solid);
			else if (KeyIs(s, eq, "stamp"))
			{
				int c = (int)(le - v) < 38 ? (int)(le - v) : 38;
				if (c > 0)
				{
					int w = MultiByteToWideChar(CP_UTF8, 0, v, c, g_stamp, 39);
					g_stamp[w] = 0;
				}
			}
			else if (ParseIntA(&v, le, &n))
			{
				if (KeyIs(s, eq, "version")) g_cfgVersion = n;
				else if (KeyIs(s, eq, "enabled")) g_cfgEnabled = n;
				else if (KeyIs(s, eq, "deadline_ms")) g_deadlineMs = n;
				else if (KeyIs(s, eq, "click_ms")) g_clickMs = n;
				else if (KeyIs(s, eq, "fade_ms")) g_fadeMs = n;
				else if (KeyIs(s, eq, "preload_workers")) g_preloadWorkers = n;
				else if (KeyIs(s, eq, "preload_ms")) g_preloadMs = n;
				else if (KeyIs(s, eq, "preload_mb")) g_preloadMb = n;
			}
		}
		s = le;
		while (s < e && (*s == '\n' || *s == '\r')) s++;
	}
}

// FALSE: no window, exit 10. The file must say version=1 and enabled=1 itself; everything else has a default.
static BOOL ReadConfig(void)
{
	wchar_t path[600];
	if (!JoinDir(path, 600, L"boot.cfg")) return FALSE;
	HANDLE h = CreateFileW(path, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, 0, OPEN_EXISTING, FILE_FLAG_SEQUENTIAL_SCAN, 0);
	if (h == INVALID_HANDLE_VALUE) return FALSE;
	DWORD total = 0, n = 0;
	while (total < sizeof g_cfgBuf && ReadFile(h, g_cfgBuf + total, sizeof g_cfgBuf - total, &n, 0) && n) total += n;
	CloseHandle(h);
	ParseConfig(g_cfgBuf, g_cfgBuf + total);
	if (g_cfgVersion != 1 || g_cfgEnabled != 1) return FALSE;
	g_deadlineMs = g_deadlineOverride > 0 ? g_deadlineOverride : Clamp(g_deadlineMs, 3000, 90000);
	g_clickMs = g_clickMs < 3000 ? 3000 : g_clickMs;
	g_clickMs = g_clickMs > g_deadlineMs ? g_deadlineMs : g_clickMs;
	g_fadeMs = Clamp(g_fadeMs, 0, 500);
	g_preloadWorkers = Clamp(g_preloadWorkers, 0, 8);
	g_preloadMs = Clamp(g_preloadMs, 0, g_deadlineMs);
	g_preloadMb = Clamp(g_preloadMb, 0, 2048);
	return TRUE;
}

// The file holds one number: covers in a row that ended with no shell. No file or anything unreadable is 0.
static void ReadStrikes(void)
{
	wchar_t path[600];
	char text[16];
	DWORD n = 0;
	if (!JoinDir(path, 600, L"timeouts")) return;
	HANDLE h = CreateFileW(path, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, 0, OPEN_EXISTING, 0, 0);
	if (h == INVALID_HANDLE_VALUE) return;
	if (ReadFile(h, text, sizeof text, &n, 0) && n)
	{
		const char* s = text;
		int v = 0;
		if (ParseIntA(&s, text + n, &v) && v > 0) g_strikes = v;
	}
	CloseHandle(h);
}

// Once per run, and not when the shell got there after all. Any failure: no count, never an error.
static void TakeStrike(void)
{
	wchar_t path[600];
	char text[16];
	if (g_ready && WaitForSingleObject(g_ready, 0) == WAIT_OBJECT_0) return;
	if (InterlockedExchange(&g_strikeTaken, 1)) return;
	if (!JoinDir(path, 600, L"timeouts")) return;
	int n = wsprintfA(text, "%d", g_strikes + 1);
	HANDLE h = CreateFileW(path, GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, 0, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, 0);
	if (h == INVALID_HANDLE_VALUE) return;
	DWORD done;
	WriteFile(h, text, (DWORD)n, &done, 0);
	CloseHandle(h);
}

// Every time from here on counts from the creation of the process. NowMs still starts at the first instruction, so what the
// system took before that comes off.
static void TimesFromCreation(void)
{
	g_deadlineMs = g_deadlineMs - g_createdToEntryMs < MIN_DEADLINE_LEFT_MS ? MIN_DEADLINE_LEFT_MS : g_deadlineMs - g_createdToEntryMs;
	g_clickMs = g_clickMs - g_createdToEntryMs < 0 ? 0 : g_clickMs - g_createdToEntryMs;
	g_clickMs = g_clickMs > g_deadlineMs ? g_deadlineMs : g_clickMs;
	g_preloadMs = g_preloadMs > g_deadlineMs ? g_deadlineMs : g_preloadMs;
}

// ---- Cover images: a worker reads every BMP straight into a DIB section --------------------------------------------------

static BOOL ReadExact(HANDLE h, void* buffer, DWORD want)
{
	BYTE* p = (BYTE*)buffer;
	while (want)
	{
		DWORD n = 0;
		if (!ReadFile(h, p, want, &n, 0) || !n) return FALSE;
		p += n;
		want -= n;
	}
	return TRUE;
}

static void LoadImageSlot(MonLine* m)
{
	ULONGLONG start = NowUs();
	wchar_t path[600];
	BYTE head[BMP_HEADER_BYTES];
	HANDLE h = INVALID_HANDLE_VALUE;
	const wchar_t* why = 0;
	const wchar_t* c;
	if (!m->file[0])
	{
		why = L"no file";
		goto done;
	}
	for (c = m->file; *c; c++)
	{
		if (*c == L'\\' || *c == L'/' || *c == L':')
		{
			why = L"bad file name";
			goto done;
		}
	}
	if (!JoinDir(path, 600, m->file))
	{
		why = L"bad file name";
		goto done;
	}
	h = CreateFileW(path, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, 0, OPEN_EXISTING, FILE_FLAG_SEQUENTIAL_SCAN, 0);
	if (h == INVALID_HANDLE_VALUE)
	{
		why = L"missing";
		goto done;
	}
	ULONGLONG pixelBytes = (ULONGLONG)m->w * (ULONGLONG)m->h * 4ULL;
	ULONGLONG expected = pixelBytes + BMP_HEADER_BYTES;
	LARGE_INTEGER size;
	if (!GetFileSizeEx(h, &size))
	{
		why = L"read error";
		goto done;
	}
	if ((ULONGLONG)size.QuadPart < expected)
	{
		why = L"truncated";
		goto done;
	}
	if ((ULONGLONG)size.QuadPart != expected || expected != m->bytes)
	{
		why = L"wrong size";
		goto done;
	}
	if (!ReadExact(h, head, BMP_HEADER_BYTES))
	{
		why = L"read error";
		goto done;
	}
	BITMAPFILEHEADER fh;
	BITMAPINFOHEADER ih;
	memcpy(&fh, head, sizeof fh);
	memcpy(&ih, head + sizeof fh, sizeof ih);
	if (fh.bfType != 0x4D42 || fh.bfOffBits != BMP_HEADER_BYTES || ih.biSize != sizeof ih || ih.biBitCount != 32 || ih.biCompression != BI_RGB || ih.biWidth != m->w || ih.biHeight != -m->h)
	{
		why = L"bad header";
		goto done;
	}
	BITMAPINFO bi;
	memset(&bi, 0, sizeof bi);
	bi.bmiHeader = ih;
	void* bits = 0;
	HBITMAP dib = CreateDIBSection(0, &bi, DIB_RGB_COLORS, &bits, 0, 0);
	if (!dib || !bits)
	{
		why = L"no memory";
		goto done;
	}
	if (!ReadExact(h, bits, (DWORD)pixelBytes))
	{
		DeleteObject(dib);
		why = L"read error";
		goto done;
	}
	m->dib = dib;
	m->bits = bits;
done:
	if (h != INVALID_HANDLE_VALUE) CloseHandle(h);
	m->loadMs = (DWORD)((NowUs() - start) / 1000ULL);
	m->why = why;
	InterlockedExchange(&m->state, why ? 2 : 1);
}

static DWORD WINAPI ImageLoader(LPVOID arg)
{
	(void)arg;
	SetThreadPriority(GetCurrentThread(), THREAD_PRIORITY_ABOVE_NORMAL);
	for (int i = 0; i < g_lineCount; i++) LoadImageSlot(&g_lines[i]);
	SetEvent(g_loaderDone);
	return 0;
}

// ---- Preload ------------------------------------------------------------------------------------------------------------

static void NotePreloadStop(const wchar_t* why)
{
	InterlockedCompareExchangePointer((PVOID volatile*)&g_preloadStop, (PVOID)why, 0);
}

static BOOL PreloadShouldStop(void)
{
	if (g_stop)
	{
		NotePreloadStop(L"end");
		return TRUE;
	}
	if (g_ready && WaitForSingleObject(g_ready, 0) == WAIT_OBJECT_0)
	{
		NotePreloadStop(L"ready");
		return TRUE;
	}
	if ((LONG)(NowMs() - g_preloadStartMs) >= g_preloadMs)
	{
		NotePreloadStop(L"time cap");
		return TRUE;
	}
	if (g_bytesDone >= (LONG64)g_preloadMb * 1024 * 1024)
	{
		NotePreloadStop(L"byte cap");
		return TRUE;
	}
	return FALSE;
}

static void PreloadPlain(HANDLE h, Record* r, BYTE* buffer, DWORD size)
{
	DWORD n = 0, total = 0;
	while (!g_stop && ReadFile(h, buffer, size, &n, 0) && n) total += n;
	r->bytes = total;
}

// The loader's image section, which a plain read does not fill. The first creation of a file's section is the step the
// antivirus makes expensive, and that cost then stays paid for the shell; the prefetch brings the pages in.
static void PreloadOne(Record* r, BYTE* buffer, DWORD size)
{
	ULONGLONG start = NowUs();
	const DWORD share = FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE;
	HANDLE h = INVALID_HANDLE_VALUE;
	if (r->image) h = CreateFileW(r->path, GENERIC_READ | GENERIC_EXECUTE, share, 0, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, 0);
	if (h == INVALID_HANDLE_VALUE) h = CreateFileW(r->path, GENERIC_READ, share, 0, OPEN_EXISTING, FILE_FLAG_SEQUENTIAL_SCAN, 0);
	if (h == INVALID_HANDLE_VALUE)
	{
		r->openUs = (DWORD)(NowUs() - start);
		r->result = 3;
		return;
	}
	HANDLE section = r->image ? CreateFileMappingW(h, 0, PAGE_EXECUTE_READ | SEC_IMAGE, 0, 0, 0) : 0;
	r->openUs = (DWORD)(NowUs() - start);
	if (section)
	{
		LARGE_INTEGER s;
		if (GetFileSizeEx(h, &s)) r->bytes = (DWORD)s.QuadPart;
		ULONGLONG t1 = NowUs();
		BYTE* view = (BYTE*)MapViewOfFile(section, FILE_MAP_READ, 0, 0, 0);
		if (view)
		{
			IMAGE_NT_HEADERS* nt = (IMAGE_NT_HEADERS*)(view + ((IMAGE_DOS_HEADER*)view)->e_lfanew);
			WIN32_MEMORY_RANGE_ENTRY range;
			range.VirtualAddress = view;
			range.NumberOfBytes = nt->OptionalHeader.SizeOfImage;
			PrefetchVirtualMemory(GetCurrentProcess(), 1, &range, 0);
			UnmapViewOfFile(view);
		}
		CloseHandle(section);
		r->prefetchUs = (DWORD)(NowUs() - t1);
		r->result = 1;
	}
	else
	{
		PreloadPlain(h, r, buffer, size);
		r->openUs = (DWORD)(NowUs() - start);
		r->result = r->image ? 2 : 1;
	}
	CloseHandle(h);
	InterlockedExchangeAdd64(&g_bytesDone, (LONG64)r->bytes);
}

static DWORD WINAPI PreloadWorker(LPVOID arg)
{
	(void)arg;
	const DWORD size = 64 * 1024;
	SetThreadPriority(GetCurrentThread(), THREAD_PRIORITY_BELOW_NORMAL);
	BYTE* buffer = (BYTE*)Alloc(size);
	while (buffer && !PreloadShouldStop())
	{
		LONG i = InterlockedIncrement(&g_recNext) - 1;
		if (i >= g_recCount)
		{
			NotePreloadStop(L"list end");
			break;
		}
		PreloadOne(&g_rec[i], buffer, size);
	}
	if (InterlockedDecrement(&g_workersLive) == 0) InterlockedExchange(&g_preloadEndMs, (LONG)NowMs());
	return 0;
}

// Reads preload.txt ("i|path" or "f|path", '#' comments) and starts the workers. A dry run only counts the entries.
static DWORD WINAPI PreloadReader(LPVOID arg)
{
	(void)arg;
	SetThreadPriority(GetCurrentThread(), THREAD_PRIORITY_BELOW_NORMAL);
	wchar_t path[600];
	if (!JoinDir(path, 600, L"preload.txt")) return 0;
	HANDLE h = CreateFileW(path, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, 0, OPEN_EXISTING, FILE_FLAG_SEQUENTIAL_SCAN, 0);
	if (h == INVALID_HANDLE_VALUE) return 0;
	g_listFound = TRUE;
	char* bytes = (char*)Alloc(MAX_LIST_BYTES);
	wchar_t* wide = (wchar_t*)Alloc((MAX_LIST_BYTES + 1) * sizeof(wchar_t));
	g_rec = (Record*)Alloc(MAX_RECORDS * sizeof(Record));
	DWORD total = 0, n = 0;
	if (bytes && wide)
	{
		while (total < MAX_LIST_BYTES && ReadFile(h, bytes + total, MAX_LIST_BYTES - total, &n, 0) && n) total += n;
	}
	CloseHandle(h);
	if (!bytes || !wide || !g_rec) return 0;
	int chars = MultiByteToWideChar(CP_UTF8, 0, bytes, (int)total, wide, MAX_LIST_BYTES);
	wide[chars] = 0;
	HeapFree(GetProcessHeap(), 0, bytes);
	wchar_t* s = wide;
	LONG count = 0;
	while (*s && count < MAX_RECORDS)
	{
		wchar_t* e = s;
		while (*e && *e != L'\n' && *e != L'\r') e++;
		wchar_t endChar = *e;
		*e = 0;
		if ((s[0] == L'i' || s[0] == L'f') && s[1] == L'|' && s[2])
		{
			g_rec[count].path = s + 2;
			g_rec[count].image = s[0] == L'i';
			count++;
		}
		s = endChar ? e + 1 : e;
	}
	g_recCount = count;
	if (g_dryRun || g_preloadWorkers <= 0) return 0;
	g_preloadStartMs = NowMs();
	g_workersLive = g_preloadWorkers;
	g_workersStarted = g_preloadWorkers;
	for (int i = 0; i < g_preloadWorkers; i++)
	{
		HANDLE t = CreateThread(0, 0, PreloadWorker, 0, 0, 0);
		if (t) CloseHandle(t);
		else if (InterlockedDecrement(&g_workersLive) == 0) InterlockedExchange(&g_preloadEndMs, (LONG)NowMs());
	}
	return 0;
}

// ---- Watchdog ---------------------------------------------------------------------------------------------------------

static DWORD WINAPI StrikeThread(LPVOID arg)
{
	(void)arg;
	TakeStrike();
	return 0;
}

// No file I/O here, on purpose: this is what ends the cover when everything else is stuck. The count goes to a thread of its
// own with a short wait, so a locked file cannot keep a stuck cover up.
static DWORD WINAPI Watchdog(LPVOID arg)
{
	(void)arg;
	ULONG due = (ULONG)g_deadlineMs + 1000UL;
	ULONG now = NowMs();
	if (WaitForSingleObject(g_exitEvent, due > now ? due - now : 0) == WAIT_TIMEOUT)
	{
		LONG n = g_coverCount;
		for (LONG i = 0; i < n; i++)
		{
			if (g_covers[i].hwnd) ShowWindowAsync(g_covers[i].hwnd, SW_HIDE);
		}
		if (n > 0)
		{
			HANDLE t = CreateThread(0, 0, StrikeThread, 0, 0, 0);
			if (t) WaitForSingleObject(t, STRIKE_WAIT_MS);
		}
		TerminateProcess(GetCurrentProcess(), EXIT_WATCHDOG);
	}
	return 0;
}

// ---- Windows ----------------------------------------------------------------------------------------------------------

static void End(int code, const wchar_t* reason);

static void Present(HWND hwnd, HBITMAP dib, int x, int y, int w, int h)
{
	HDC screen = GetDC(0);
	HDC mem = CreateCompatibleDC(screen);
	HGDIOBJ old = SelectObject(mem, dib);
	POINT src = { 0, 0 }, dst;
	SIZE size;
	BLENDFUNCTION bf;
	dst.x = x;
	dst.y = y;
	size.cx = w;
	size.cy = h;
	bf.BlendOp = AC_SRC_OVER;
	bf.BlendFlags = 0;
	bf.SourceConstantAlpha = 255;
	bf.AlphaFormat = AC_SRC_ALPHA;
	UpdateLayeredWindow(hwnd, screen, &dst, &size, mem, &src, 0, &bf, ULW_ALPHA);
	SelectObject(mem, old);
	DeleteDC(mem);
	ReleaseDC(0, screen);
}

static void PresentSolid(Cover* c, DWORD rgb)
{
	BITMAPINFO bi;
	void* bits = 0;
	memset(&bi, 0, sizeof bi);
	bi.bmiHeader.biSize = sizeof bi.bmiHeader;
	bi.bmiHeader.biWidth = c->w;
	bi.bmiHeader.biHeight = -c->h;
	bi.bmiHeader.biPlanes = 1;
	bi.bmiHeader.biBitCount = 32;
	bi.bmiHeader.biCompression = BI_RGB;
	HBITMAP dib = CreateDIBSection(0, &bi, DIB_RGB_COLORS, &bits, 0, 0);
	if (!dib || !bits) return;
	__stosd((unsigned long*)bits, 0xFF000000UL | rgb, (size_t)c->w * (size_t)c->h);
	Present(c->hwnd, dib, c->x, c->y, c->w, c->h);
	DeleteObject(dib);
}

// The picture when its file arrived and the monitor still matches it, otherwise that monitor's average colour.
static void PaintCover(Cover* c)
{
	MonLine* m = c->slot >= 0 ? &g_lines[c->slot] : 0;
	if (m && m->state == 1 && !c->why)
	{
		Present(c->hwnd, m->dib, c->x, c->y, c->w, c->h);
		c->hasImage = TRUE;
		return;
	}
	PresentSolid(c, m && m->hasAvg ? m->avg : g_solid);
}

static void MatchSlot(Cover* c)
{
	c->slot = -1;
	c->why = L"no mon line";
	for (int i = 0; i < g_lineCount; i++)
	{
		MonLine* m = &g_lines[i];
		if (m->x == c->x && m->y == c->y && m->w == c->w && m->h == c->h)
		{
			c->slot = i;
			c->why = 0;
			break;
		}
	}
}

static BOOL CreateCover(Cover* c, const Target* t)
{
	DWORD ex = WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_LAYERED;
	if (g_testRectCount == 0 || g_testTopmost) ex |= WS_EX_TOPMOST;
	memset(c, 0, sizeof *c);
	c->x = t->x;
	c->y = t->y;
	c->w = t->w;
	c->h = t->h;
	MatchSlot(c);
	c->hwnd = CreateWindowExW(ex, COVER_CLASS, L"", WS_POPUP, t->x, t->y, t->w, t->h, 0, 0, g_inst, 0);
	if (!c->hwnd) return FALSE;
	// A changed display scale since the capture: the picture no longer fits what the shell will draw. A test rect sits on
	// no monitor, so it has no scale to compare.
	if (c->slot >= 0 && g_testRectCount == 0 && (int)GetDpiForWindow(c->hwnd) != g_lines[c->slot].dpi) c->why = L"dpi changed";
	return TRUE;
}

static BOOL CALLBACK OnMonitor(HMONITOR m, HDC d, LPRECT r, LPARAM l)
{
	(void)m;
	(void)d;
	(void)l;
	if (g_targetCount < MAX_MON)
	{
		Target* t = &g_targets[g_targetCount++];
		t->x = r->left;
		t->y = r->top;
		t->w = r->right - r->left;
		t->h = r->bottom - r->top;
	}
	return TRUE;
}

static void CollectTargets(void)
{
	g_targetCount = 0;
	if (g_testRectCount > 0)
	{
		for (int i = 0; i < g_testRectCount; i++)
		{
			Target* t = &g_targets[g_targetCount++];
			t->x = g_testRects[i].left;
			t->y = g_testRects[i].top;
			t->w = g_testRects[i].right - g_testRects[i].left;
			t->h = g_testRects[i].bottom - g_testRects[i].top;
		}
		return;
	}
	EnumDisplayMonitors(0, 0, OnMonitor, 0);
}

// Nothing may stay above the cover by accident: Explorer's taskbars share our topmost band, so one that shows after the
// cover lands above it. Only the cover moves; the stub never shows, hides, moves or sends anything to Explorer's windows.
static BOOL IsWatchedClass(const wchar_t* cls)
{
	if (WEq(cls, L"Shell_TrayWnd") || WEq(cls, L"Shell_SecondaryTrayWnd")) return TRUE;
	return g_watchClass[0] && WEq(cls, g_watchClass);
}

// The shell's own Shell_TrayWnd sits zero-size off-screen, so the overlap test passes over it.
static void CheckRaise(void)
{
	wchar_t cls[64];
	LONG n = g_coverCount;
	for (LONG i = 0; i < n; i++)
	{
		Cover* c = &g_covers[i];
		HWND p = c->hwnd;
		int steps = 0;
		while (p && steps++ < 512 && (p = GetWindow(p, GW_HWNDPREV)) != 0)
		{
			if (!IsWindowVisible(p) || !GetClassNameW(p, cls, 64) || !IsWatchedClass(cls)) continue;
			RECT r;
			if (!GetWindowRect(p, &r) || r.left >= c->x + c->w || r.right <= c->x || r.top >= c->y + c->h || r.bottom <= c->y) continue;
			SetWindowPos(c->hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
			if (g_firstRaiseMs < 0) g_firstRaiseMs = (int)NowMs();
			g_raises++;
			break;
		}
	}
}

// Late picture: swap it in, on the next timer tick after it arrived. A monitor that has its picture already is left alone.
static void SwapInImages(void)
{
	LONG n = g_coverCount;
	for (LONG i = 0; i < n; i++)
	{
		Cover* c = &g_covers[i];
		if (!c->hasImage && !c->why && c->slot >= 0 && g_lines[c->slot].state == 1) PaintCover(c);
	}
}

static void CALLBACK OnRaiseTimer(HWND h, UINT m, UINT_PTR id, DWORD t)
{
	(void)h;
	(void)m;
	(void)id;
	(void)t;
	if (g_ending) return;
	CheckRaise();
	SwapInImages();
}

static void CALLBACK OnShowEvent(HWINEVENTHOOK hook, DWORD ev, HWND hwnd, LONG obj, LONG child, DWORD thread, DWORD time)
{
	(void)hook;
	(void)ev;
	(void)child;
	(void)thread;
	(void)time;
	if (g_ending || obj != OBJID_WINDOW || !hwnd) return;
	wchar_t cls[64];
	if (GetClassNameW(hwnd, cls, 64) && IsWatchedClass(cls)) CheckRaise();
}

// Monitors changed: the new set goes up first, then the old set goes. There is never a moment with nothing up.
static void Rebuild(void)
{
	if (!TestRectsOffScreen())
	{
		End(EXIT_RECT_REFUSED, L"rect refused");
		return;
	}
	CollectTargets();
	int made = 0;
	for (int i = 0; i < g_targetCount; i++)
	{
		if (CreateCover(&g_nextCovers[made], &g_targets[i]))
		{
			PaintCover(&g_nextCovers[made]);
			ShowWindow(g_nextCovers[made].hwnd, SW_SHOWNOACTIVATE);
			made++;
		}
	}
	if (made == 0) return;
	LONG old = g_coverCount;
	HWND gone[MAX_MON];
	for (LONG i = 0; i < old; i++) gone[i] = g_covers[i].hwnd;
	InterlockedExchange(&g_coverCount, 0);
	for (int i = 0; i < made; i++) g_covers[i] = g_nextCovers[i];
	InterlockedExchange(&g_coverCount, made);
	for (LONG i = 0; i < old; i++) DestroyWindow(gone[i]);
	g_rebuilds++;
}

static void CALLBACK OnRebuildTimer(HWND h, UINT m, UINT_PTR id, DWORD t)
{
	(void)h;
	(void)m;
	(void)t;
	KillTimer(0, id);
	g_rebuildTimer = 0;
	if (!g_ending) Rebuild();
}

static void CALLBACK OnTestMonitorChange(HWND h, UINT m, UINT_PTR id, DWORD t)
{
	(void)h;
	(void)m;
	(void)t;
	KillTimer(0, id);
	g_rebuildTimer = SetTimer(0, g_rebuildTimer, REBUILD_DEBOUNCE_MS, OnRebuildTimer);
}

// A stray click never drops the cover: before click_ms it takes three presses within 1.5 s, from click_ms any press (at
// that point the boot is a bad one and the native desktop is the honest state).
static void OnPress(void)
{
	ULONG now = NowMs();
	g_clicks++;
	if (now >= (ULONG)g_clickMs) End(EXIT_CLICK, L"click");
	g_press[0] = g_press[1];
	g_press[1] = g_press[2];
	g_press[2] = now;
	if (g_clicks >= 3 && g_press[2] - g_press[0] <= TRIPLE_PRESS_MS) End(EXIT_CLICK, L"click");
}

static LRESULT CALLBACK CoverProc(HWND h, UINT m, WPARAM w, LPARAM l)
{
	switch (m)
	{
	case WM_MOUSEACTIVATE:
		return MA_NOACTIVATE;
	case WM_DPICHANGED:
	case WM_GETDPISCALEDSIZE:
		return 0;
	case WM_DISPLAYCHANGE:
		g_rebuildTimer = SetTimer(0, g_rebuildTimer, REBUILD_DEBOUNCE_MS, OnRebuildTimer);
		return 0;
	case WM_QUERYENDSESSION:
		return TRUE;
	case WM_ENDSESSION:
		if (w) ExitProcess(EXIT_SESSION_END);
		return 0;
	case WM_LBUTTONDOWN:
	case WM_RBUTTONDOWN:
	case WM_MBUTTONDOWN:
		if (!g_ending) OnPress();
		return 0;
	case WM_CLOSE:
		End(EXIT_CLOSED, L"closed");
		return 0;
	}
	return DefWindowProcW(h, m, w, l);
}

// ---- The end ------------------------------------------------------------------------------------------------------------

static void LogImages(const wchar_t* verb)
{
	static wchar_t line[900];
	int len = 0, images = 0;
	LONG n = g_coverCount;
	line[0] = 0;
	for (LONG i = 0; i < n; i++)
	{
		Cover* c = &g_covers[i];
		MonLine* m = c->slot >= 0 ? &g_lines[c->slot] : 0;
		const wchar_t* why = c->why ? c->why : m && m->state == 2 ? m->why : m && m->state == 0 ? L"still loading" : 0;
		if (c->hasImage) images++;
		if (len < 780)
		{
			len += c->hasImage || (!why && m) ? wsprintfW(line + len, L"%smon%d %lu ms", i ? L", " : L"", (int)i, m->loadMs)
				: wsprintfW(line + len, L"%smon%d solid: %s", i ? L", " : L"", (int)i, why ? why : L"not loaded");
		}
	}
	LogAdd(L"%s %d, images %d of %d (%s)", verb, (int)n, images, (int)n, line);
}

static void LogPreload(void)
{
	if (g_preloadWorkers <= 0)
	{
		LogAdd(L"preload: off");
		return;
	}
	if (!g_listFound)
	{
		LogAdd(L"preload: no list");
		return;
	}
	if (!g_rec)
	{
		LogAdd(L"preload: no memory");
		return;
	}
	ULONGLONG openSum = 0, prefetchSum = 0;
	int files = 0, failures = 0;
	LONG count = g_recCount;
	for (LONG i = 0; i < count; i++)
	{
		if (!g_rec[i].result) continue;
		files++;
		if (g_rec[i].result == 3) failures++;
		openSum += g_rec[i].openUs;
		prefetchSum += g_rec[i].prefetchUs;
	}
	LONG endMs = g_preloadEndMs;
	const wchar_t* stop = g_preloadStop;
	LogAdd(L"preload: %d workers, %d of %d files, %d MB, %d ms, stopped by %s; section sum %d ms; prefetch sum %d ms; failures %d", g_workersStarted, files, (int)count,
		(int)(g_bytesDone / (1024 * 1024)), (int)((endMs ? (ULONG)endMs : NowMs()) - g_preloadStartMs), stop ? stop : L"end", (int)(openSum / 1000ULL), (int)(prefetchSum / 1000ULL), failures);
	static BYTE used[MAX_RECORDS];
	for (int k = 0; k < SLOWEST_LOGGED; k++)
	{
		LONG best = -1;
		DWORD bestUs = 0;
		for (LONG i = 0; i < count; i++)
		{
			if (used[i] || !g_rec[i].result) continue;
			DWORD us = g_rec[i].openUs + g_rec[i].prefetchUs;
			if (best < 0 || us > bestUs)
			{
				best = i;
				bestUs = us;
			}
		}
		if (best < 0) break;
		used[best] = 1;
		Record* r = &g_rec[best];
		LogAdd(L"  slowest %d: %lu ms (section %lu, prefetch %lu) %lu KB %s%s", k + 1, bestUs / 1000UL, r->openUs / 1000UL, r->prefetchUs / 1000UL, r->bytes / 1024UL, BaseName(r->path), r->result == 3 ? L" FAILED" : r->result == 2 ? L" plain" : L"");
	}
}

static void End(int code, const wchar_t* reason)
{
	if (InterlockedExchange(&g_ending, 1)) return;
	ULONG endMs = NowMs();
	InterlockedExchange(&g_stop, 1);
	if (g_hook) UnhookWinEvent(g_hook);
	if (g_raiseTimer) KillTimer(0, g_raiseTimer);
	if (g_rebuildTimer) KillTimer(0, g_rebuildTimer);
	LONG n = g_coverCount;
	BLENDFUNCTION bf;
	bf.BlendOp = AC_SRC_OVER;
	bf.BlendFlags = 0;
	bf.AlphaFormat = AC_SRC_ALPHA;
	ULONG fadeStart = NowMs();
	if (g_fadeMs > 0)
	{
		const int steps = 10;
		for (int s = 1; s <= steps; s++)
		{
			bf.SourceConstantAlpha = (BYTE)(255 * (steps - s) / steps);
			for (LONG i = 0; i < n; i++) UpdateLayeredWindow(g_covers[i].hwnd, 0, 0, 0, 0, 0, 0, &bf, ULW_ALPHA);
			Sleep((DWORD)g_fadeMs / steps);
		}
	}
	for (LONG i = 0; i < n; i++) DestroyWindow(g_covers[i].hwnd);
	int fadeMs = (int)(NowMs() - fadeStart);
	if (code == EXIT_DEADLINE || code == EXIT_CLICK) TakeStrike();
	LogHeader(L"");
	LogAdd(L"created-to-entry %d ms; cfg %d ms; ready event %s", g_createdToEntryMs, g_cfgMs, g_readyState);
	LogImages(L"monitors");
	LogAdd(L"cover up at +%d ms", g_coverUpMs);
	if (g_raises) LogAdd(L"native bar raised over: %d (first at +%d ms)", g_raises, g_firstRaiseMs);
	else LogAdd(L"native bar raised over: 0");
	if (g_rebuilds) LogAdd(L"monitors changed: rebuilt %d time(s)", g_rebuilds);
	LogPreload();
	if (g_strikeTaken && g_strikes + 1 >= STRIKE_LIMIT) LogAdd(L"%d covers in a row with no shell: no cover at the next sign-in, until a shell has come up", g_strikes + 1);
	LogAdd(L"%s at +%lu ms; clicks %d; fade %d ms; total %lu ms; exit %d", reason, endMs, g_clicks, fadeMs, NowMs(), code);
	LogFlush();
	SetEvent(g_exitEvent);
	ExitProcess((UINT)code);
}

// ---- Started late: no window, the files are still read ahead for the shell ------------------------------------------------

static int LateStart(int lateMs)
{
	HANDLE reader = 0;
	const wchar_t* why = L"timeout";
	HANDLE t = CreateThread(0, 0, Watchdog, 0, 0, 0);
	if (t) CloseHandle(t);
	if (g_preloadWorkers > 0) reader = CreateThread(0, 0, PreloadReader, 0, 0, 0);
	while (NowMs() < (ULONG)g_deadlineMs)
	{
		if (g_ready && WaitForSingleObject(g_ready, LATE_POLL_MS) == WAIT_OBJECT_0)
		{
			why = L"ready";
			break;
		}
		if (!g_ready) Sleep(LATE_POLL_MS);
		if ((!reader || WaitForSingleObject(reader, 0) == WAIT_OBJECT_0) && g_workersLive == 0)
		{
			why = L"preload done";
			break;
		}
	}
	ULONG endMs = NowMs();
	InterlockedExchange(&g_stop, 1);
	LogHeader(L"");
	LogAdd(L"created-to-entry %d ms; cfg %d ms; ready event %s", g_createdToEntryMs, g_cfgMs, g_readyState);
	LogAdd(L"late start, %d ms after creation (limit %d): no cover, preload only", lateMs, LATE_LIMIT_MS);
	LogPreload();
	LogAdd(L"%s at +%lu ms; total %lu ms; exit %d", why, endMs, NowMs(), EXIT_LATE);
	LogFlush();
	SetEvent(g_exitEvent);
	ExitProcess(EXIT_LATE);
}

// ---- Dry run: says what a real run would do, touches nothing --------------------------------------------------------------

static int DryRun(void)
{
	HANDLE t = CreateThread(0, 0, ImageLoader, 0, 0, 0);
	if (t)
	{
		WaitForSingleObject(g_loaderDone, 5000);
		CloseHandle(t);
	}
	t = CreateThread(0, 0, PreloadReader, 0, 0, 0);
	if (t)
	{
		WaitForSingleObject(t, 5000);
		CloseHandle(t);
	}
	CollectTargets();
	LogHeader(L" dry run");
	LogAdd(L"created-to-entry %d ms; cfg %d ms; ready event %s", g_createdToEntryMs, g_cfgMs, g_readyState);
	LogAdd(L"deadline %d ms; click %d ms; fade %d ms; solid %06X", g_deadlineMs, g_clickMs, g_fadeMs, g_solid);
	LogAdd(L"covers in a row with no shell: %d (limit %d)", g_strikes, STRIKE_LIMIT);
	if (g_createdToEntryMs + (int)NowMs() > LATE_LIMIT_MS) LogAdd(L"late start, %d ms after creation (limit %d): would show no cover, preload only", g_createdToEntryMs + (int)NowMs(), LATE_LIMIT_MS);
	int images = 0;
	for (int i = 0; i < g_targetCount; i++)
	{
		Cover c;
		Target* m = &g_targets[i];
		memset(&c, 0, sizeof c);
		c.x = m->x;
		c.y = m->y;
		c.w = m->w;
		c.h = m->h;
		MatchSlot(&c);
		MonLine* line = c.slot >= 0 ? &g_lines[c.slot] : 0;
		if (line && line->state == 1) images++;
		LogAdd(L"would cover %d,%d %dx%d with %s%s", m->x, m->y, m->w, m->h, line && line->state == 1 ? L"image " : L"solid: ", line ? (line->state == 1 ? line->file : line->why ? line->why : L"not loaded") : L"no mon line");
	}
	LogAdd(L"mon lines %d; monitors %d; images %d", g_lineCount, g_targetCount, images);
	if (g_listFound) LogAdd(L"preload list %d entries; workers %d; cap %d MB, %d ms", (int)g_recCount, g_preloadWorkers, g_preloadMb, g_preloadMs);
	else LogAdd(L"preload: no list");
	LogAdd(L"dry run done; exit 0");
	LogFlush();
	return EXIT_READY;
}

// ---- Main ---------------------------------------------------------------------------------------------------------------

static int Run(HINSTANCE instance, const wchar_t* args)
{
	FILETIME created, exited, kernel, user, now;
	QueryPerformanceFrequency(&g_freq);
	QueryPerformanceCounter(&g_t0);
	GetSystemTimePreciseAsFileTime(&now);
	GetLocalTime(&g_localStart);
	if (GetProcessTimes(GetCurrentProcess(), &created, &exited, &kernel, &user))
	{
		ULONGLONG c = ((ULONGLONG)created.dwHighDateTime << 32) | created.dwLowDateTime;
		ULONGLONG n = ((ULONGLONG)now.dwHighDateTime << 32) | now.dwLowDateTime;
		g_createdToEntryMs = n > c ? (int)((n - c) / 10000ULL) : 0;
	}
	g_pid = GetCurrentProcessId();
	g_inst = instance;
	g_log = (wchar_t*)Alloc(LOG_CHARS * sizeof(wchar_t));

	if (!ParseArgs(args)) return EXIT_BAD_ARGS;
	if (!TestRectsOffScreen()) return EXIT_RECT_REFUSED;
	g_createdToEntryMs += g_testLateMs;
	if (!g_anyFlag)
	{
		static wchar_t self[520];
		DWORD n = GetModuleFileNameW(0, self, 500);
		if (n == 0 || n >= 500) return EXIT_NO_CONFIG;
		while (n > 0 && self[n - 1] != L'\\') n--;
		self[n] = 0;
		WCopy(g_dir, 500, self);
		JoinDir(self, 520, L"boot\\");
		WCopy(g_dir, 500, self);
	}

	ULONG cfgStart = NowMs();
	BOOL ok = ReadConfig();
	g_cfgMs = (int)(NowMs() - cfgStart);
	if (!ok)
	{
		LogHeader(L"");
		LogAdd(L"no valid config or disabled (version %d, enabled %d); exit 10", g_cfgVersion, g_cfgEnabled);
		LogFlush();
		return EXIT_NO_CONFIG;
	}

	if (g_dryRun)
	{
		g_ready = OpenEventW(SYNCHRONIZE, FALSE, g_eventName);
		g_readyState = !g_ready ? L"not there" : WaitForSingleObject(g_ready, 0) == WAIT_OBJECT_0 ? L"signalled" : L"open";
	}
	else
	{
		g_ready = CreateEventW(0, TRUE, FALSE, g_eventName);
		if (g_ready) g_readyState = GetLastError() == ERROR_ALREADY_EXISTS ? L"opened" : L"created";
		else
		{
			g_ready = OpenEventW(SYNCHRONIZE, FALSE, g_eventName);
			g_readyState = g_ready ? L"opened for wait" : L"unavailable, deadline only";
		}
		if (g_ready && WaitForSingleObject(g_ready, 0) == WAIT_OBJECT_0)
		{
			LogHeader(L"");
			LogAdd(L"shell already ready; created-to-entry %d ms; exit 11", g_createdToEntryMs);
			LogFlush();
			return EXIT_ALREADY_READY;
		}
	}

	ReadStrikes();
	g_exitEvent = CreateEventW(0, TRUE, FALSE, 0);
	g_loaderDone = CreateEventW(0, TRUE, FALSE, 0);
	if (g_dryRun) return DryRun();

	if (g_strikes >= STRIKE_LIMIT)
	{
		LogHeader(L"");
		LogAdd(L"%d covers in a row with no shell: no cover until a shell has come up; exit 10", g_strikes);
		LogFlush();
		return EXIT_NO_CONFIG;
	}
	TimesFromCreation();
	int lateMs = g_createdToEntryMs + (int)NowMs();
	if (lateMs > LATE_LIMIT_MS) return LateStart(lateMs);

	SetThreadPriority(GetCurrentThread(), THREAD_PRIORITY_ABOVE_NORMAL);
	MSG msg;
	HANDLE t = CreateThread(0, 0, Watchdog, 0, 0, 0);
	if (t) CloseHandle(t);
	t = CreateThread(0, 0, ImageLoader, 0, 0, 0);
	if (t) CloseHandle(t);

	WNDCLASSEXW wc;
	memset(&wc, 0, sizeof wc);
	wc.cbSize = sizeof wc;
	wc.lpfnWndProc = CoverProc;
	wc.hInstance = g_inst;
	wc.lpszClassName = COVER_CLASS;
	wc.hCursor = LoadCursorW(0, IDC_APPSTARTING);
	RegisterClassExW(&wc);

	CollectTargets();
	if (g_targetCount == 0) return EXIT_NO_CONFIG;
	LONG made = 0;
	for (int i = 0; i < g_targetCount; i++)
	{
		if (CreateCover(&g_covers[made], &g_targets[i])) made++;
	}
	InterlockedExchange(&g_coverCount, made);

	// The picture when it comes quickly, otherwise a colour now and the picture when it arrives. The first frame is atomic:
	// a layered window has no content before UpdateLayeredWindow, so nothing flashes.
	WaitForSingleObject(g_loaderDone, IMAGE_WAIT_MS);
	for (LONG i = 0; i < made; i++) PaintCover(&g_covers[i]);
	for (LONG i = 0; i < made; i++) ShowWindow(g_covers[i].hwnd, SW_SHOWNOACTIVATE);
	g_coverUpMs = (int)NowMs();

	g_hook = SetWinEventHook(EVENT_OBJECT_SHOW, EVENT_OBJECT_SHOW, 0, OnShowEvent, 0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
	g_raiseTimer = SetTimer(0, 0, RAISE_TICK_MS, OnRaiseTimer);
	if (g_preloadWorkers > 0)
	{
		t = CreateThread(0, 0, PreloadReader, 0, 0, 0);
		if (t) CloseHandle(t);
	}
	if (g_testMonitorChange) SetTimer(0, 0, 500, OnTestMonitorChange);
	if (g_testHangUi) Sleep(INFINITE);

	for (;;)
	{
		ULONG elapsed = NowMs();
		if (elapsed >= (ULONG)g_deadlineMs) End(EXIT_DEADLINE, L"timeout");
		DWORD r = MsgWaitForMultipleObjects(g_ready ? 1 : 0, g_ready ? &g_ready : 0, FALSE, (ULONG)g_deadlineMs - elapsed, QS_ALLINPUT);
		if (g_ready && r == WAIT_OBJECT_0) End(EXIT_READY, L"ready");
		while (PeekMessageW(&msg, 0, 0, 0, PM_REMOVE)) DispatchMessageW(&msg);
	}
}

int WINAPI wWinMain(HINSTANCE instance, HINSTANCE previous, PWSTR commandLine, int show)
{
	(void)previous;
	(void)show;
	return Run(instance, commandLine);
}
