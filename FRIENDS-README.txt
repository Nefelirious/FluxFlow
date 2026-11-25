FluxFlow - friend build
=======================
Made by Nefeli

How to start
1. Unzip this whole folder somewhere (for example your Desktop). Do not run it from inside the zip.
2. Double-click FluxFlow.exe.

Windows may show a blue "Windows protected your PC" screen, because this app is not signed with a
paid certificate. Click "More info", then "Run anyway". Only do this with a copy you got directly
from the person who made it.

What you need
- Windows 10 or 11 (64-bit).
- The Microsoft Edge WebView2 Runtime, used by the "Add account" login window. It is already on
  almost every Windows 10/11 PC. If the login window does not open, install it from Microsoft.

Your data
- Your accounts and settings are saved on this PC only, in %LocalAppData%\FluxFlow.
  Logins are encrypted so only your Windows user can read them.
- It only talks to Roblox's own servers (to sign in, start your accounts and show which ones are in a
  game), to GitHub (to look for a new version; you can turn that off in Settings) and, if you set one
  up, to the Discord webhook address you paste in yourself (alerts and progress reports).
- To remove everything: delete this folder and the %LocalAppData%\FluxFlow folder.

Walk page: Auto-walk follows a route made from the markers you put on the in-game map, and can
walk up to monsters so Auto-attack has something to hit. You can save a route for each area.
It needs Shift-Lock turned on in the game, and it is measured for a 2560x1440 game window.
F6 starts/stops it, F10 scans the markers, F9 saves pictures to help fix problems.

New in V1.4: XP per hour and time to the next level, Discord progress reports (with a picture of
the game if you want), auto-rejoin after a crash or disconnect, keeping the PC awake while a tool
runs, hiding to the tray, and a choice of reel key (B or E) for Auto-fish.

New in V1.5: XP per hour for each saved route, a dot that shows which accounts are in a game,
update checks (it always asks before updating, and checks the download first), and Smart hunting
on the Walk page: it learns which monsters give the most XP per second and goes for those. Smart
hunting is off at first; it needs Hunt and the XP counter on.
The stuck alert can now also warn you when no XP comes in for a few minutes. In areas where
monsters come to you, use Auto-walk with Hunt and a route of just one marker where you want to
stand: it turns to the monsters and walks back to the marker after knockback.

The code is public: https://github.com/OWNER/FluxFlow . The downloads on its
Releases page are built by GitHub from that code.

Use at your own risk. Only use the automation features (Anti-AFK, Auto-fish, Auto-attack, Auto-walk) in
games and servers where macros are allowed.
