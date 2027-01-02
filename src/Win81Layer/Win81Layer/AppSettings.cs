using System.Collections.Generic;

namespace Win81Layer;

public sealed class AppSettings
{
	public bool HotCornersEnabled { get; set; }

	// Pull in from the right screen edge to open the charms (Win+C always works).
	public bool EdgeCharms { get; set; }

	// The lean defaults were applied once (SettingsStore.MigrateLeanDefaults).
	public bool LeanDefaultsV1 { get; set; }

	// App switcher (left-edge / top-left) mouse reveal. Off = open it only via Win+Tab or the taskbar Task View button.
	public bool SwitcherEdgeReveal { get; set; }

	// Maps and Connect in the Action center.
	public bool ActionCenterExtraTiles { get; set; }

	// How long the mouse must rest at the left edge before the switcher appears (ms), in the "Edge" mode only. Higher = fewer
	// accidental reveals.
	public int SwitcherEdgeDwellMs { get; set; } = 900;

	// How the mouse opens the switcher when SwitcherEdgeReveal is on. "CornerSlide" (the default): the top-left corner, then
	// down along the left edge, Windows 8.1's gesture, which a pointer passing by does not make. "Edge": resting anywhere on
	// the left edge or in the top-left corner, as before. Anything else reads as CornerSlide.
	public string SwitcherRevealMode { get; set; } = "CornerSlide";

	internal static bool SwitcherRevealIsEdge(string? mode)
	{
		return string.Equals(mode, "Edge", System.StringComparison.OrdinalIgnoreCase);
	}

	// Default to booting to the DESKTOP (Start closed). The user can re-enable "Open Start at launch" in PC Settings.
	public bool BootToStart { get; set; } = false;

	// One-shot migration guard: flips an older persisted BootToStart=true to false exactly once (see SettingsStore).
	public bool BootToStartMigratedV2 { get; set; } = false;

	public bool ReplaceStartMenu { get; set; } = true;

	// Opt-in: show the classic Win7 orb Start menu instead of the full-screen Metro Start. OFF = Metro 8.1 Start
	// stays the permanent default. Deliberately INDEPENDENT of desktop-composition mode (never auto-driven by it).
	public bool Win7StartMenuEnabled { get; set; } = false;

	// 8.1 owned-window caption style: TRUE = authentic LIGHT caption (white bar, dark glyphs, red-at-rest close — the
	// out-of-box 8.1 default, VM-verified); FALSE = accent-coloured caption (8.1 with "show color on title bar"). Only
	// affects the flat 8.1 owned-frame style (not the Win7-Aero glossy caption).
	public bool Win81LightCaption { get; set; } = true;

	// The launcher-owned Windows 8.1 Explorer keeps its two user-facing layout choices durable without affecting
	// the native Explorer profile. Details uses a recycling GridView; Icons uses a larger recycling list row.
	// FALSE (default) = the 8.1 composition uses the REAL native File Explorer: full functionality (view modes,
	// copy/paste, drag-drop, multi-select, the complete Windows context menus) reskinned only with the 8.1 system
	// icons (+ border where the OS allows it). TRUE re-enables the launcher's own lightweight 8.1 browser window
	// (fewer features). The user chose native Explorer over the limited custom browser.
	// The launcher's own window for files opens for the folders that are opened from the launcher; off: Windows' File Explorer.
	public bool OwnFiles { get; set; } = false;

	// With OwnFiles: also a folder that is opened from the desktop or from another program (the registered command of FilesOnly).
	public bool FilesOnly { get; set; } = true;

	// "": as the shell looks; or mac, windows11, windows81, windows7.
	public string FilesStyle { get; set; } = "";

	public bool ReplaceDesktopMenu { get; set; } = true;

	public bool ReplaceSystemIcons { get; set; } = true;

	public bool Replace81AppIcons { get; set; } = true;

	// A set of the user's own in mods\icons (IconSets) that takes the place of both; "" = none.
	public string IconSet { get; set; } = "";

	// The set's folder icon also on desktop folders that would show a preview (DesktopFolders).
	public bool IconDesktopFolders { get; set; }

	// Programs the icon set has no picture of, on a tile of the same shape. Null: with a set of Mac icons.
	public bool? IconSetShape { get; set; }

	// Declarative profile-owned state. Older builds inferred these from the presence of a registry snapshot,
	// which made the effective experience impossible to reproduce or switch transactionally.
	public bool UseWin81Sounds { get; set; }

	// The name of a folder in mods\sounds (SoundSets), or "" for the switch above.
	public string SoundSet { get; set; } = "";

	public bool UseWin81Cursors { get; set; }

	// Alchemy pointers: "" (off), "dark", "light" or "auto" (follows light/dark mode). Profile-owned. When set it takes
	// the place of UseWin81Cursors: one pointer scheme at a time.
	public string AlchemyCursors { get; set; } = "";

	// While Dark rest is on, the Alchemy pointers take its colours. Not profile-owned.
	public bool AlchemyCursorsSeasonal { get; set; } = true;

	public bool AutoRecoverShell { get; set; } = true;

	public bool RescueWatch { get; set; } = true;   // look for a black screen after the start, sleep and changes of screens

	public bool RescueVoice { get; set; } = true;

	public bool RescueKey { get; set; } = true;     // the shortcut whose key works without the launcher

	public bool ForceRebootOnShellFailure { get; set; } = false;

	public bool Win81Wallpaper { get; set; }

	public double TileScale { get; set; } = 1.0;

	public string WeatherCity { get; set; } = "";   // (empty: the city the time zone is named after)

	public string WeatherUnits { get; set; } = "C";

	public string NewsFeedUrl { get; set; } = NewsFeedService.WorldUrl;

	public bool PublicAddress { get; set; }   // the network panel asks api.ipify.org itself; off: only when "Show" is clicked

	public string PlaceSearchEngine { get; set; } = "Bing";

	public bool SuspendNativeStart { get; set; }

	public bool TaskbarEnabled { get; set; }

	public bool DominantMode { get; set; }

	public bool RunFirstTask { get; set; }

	// "Shut down" ends Windows completely: its Fast Startup is kept off.
	public bool FullShutDown { get; set; } = true;

	// From the first moment of a sign-in a picture of the desktop and taskbar covers the monitors until the shell is up
	// (Win81Boot.exe, BootCover). Takes effect at the next sign-in.
	public bool BootCover { get; set; } = true;

	public int AutoLockMinutes { get; set; }

	public string ScreenshotApp { get; set; } = "";

	public string StartBgMode { get; set; } = "default";

	public string StartBgCustomPath { get; set; } = "";

	public string StartBgColor { get; set; } = "#FF3C1E70";

	public string StartAccentColor { get; set; } = "";

	// Window frames and 8.1 captions keep a colour of their own (FrameAccentColor, one of the Windows 8.1 window-border
	// colours) instead of following StartAccentColor. Off by default.
	public bool FrameAccentSeparate { get; set; }

	public string FrameAccentColor { get; set; } = "";

	// PC settings: the window's bounds per monitor ("device|x,y,w,h,max;..." in physical pixels) and the immersive
	// full-screen mode instead of the compact window.
	public string PcSettingsBounds { get; set; } = "";

	public bool PcSettingsFullScreen { get; set; }

	// PC settings: the rows starred as Favourites (row ids, ";"-separated, shown live on Home) and the user's Setups
	// (one "name|row=value,row=value" per line; at most 6, applied by hand as one undoable group).
	public string PcFavorites { get; set; } = "";

	public string PcSetups { get; set; } = "";

	// The Action Center's "All settings" opens PC settings (Shift+click opens Windows Settings); false: Windows Settings.
	public bool AllSettingsOpensHub { get; set; } = true;

	// Lighter rendering: the launcher renders in software, so no Direct3D device exists unless Metro Start is showing (see
	// RenderDevice). Less memory; read once at start, so a change needs a restart.
	public bool ProcessSoftwareRender { get; set; }

	// The one-time move to Lighter rendering for Windows 7 Start users (SettingsStore.MigrateSoftwareRenderDefault): the old
	// default false is written in every existing settings file, so it cannot tell a choice from the default.
	public bool ProcessSoftwareRenderDefaultV1 { get; set; }

	// The design of the whole shell (Look): "Premium" is rounded panels, a floating taskbar and one warm accent; "Classic" is the
	// flat, square Windows 8.1 look. Read once at start, so a change needs a restart.
	public string ShellLook { get; set; } = "Premium";

	// The tone of the launcher's dark colours (ColorThemes): "" or "warm", "graphite", "midnight" ..., "picture" or "own". The last
	// two keep theirs in ColorOwn ("hue,tint,accent hue,accent"). Read once at start.
	public string ColorTheme { get; set; } = "";

	public string ColorOwn { get; set; } = "";

	// What a ready look (LookPresets) replaced, until "Put mine back".
	public string LookBefore { get; set; } = "";

	public string StartPattern { get; set; } = "waves";

	// The marker of a look that is on ("" = none, "rest" = Dark rest). Written in the same save as the Start values it
	// describes; the user's own values live in seasonal-state.json until the look is left. Not profile-owned.
	public string SeasonalActive { get; set; } = "";

	// Seasonal preferences (kept across Normal): also set a matching desktop wallpaper, and show the Start effect. The
	// wallpaper is the user's: no look, preset or profile touches it unless the user turns this (or RestWallpaper) on.
	public bool SeasonalWallpaper { get; set; }

	// The two were turned off once for everybody (SettingsStore.MigrateWallpaperStays).
	public bool WallpaperStaysV1 { get; set; }

	// Dark rest options (SeasonalActive = "rest"): a calm drawn desktop wallpaper, calmer animations (Motion plays as
	// Reduced, the Motion setting itself is not changed) and slightly dimmed Start tiles. Not profile-owned; kept
	// across Normal.
	public bool RestWallpaper { get; set; }

	public bool RestCalmMotion { get; set; } = true;

	public bool RestDimTiles { get; set; } = true;

	// The Metro Tab browser extension's folder, where the launcher writes shell-look.json (ShellLookLink). Empty = find
	// it next to the launcher (<parent of the launcher folder>\ChromeExtension). Not profile-owned.
	public string ShellLookExtensionDir { get; set; } = "";

	public bool StartGridFilledV1 { get; set; }

	public string MotionMode { get; set; } = "Authentic";

	public bool PackedGrid { get; set; } = false;

	public bool FreeGridDefaultV1 { get; set; }

	public bool PackedGridMigratedV1 { get; set; }

	public bool PackedGridAlignedV2 { get; set; }

	public bool PerfMonEnabled { get; set; }

	// Phase-3 DWM frame-timing telemetry master switch (default OFF). The on-demand capture burst is additionally
	// manual (a tray / PC-Settings action) — this flag just gates whether that action does anything.
	public bool EnableDwmTimingTelemetry { get; set; }

	// Master consent for build-gated, allowlisted experiments. Unknown feature IDs are never writable even when
	// this is enabled; ExperimentRegistry additionally requires a capture/apply/verify/undo implementation.
	public bool EnableExperimentalFeatures { get; set; }

	public string DesktopCompositionMode { get; set; } = "native";   // guaranteed clean fallback — no Alchemy composition effects by default

	// Reversibility state (the accent-registry snapshot itself lives in deskcomp-accent.json, not here).
	public string DeskCompPreviousMode { get; set; } = "";          // target for "Restore Previous"

	public string DeskCompPreviewMode { get; set; } = "";           // non-empty while a Preview is live (for crash/reboot reconciliation)

	public long DeskCompPreviewUntilUtcTicks { get; set; }          // wall-clock deadline of the live preview

	// Desktop-composition option toggles + sliders (shown on the Desktop Composition settings page).
	public bool DeskCompTransparency { get; set; } = true;

	public bool DeskCompShadows { get; set; } = true;

	public bool DeskCompAnimations { get; set; } = true;

	public bool DeskCompOptimizePerf { get; set; }

	// Legacy compatibility field. The external hook is permanently disabled; authentic presets use
	// launcher-owned frames and never mutate foreign windows or inject into DWM.
	public bool UseDwmBlurGlassForWin7 { get; set; }

	public int DeskCompBlur { get; set; } = 60;                     // 0..100 shell tint opacity / blur intensity

	public int DeskCompAnimSpeed { get; set; } = 50;                // 0..100 (50 = Normal) → Motion scale

	public bool TaskbarLocked { get; set; }

	public bool SearchEntityCards { get; set; } = true;

	public bool TaskbarAutoHide { get; set; }

	public string TaskbarSize { get; set; } = "Medium";

	public string TaskbarPosition { get; set; } = "Bottom";

	public string TaskbarAlignment { get; set; } = "Left";

	public string TaskbarCombine { get; set; } = "Always";

	public string TaskbarColorMode { get; set; } = "Wallpaper";

	public bool TaskbarTransparent { get; set; }

	public bool ShowSearch { get; set; }

	// Where the search button stands when it is shown and there are two bars: "Menu" (the bar at the top) or "Dock"; and
	// whether it is a small field there with the word in it ("Field") or only a sign. Profile-owned.
	public string SearchPlace { get; set; } = "Menu";

	public string SearchShape { get; set; } = "Sign";

	// The three lights of our own windows in the macOS style: "Right" or "Left". The user's own choice, not a profile's.
	public string MacButtons { get; set; } = "Right";

	// How large the three lights are, and the room around each where a click still counts: Small (as on a Mac), Medium, Large.
	public string MacButtonSize { get; set; } = "Medium";

	// The design of the macOS style: "New", or "Before", as it was until the end of 2026 (MacTokens). The user's own choice, not a profile's.
	public string MacDesign { get; set; } = "New";

	// What stands before a place at the side of the files in the macOS style: "Signs", as in the Finder, or "Pictures", the icons themselves.
	public string FilesSideSigns { get; set; } = "Signs";

	// What it opens: "" goes with the look (Quick Search in the Premium look, the pane at the side in Classic), "Window", "Pane".
	public string SearchStyle { get; set; } = "";

	// Quick Search finds files too: a list of their names is kept on the disk (FileNames).
	public bool SearchFileNames { get; set; } = true;

	public bool ShowTaskView { get; set; }

	public bool ShowActionCenter { get; set; } = true;

	// Where the Action center button sits in the tray. "Right" = far right after the date (Win10 style, default);
	// "Left" = to the left of the clock (Win8.1 style). Applied identically on every monitor so the position is
	// consistent across displays.
	public string ActionCenterPosition { get; set; } = "Right";

	// What the bar is drawn on in the Premium look: "Glass" (the wallpaper under it, frosted; the default), "Clear" (the
	// wallpaper shows through), "Solid", or "None" (only the icons, on the wallpaper).
	public string TaskbarBody { get; set; } = "";

	// Start, the menus and the panels: "Glass" (what is behind them, frosted; the default), "Clear" (lighter glass) or "Solid".
	public string PanelGlass { get; set; } = "";

	// What Windows' memory savers were like before the user switched them on here (see MemorySavers); empty: never touched.
	public string MemorySaversBefore { get; set; } = "";

	// When our own windows show their glass: always (empty, the default), "Front" (only the window in use, as Windows does by
	// itself) or "Off" (a plain colour).
	public string WindowGlassWhen { get; set; } = "";

	// The apps' icons beside the clock: "All" on the bar, "Hidden" behind an arrow (an icon dragged out of it stays on the
	// bar), or empty for the look's own habit (hidden in Premium, all in Classic).
	public string TrayAppIcons { get; set; } = "";

	// The network, sound and notification symbols: "Line" (thin lines), "Windows81" (the 8.1 pictures), or empty for the
	// look's own.
	public string TraySymbols { get; set; } = "";

	// Learning from use (Habits): "On", "Off", or empty to follow Windows' own "track app launches" setting.
	public string LearnHabits { get; set; } = "";

	// What it may do with the pins: "Ask" (or empty) proposes changes on the settings page, "Auto" makes them, "Never".
	public string HabitPins { get; set; } = "";

	// Where windows go: the bar of arrangements at the top edge and the choice of the next window beside a snapped one.
	public bool SnapLayouts { get; set; } = true;

	// The sign on the Start button (StartLogo): "" the launcher's own, a built-in shape, or a file of mods\logos.
	public string StartLogo { get; set; } = "";

	// Two bars instead of one: Start, the app in front, the tray and the clock in a slim line at the top, the apps in a
	// dock below (TaskbarWindow.Mac.cs). And whether the bar's icons grow under the mouse.
	public bool MenuBar { get; set; }

	// These two as one: everything on a single island in the middle of the edge that TaskbarPosition names.
	public bool BarsJoined { get; set; }

	// Space on a chosen file shows what is in it (QuickLook). Null: with the menu bar, not without it.
	public bool? QuickLook { get; set; }

	// The dock's icon hops while its program starts.
	public bool DockHop { get; set; } = true;

	// What a minimized window does (Genie): "genie" is poured into its icon, "scale" shrinks into it, "windows" is left to
	// Windows. Null: poured with the menu bar, else shrunk.
	public string? MinimizeEffect { get; set; }

	// Alt+Tab shows the open apps as a row of icons (SwitchPanel). Null: with the menu bar, else Windows' own.
	public bool? AppCards { get; set; }

	public bool TaskbarMagnify { get; set; }

	// The menu bar and the dock step aside for a maximized window, until the mouse rests on their edge of the screen.
	public bool BarsMakeRoom { get; set; } = true;

	// The dock (or the taskbar drawn as islands) keeps no strip of the screen for itself: windows reach down to the edge, and
	// around it one sees them or the wallpaper.
	public bool DockFloats { get; set; }

	// The menu bar stays then all the same: such a window begins below it. (Under a fullscreen one it always goes.)
	public bool MenuBarStays { get; set; }

	// The two profiles of the speakers in the volume flyout (SpeakerProfiles): whether they are there, what is written under
	// them about the knobs on the speakers, which output it is, and how everything was before the first one.
	public bool SpeakerButtons { get; set; }

	public string SoundIcons { get; set; } = "";   // the icon chosen for a sound device: "device=kind|device=kind"

	public string? SpeakerMusicNote { get; set; }

	public string? SpeakerMoviesNote { get; set; }

	public string SpeakerLanguage { get; set; } = "";   // "" English, "el" Greek

	public string SpeakerDevice { get; set; } = "";

	public string SpeakerBefore { get; set; } = "";

	// How large the launcher's pointers are (PointerSize): "" by the screen. And the base size it has set in Windows for
	// that, 0 when Windows' own is in use.
	public string PointerSize { get; set; } = "";

	public int PointerBase { get; set; }

	// The cards on the desktop (Widgets); which ones and where is kept in widgets.json.
	public bool DesktopWidgets { get; set; } = true;

	// "Task Manager" in the menus and Ctrl+Shift+Esc open the launcher's own Activity window.
	public bool OwnTaskManager { get; set; } = true;

	// The title bars and edges of other programs' windows: "" as Windows has them, "Style" in the manner of the chosen style; and the
	// programs that are left alone (file names, with ;).
	public string OtherFrames { get; set; } = "";

	public string OtherFramesNot { get; set; } = "";

	// Another program asks for a file, a folder or a name to save under: the launcher's own window for choosing stands in the place of
	// Windows' dialog (Picker); and the programs that keep Windows' own (file names, with ;).
	public bool OwnPicker { get; set; }

	public string OwnPickerNot { get; set; } = "";

	// The frame pulled open over the desktop: "" in Windows' own colour, "Style" in that of the chosen style.
	public string DesktopFrame { get; set; } = "";

	// The launcher's own Run window for Win+R, the menus and search.
	public bool OwnRun { get; set; } = true;

	// ... and its own "About Windows" (the command winver).
	public bool OwnAbout { get; set; } = true;

	// The launcher's small programs (OwnApps): in place of the ones of Windows, never, or for every file they can show.
	public OwnUse OwnNotes { get; set; } = OwnUse.Instead;

	public OwnUse OwnPhotos { get; set; } = OwnUse.Instead;

	public OwnUse OwnPlayer { get; set; } = OwnUse.Instead;

	public bool OwnCalc { get; set; } = true;

	// (the registry and the policies in place of regedit and gpedit.msc; they open from their page either way)
	public bool OwnAdvanced { get; set; }

	// (which of them, one by one: reg;pol;svc;tsk. Null: all, as OwnAdvanced says)
	public string? OwnTools { get; set; }

	// (Find files also when the launcher is asked for the program Everything; off until somebody wants that)
	public bool OwnSeek { get; set; }

	// Ours also for "Edit" in the menus of Windows and for the calculator key (OwnOutside).
	public bool OwnOutside { get; set; }

	// Notes for a program that starts notepad.exe itself (OwnNotepad; one entry for the whole PC).
	public bool OwnNotepad { get; set; }

	// With OwnOutside: in Windows' page of default programs too. Only after the user has asked for that page.
	public bool OwnKinds { get; set; }

	// "Ask ..." on the right click of files and picked words: which assistant ("" = no such row), and in the assistant's own program
	// where it has one and it is installed.
	public string AskWho { get; set; } = "";

	public bool AskInApp { get; set; } = true;

	// "Control Panel" opens the page of it in PC settings, at once; Windows' own is one click away there.
	public bool OwnControlPanel { get; set; } = true;

	// What the Activity window keeps: its columns, the open page, its size. One "name=value" per line.
	public string ActivityKept { get; set; } = "";

	// "Auto" (on battery, and on a small PC), "On" or "Off": see Lite.
	public string LiteMode { get; set; } = "Auto";

	// Slipstream: the launcher rests while a game is in front, and other programs step back for it.
	public bool Slipstream { get; set; } = true;

	public bool SlipEase { get; set; } = true;

	// A program whose windows are all minimized takes less until one of them comes back (MinimizedRest).
	public bool RestMinimized { get; set; } = true;

	// The Windows key does nothing while a game is in front.
	public bool SlipNoWinKey { get; set; }

	// Programs (full paths, "|" between them): games the user added, programs that are not games, programs to close for a game.
	public string SlipGames { get; set; } = "";

	public string SlipNotGames { get; set; } = "";

	public string SlipClose { get; set; } = "";

	// Closed programs come back when the game ends.
	public bool SlipReopen { get; set; } = true;

	// Focus, study, winding down and recording (WorkModes): what the user changed in them, one "name=value" per line.
	public string ModesKept { get; set; } = "";

	// The notifications of the whole PC are shown by us (Notices), and Windows' own banners are off. While this is false nothing of ours writes
	// to Windows' switches, except to give back. What was before is kept in the registry (NoticesSwitch), not here.
	public bool OwnNotices { get; set; }

	// What the user has chosen for single programs, one "id=banner|stay|list|off;windows|ours|;sound|;hide|" per line (an empty part: as the
	// rules say, no sound, not hidden), and what was learned about them, "id=rings|live|answer" per line: these are left to Windows.
	public string NoticesPrograms { get; set; } = "";

	public string NoticesTraits { get; set; } = "";

	// Programs that come through when it is quiet (ids, "|" between them).
	public string NoticesThrough { get; set; } = "";

	// Do not disturb: "" off, "on" until it is switched off, or the time it ends (round-trip form, "o"). And every day by the hours, "23:00-08:00" or "".
	public string NoticesQuietUntil { get; set; } = "";

	public string NoticesHours { get; set; } = "";

	// Our focus modes also set Windows' own do not disturb, for the programs that are left to Windows.
	public bool NoticesQuietWindows { get; set; }

	public bool NoticesSound { get; set; } = true;

	// Cards and list can be seen in recordings, shared screens and screenshots.
	public bool NoticesInRecordings { get; set; }

	// Muted chats, never by name: the salt of this PC, then "SHA-256 of salt and chat=time it ends, or on" ("|" between them).
	public string NoticesMuted { get; set; } = "";

	// Quiet in games, full screen, presentations and recordings; one card for one chat; a button for a one-time code; "While you were away";
	// the count at the clock.
	public bool NoticesAutoQuiet { get; set; } = true;

	public bool NoticesTogether { get; set; } = true;

	public bool NoticesCodes { get; set; } = true;

	public bool NoticesMissed { get; set; } = true;

	public bool NoticesCount { get; set; } = true;

	// The words are hidden until the pointer is on them: "Shared" (the screen is duplicated or presented), "Always" or "Never".
	public string NoticesHide { get; set; } = "Shared";

	// The screens get warmer in the evening (EveningLight): "Sun", "Hours" or "Always", how warm (kelvin) and how much darker
	// (percent), and the programs (full paths, "|" between them) that keep the true colours.
	public bool EveningLight { get; set; }

	public string EveningWhen { get; set; } = "Sun";

	public string EveningFrom { get; set; } = "21:00";

	public string EveningTo { get; set; } = "07:00";

	public int EveningKelvin { get; set; } = 3400;

	public int EveningDim { get; set; }

	public bool EveningNotGames { get; set; } = true;

	public string EveningNot { get; set; } = "";

	// Screens that take no orders about their brightness and are darker by their picture: "screen=percent|screen=percent".
	public string ScreenDims { get; set; } = "";

	public bool ClockShowDate { get; set; } = true;

	public bool TaskbarSameOnAllDisplays { get; set; } = true;

	// Taskbar surfaces (bar, preview, tooltips, menus) on non-primary monitors render in software, so the shell never
	// creates a second Direct3D device (~48 MB private, ~20 MB pinned RAM, ~24 MB VRAM). False = hardware everywhere.
	public bool SecondaryMonitorSoftwareRender { get; set; } = true;

	// Files, settings and the task manager are drawn on the graphics card while they are open, whatever ProcessSoftwareRender says
	// of the rest (RenderDevice).
	public bool WindowsOnCard { get; set; } = true;

	public List<string> TrayOrder { get; set; } = new List<string>();

	public List<string> TrayForceShown { get; set; } = new List<string>();

	public List<string> TrayForceHidden { get; set; } = new List<string>();

	public List<string> CharmQuickOrder { get; set; } = new List<string>();

	public List<string> CharmQuickHidden { get; set; } = new List<string>();

	// Classic taskbar "Toolbars": folder paths shown as a shortcuts toolbar next to the tray (Desktop/Links/custom).
	public List<string> TaskbarToolbars { get; set; } = new List<string>();

	public List<string> Win7StartMenuPins { get; set; } = new List<string>();

	public List<string> Win7StartMenuMruHidden { get; set; } = new List<string>();

	// The "Address" taskbar toolbar (a path/command box next to the tray).
	public bool TaskbarAddressBar { get; set; }

	public bool CharmQuickCustomised { get; set; }

	public bool CharmCompact { get; set; }

	public bool CharmTransparent { get; set; }

	public bool CharmBlur { get; set; }

	public AppSettings Clone()
	{
		AppSettings c = (AppSettings)MemberwiseClone();
		c.TrayOrder = new List<string>(TrayOrder);
		c.TrayForceShown = new List<string>(TrayForceShown);
		c.TrayForceHidden = new List<string>(TrayForceHidden);
		c.CharmQuickOrder = new List<string>(CharmQuickOrder);
		c.CharmQuickHidden = new List<string>(CharmQuickHidden);
		c.TaskbarToolbars = new List<string>(TaskbarToolbars);
		c.Win7StartMenuPins = new List<string>(Win7StartMenuPins ?? new List<string>());
		c.Win7StartMenuMruHidden = new List<string>(Win7StartMenuMruHidden ?? new List<string>());
		return c;
	}
}
