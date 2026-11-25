FluxFlow for Mac V1
===================
Made by Nefeli

Anti-AFK and Auto-fish for Everveil, for Macs with Apple Silicon (M1, M2, M3, M4...).
It only looks at the screen and presses keys, like a person would.


FIRST TIME (about 2 minutes)
----------------------------
1. Unzip the file. You get a folder called FluxFlow-Mac.

2. macOS blocks programs that are downloaded from the internet and are not from the App Store.
   To allow this one:
   - Open the Terminal app (press Cmd+Space, type Terminal, press Enter).
   - Type this, with a space at the end, but DON'T press Enter yet:
         xattr -dr com.apple.quarantine 
   - Drag the FluxFlow-Mac folder into the Terminal window. Its path appears after the text.
   - Press Enter. Nothing is shown when it works. That's normal.

3. Double-click "Start FluxFlow.command". A Terminal window opens with FluxFlow in it.

4. macOS asks for two permissions for Terminal. Both are needed:
   - Screen Recording (on newer macOS: "Screen & System Audio Recording"):
     FluxFlow has to see the fishing minigame.
   - Accessibility: FluxFlow has to press keys in Roblox.
   Open System Settings > Privacy & Security, find each one, and turn on Terminal.
   Then quit Terminal completely (Cmd+Q) and double-click "Start FluxFlow.command" again.


EVERY TIME
----------
Double-click "Start FluxFlow.command". In the Terminal window, type a letter and press Enter:

   f   Auto-fish on/off
   a   Anti-AFK on/off
   c   Auto-cast on/off (casts again by itself when the "Cast" prompt shows)
   t   test (see below)
   i   status
   h   help (shows all commands)
   q   quit

Auto-fish: go to your fishing spot, type f and Enter, then click into Roblox. It only works while
Roblox is the app in front. To stop it, click the Terminal window: it pauses at once.

Anti-AFK: type a and Enter. Every few minutes Roblox gets a jump so it doesn't kick you for being
idle. If you use another app meanwhile, it brings Roblox to the front for a moment, jumps, and
gives you your app back. It waits while you're typing.

Settings are saved, so you only set them once.


IF SOMETHING DOESN'T WORK
-------------------------
- "Roblox is not open" although it is: Screen Recording isn't allowed for Terminal yet (step 4).
- It sees the minigame but never presses: Accessibility isn't allowed for Terminal yet (step 4).
- Presses land too late or too early: type + (aim more ahead) or - (aim less ahead), then Enter.
- Presses do nothing in the game: type r and Enter to switch the reel key between E and B.
- Anything else: type t and Enter, click into Roblox within 5 seconds (best with the fishing
  minigame on screen). Two files named FluxFlow-test-... appear in the FluxFlow-Mac folder.
  Send both to Nefeli.

While FluxFlow is running, macOS may show a small "recording" icon in the menu bar. That is
FluxFlow looking at the screen. Nothing is saved or sent anywhere.


YOUR PRIVACY
------------
- FluxFlow sends nothing anywhere. The test pictures only exist if you press t.
- The permissions are given to Terminal. When you don't use FluxFlow anymore, you can turn them
  off again in System Settings > Privacy & Security.
- To remove FluxFlow: delete the FluxFlow-Mac folder and
  ~/Library/Application Support/FluxFlow/mac-settings.json

Use at your own risk, and only in games and servers where macros are allowed.
