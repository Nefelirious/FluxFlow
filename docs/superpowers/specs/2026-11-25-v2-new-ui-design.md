# FluxFlow V2.0: the new window

Status: waiting for Nefeli's approval

Decisions marked "(developer's call)" in the summary to Nefeli: dark as default theme, "Same as Windows" option,
one font set for both themes (look A's), separate WebView2 data folder, in-page dialogs, reload on crash.
Date: 2026-11-25

## Why

FluxFlow is about to become public on GitHub, and new people (including friends who are careful about what they
install) will judge it by its window first. The current window works, but it looks plain, and things are hard to find:
Anti-AFK sits under "Tools" instead of "AFK", the AFK page only has Auto-attack, and Auto-rejoin sits under "Alerts"
although it is an action. V2.0 gives FluxFlow a modern look, a clear page order, and a light mode, for the public
release.

## Goals

- **Look A ("Obsidian")** from the design canvas as the dark theme: near-black background, purple accent, rounded
  cards, big easy numbers. Look C ("Daylight") colours as the light theme. Both themes use the same layout and
  fonts; only the colours change.
- **Theme switch** in Settings: Dark (default), Light, or Same as Windows.
- **New page order** (sidebar with icons, a green dot next to a page while one of its tools is running):

  | Page | What is on it (moved from) |
  |---|---|
  | Accounts | account list with in-game dots, add/check accounts, launch card (Accounts) |
  | Windows | running Roblox windows, close all, allow multiple windows (Windows); Background saver (Tools) |
  | Grind | session numbers at the top (XP per hour, next level, session XP, level-ups); Auto-attack with skills (AFK); Auto-walk settings and Smart hunting with what it learned (Walk) |
  | Route | saved route slots and name, route XP per hour, scan markers (F10), order/clear buttons, the route map (Walk) |
  | Fish | Auto-fish (Tools) |
  | Stay online | Anti-AFK (Tools), Auto-rejoin (Alerts), keep PC awake (Settings) |
  | Progress | XP counter switch and details (AFK); stuck alert with the no-XP alert, Discord webhook and ping ID (Alerts); progress report (Alerts) |
  | Settings | theme, hide to tray, protect shared login, updates, files and debug pictures, version and "Made by Nefeli" |

- **Every feature keeps working exactly as in V1.5**, with the same hotkeys (F6 walk, F7 attack, F8 fish, F9 debug
  pictures, F10 scan), tray icon and menu, update checker, alerts and settings file. Updating from V1.5 keeps all
  accounts and settings.

## Not in V2.0

- No change to how any tool works (fishing, walking, reading the XP, rejoining...).
- No new tools. Ideas that come up while building go on a list for later.
- No Mac or phone window.

## Must not happen (a failure even if it looks great)

- Settings, accounts or saved routes lost or changed by the update.
- The window slowing the tools down (tools run on their own threads; the window only shows their state).
- The window needing the internet: every file it shows (pages, fonts, icons) is inside FluxFlow.exe.
- Important information getting hidden: every status, warning and pause reason the V1.5 window shows is still visible.
- A web page that can reach anything: the window only loads FluxFlow's own files, links open in the normal browser.

## Constraints

- Windows 10/11 64-bit, single FluxFlow.exe as today (plus the same few DLLs).
- The window uses the Microsoft Edge WebView2 Runtime, which the "Add account" login window already needs. If it is
  missing, FluxFlow shows a short message with Microsoft's download link instead of the window.
- The Discord webhook stays encrypted in C#; the page never gets it back (it only learns "a webhook is saved").
- Fonts are bundled (Inter for text, JetBrains Mono for numbers, both under the SIL Open Font License; the license
  texts ship next to them in the repository).
- Version 2.0.0. The zip is named `FluxFlow-V2-win-x64.zip`, which V1.5's updater already recognises.

## Approaches considered

1. **Restyle the current WinForms window.** Smallest change, but it can't match the mockups (fonts, smooth corners,
   animation), and a light mode means repainting every control by hand.
2. **Rebuild in WPF.** Native and fast, but it only runs on Windows, so the developer can't open or screenshot it; every
   visual mistake would first show up on Nefeli's PC. Harder to match the mockups.
3. **The window is a web page inside the app (WebView2), the tools stay in C#.** Can match the mockups exactly, light
   mode is easy, later redesigns are quick, and every screen can be rendered and screenshotted on the developer's side
   before Nefeli sees it. Costs about 100 MB more RAM while the window is open. **Picked.**
4. **Avalonia.** Like WPF but can be checked on the developer's side; lighter on RAM, about 20 MB bigger download, more
   work than 3. Second choice.

## How it is built (decided)

- **Host:** the main window becomes a thin Form holding one WebView2 control, plus what needs a real window today:
  hotkeys (RegisterHotKey), tray icon, closing/saving, the timers that drive the tools. Everything that builds controls
  in MainForm.cs today is replaced.
- **Page files:** plain HTML, CSS and JavaScript, no build step (no npm needed to build FluxFlow). They are embedded in
  the exe and served to WebView2 from a private address (for example `https://fluxflow.local/`) that only FluxFlow
  answers. Navigation anywhere else is blocked; links open in the default browser.
- **Talking between page and C#:** JSON messages over WebView2's message channel.
  - Page to C#: `set` (a setting changed: name and value), `action` (a button: name and arguments).
  - C# to page: `state` (everything the page shows: settings, tool status, XP numbers, accounts, windows, route...)
    sent when something changes, at most about 4 times per second, and not while the window is hidden in the tray;
    `toast` for one-line messages (what the status bar shows today).
  - C# checks every incoming value (type, range) before using it, as the current controls do.
- **Themes:** CSS variables, one set for dark (look A colours) and one for light (look C colours), switched on the
  page; "Same as Windows" follows the system setting.
- **Route map:** redrawn in the page (canvas or SVG) with the same behaviour as today's map panel: pins, the order you
  click, your position after a scan.
- **Login window** ("Add account") stays as it is. The main window's WebView2 gets its own data folder
  (`%LOCALAPPDATA%\FluxFlow\ui-web`), separate from the login window's, so the page can never see Roblox cookies.
- **Dialogs** (update offer, confirmations, messages) are drawn in the page in the app's style; Windows' own file and
  folder pickers stay native.
- **If the page crashes** (WebView2 process failure), FluxFlow reloads it; the tools keep running meanwhile.
- **XP numbers on Grind** while the XP counter is off: the cards say so and link to the switch on Progress.
- **Checks before Nefeli gets a build:** the pages run in a headless browser on the developer's side against a fake C#
  side with sample states (tools off, running, paused with a reason, alerts, empty lists, long account names). Every
  page is screenshotted in dark and light at the normal and the smallest window size and looked at. The C# side of the
  messages (applying settings, checking values, building the state) gets unit tests like the rest of FluxFlow.
- **Release:** a `v2.0.0-beta` pre-release first (the updater ignores it), then `v2.0.0` once Nefeli has tested it.
- **Order of work:** V1.5 stays the event version and gets its fixes first. V2.0 is built next to it and only released
  after testing.

## Left to the builder

- How the page code is split into files, the exact markup, the icon drawings, small animations.
- The smallest window size and how cards wrap on narrow windows.
- Exact wording of labels and help texts (plain, short English, as today).
