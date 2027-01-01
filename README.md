# Alchemy Launcher

A light desktop shell for Windows 11 in one program: a menu bar and a dock or a
taskbar, Start, search, widgets, an action center and a full task manager. It is
made to be quick, to use little, and to look the way you like: Windows 11, macOS,
Windows 8.1, Windows 7 or Windows' own style, with one click and back.

It runs as a normal user program on top of the current desktop. It does not
replace Windows' files and does not modify the operating system.

Built with C# and WPF on .NET 10. The program is `AlchemyLauncher.exe`. A build also
holds it as `Win81Layer.exe`, its first name, so that older shortcuts and updates find
it, and the settings folder keeps the name `%LOCALAPPDATA%\Win81Layer`.

## Screenshots

The app UI only. These are synthetic renders with sample data, not real content.

![About This PC, the level card and Quick Look](docs/images/details.png)

![Start screen](docs/images/start.png)

![Search](docs/images/search.png)

![Settings](docs/images/settings.png)

## Features

- Five styles: Windows 11 with one bar and a small Start menu, macOS with a menu bar
  and a dock, Windows 8.1 with the Start screen, Windows 7 with its Start menu, and
  Windows itself. Each comes back as you left it
- Taskbar or dock with pinned apps, running windows and tray icons
- Alt+Tab as a row of app icons, the last used first
- Windows go into the icon of their app when you minimize them
- Quick Look: Space on a file shows it (pictures, text, code, PDF, folders, zip)
- Task manager in one window (Ctrl+Shift+Esc): processes as a tree, performance,
  what starts with Windows, services, connections, open files and modules, and a
  recording of what a program does with files, the registry and the network
- "Starts by itself" in the same window: every place Windows starts things from (sign-in
  entries, tasks, services, drivers, add-ins of the file window and more), who signed each
  one, and a switch that keeps what was there so that it can be put back
- Action center with quick toggles, sound outputs with an icon for each kind of
  device, and two one-click sound profiles for speakers with their own controls
- Search for apps, settings, a calculator and place cards, and a Run window of its own
  (Win+R) in the same look
- Small programs that open at once: notes, calculator, photos and a media player. Notes
  knows what you paste (registry, batch, PowerShell, JSON, XML, tables), colours it and
  offers to tidy, check and save it as what it is
- Tools for the PC with a way back for each change: registry, policies, services and
  scheduled tasks
- Find files: every file of the PC by its name while you type, with size and date. Nothing
  runs while its window is closed. It is off until you choose it
- Ask an assistant: one row in the menu of files, pictures and picked words, for the one you
  choose in the settings (Claude, ChatGPT, Gemini, Perplexity or Copilot). You see what goes
  along first. The launcher needs no account or key and sends nothing by itself
- Microsoft Defender exclusions from the menu of a file or folder, only where Defender is the
  antivirus that works, always after a question, and never for whole drives or Windows itself
- Tools for presentations: zoom, live zoom, drawing on the screen, a board and a break
  timer, each with a key you choose and a card for the desktop. They are off, and nothing
  of them is there, until you switch them on
- Title bars of other programs in the look of the style, by Windows' own documented
  settings for windows. Nothing is put into other programs
- A file window of its own with tabs, columns and previews, in the look you chose
- Settings that show a small picture of what each choice changes
- Desktop pictures of its own, sorted by what goes with the style, and twelve more that
  are worked out for the size of the screen. Nothing is set until you choose one, and your
  own picture can be put back, screen by screen
- Widgets on the desktop: clock, calendar, weather, music, system, notes and more, with a
  group for people who look after PCs (services, event log, open ports, hosts and their
  certificates, disk health, file hashes, the tools of Sysinternals and the Windows ADK).
  Each style has its own frame, clock, dials and lists for them, in light and dark
- Desktop and file menus that open at once, act on every selected icon, work with
  7-Zip, and can still open the full Windows menu (or hold Shift)
- Arranging windows by dragging them to an edge, or with Win+Z
- Per user settings, applied without a restart where possible
- Multi monitor support
- Slipstream: while a game is in front the shell rests (no hook on the mouse, no
  refreshing, its memory given back) and the programs in the background step back
  with Windows' own efficiency mode. All of it is put back when the game ends
- Programs you minimized take less until they come back: efficiency mode for their
  helpers and memory that goes first, except for what plays sound or is at work
- Light mode, by itself on battery and on a small PC
- Optional sign-in cover: a small native program shows the desktop and the bar
  until the shell is ready, then fades away
- Ready sooner after a restart: a task reads the shell's files into memory while
  Windows is still starting, then ends, and a second processor core prepares the code
  the start is about to need
- How long the PC took to start and where the time went, compared with the starts before
- Watched over by a native program of about 1 MB that starts the shell again if it
  crashes or hangs
- A rescue page (Ctrl+Alt+Shift+R) for a screen that shows nothing useful: it restarts
  the picture, goes to a safe resolution, starts the shell again, gives the desktop
  back to Windows or starts Windows' recovery. It reads its choices aloud and works
  with the number keys alone. It opens by itself when every screen stays black
- Reversible by design. It changes per user settings and its own files only.

## Requirements

- Windows 11, 64 bit
- .NET 10 SDK to build, or the .NET 10 Desktop Runtime to run a build

## Build

```
dotnet build src/Win81Layer/Win81Layer.csproj -c Release
```

The sign-in cover is optional and builds on its own with the Visual C++ tools.
Put the resulting `Win81Boot.exe` next to `AlchemyLauncher.exe`. The shell works
without it.

```
powershell -ExecutionPolicy Bypass -File src/Win81Boot/build.ps1
```

The small guard is built the same way. Without it the shell's own supervisor, which
needs about 20 MB, stays and does the same work.

```powershell
powershell -ExecutionPolicy Bypass -File src/Win81Watch/build.ps1
```

## Run

```
dotnet run --project src/Win81Layer/Win81Layer.csproj -c Release
```

A plain build gives `Win81Layer.exe` in its output folder, which you can also run. `dotnet publish`
adds `AlchemyLauncher.exe`.

To close the shell overlay and return to the normal desktop, press
`Ctrl + Alt + Shift + Backspace`.

## Install on a PC, and take it away again

`src/Setup/pack.ps1` puts published builds into a folder that can be copied to another PC:

```powershell
powershell -ExecutionPolicy Bypass -File src/Setup/pack.ps1 -out C:\AlchemyShell -x64 <publish folder> -arm64 <publish folder>
```

`Install.cmd` in that folder chooses the build for the processor (Intel and AMD, or ARM),
checks that the files are whole, writes down what Windows has now, and starts the shell. When
the shell does not come up well within 90 seconds, everything goes back by itself. Run it again
with a newer folder to update; a version that does not come up well makes room for the one before.

`Uninstall.cmd`, or "Alchemy Launcher" under Installed apps in Windows' settings, ends the shell,
lets it put back what it changed (icons, sounds, pointers, colours, the free area of the screens),
takes away its tasks and files, and compares Windows with what was written down. What still differs
and is not the shell's is listed and left alone.

Where Microsoft Defender is the antivirus, the installation asks one question: whether Defender
should leave the launcher's own folder out of its checks. It says what that is for and what the
risk is. The launcher works without it, a no is not asked again, and it can be taken back at any time
in the settings (Privacy & security, Defender), in Windows Security, or by uninstalling. Without
questions (`-Quiet`) it only happens with `-DefenderExclusion`. Other antivirus programs are never
changed: the installation only names the folder to allow by hand, should one complain.

A folder named `look` beside `Install.cmd`, with a `settings.json` and a `mods` folder, brings a
look of your own along to a PC that has none yet. Without it a new user starts in the Windows 11 style.

The ARM build has no sign-in cover and no native guard, because those two are built for x64;
the shell's own supervisor does the guard's work there.

## Customize

The shell has two looks: Premium (floating, rounded, warm dark) and Classic
(flat, with sharp corners). Switch between them in PC settings, "Appearance",
"Shapes and corners". The change applies after the shell restarts.

In the Premium look the panels and the taskbar are frosted glass. "Appearance"
and "Desktop & taskbar" in PC settings also offer light glass, a solid colour,
and a taskbar that is only its icons on the wallpaper.

Each app's tray icon can stay on the taskbar or wait behind the arrow: drag it
there, right-click the arrow for a list, or use the switches in PC settings.

Right-click the desktop and choose "Widgets" to put cards on it: clock, calendar,
weather, music, your usual apps, system, drives, notes, a photo, GitHub, Linear,
Slack, notifications, a map, web search. Each card comes in up to three sizes. Drag a card to
move it, right-click it for its choices, and press the cross on it to close it. The cards
take the body of the style you chose: glass and round dials in macOS, plates with a title in
Windows 11, flat coloured tiles in Windows 8.1, gadgets in Windows 7.

The GitHub card uses GitHub's own command line program if you are signed in there, or
a key of yours. The Linear card needs a key of yours. Keys are kept encrypted for your
Windows account and go only to their own service. The Slack and notifications cards
show what apps have told Windows; that is read on your PC and never leaves it. The map
comes from OpenStreetMap and is asked for only while there is a map card. The search
card opens what you type in the browser you choose on it; nothing is sent while you type.

"Start logo" in PC settings changes the sign on the Start button. For one of your
own, put a one-colour svg or png into the `mods\logos` folder. "Pointers" there
also has a set in the macOS style, drawn by the shell. For a pointer set of your
own, put its folder with the .cur and .ani files into `mods\pointers`; it is then
offered by its name. "Pointer size" goes by the resolution and scaling of the main
screen, or stays at the size you choose.

"Icons" in PC settings, under Appearance, goes with one click between the original icons,
the Windows 8.1 ones and sets of your own, and back. For a set, put a folder with .png
(square, 256 or larger) or .ico files into `mods\icons`. Names it knows are folder,
folder-open, documents, downloads, music, pictures, videos, this-pc, bin-empty, bin-full,
network, user-folder, control-panel, explorer, settings, store, photos, calculator, mail,
calendar, weather, clock, notepad, terminal, task-manager, remote-desktop, paint, drive,
drive-system, drive-usb, drive-optical and drive-network. Any other picture stands for the
program of that name (chrome.png, spotify.png). What a set does not have keeps its original
icon. With a set for the Mac (its name starts with Mac or Apple), "Same shape for all programs"
puts every other program's own logo on the same rounded shape, on the taskbar and in Start.
With a set there, the desktop's right-click menu has "Icons" too. `AlchemyLauncher.exe --icon-set <name>` does the same
from a command, with "original" and "81" for the other two. Windows 11 has one icon for plain folders for
the whole PC, so with a set these change for every account on it. That needs the shell
to run as administrator; without it plain folders keep their icon.
With "Original" that value stays and names Windows' own folder picture. The first time, plain folders and shortcuts to
folders may show the change only after the next sign-in. Where Windows draws a preview of the contents into
a folder (the desktop, medium icons and larger), that picture is its own and stays yellow.
For the folders on the desktop, and those its shortcuts lead to, "Icons on desktop folders" shows the set's icon instead: each gets a small
hidden desktop.ini, which goes away again with the switch or with "Original" (`--desktop-folders on` after
`--icon-set <name>` does it from a command).

"Sounds" next to it goes between your own Windows sounds, the Windows 8.1 ones and sets of
your own: a folder with .wav files in `mods\sounds`. Names it knows are beep, information,
warning, error, notification, message, mail, permission, empty-bin, battery-low and the like;
"Open folder" shows the place. Your own sound scheme is never written over.
`AlchemyLauncher.exe --sound-set <name>` does it from a command, with "original" and "81" for the
other two.

Your desktop wallpaper stays yours. No look or profile changes it, unless you turn on
"desktop wallpaper" for Dark rest.

"Style" changes all of this together, with one click: Windows 11, macOS, Windows 8.1, Windows 7
or Windows itself. It is in PC settings under "Launcher", on the shell's tray icon and in the desktop's
right-click menu. Each style comes back the way you left it, and a setup of your own waits
under "My own setup". A style with other shapes starts the shell again by itself.

The macOS style has a slim bar at the top with Start, the name of the app in front, the
tray and the clock, and a dock below whose icon grows under the mouse. It follows light
and dark mode. The two bars and the growing icon are also switches of their
own on the taskbar page.

With it come some more of the details of a Mac, each with a switch of its own:

- Space on a chosen file on the desktop or in File Explorer shows what is in it. The
  arrows go on to the next file, Space or Esc closes it. Files that are only in the
  cloud are not fetched for it.
- Alt+Tab shows the open apps. Tab and the arrows left and right choose the app, up and
  down one of its windows. Over a fullscreen game it stays Windows' own.
- A minimized window pours into its icon in the dock. "Minimizing a window" on the
  taskbar page also has Windows' own movement, aimed at the icon, which costs nothing;
  on battery that one is used by itself.
- The volume and brightness keys show a small card with the device that is playing.
- An icon in the dock hops while its program starts.
- A right-click on the sign at the left end of the menu bar has About This PC, settings,
  sleep, restart and shut down.

A maximized window gets the whole screen: the two bars step aside for it, so its own
title bar is the only one left. They come back when the mouse rests on the top or the
bottom edge, when Start opens, and when no window is maximized on that screen any more.
While the top bar is there the window under it gets smaller by its height, so that
nothing of it is covered, and fills the screen again when the bar goes.
"Maximized windows get the whole screen" there turns this off.

Each small program and tool can stand in for the one of Windows, or stay away: "Built-in programs" in
PC settings has a switch for each. With Notes on, programs that start Notepad by its name get
Notes too. That is one entry in the registry of this PC; the switch, the uninstaller and
`AlchemyLauncher.exe --own-notepad off` take it away again. What you do not choose is not started.

Open "Launcher settings", then "Launcher", then "Customize menus and colours".
This opens `%LOCALAPPDATA%\Win81Layer\mods` and writes two example files there:

- `menus.json` hides rows of the context menus and adds your own. Changes apply
  the next time a menu opens.
- `theme.json` sets the colours of the dark look. Changes apply after the
  shell restarts.

Delete a file to go back to the normal menus or colours.

## Assets

This repository contains source code only. The icons of the Windows 8.1 style, cursors,
themes and wallpapers are not included, because they are Microsoft material and
cannot be redistributed. Without them the app runs but looks plain.

To get that style in full, put your own Windows 8.1 asset files under
`src/Win81Layer/assets` before you build. The project reads any files placed
there. The layout the code expects is:

- `assets/Cursors81` for `.cur` and `.ani` cursors
- `assets/Windows81` for the icon library and its `.json` manifests
- `assets/Win81Icons`, `assets/Wallpapers`, `assets/Weather` for the rest

## Contributing

Bug reports and pull requests are welcome. Please read
[CONTRIBUTING.md](CONTRIBUTING.md) first. It covers how to report a bug, how to
build for development, and how to send a change safely.

## Security

Please do not open a public issue for a security problem. See
[SECURITY.md](SECURITY.md) for how to report it privately.

## Notes

- This code was produced by decompiling and cleaning an earlier build, so some
  compiler generated names and comments are still present.
- The Google Calendar and Gmail tiles are optional. They use your own Google
  OAuth client id and secret, which you enter at runtime. No credentials are
  stored in this repository.

## License

MIT. See the [LICENSE](LICENSE) file.
