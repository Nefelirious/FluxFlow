# FluxFlow guide

## What FluxFlow is

FluxFlow is a free Windows app for Roblox, made for the game **Everveil**. It does two jobs:

1. **Multi-account launcher.** Save several Roblox accounts and start them together, each in its own Roblox window.
2. **AFK tools.** It keeps your accounts online and can attack, walk a route, hunt monsters, fish and count your XP
   while you're away. It can also message you on Discord when something goes wrong.

It works like a person at the keyboard: it **looks at the screen and presses keys and mouse buttons**. It never reads or
changes the game's memory, never injects anything and never modifies Roblox. Your logins stay on your PC, encrypted.
The code is public, and the downloads are built by GitHub from that code.

> Only use the automation tools in games and servers where macros are allowed. Everveil's staff allow macros as long as
> they don't automatically kill other players or fly around the map. FluxFlow is made with that rule in mind: its tools
> are meant for monsters, not players, and it never flies. Use at your own risk.

## Getting started

1. Download `FluxFlow-V2-win-x64.zip` from the [Releases](https://github.com/Nefelirious/FluxFlow/releases) page
   (Windows 10/11, 64-bit). Unzip it and start `FluxFlow.exe`. If Windows says "Windows protected your PC", click
   **More info**, then **Run anyway** (the app isn't signed with a paid certificate).
2. On the **Accounts** page, click **Add account** and log in with the normal Roblox login window.
3. Tick the accounts you want, paste the game link in **Launch**, and press **Launch**.

## Hotkeys

They work from anywhere, also while the game is in front.

| Key | What it does |
|---|---|
| F6 | Auto-walk on/off |
| F7 | Auto-attack on/off |
| F8 | Auto-fish on/off |
| F9 | Save debug pictures of what the tools see (and, while Auto-walk runs, its last 30 seconds) |
| F10 | Scan the map markers for a route |

## The pages

### Accounts

- **Your accounts:** add and remove accounts. A dot shows who is in a game, online or offline. **Check logins**
  tells you if a login has expired, so you can log in again.
- **Launch:** start the ticked accounts in a game. Paste the game link or Place ID. A private server link or a server
  (job) ID is optional, to join a specific server. **Delay between launches** spaces the windows out so your PC isn't
  overloaded.

**How to:** tick the accounts → paste the game link → press **Launch N accounts**.

### Windows

- **Running windows:** every Roblox window that is open, with a **Close** button, or **Close all**.
- **Allow multiple Roblox windows:** keeps older windows open when you start another one. Start FluxFlow before the
  first Roblox window.
- **Background saver:** lowers the priority of the Roblox windows you aren't looking at, so your PC stays smooth with
  many windows open (Light or Strong).

### Grind

- **Session numbers:** the XP you gained and your XP per hour.
- **Auto-attack (F7):** clicks the left mouse button over and over to kill monsters, and uses up to 6 skills, each on
  its own key and cooldown. It works while a Roblox window is in front and your mouse pointer is inside it. On its own
  it doesn't walk or aim, so stand where monsters come to you. It can't run together with Auto-fish.

  **How to:** set the clicks per second → turn on the skills you want, with their key and cooldown → press **F7** in
  the game.
- **Auto-walk (F6):** walks your route and/or chases monsters it sees. **Shift-Lock must be on** and the Roblox window
  must be in front. Options:
  - **Walk the stops:** in a loop, or back and forth.
  - **Wait at each stop:** a few seconds at every marker.
  - **Hunt monsters I can see:** walks up to monsters and fights them, charged ones too. Use this in Purgatory. At
    each stop and after each kill it turns all the way around once (stopping as soon as it sees one), so it also finds
    monsters beside and behind you.
  - **Turn on Auto-attack too:** clicks only when a monster is close, also at the stops.
  - **Smart hunting:** see below.
  - **Back out of lava:** off by default, so it runs straight through lava. That hurts the least when your route has
    to cross lava. When it's on, it backs out when "The lava burns!" shows and remembers the spot, so it walks around
    it on the next lap. If there is no way around, it walks through and warns you.
  - **Take the weapon out again (on):** after dying the game puts your weapon away. It checks the hotbar every 2 s and
    presses the weapon key (1) when slot 1 is not in hand, then checks it worked (it never keeps pressing).
  - **Keep sprint on (on):** after dying sprint is off. When you walk clearly slower than usual for a few seconds it
    presses the sprint key (Shift) once; if that did not make you faster, it presses it again to undo it.
  - **Dash:** off by default. Presses the dash key (Q) on long walks between stops and to cross lava. It remembers
    where lava burned you, and next lap it dashes just before that spot, so the shadow covers the crossing. It never
    dashes while fighting, waiting at a stop or near a stop.

  It turns the camera with the mouse, which is fast (at the start it tests how far the camera turns per mouse move).
  If the camera doesn't follow the mouse, it uses the arrow keys instead, which is slower. When it gets stuck, it
  jumps, backs up and goes around.

  **How to:** make a route on the **Route** page → turn on Shift-Lock in the game → choose the options → press **F6**.

  **Tip:** where monsters come to you, make a route with just one marker where you want to stand and turn on Hunt. It
  turns to the monsters, and walks back to the marker when it gets knocked away.

  **Fine tuning** (keep the defaults unless it misbehaves):
  - **Stop at (625):** how low on the screen a monster's health bar must be before it stops walking and fights. A
    bigger number means it gets closer.
  - **Aim at (1230):** the spot from left to right on the screen that counts as straight ahead of your character.
  - **Stop is reached within (4 px):** how close to a marker counts as arrived.
  - **Turn with the mouse (on):** much faster turning. Off: the arrow keys, as before. Takes effect when Auto-walk
    starts.
  - **Dash key (Q)** and **Dash at most every (6 s):** the shadow lasts about 3 s and needs about 3 s to be ready
    again.
- **Smart hunting (optional, only with Hunt):** learns how much XP each kind of monster gives and how long it takes to
  kill, and goes for the best XP per second first. **What smart hunting learned** shows the table, and **Forget**
  starts over. Since Hunt looks round for the next monster after each kill, plain Hunt earns about as much in tests, so
  this is only worth trying where some monsters give far more XP than the others.

### Route

- **Saved routes:** one per area. Each one keeps its own XP per hour, so you can see which area is best.
- **Scan markers (F10):** your map markers are the stops. In the game, stand where markers show on the minimap and
  press **F10**. Walk a bit so some of the same markers stay on the minimap, then scan again to add more.
- **The map:** click the dots in the order you want to walk them. **Order by distance** does it for you.
  **Clear order** and **Clear markers** start over.

### Fish

- **Auto-fish (F8):** plays the fishing minigame by watching the screen.
  - **Reel with:** B or E.
  - **Also cast:** presses the cast key whenever a prompt box like "Cast" is on screen, so only use it at your fishing
    spot.
  - **Reaction lead:** presses a little earlier (in milliseconds), to make up for lag.

**How to:** stand at the water with your rod → press **F8**.

### Stay online

- **Anti-AFK:** Roblox kicks idle windows after about 20 minutes. Every few minutes, this briefly focuses each Roblox
  window and jumps, steps or presses a key you choose. **Test now** tries it at once.
- **Auto-rejoin:** if a Roblox window crashes, or is stuck on "Disconnected", the account joins the same server again
  by itself.
- **Keep the PC awake:** stops the PC and screen from sleeping while a tool is on.

### Progress

- **XP counter:** counts the XP you gain by reading the EXP line on your screen. It shows XP per hour, level-ups and
  the time to your next level. It only works while the game is in front.
- **Stuck alert:** a beep on your PC and/or a Discord message (with a ping, if you want) when a tool stops working.
  It can also warn you when no XP comes in while you farm. You get one alert, then up to 3 reminders 15 minutes
  apart. **Send test alert** tries it.
- **Progress report:** a short Discord message every few minutes with your XP, XP per hour and what is running, so you
  can check from your phone. It can include a picture of the game.

**Discord setup:** in Discord, open Server Settings → Integrations → Webhooks → New Webhook, copy its address and paste
it into **Discord webhook**. To be pinged as well, turn on Developer Mode (Settings → Advanced), right-click your name,
choose **Copy User ID** and paste it into **Discord user ID to ping**. The webhook is saved encrypted and is never
shown again.

### Settings

- **Appearance:** dark, light, or the same as Windows. You can also hide FluxFlow to the tray (next to the clock) when
  you minimize it.
- **Protect shared login (experimental):** all Roblox windows share two login files, which can cause teleport error
  773. This locks them while FluxFlow is open. Turn it on before you start Roblox.
- **Updates:** FluxFlow looks for a new version and asks before updating. It checks the download before using it, and
  your accounts and settings are kept.
- **Files:** open the data folder or the debug pictures, or save debug pictures now (F9).

## Good to know

- Auto-walk, hunting and the XP counter were tuned on a **2560x1440** game window. Other sizes are scaled and may be
  less reliable.
- Auto-attack, Auto-walk, Auto-fish and the XP counter need the Roblox window **in front**. Anti-AFK and Auto-rejoin
  also work in the background.
- If a tool misbehaves, press **F9** in the game. The pictures and notes land in `%LOCALAPPDATA%\FluxFlow\debug` and
  show exactly what the tools saw.
