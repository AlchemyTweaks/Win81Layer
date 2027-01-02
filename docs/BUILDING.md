# Building, packing and customizing

For people who build Alchemy Launcher themselves, pack it for other PCs, or want their own icons, sounds and menus. If you only want to use it, the [front page](../README.md) and the [manual](../MANUAL.md) are enough.

- [What you need](#what-you-need)
- [Build and run](#build-and-run)
- [The two native parts](#the-two-native-parts)
- [Make a package for other PCs](#make-a-package-for-other-pcs)
- [What the installation does](#what-the-installation-does)
- [Your own icons, sounds, pointers and menus](#your-own-icons-sounds-pointers-and-menus)
- [Pictures and sounds that are not here](#pictures-and-sounds-that-are-not-here)
- [Names and notes](#names-and-notes)

## What you need

- Windows 11, 64 bit
- .NET 10 SDK
- The Visual C++ tools, only for the two native parts

## Build and run

```
dotnet build src/Win81Layer/Win81Layer.csproj -c Release
dotnet run --project src/Win81Layer/Win81Layer.csproj -c Release
```

This starts the launcher over your own desktop. `Ctrl+Alt+Shift+Backspace` closes it and brings Windows' own bar back.

A plain build gives `Win81Layer.exe`. `dotnet publish` adds `AlchemyLauncher.exe`, which is the name people see. Both are the same program.

## The two native parts

Both are optional and need the Visual C++ tools. They are built for x64 only.

**The sign-in cover** shows the desktop and the bar until the launcher is ready, then fades away. Put `Win81Boot.exe` next to `AlchemyLauncher.exe`.

```powershell
powershell -ExecutionPolicy Bypass -File src/Win81Boot/build.ps1
```

**The small guard** starts the launcher again if it stops or hangs. It needs about 1 MB. It takes over two minutes after the start. Without it the launcher's own supervisor stays and does the same. That one needs about 12 MB.

```powershell
powershell -ExecutionPolicy Bypass -File src/Win81Watch/build.ps1
```

## Make a package for other PCs

`src/Setup/pack.ps1` puts published builds into a new folder:

```powershell
powershell -ExecutionPolicy Bypass -File src/Setup/pack.ps1 -out C:\AlchemyLauncher -x64 <publish folder> -arm64 <publish folder> -client
```

| Option | What it is for |
|---|---|
| `-out` | The new folder. It must not exist yet |
| `-x64`, `-arm64` | The folders of the published builds. One of them is enough |
| `-client` | Leaves the `assets` folder out. Use it for every package you give to others, because those pictures may belong to Microsoft |
| `-pictures` | A folder with desktop pictures and its `pictures.json` |
| `-look` | A folder with a `settings.json` and a `mods` folder: your own look for a PC that has none yet |

The folder then holds `Install.cmd`, `Uninstall.cmd`, `READ ME.txt`, the builds as zip files and their check sums. If you hand the package on, put [THIRD-PARTY-NOTICES.txt](../THIRD-PARTY-NOTICES.txt) in as well: the builds contain .NET, AvalonEdit and a few other parts, and their licences ask for it.

Without questions:

```powershell
powershell -ExecutionPolicy Bypass -File setup\setup.ps1 -Do install -Quiet
powershell -ExecutionPolicy Bypass -File setup\setup.ps1 -Do uninstall -Quiet
```

Microsoft Defender is then left as it is. Add `-DefenderExclusion` to the first line only if the owner of the PC wants the launcher's folder left out of its checks. `-Do check` changes nothing and tells what differs from before. The numbers the script ends with are explained at its top.

## What the installation does

1. It chooses the build for the processor and compares its check sum.
2. It writes down what Windows has now, in `before.json`.
3. It unpacks the new files beside the old ones, so that a copy that fails halfway changes nothing.
4. It starts the launcher and waits. If the launcher does not come up well within 90 seconds, everything goes back. After an update the version before runs again.
5. It adds an entry to Installed apps.

Uninstalling ends the launcher, lets it put back what it changed, takes away its tasks and files, and compares Windows with `before.json`. What still differs and is not the launcher's is listed and left alone.

## Your own icons, sounds, pointers and menus

Everything of your own goes into the folder `mods`. Open it with **PC settings > Launcher > Customize menus and colours**. It is `%LOCALAPPDATA%\Win81Layer\mods`.

| Folder or file | What to put there |
|---|---|
| `mods\icons\<name>` | `.png` files (square, 256 or larger) or `.ico` files |
| `mods\sounds\<name>` | `.wav` files |
| `mods\pointers\<name>` | `.cur` and `.ani` files |
| `mods\logos` | A one-colour `.svg` or `.png` for the Start sign |
| `mods\menus.json` | Hides rows of the right-click menus and adds your own |
| `mods\theme.json` | The colours of the dark look |

A set appears in PC settings by the name of its folder. Delete a file or a folder to go back. Changes of the menus apply the next time a menu opens. Changes of the colours apply after the launcher starts again. The first time, two example files are written for you.

<details>
<summary><b>Names an icon set knows</b></summary>

<br>

folder, folder-open, documents, downloads, music, pictures, videos, this-pc, bin-empty, bin-full, network, user-folder, control-panel, explorer, settings, store, photos, calculator, mail, calendar, weather, clock, notepad, terminal, task-manager, remote-desktop, paint, drive, drive-system, drive-usb, drive-optical, drive-network.

Any other picture stands for the program of that name, for example `chrome.png`. What a set does not have keeps its original icon.

Good to know:

- Windows 11 has one icon for plain folders for the whole PC. A set changes it for every user of the PC. That needs administrator rights. Without them plain folders keep their icon.
- With "Original" that value stays and names Windows' own folder picture.
- The first time, plain folders may show the change only after the next sign-in.
- Where Windows draws a preview of the contents into a folder, that picture is its own and stays as it is. For folders on the desktop, **Icons on desktop folders** shows the icon of the set. Each gets a small hidden `desktop.ini`, which goes away again with the switch.
- With a set whose name starts with Mac or Apple, **Same shape for all programs** puts the sign of every other program on the same rounded shape.

</details>

<details>
<summary><b>Names a sound set knows</b></summary>

<br>

beep, information, warning, error, notification, message, mail, permission, empty-bin, battery-low and others like them. **Open folder** beside "Sounds" in PC settings shows the place. Your own sound scheme is never written over.

</details>

<details>
<summary><b>From a command</b></summary>

<br>

```
AlchemyLauncher.exe --icon-set <name>
AlchemyLauncher.exe --icon-set <name> --desktop-folders on
AlchemyLauncher.exe --sound-set <name>
AlchemyLauncher.exe --own-notepad off
```

`original` and `81` stand for Windows' own set and the Windows 8.1 set.

</details>

## Pictures and sounds that are not here

This repository holds source code only. AvalonEdit and the parts of .NET come from NuGet when you build. They and their licences are named in [THIRD-PARTY-NOTICES.txt](../THIRD-PARTY-NOTICES.txt).

The icons, pointers, sounds and wallpapers of Windows 8.1 belong to Microsoft and cannot be handed on. Without them the Windows 8.1 style looks plainer, and everything works.

To have that style in full on your own PC, put files from your own Windows 8.1 under `src/Win81Layer/assets` before you build:

| Folder | What the code expects |
|---|---|
| `assets/Cursors81` | `.cur` and `.ani` pointers |
| `assets/Windows81` | The icon library and its `.json` lists |
| `assets/Win81Icons`, `assets/Wallpapers`, `assets/Weather` | The rest |

Git ignores this folder. Please keep it that way, and do not give such a build to others.

## Names and notes

- The project had another name first. Inside, it is still `Win81Layer`: the folders, the settings folder and the first name of the program. Older shortcuts and updates depend on it.
- This code was produced by decompiling and cleaning an earlier build. Some compiler generated names and comments are still there. New code does not need to copy that.
- Mail and agenda tiles use your own Google OAuth client id and secret, which you enter while the program runs. No credentials are in this repository.
- How to report a bug or send a change: [CONTRIBUTING.md](../CONTRIBUTING.md). Security problems: [SECURITY.md](../SECURITY.md).
