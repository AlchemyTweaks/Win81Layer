using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Win81Layer;

internal static class ShellProfileIds
{
	public const string Custom = "custom";
	public const string Windows11 = "windows11";
	public const string Windows81 = "windows81";
	public const string Windows7 = "windows7";
	public const string MacOS = "macos";
	public const string Native = "native";
}

internal sealed class ShellProfileDescriptor
{
	public string Id { get; init; } = ShellProfileIds.Native;

	public string Name { get; init; } = "Windows Native / Recovery";

	public string Summary { get; init; } = string.Empty;

	public int Glyph { get; init; }
}

// Only experience-owned settings live in a profile slot. Everything else remains common across profiles, so
// switching the shell never rolls back weather, app data, consent flags, autostart, pins, or the Start layout.
internal sealed class ShellProfileOwnedSettings
{
	public bool HotCornersEnabled { get; set; }
	public bool BootToStart { get; set; }
	public bool ReplaceStartMenu { get; set; }
	public bool Win7StartMenuEnabled { get; set; }
	public bool Win81LightCaption { get; set; }
	public bool ReplaceDesktopMenu { get; set; }
	public bool ReplaceSystemIcons { get; set; }
	public bool Replace81AppIcons { get; set; }
	public bool UseWin81Sounds { get; set; }
	public string SoundSet { get; set; } = "";
	public bool UseWin81Cursors { get; set; }
	public string AlchemyCursors { get; set; } = "";
	public string IconSet { get; set; } = "";
	public bool SuspendNativeStart { get; set; }
	public bool TaskbarEnabled { get; set; }
	public bool DominantMode { get; set; }
	// NOTE: TileScale + StartBg*/StartAccent/StartPattern are DELIBERATELY NOT profile-owned. They are personal
	// content (the user's Start background, accent, tile size) that must persist across every profile / desktop-
	// composition switch — same principle as pins and the Start layout (see the class comment). Switching the shell
	// ADAPTS the chrome around them; it never rewrites them. They live only in common AppSettings.
	public string MotionMode { get; set; } = "Authentic";
	public string DesktopCompositionMode { get; set; } = "native";
	public bool DeskCompTransparency { get; set; }
	public bool DeskCompShadows { get; set; }
	public bool DeskCompAnimations { get; set; }
	public int DeskCompBlur { get; set; }
	public int DeskCompAnimSpeed { get; set; }
	public bool TaskbarLocked { get; set; }
	public bool TaskbarAutoHide { get; set; }
	public string TaskbarSize { get; set; } = "Medium";
	public string TaskbarPosition { get; set; } = "Bottom";
	public string TaskbarAlignment { get; set; } = "Left";
	public string TaskbarCombine { get; set; } = "Always";
	public string TaskbarColorMode { get; set; } = "Wallpaper";
	public bool TaskbarTransparent { get; set; }
	public bool ShowSearch { get; set; }
	public string SearchPlace { get; set; } = "Menu";
	public string SearchShape { get; set; } = "Sign";
	public bool ShowTaskView { get; set; }
	public bool ShowActionCenter { get; set; }
	public bool TaskbarSameOnAllDisplays { get; set; }
	public bool CharmCompact { get; set; }
	public bool CharmTransparent { get; set; }
	public bool CharmBlur { get; set; }
	public string StartLogo { get; set; } = "";
	public bool MenuBar { get; set; }
	public bool BarsJoined { get; set; }
	public bool TaskbarMagnify { get; set; }
	public bool DesktopWidgets { get; set; } = true;
	public string? ShellLook { get; set; }   // null: kept before looks belonged to the styles, the look stays as it is

	public static ShellProfileOwnedSettings Capture(AppSettings source)
	{
		return new ShellProfileOwnedSettings
		{
			HotCornersEnabled = source.HotCornersEnabled,
			BootToStart = source.BootToStart,
			ReplaceStartMenu = source.ReplaceStartMenu,
			Win7StartMenuEnabled = source.Win7StartMenuEnabled,
			Win81LightCaption = source.Win81LightCaption,
			ReplaceDesktopMenu = source.ReplaceDesktopMenu,
			ReplaceSystemIcons = source.ReplaceSystemIcons,
			Replace81AppIcons = source.Replace81AppIcons,
			UseWin81Sounds = source.UseWin81Sounds,
			SoundSet = source.SoundSet ?? "",
			UseWin81Cursors = source.UseWin81Cursors,
			AlchemyCursors = source.AlchemyCursors ?? "",
			IconSet = source.IconSet ?? "",
			SuspendNativeStart = source.SuspendNativeStart,
			TaskbarEnabled = source.TaskbarEnabled,
			DominantMode = source.DominantMode,
			MotionMode = source.MotionMode ?? "Authentic",
			DesktopCompositionMode = source.DesktopCompositionMode ?? "native",
			DeskCompTransparency = source.DeskCompTransparency,
			DeskCompShadows = source.DeskCompShadows,
			DeskCompAnimations = source.DeskCompAnimations,
			DeskCompBlur = source.DeskCompBlur,
			DeskCompAnimSpeed = source.DeskCompAnimSpeed,
			TaskbarLocked = source.TaskbarLocked,
			TaskbarAutoHide = source.TaskbarAutoHide,
			TaskbarSize = source.TaskbarSize ?? "Medium",
			TaskbarPosition = source.TaskbarPosition ?? "Bottom",
			TaskbarAlignment = source.TaskbarAlignment ?? "Left",
			TaskbarCombine = source.TaskbarCombine ?? "Always",
			TaskbarColorMode = source.TaskbarColorMode ?? "Wallpaper",
			TaskbarTransparent = source.TaskbarTransparent,
			ShowSearch = source.ShowSearch,
			SearchPlace = source.SearchPlace ?? "Menu",
			SearchShape = source.SearchShape ?? "Sign",
			ShowTaskView = source.ShowTaskView,
			ShowActionCenter = source.ShowActionCenter,
			TaskbarSameOnAllDisplays = source.TaskbarSameOnAllDisplays,
			CharmCompact = source.CharmCompact,
			CharmTransparent = source.CharmTransparent,
			CharmBlur = source.CharmBlur,
			StartLogo = source.StartLogo ?? "",
			MenuBar = source.MenuBar,
			BarsJoined = source.BarsJoined,
			TaskbarMagnify = source.TaskbarMagnify,
			DesktopWidgets = source.DesktopWidgets,
			ShellLook = source.ShellLook
		};
	}

	public AppSettings ApplyTo(AppSettings common)
	{
		AppSettings target = common.Clone();
		target.HotCornersEnabled = HotCornersEnabled;
		target.BootToStart = BootToStart;
		target.ReplaceStartMenu = ReplaceStartMenu;
		target.Win7StartMenuEnabled = Win7StartMenuEnabled;
		target.Win81LightCaption = Win81LightCaption;
		target.ReplaceDesktopMenu = ReplaceDesktopMenu;
		target.ReplaceSystemIcons = ReplaceSystemIcons;
		target.Replace81AppIcons = Replace81AppIcons;
		target.UseWin81Sounds = UseWin81Sounds;
		target.SoundSet = SoundSet ?? "";
		target.UseWin81Cursors = UseWin81Cursors;
		target.AlchemyCursors = AlchemyCursors ?? "";
		target.IconSet = IconSet ?? "";
		target.SuspendNativeStart = SuspendNativeStart;
		target.TaskbarEnabled = TaskbarEnabled;
		target.DominantMode = DominantMode;
		// TileScale + StartBg*/StartAccent/StartPattern intentionally NOT copied here — they stay whatever the
		// common settings already hold, so a profile switch preserves the user's Start background / accent / tile size.
		target.MotionMode = MotionMode;
		target.DesktopCompositionMode = DesktopCompositionMode;
		target.DeskCompTransparency = DeskCompTransparency;
		target.DeskCompShadows = DeskCompShadows;
		target.DeskCompAnimations = DeskCompAnimations;
		target.DeskCompBlur = DeskCompBlur;
		target.DeskCompAnimSpeed = DeskCompAnimSpeed;
		target.TaskbarLocked = TaskbarLocked;
		target.TaskbarAutoHide = TaskbarAutoHide;
		target.TaskbarSize = TaskbarSize;
		target.TaskbarPosition = TaskbarPosition;
		target.TaskbarAlignment = TaskbarAlignment;
		target.TaskbarCombine = TaskbarCombine;
		target.TaskbarColorMode = TaskbarColorMode;
		target.TaskbarTransparent = TaskbarTransparent;
		target.ShowSearch = ShowSearch;
		target.SearchPlace = SearchPlace;
		target.SearchShape = SearchShape;
		target.ShowTaskView = ShowTaskView;
		target.ShowActionCenter = ShowActionCenter;
		target.TaskbarSameOnAllDisplays = TaskbarSameOnAllDisplays;
		target.CharmCompact = CharmCompact;
		target.CharmTransparent = CharmTransparent;
		target.CharmBlur = CharmBlur;
		target.StartLogo = StartLogo ?? "";
		target.MenuBar = MenuBar;
		target.BarsJoined = BarsJoined;
		target.TaskbarMagnify = TaskbarMagnify;
		target.DesktopWidgets = DesktopWidgets;
		target.ShellLook = ShellLook ?? target.ShellLook;
		return target;
	}
}

internal sealed class ShellProfileSlot
{
	public string ProfileId { get; set; } = ShellProfileIds.Custom;
	public int DefinitionVersion { get; set; } = 1;
	public DateTime CapturedUtc { get; set; }
	public ShellProfileOwnedSettings Settings { get; set; } = new ShellProfileOwnedSettings();
}

internal sealed class ShellProfileTransaction
{
	public string TransactionId { get; set; } = string.Empty;
	public string SourceProfileId { get; set; } = ShellProfileIds.Custom;
	public string TargetProfileId { get; set; } = ShellProfileIds.Native;
	public DateTime PreparedUtc { get; set; }
	public string BeforeCompositionPreviousMode { get; set; } = string.Empty;
	public ShellProfileOwnedSettings Before { get; set; } = new ShellProfileOwnedSettings();
	public ShellProfileOwnedSettings After { get; set; } = new ShellProfileOwnedSettings();
}

internal sealed class ShellProfileState
{
	public int SchemaVersion { get; set; } = 1;
	public string ActiveProfileId { get; set; } = ShellProfileIds.Custom;
	public string PreviousProfileId { get; set; } = string.Empty;
	public Dictionary<string, ShellProfileSlot> Slots { get; set; } = new Dictionary<string, ShellProfileSlot>(StringComparer.OrdinalIgnoreCase);
	public ShellProfileTransaction? Pending { get; set; }
	public string LastTransactionId { get; set; } = string.Empty;
	public string LastResult { get; set; } = "not-applied";
	public string LastError { get; set; } = string.Empty;
	public DateTime UpdatedUtc { get; set; }
	// One-shot: once-true, every stored slot (and any pending transaction) has had BootToStart neutralized to false so a
	// profile Apply / interrupted-transaction recovery can never resurrect the old "auto-open Start at login" behaviour.
	public bool BootToStartSlotsMigrated { get; set; }
	// One-shot: ShellProfileManager.SortOut has been through the slots of older builds.
	public bool SlotsSorted { get; set; }
}

internal sealed class ShellProfileApplyResult
{
	public bool Success { get; init; }
	public string ProfileId { get; init; } = string.Empty;
	public string Message { get; init; } = string.Empty;
	public IReadOnlyList<string> Errors { get; init; } = Array.Empty<string>();
}

internal sealed class ShellProfileStatus
{
	public string ActiveProfileId { get; init; } = ShellProfileIds.Custom;
	public string ActiveProfileName { get; init; } = "Existing custom setup";
	public string PreviousProfileId { get; init; } = string.Empty;
	public bool RecoveryPending { get; init; }
	public bool IsCustomized { get; init; }
	public bool HasOwnSetup { get; init; }
	public int SavedSlots { get; init; }
	public string LastResult { get; init; } = string.Empty;
	public string LastError { get; init; } = string.Empty;
}

internal static class ShellProfileManager
{
	private const string StateName = "shell-profile";
	private const string TransactionMutexName = "Local\\Win81Layer.ShellProfileTransaction.v1";
	private const int DefinitionVersion = 2;
	private static readonly object Gate = new object();
	private static readonly JsonSerializerOptions Json = new JsonSerializerOptions
	{
		PropertyNameCaseInsensitive = true,
		WriteIndented = true
	};

	public static readonly string StatePath = Path.Combine(
		Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
		"Win81Layer",
		"shell-profile-state.json");

	public static readonly ShellProfileDescriptor[] Profiles = new[]
	{
		new ShellProfileDescriptor
		{
			Id = ShellProfileIds.Windows11,
			Name = "Windows 11 style",
			Summary = "One bar with its icons in the middle, a small Start menu and rounded panels, with Windows' own icons, sounds and pointers.",
			Glyph = 0xE977
		},
		new ShellProfileDescriptor
		{
			Id = ShellProfileIds.Windows81,
			Name = "Windows 8.1",
			Summary = "The Start screen, charms, flat square bars, and the icons, sounds and pointers of Windows 8.1.",
			Glyph = 0xE80A
		},
		new ShellProfileDescriptor
		{
			Id = ShellProfileIds.Windows7,
			Name = "Windows 7",
			Summary = "The Start menu, the glass bar and the window frames of Windows 7.",
			Glyph = 0xE737
		},
		new ShellProfileDescriptor
		{
			Id = ShellProfileIds.MacOS,
			Name = "macOS style",
			Summary = "A dock whose icons grow under the pointer, a slim menu bar at the top, widgets, and your Mac icons, sounds and pointers.",
			Glyph = 0xE7F8
		},
		new ShellProfileDescriptor
		{
			Id = ShellProfileIds.Native,
			Name = "Windows itself",
			Summary = "Windows' own Start, taskbar, icons, sounds and pointers. The launcher waits behind its icon beside the clock.",
			Glyph = 0xE7F4
		}
	};

	// The setup the user kept, offered beside the styles once there is one.
	internal static readonly ShellProfileDescriptor OwnSetup = new ShellProfileDescriptor
	{
		Id = ShellProfileIds.Custom,
		Name = "My own setup",
		Summary = "The setup you kept.",
		Glyph = 0xE77B
	};

	internal static ShellProfileDescriptor[] Offered(ShellProfileStatus status) => status.HasOwnSetup ? Profiles.Append(OwnSetup).ToArray() : Profiles;

	private static ShellProfileStatus? _known;

	// What Describe said last: for a menu, which must not wait for a change that is under way.
	internal static ShellProfileStatus Known => _known ?? Describe();

	public static void InitializeAndRecover()
	{
		Mutex? transactionMutex = AcquireTransactionMutex();
		if (transactionMutex == null)
		{
			Logger.Log("Shell profile startup recovery deferred: transaction manager is busy.");
			return;
		}
		try
		{
			lock (Gate)
			{
				ShellProfileState state = LoadOrInitializeLocked();
				if (state.Pending != null)
				{
					RecoverInterruptedLocked(state);
				}
			}
		}
		finally
		{
			ReleaseTransactionMutex(transactionMutex);
		}
	}

	// Never waits for a change under way in this process: that one asks the UI thread to do its part, and this is called there.
	public static ShellProfileStatus Describe()
	{
		ShellProfileStatus busy = new ShellProfileStatus
		{
			ActiveProfileId = _known?.ActiveProfileId ?? ShellProfileIds.Custom,
			ActiveProfileName = DisplayName(_known?.ActiveProfileId ?? ShellProfileIds.Custom),
			PreviousProfileId = _known?.PreviousProfileId ?? string.Empty,
			HasOwnSetup = _known?.HasOwnSetup ?? false,
			LastResult = "busy"
		};
		if (!Monitor.TryEnter(Gate))
		{
			return busy;
		}
		try
		{
			Mutex? transactionMutex = AcquireTransactionMutex(2);
			if (transactionMutex == null)
			{
				return busy;
			}
			try
			{
				return _known = StatusOf(LoadOrInitializeLocked());
			}
			finally
			{
				ReleaseTransactionMutex(transactionMutex);
			}
		}
		finally
		{
			Monitor.Exit(Gate);
		}
	}

	private static ShellProfileStatus StatusOf(ShellProfileState state)
	{
		return new ShellProfileStatus
		{
			ActiveProfileId = state.ActiveProfileId,
			ActiveProfileName = DisplayName(state.ActiveProfileId),
			PreviousProfileId = state.PreviousProfileId,
			RecoveryPending = state.Pending != null,
			IsCustomized = state.Slots.TryGetValue(state.ActiveProfileId, out ShellProfileSlot? activeSlot)
				&& !OwnedEqual(activeSlot.Settings, ShellProfileOwnedSettings.Capture(SettingsStore.Load())),
			HasOwnSetup = state.Slots.ContainsKey(ShellProfileIds.Custom),
			SavedSlots = state.Slots.Count,
			LastResult = state.LastResult,
			LastError = state.LastError
		};
	}

	// Windows' own shell is on and the launcher only waits behind its icon beside the clock.
	internal static bool StandsBack(AppSettings s) => !s.DominantMode && !s.TaskbarEnabled && !s.ReplaceStartMenu;

	private static int _changing;

	// From a menu or PC settings: off the UI thread, so nothing on the screen stops meanwhile.
	internal static async Task<ShellProfileApplyResult> ApplyAsync(string id, bool original = false)
	{
		if (Interlocked.Exchange(ref _changing, 1) != 0)
		{
			return Failure(id, "Another change is still under way.");
		}
		try
		{
			ShellProfileApplyResult result = await Task.Run(() => original ? ResetAndApply(id) : Apply(id));
			if (result.Success)
			{
				Shell?.RestartForLook();
			}
			return result;
		}
		finally
		{
			Volatile.Write(ref _changing, 0);
		}
	}

	// Keeps what is on now as the user's own setup. Not on the UI thread: see Describe.
	public static bool KeepAsOwn()
	{
		lock (Gate)
		{
			Mutex? transactionMutex = AcquireTransactionMutex();
			if (transactionMutex == null)
			{
				return false;
			}
			try
			{
				ShellProfileState state = LoadOrInitializeLocked();
				state.Slots[ShellProfileIds.Custom] = NewSlot(ShellProfileIds.Custom, ShellProfileOwnedSettings.Capture(SettingsStore.Load()));
				bool stored = SaveStateLocked(state);
				_known = StatusOf(state);
				return stored;
			}
			finally
			{
				ReleaseTransactionMutex(transactionMutex);
			}
		}
	}

	public static ShellProfileApplyResult Apply(string targetProfileId)
	{
		return ApplyCore(targetProfileId, resetTargetSlot: false);
	}

	public static ShellProfileApplyResult ResetAndApply(string targetProfileId)
	{
		return ApplyCore(targetProfileId, resetTargetSlot: true);
	}

	public static ShellProfileApplyResult RestorePrevious()
	{
		Mutex? transactionMutex = AcquireTransactionMutex();
		if (transactionMutex == null)
		{
			return Failure(string.Empty, "Another shell profile transaction is still running.");
		}
		try
		{
			lock (Gate)
			{
				string previous = LoadOrInitializeLocked().PreviousProfileId;
				if (string.IsNullOrWhiteSpace(previous))
				{
					return Failure(string.Empty, "No previous experience profile has been committed.");
				}
				return ApplyCoreLocked(NormalizeTarget(previous), resetTargetSlot: false);
			}
		}
		finally
		{
			ReleaseTransactionMutex(transactionMutex);
		}
	}

	internal static ShellProfileOwnedSettings BuildDefaultsForTest(string profileId, AppSettings current)
	{
		return BuildDefaults(profileId, current);
	}

	// What makes a style, with everything else as it is in these settings.
	internal static ShellProfileOwnedSettings Definition(string profileId, AppSettings current) => BuildDefaults(profileId, current);

	// The style these settings are, to the letter; or the user's own setup.
	internal static string NameOf(AppSettings s)
	{
		ShellProfileOwnedSettings now = ShellProfileOwnedSettings.Capture(s);
		return Profiles.FirstOrDefault(p => OwnedEqual(now, BuildDefaults(p.Id, s)))?.Id ?? ShellProfileIds.Custom;
	}

	internal static bool OwnedEqualForTest(ShellProfileOwnedSettings left, ShellProfileOwnedSettings right)
	{
		return OwnedEqual(left, right);
	}

	private static ShellProfileApplyResult ApplyCore(string targetProfileId, bool resetTargetSlot)
	{
		string targetId = NormalizeTarget(targetProfileId);
		if (!IsApplyTarget(targetId))
		{
			return Failure(targetId, "Unknown experience profile: " + targetProfileId);
		}

		Mutex? transactionMutex = AcquireTransactionMutex();
		if (transactionMutex == null)
		{
			return Failure(targetId, "Another shell profile transaction is still running.");
		}
		try
		{
			lock (Gate)
			{
				return ApplyCoreLocked(targetId, resetTargetSlot);
			}
		}
		finally
		{
			ReleaseTransactionMutex(transactionMutex);
		}
	}

	private static ShellProfileApplyResult ApplyCoreLocked(string targetId, bool resetTargetSlot)
	{
		ShellProfileState state = LoadOrInitializeLocked();
		if (state.Pending != null && !RecoverInterruptedLocked(state))
		{
			return Failure(targetId, "An interrupted profile transaction could not be recovered yet.");
		}

		AppSettings current = SettingsStore.Load();
		string sourceId = string.IsNullOrWhiteSpace(state.ActiveProfileId) ? ShellProfileIds.Custom : state.ActiveProfileId;
		ShellProfileOwnedSettings before = ShellProfileOwnedSettings.Capture(current);
		state.Slots[sourceId] = NewSlot(sourceId, before);
		if (resetTargetSlot)
		{
			state.Slots.Remove(targetId);
		}

		if (string.Equals(targetId, ShellProfileIds.Custom, StringComparison.OrdinalIgnoreCase)
			&& !state.Slots.ContainsKey(targetId))
		{
			return Failure(targetId, "The original custom baseline is no longer available.");
		}
		ShellProfileOwnedSettings after = state.Slots.TryGetValue(targetId, out ShellProfileSlot? saved)
			? AsThatStyle(targetId, saved.Settings, BuildDefaults(targetId, current))
			: BuildDefaults(targetId, current);
		after.ShellLook ??= current.ShellLook;
		AppSettings target = after.ApplyTo(current);
		if (!string.Equals(current.DesktopCompositionMode, target.DesktopCompositionMode, StringComparison.OrdinalIgnoreCase))
		{
			target.DeskCompPreviousMode = current.DesktopCompositionMode;
		}
		target.DeskCompPreviewMode = string.Empty;
		target.DeskCompPreviewUntilUtcTicks = 0L;
		string transactionId = Guid.NewGuid().ToString("N");
		state.Pending = new ShellProfileTransaction
		{
			TransactionId = transactionId,
			SourceProfileId = sourceId,
			TargetProfileId = targetId,
			PreparedUtc = DateTime.UtcNow,
			BeforeCompositionPreviousMode = current.DeskCompPreviousMode ?? string.Empty,
			Before = CloneOwned(before),
			After = CloneOwned(after)
		};
		state.LastTransactionId = transactionId;
		state.LastResult = "prepared";
		state.LastError = string.Empty;
		state.UpdatedUtc = DateTime.UtcNow;
		if (!SaveStateLocked(state))
		{
			return Failure(targetId, "The profile transaction journal could not be stored.");
		}

		if (!SettingsStore.TrySave(target))
		{
			return RollbackLocked(state, current, target, "Target settings were not durable.");
		}

		List<string> runtimeErrors = ApplyRuntime(current, target);
		ShellProfileOwnedSettings persisted = ShellProfileOwnedSettings.Capture(SettingsStore.Load());
		if (!OwnedEqual(after, persisted))
		{
			runtimeErrors.Add("The read-back settings do not match the selected profile.");
		}
		if (runtimeErrors.Count > 0)
		{
			return RollbackLocked(state, current, target, string.Join(" ", runtimeErrors));
		}

		ShellProfileTransaction transaction = state.Pending;
		string previousProfileBeforeCommit = state.PreviousProfileId;
		state.ActiveProfileId = targetId;
		if (!string.Equals(sourceId, targetId, StringComparison.OrdinalIgnoreCase))
		{
			state.PreviousProfileId = sourceId;
		}
		state.Slots[targetId] = NewSlot(targetId, after);
		state.Pending = null;
		state.LastResult = "committed";
		state.LastError = string.Empty;
		state.UpdatedUtc = DateTime.UtcNow;
		if (!SaveStateLocked(state))
		{
			state.ActiveProfileId = sourceId;
			state.PreviousProfileId = previousProfileBeforeCommit;
			state.Pending = transaction;
			return RollbackLocked(state, current, target, "The final profile commit could not be stored.");
		}

		_known = StatusOf(state);
		TellTheShell();
		Logger.Log($"Shell profile committed: {sourceId} -> {targetId}; transaction={transactionId}");
		return new ShellProfileApplyResult
		{
			Success = true,
			ProfileId = targetId,
			Message = DisplayName(targetId) + " applied."
		};
	}

	private static ShellProfileApplyResult RollbackLocked(ShellProfileState state, AppSettings beforeCommon, AppSettings failedTarget, string reason)
	{
		ShellProfileTransaction? transaction = state.Pending;
		if (transaction == null)
		{
			return Failure(state.ActiveProfileId, reason);
		}

		AppSettings rollbackBase = SettingsStore.Load();
		AppSettings rollback = transaction.Before.ApplyTo(rollbackBase);
		rollback.DeskCompPreviousMode = beforeCommon.DeskCompPreviousMode ?? string.Empty;
		rollback.DeskCompPreviewMode = string.Empty;
		rollback.DeskCompPreviewUntilUtcTicks = 0L;
		if (!SettingsStore.TrySave(rollback))
		{
			state.LastResult = "rollback-pending";
			state.LastError = reason + " Rollback settings could not be stored; startup recovery remains armed.";
			state.UpdatedUtc = DateTime.UtcNow;
			SaveStateLocked(state);
			Logger.Log("Shell profile rollback remains pending: " + state.LastError);
			return Failure(transaction.TargetProfileId, state.LastError);
		}

		List<string> rollbackErrors = ApplyRuntime(failedTarget, rollback);
		state.ActiveProfileId = transaction.SourceProfileId;
		state.Slots[transaction.SourceProfileId] = NewSlot(transaction.SourceProfileId, transaction.Before);
		state.Pending = rollbackErrors.Count == 0 ? null : transaction;
		state.LastResult = rollbackErrors.Count == 0 ? "rolled-back" : "rollback-runtime-pending";
		state.LastError = rollbackErrors.Count == 0 ? reason : reason + " Rollback: " + string.Join(" ", rollbackErrors);
		state.UpdatedUtc = DateTime.UtcNow;
		bool rollbackStateStored = SaveStateLocked(state);
		if (!rollbackStateStored)
		{
			state.Pending = transaction;
			state.LastResult = "rollback-journal-pending";
			state.LastError += " The rollback completed, but its journal cleanup is still pending.";
			SaveStateLocked(state);
		}
		_known = StatusOf(state);
		TellTheShell();
		Logger.Log($"Shell profile transaction rolled back to {state.ActiveProfileId}: {state.LastError}");
		return new ShellProfileApplyResult
		{
			Success = false,
			ProfileId = transaction.TargetProfileId,
			Message = state.Pending == null
				? "Profile apply failed and the previous setup was restored."
				: "Profile apply failed; the previous setup was restored and startup recovery remains armed.",
			Errors = new[] { state.LastError }
		};
	}

	private static bool RecoverInterruptedLocked(ShellProfileState state)
	{
		ShellProfileTransaction? transaction = state.Pending;
		if (transaction == null)
		{
			return true;
		}
		AppSettings current = SettingsStore.Load();
		AppSettings rollback = transaction.Before.ApplyTo(current);
		rollback.DeskCompPreviousMode = transaction.BeforeCompositionPreviousMode ?? string.Empty;
		rollback.DeskCompPreviewMode = string.Empty;
		rollback.DeskCompPreviewUntilUtcTicks = 0L;
		if (!SettingsStore.TrySave(rollback))
		{
			state.LastResult = "recovery-pending";
			state.LastError = "Interrupted profile transaction could not restore its source settings.";
			state.UpdatedUtc = DateTime.UtcNow;
			SaveStateLocked(state);
			Logger.Log("Shell profile startup recovery remains pending.");
			return false;
		}

		List<string> errors = ApplyRuntime(current, rollback);
		state.ActiveProfileId = transaction.SourceProfileId;
		state.Slots[transaction.SourceProfileId] = NewSlot(transaction.SourceProfileId, transaction.Before);
		state.Pending = errors.Count == 0 ? null : transaction;
		state.LastResult = errors.Count == 0 ? "recovered-interrupted-transaction" : "recovery-runtime-pending";
		state.LastError = errors.Count == 0 ? string.Empty : string.Join(" ", errors);
		state.UpdatedUtc = DateTime.UtcNow;
		bool stored = SaveStateLocked(state);
		if (!stored)
		{
			state.Pending = transaction;
			state.LastResult = "recovery-journal-pending";
			state.LastError = string.IsNullOrWhiteSpace(state.LastError)
				? "Recovered settings are active, but the transaction journal could not be cleared."
				: state.LastError + " The transaction journal could not be cleared.";
			SaveStateLocked(state);
		}
		ShellProfileChangeSignal.Set();
		Logger.Log($"Shell profile startup recovery -> {state.ActiveProfileId}; stored={stored}; errors={state.LastError}");
		return stored && state.Pending == null;
	}

	private static List<string> ApplyRuntime(AppSettings before, AppSettings after)
	{
		List<string> errors = new List<string>();
		void Part(string what, Action act)
		{
			try
			{
				act();
			}
			catch (Exception ex)
			{
				lock (errors)
				{
					errors.Add(what + " failed: " + ex.Message);
				}
			}
		}
		void Must(bool ok, string otherwise)
		{
			if (!ok)
			{
				throw new InvalidOperationException(otherwise);
			}
		}
		// What is seen at once comes first: the bars, Start and the window frames. Then the rest of Windows, side by side.
		Part("The bars and Start", () => OnUi(delegate
		{
			DesktopComposition.ApplyPersistedModeTransition(before.DesktopCompositionMode);
			Must(DesktopComposition.LastStatus is not (DesktopComposition.ApplyStatus.Degraded or DesktopComposition.ApplyStatus.Partial),
				"Composition: " + (string.IsNullOrWhiteSpace(DesktopComposition.LastError) ? DesktopComposition.LastStatus.ToString() : DesktopComposition.LastError));
			AppIconOverrides.RefreshAllSurfaces();
			if (Shell is App app && !App.LookDiffers(after))   // (another look starts the launcher again: RestartForLook)
			{
				app.ApplyShellProfileLive(after);
			}
		}));
		Task.WaitAll(
			Task.Run(() => Part("Pointer scheme", delegate
			{
				if (after.UseWin81Cursors)
				{
					CursorScheme.EnsureSchemeInstalled();
				}
			})),
			Task.Run(() => Part("Icons", delegate
			{
				SystemIcons81.Sync(after);
				Must(SystemIcons81.IsApplied == SystemIcons81.Wanted(after), "their state did not verify.");
			})),
			Task.Run(() => Part("Sounds", delegate
			{
				SoundScheme.Sync(after);
				Must(SoundScheme.Matches(after), "their state did not verify.");
			})),
			Task.Run(() => Part("Pointers", delegate
			{
				PointerResult pointers = PointerScheme.ApplyBlocking(after, "profile");
				Must(PointerScheme.MatchesEffective(after), "their state did not verify." + (pointers.Success ? "" : " " + pointers.Message));
			})));
		return errors;
	}

	// The running launcher itself; null in a maintenance command, which only tells it.
	private static App? Shell => System.Windows.Application.Current is App { IsRunningShell: true } app ? app : null;

	private static void OnUi(Action act)
	{
		if (System.Windows.Application.Current?.Dispatcher is { HasShutdownStarted: false } ui && !ui.CheckAccess())
		{
			ui.Invoke(act);
		}
		else
		{
			act();
		}
	}

	// The running launcher has already put the change on when it made it itself.
	private static void TellTheShell()
	{
		if (Shell == null)
		{
			ShellProfileChangeSignal.Set();
		}
	}

	// ----- what a slot may bring along

	// A style comes back the way the user left it, but always as that style: what makes it what it is comes from its
	// definition, and what belongs to another style does not stay in it.
	internal static ShellProfileOwnedSettings AsThatStyle(string id, ShellProfileOwnedSettings left, ShellProfileOwnedSettings own)
	{
		if (id == ShellProfileIds.Custom)
		{
			return CloneOwned(left);
		}
		if (id == ShellProfileIds.Native)
		{
			return CloneOwned(own);
		}
		ShellProfileOwnedSettings v = CloneOwned(left);
		v.ReplaceStartMenu = own.ReplaceStartMenu;
		v.SuspendNativeStart = own.SuspendNativeStart;
		v.TaskbarEnabled = own.TaskbarEnabled;
		v.DominantMode = own.DominantMode;
		v.DesktopCompositionMode = own.DesktopCompositionMode;
		v.ShellLook ??= own.ShellLook;
		bool mac = id == ShellProfileIds.MacOS, win81 = id == ShellProfileIds.Windows81;
		if (!mac)
		{
			v.Win7StartMenuEnabled = own.Win7StartMenuEnabled;
			v.MenuBar = own.MenuBar;
			v.TaskbarMagnify = own.TaskbarMagnify;
			v.StartLogo = v.StartLogo == Win81Layer.StartLogo.ForMac() ? own.StartLogo : v.StartLogo;
		}
		if ((!mac && v.IconSet.Length > 0 && v.IconSet == IconSets.ForMac()) || (!win81 && (v.ReplaceSystemIcons || v.Replace81AppIcons)))
		{
			(v.IconSet, v.ReplaceSystemIcons, v.Replace81AppIcons) = (own.IconSet, own.ReplaceSystemIcons, own.Replace81AppIcons);
		}
		if ((!mac && v.SoundSet.Length > 0 && v.SoundSet == SoundSets.ForMac()) || (!win81 && v.UseWin81Sounds))
		{
			(v.SoundSet, v.UseWin81Sounds) = (own.SoundSet, own.UseWin81Sounds);
		}
		if ((!mac && (v.AlchemyCursors == AlchemyPalettes.Mac || v.AlchemyCursors == PointerSets.ForMac())) || (!win81 && v.UseWin81Cursors))
		{
			(v.AlchemyCursors, v.UseWin81Cursors) = (own.AlchemyCursors, own.UseWin81Cursors);
		}
		return v;
	}

	// Builds before 2026-12-28 kept under a style's name whatever was on when it was left, so "Windows 8.1" or "Windows
	// itself" could bring back a setup that had long been something else. Such a slot is let go and the style starts
	// from its definition; the one left last is the setup the user really had, and stays as "My own setup".
	internal static void SortOut(ShellProfileState state, AppSettings current)
	{
		if (state.SlotsSorted)
		{
			return;
		}
		state.SlotsSorted = true;
		ShellProfileSlot? last = null;
		foreach (string id in Profiles.Select(p => p.Id).Where(id => id != state.ActiveProfileId))
		{
			if (state.Slots.TryGetValue(id, out ShellProfileSlot? slot) && !OwnedEqual(slot.Settings, AsThatStyle(id, slot.Settings, BuildDefaults(id, current)), butLook: true))
			{
				last = last == null || slot.CapturedUtc > last.CapturedUtc ? slot : last;
				state.Slots.Remove(id);
			}
		}
		if (last != null && (!state.Slots.TryGetValue(ShellProfileIds.Custom, out ShellProfileSlot? own) || own.CapturedUtc < last.CapturedUtc))
		{
			if (own != null)
			{
				state.Slots["custom-before"] = own;
			}
			state.Slots[ShellProfileIds.Custom] = last;
			last.ProfileId = ShellProfileIds.Custom;
		}
		foreach (ShellProfileSlot slot in state.Slots.Values)
		{
			slot.Settings.ShellLook ??= current.ShellLook;
		}
	}

	internal static bool ReadOnlyDiagnosticsSupported => true;

	private static ShellProfileState LoadOrInitializeLocked()
	{
		DurableStateReadResult read = DurableStateStore.Read(StateName, StatePath, null, ValidateStateJson, 8);
		if (read.Json != null)
		{
			try
			{
				ShellProfileState? parsed = JsonSerializer.Deserialize<ShellProfileState>(read.Json, Json);
				if (parsed != null)
				{
					NormalizeState(parsed);
					SortOut(parsed, SettingsStore.Load());
					return parsed;
				}
			}
			catch (Exception ex)
			{
				Logger.Log("Shell profile state parse failed after validation: " + ex.Message);
			}
		}

		AppSettings current = SettingsStore.Load();
		bool migrated = false;
		if (PointerScheme.PeekAppliedKind() == PointerKind.Win81 && !current.UseWin81Cursors && string.IsNullOrEmpty(current.AlchemyCursors))
		{
			current.UseWin81Cursors = true;
			migrated = true;
		}
		if (migrated && !SettingsStore.ReadOnlyDiagnostics)
		{
			SettingsStore.TrySave(current);
		}

		string id = NameOf(current);
		ShellProfileState created = new ShellProfileState
		{
			SlotsSorted = true,
			ActiveProfileId = id,
			LastResult = id == ShellProfileIds.Custom ? "initialized-custom-baseline" : "initialized-as-style",
			UpdatedUtc = DateTime.UtcNow
		};
		created.Slots[id] = NewSlot(id, ShellProfileOwnedSettings.Capture(current));
		if (!SettingsStore.ReadOnlyDiagnostics) SaveStateLocked(created);
		Logger.Log("Shell profile manager initialized: " + id);
		return created;
	}

	private static ShellProfileOwnedSettings BuildDefaults(string profileId, AppSettings current)
	{
		ShellProfileOwnedSettings value = ShellProfileOwnedSettings.Capture(current);
		// one bar with the launcher's own sign, unless the profile below asks for more
		value.StartLogo = "";
		value.IconSet = "";
		value.SoundSet = "";
		value.MenuBar = false;
		value.TaskbarMagnify = false;
		switch (profileId)
		{
			case ShellProfileIds.Windows11:
				value.HotCornersEnabled = false;
				value.BootToStart = false;
				value.ReplaceStartMenu = true;
				value.Win7StartMenuEnabled = true;
				value.ReplaceDesktopMenu = true;
				value.ReplaceSystemIcons = false;
				value.Replace81AppIcons = false;
				value.UseWin81Sounds = false;
				value.UseWin81Cursors = false;
				value.AlchemyCursors = "";
				value.SuspendNativeStart = true;
				value.TaskbarEnabled = true;
				value.DominantMode = true;
				value.DesktopCompositionMode = "native";
				value.DeskCompTransparency = false;
				value.TaskbarAutoHide = false;
				value.TaskbarSize = "Medium";
				value.TaskbarPosition = "Bottom";
				value.TaskbarAlignment = "Center";
				value.TaskbarCombine = "Always";
				value.ShowSearch = true;
				value.SearchPlace = "Dock";
				value.SearchShape = "Sign";
				value.ShowTaskView = false;
				value.ShowActionCenter = true;
				value.TaskbarSameOnAllDisplays = true;
				value.CharmCompact = false;
				value.CharmTransparent = false;
				value.CharmBlur = false;
				value.ShellLook = Look.PremiumId;
				break;

			case ShellProfileIds.MacOS:
				value.HotCornersEnabled = false;
				value.BootToStart = false;
				value.ReplaceStartMenu = true;
				value.Win7StartMenuEnabled = true;
				value.ReplaceDesktopMenu = true;
				value.ReplaceSystemIcons = false;
				value.Replace81AppIcons = false;
				value.UseWin81Sounds = false;
				value.UseWin81Cursors = false;
				value.AlchemyCursors = PointerSets.ForMac();
				value.SuspendNativeStart = true;
				value.TaskbarEnabled = true;
				value.DominantMode = true;
				value.DesktopCompositionMode = "native";
				value.DeskCompTransparency = false;
				value.TaskbarAutoHide = false;
				value.TaskbarSize = "Large";
				value.TaskbarPosition = "Bottom";
				value.TaskbarAlignment = "Center";
				value.TaskbarCombine = "Always";
				value.ShowSearch = true;
				value.SearchPlace = "Dock";
				value.SearchShape = "Sign";
				value.ShowTaskView = false;
				value.ShowActionCenter = true;
				value.TaskbarSameOnAllDisplays = true;
				value.CharmCompact = false;
				value.CharmTransparent = false;
				value.CharmBlur = false;
				value.StartLogo = Win81Layer.StartLogo.ForMac();
				value.IconSet = IconSets.ForMac();
				value.SoundSet = SoundSets.ForMac();
				value.MenuBar = true;
				value.TaskbarMagnify = true;
				value.DesktopWidgets = true;
				value.ShellLook = Look.PremiumId;
				break;

			case ShellProfileIds.Windows81:
				value.HotCornersEnabled = true;
				value.BootToStart = false;   // boot to desktop by default even under the Windows 8.1 profile
				value.ReplaceStartMenu = true;
				value.Win7StartMenuEnabled = false;
				value.Win81LightCaption = true;
				value.ReplaceDesktopMenu = true;
				value.ReplaceSystemIcons = true;
				value.Replace81AppIcons = true;
				value.UseWin81Sounds = true;
				value.UseWin81Cursors = true;
				value.AlchemyCursors = "";
				value.SuspendNativeStart = true;
				value.TaskbarEnabled = true;
				value.DominantMode = true;
				value.MotionMode = "Authentic";
				value.DesktopCompositionMode = "windows81";
				value.DeskCompTransparency = false;
				value.DeskCompShadows = true;
				value.DeskCompAnimations = true;
				value.DeskCompBlur = 0;
				value.DeskCompAnimSpeed = 50;
				value.TaskbarAutoHide = false;
				value.TaskbarSize = "Medium";
				value.TaskbarPosition = "Bottom";
				value.TaskbarAlignment = "Left";
				value.TaskbarCombine = "Always";
				value.TaskbarColorMode = "Wallpaper";
				value.TaskbarTransparent = true;
				value.ShowSearch = false;
				value.ShowTaskView = false;
				value.ShowActionCenter = true;
				value.TaskbarSameOnAllDisplays = true;
				value.CharmCompact = false;
				value.CharmTransparent = false;
				value.CharmBlur = false;
				value.ShellLook = Look.ClassicId;
				break;

			case ShellProfileIds.Windows7:
				value.HotCornersEnabled = false;
				value.BootToStart = false;
				value.ReplaceStartMenu = true;
				value.Win7StartMenuEnabled = true;
				value.ReplaceDesktopMenu = true;
				value.ReplaceSystemIcons = false;
				value.Replace81AppIcons = false;
				value.UseWin81Sounds = false;
				value.UseWin81Cursors = false;
				value.AlchemyCursors = "";
				value.SuspendNativeStart = true;
				value.TaskbarEnabled = true;
				value.DominantMode = true;
				value.MotionMode = "Authentic";
				value.DesktopCompositionMode = "windows7-aero";
				value.DeskCompTransparency = true;
				value.DeskCompShadows = true;
				value.DeskCompAnimations = true;
				value.DeskCompBlur = 65;
				value.DeskCompAnimSpeed = 50;
				value.TaskbarAutoHide = false;
				value.TaskbarSize = "Medium";
				value.TaskbarPosition = "Bottom";
				value.TaskbarAlignment = "Left";
				value.TaskbarCombine = "Always";
				value.TaskbarColorMode = "Wallpaper";
				value.TaskbarTransparent = true;
				value.ShowSearch = false;
				value.ShowTaskView = false;
				value.ShowActionCenter = true;
				value.TaskbarSameOnAllDisplays = true;
				value.CharmCompact = true;
				value.CharmTransparent = true;
				value.CharmBlur = true;
				value.ShellLook = Look.ClassicId;
				break;

			case ShellProfileIds.Native:
				value.HotCornersEnabled = false;
				value.BootToStart = false;
				value.ReplaceStartMenu = false;
				value.Win7StartMenuEnabled = false;
				value.ReplaceDesktopMenu = false;
				value.ReplaceSystemIcons = false;
				value.Replace81AppIcons = false;
				value.UseWin81Sounds = false;
				value.UseWin81Cursors = false;
				value.AlchemyCursors = "";
				value.SuspendNativeStart = false;
				value.TaskbarEnabled = false;
				value.DominantMode = false;
				value.DesktopCompositionMode = "native";
				value.DeskCompTransparency = false;
				value.CharmCompact = false;
				value.CharmTransparent = false;
				value.CharmBlur = false;
				value.DesktopWidgets = false;
				break;
		}
		return value;
	}

	private static ShellProfileSlot NewSlot(string profileId, ShellProfileOwnedSettings settings)
	{
		return new ShellProfileSlot
		{
			ProfileId = profileId,
			DefinitionVersion = DefinitionVersion,
			CapturedUtc = DateTime.UtcNow,
			Settings = CloneOwned(settings)
		};
	}

	private static ShellProfileOwnedSettings CloneOwned(ShellProfileOwnedSettings source)
	{
		string json = JsonSerializer.Serialize(source, Json);
		return JsonSerializer.Deserialize<ShellProfileOwnedSettings>(json, Json) ?? new ShellProfileOwnedSettings();
	}

	private static bool OwnedEqual(ShellProfileOwnedSettings left, ShellProfileOwnedSettings right, bool butLook = false)
	{
		if (butLook)
		{
			right = CloneOwned(right);
			right.ShellLook = left.ShellLook;
		}
		return string.Equals(JsonSerializer.Serialize(left, Json), JsonSerializer.Serialize(right, Json), StringComparison.Ordinal);
	}

	private static bool SaveStateLocked(ShellProfileState state)
	{
		NormalizeState(state);
		state.UpdatedUtc = DateTime.UtcNow;
		string json = JsonSerializer.Serialize(state, Json);
		return DurableStateStore.Commit(StateName, StatePath, json, ValidateStateJson).IsDurable;
	}

	private static Mutex? AcquireTransactionMutex(int seconds = 15)
	{
		Mutex? mutex = null;
		try
		{
			mutex = new Mutex(false, TransactionMutexName);
			try
			{
				if (!mutex.WaitOne(TimeSpan.FromSeconds(seconds)))
				{
					mutex.Dispose();
					return null;
				}
			}
			catch (AbandonedMutexException)
			{
				Logger.Log("Shell profile transaction mutex was abandoned; ownership recovered.");
			}
			return mutex;
		}
		catch (Exception ex)
		{
			try { mutex?.Dispose(); } catch { }
			Logger.Log("Shell profile transaction mutex failed: " + ex.Message);
			return null;
		}
	}

	private static void ReleaseTransactionMutex(Mutex mutex)
	{
		try { mutex.ReleaseMutex(); } catch { }
		try { mutex.Dispose(); } catch { }
	}

	private static bool ValidateStateJson(string json)
	{
		try
		{
			ShellProfileState? state = JsonSerializer.Deserialize<ShellProfileState>(json, Json);
			if (state == null || state.SchemaVersion != 1 || string.IsNullOrWhiteSpace(state.ActiveProfileId) || state.Slots == null)
			{
				return false;
			}
			foreach (KeyValuePair<string, ShellProfileSlot> item in state.Slots)
			{
				if (string.IsNullOrWhiteSpace(item.Key) || item.Value?.Settings == null)
				{
					return false;
				}
			}
			return state.Pending == null
				|| (!string.IsNullOrWhiteSpace(state.Pending.TransactionId)
					&& !string.IsNullOrWhiteSpace(state.Pending.SourceProfileId)
					&& !string.IsNullOrWhiteSpace(state.Pending.TargetProfileId)
					&& state.Pending.Before != null
					&& state.Pending.After != null);
		}
		catch
		{
			return false;
		}
	}

	private static void NormalizeState(ShellProfileState state)
	{
		state.SchemaVersion = 1;
		state.ActiveProfileId = string.IsNullOrWhiteSpace(state.ActiveProfileId) ? ShellProfileIds.Custom : state.ActiveProfileId.Trim().ToLowerInvariant();
		state.PreviousProfileId = state.PreviousProfileId?.Trim().ToLowerInvariant() ?? string.Empty;
		Dictionary<string, ShellProfileSlot> slots = new Dictionary<string, ShellProfileSlot>(StringComparer.OrdinalIgnoreCase);
		if (state.Slots != null)
		{
			foreach (KeyValuePair<string, ShellProfileSlot> item in state.Slots)
			{
				if (!string.IsNullOrWhiteSpace(item.Key) && item.Value?.Settings != null)
				{
					item.Value.ProfileId = item.Key.Trim().ToLowerInvariant();
					slots[item.Value.ProfileId] = item.Value;
				}
			}
		}
		state.Slots = slots;
		// One-shot boot-to-desktop slot migration: older stored slots (and any pending transaction) captured
		// BootToStart=true; neutralize them once so a profile Apply or interrupted-transaction recovery cannot
		// re-introduce auto-open-Start-at-login. The hardcoded profile cases already all set BootToStart=false, so after
		// this the whole profile system is boot-to-desktop. Honors the user's later choice (lives in settings.json).
		if (!state.BootToStartSlotsMigrated)
		{
			foreach (ShellProfileSlot s in state.Slots.Values)
			{
				if (s?.Settings != null) { s.Settings.BootToStart = false; }
			}
			if (state.Pending != null)
			{
				if (state.Pending.Before != null) { state.Pending.Before.BootToStart = false; }
				if (state.Pending.After != null) { state.Pending.After.BootToStart = false; }
			}
			state.BootToStartSlotsMigrated = true;
		}
		state.LastTransactionId ??= string.Empty;
		state.LastResult ??= string.Empty;
		state.LastError ??= string.Empty;
	}

	// Every profile that is offered, and the user's own setup.
	internal static bool IsApplyTarget(string profileId)
	{
		return profileId == ShellProfileIds.Custom || Profiles.Any(p => p.Id == profileId);
	}

	private static string NormalizeTarget(string profileId)
	{
		return profileId?.Trim().ToLowerInvariant() switch
		{
			"win11" or "11" => ShellProfileIds.Windows11,
			"windows8.1" or "win81" or "8.1" => ShellProfileIds.Windows81,
			"windows7-aero" or "win7" or "7" => ShellProfileIds.Windows7,
			"windows-native" or "recovery" => ShellProfileIds.Native,
			string value => value,
			_ => string.Empty
		};
	}

	private static string DisplayName(string profileId)
	{
		if (string.Equals(profileId, ShellProfileIds.Custom, StringComparison.OrdinalIgnoreCase))
		{
			return OwnSetup.Name;
		}
		foreach (ShellProfileDescriptor profile in Profiles)
		{
			if (string.Equals(profile.Id, profileId, StringComparison.OrdinalIgnoreCase))
			{
				return profile.Name;
			}
		}
		return profileId;
	}

	private static ShellProfileApplyResult Failure(string profileId, string message)
	{
		Logger.Log("Shell profile: " + message);
		return new ShellProfileApplyResult
		{
			Success = false,
			ProfileId = profileId,
			Message = message,
			Errors = new[] { message }
		};
	}
}
