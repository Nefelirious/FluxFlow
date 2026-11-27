# FluxFlow

A Roblox multi-account launcher with AFK tools for **Everveil**. Made by Nefeli.

- **Windows:** the full app (accounts, multiple windows, Anti-AFK, Auto-fish, Auto-attack, Auto-walk, alerts and more), in a dark or light window.
- **Mac (Apple Silicon):** a small Terminal tool with Anti-AFK and Auto-fish, in the [`mac`](mac) folder.

> Only use the automation tools in games and servers where macros are allowed. Use at your own risk.

## Download

Get the newest version from the [**Releases**](../../releases) page:

- `FluxFlow-V2-win-x64.zip` for Windows 10/11 (64-bit). Unzip it and start `FluxFlow.exe`.
- `FluxFlow-Mac-V1.zip` for Macs with an M1, M2, M3 or M4 chip. Read the `README.txt` inside.

Windows may show "Windows protected your PC" because the app is not signed with a paid certificate:
click **More info**, then **Run anyway**.

## Is it safe?

The code is public so anyone can check it. In short:

- **It only looks at the screen and presses keys**, like a person or a macro keyboard would. It never reads or changes
  the game's memory, never injects anything, and never modifies Roblox.
- **Your logins stay on your PC.** Accounts are saved in `%LOCALAPPDATA%\FluxFlow`, encrypted with Windows' own
  protection (DPAPI), so only your Windows user can read them.
- **Where it connects:** Roblox's own servers (`auth.roblox.com`, `users.roblox.com`, `apis.roblox.com`,
  `www.roblox.com`, `presence.roblox.com`), to sign in, start your accounts and show which ones are in a game;
  GitHub (`api.github.com`, and `github.com` for a download you said yes to), to look for a new version, which you
  can turn off; and, only if you set it up, your own Discord webhook (`discord.com`) for alerts and reports.
  Nothing else.
- **The window is a web page, but a local one.** It uses WebView2, the Edge component that is already part of
  Windows 10/11. It only loads FluxFlow's own files from the app folder, nothing from the internet, and links open in
  your normal browser.
- **Builds are made by GitHub,** from exactly this code (see [`.github/workflows/build.yml`](.github/workflows/build.yml)).
  Every release lists SHA-256 checksums and has a build attestation. To check that a download really came from this
  repository's build, install the [GitHub CLI](https://cli.github.com/) and run:

  ```
  gh attestation verify FluxFlow-V2-win-x64.zip --repo Nefelirious/FluxFlow
  ```

## What's in the Windows app

The [**guide**](GUIDE.md) explains every feature and how to use it.

| Page | What it does |
|---|---|
| Accounts | Add Roblox accounts (normal Roblox login window), launch several at once into a game or private server, see which ones are in a game. |
| Windows | See and close running Roblox windows; allow multiple windows; **Background saver** lowers the priority of Roblox windows you aren't using. |
| Grind | This session's XP numbers, **Auto-attack** (F7) clicks and uses skills on cooldown, **Auto-walk** (F6) walks your route and/or chases monsters it sees (needs Shift-Lock), and **Smart hunting** (optional) learns which monsters give the most XP per second and goes for those. |
| Route | Your saved routes (one per area, each with its own XP per hour), scanning map markers (F10) and the map where you click the stops in order. |
| Fish | **Auto-fish** (F8) plays the fishing minigame. |
| Stay online | **Anti-AFK** (a jump every few minutes so Roblox doesn't kick you), **Auto-rejoin** after a crash or disconnect, and keeping the PC awake while a tool runs. |
| Progress | The XP counter, the **Progress report** to Discord, and the **Stuck alert** (beep and/or Discord ping when a tool stops working, or when no XP comes in while farming). |
| Settings | Dark or light mode, hide to the tray, updates, data folder. |

| Dark | Light |
|---|---|
| ![The Grind page in dark mode](docs/images/grind-dark.png) | ![The Grind page in light mode](docs/images/grind-light.png) |

F9 saves debug pictures of what the tools see (in `%LOCALAPPDATA%\FluxFlow\debug`).

## Updates

FluxFlow looks for a newer release on this repository's Releases page when it starts and twice a day (turn it off in
Settings). It never updates on its own: it asks first. If you say yes, it downloads the Windows zip, checks it against
the release's `SHA256SUMS.txt`, closes, puts the new files in place and starts again. Your accounts and settings are
kept. Test releases (tags with a dash, like `v2.1.0-beta`) are never offered.

## Build it yourself

Windows app (needs the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)):

```
publish.bat
```

or `dotnet publish FluxFlow.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish`.

Tests (they run on any system; the screen readers are tested on real game pictures):

```
dotnet run --project tests/FluxFlow.Tests.csproj -c Release
```

Mac version (needs [Go](https://go.dev/dl/) 1.25 or newer, on any system): `mac/build-mac.bat` on Windows or
`mac/build-mac.sh` elsewhere. It runs the tests and makes `FluxFlow-Mac-V1.zip`.

## Making a release

1. Set the new `<Version>` in `FluxFlow.csproj` (for example `2.1.0`) and commit.
2. Push a tag with the same number: `git tag v2.1.0 && git push origin v2.1.0`. The build checks that the two match.
3. GitHub builds both downloads, adds `SHA256SUMS.txt` and an attestation, and publishes the release. A tag with a
   dash (`v2.1.0-beta`) becomes a pre-release that the updater ignores, for testing first.

## License

No license: the code is public so you can read it and check it, but it is not licensed for reuse or redistribution.
Copyright © Nefeli.
