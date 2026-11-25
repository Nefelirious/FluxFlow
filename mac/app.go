package main

import (
	"bufio"
	"flag"
	"fmt"
	"os"
	"os/signal"
	"strconv"
	"strings"
	"sync"
	"syscall"
	"time"
)

const appVersion = "V1"

// App is the Terminal program: a small menu, the settings, and the two tools.
type App struct {
	p      Platform
	mu     sync.Mutex
	set    Settings
	grabMu sync.Mutex

	fisher     *Fisher
	fishStop   chan struct{}
	afk        *AntiAfk
	afkStop    chan struct{}
	afkPresses int64
}

func logLine(s string) {
	fmt.Printf("[%s] %s\n", time.Now().Format("15:04:05"), s)
}

func (a *App) cfg() Settings {
	a.mu.Lock()
	defer a.mu.Unlock()
	return a.set
}

func (a *App) change(f func(s *Settings)) {
	a.mu.Lock()
	f(&a.set)
	a.set.fix()
	s := a.set
	a.mu.Unlock()
	s.save()
}

func run(args []string) int {
	fs := flag.NewFlagSet("fluxflow", flag.ContinueOnError)
	capture := fs.String("capture", "", "force a capture method: sck or legacy (for troubleshooting)")
	if err := fs.Parse(args); err != nil {
		return 2
	}

	fmt.Printf("\nFluxFlow for Mac %s · Made by Nefeli\n", appVersion)
	fmt.Println("Anti-AFK and Auto-fish for Everveil. It only looks at the screen and presses keys.")
	fmt.Println()

	p, err := newPlatform(*capture)
	if err != nil {
		fmt.Println("Can't start:", err)
		return 1
	}
	a := &App{p: p, set: loadSettings()}
	a.checkPermissions()
	if w, ok := p.Roblox(); ok {
		fmt.Printf("Roblox found: window %.0fx%.0f points.\n", w.Bounds.W, w.Bounds.H)
	} else {
		fmt.Println("Roblox is not open yet. That's fine: start it whenever you like.")
	}
	fmt.Println()
	a.help()

	quit := make(chan struct{})
	var once sync.Once
	stop := func() { once.Do(func() { close(quit) }) }

	sig := make(chan os.Signal, 1)
	signal.Notify(sig, os.Interrupt, syscall.SIGTERM, syscall.SIGHUP)
	go func() { <-sig; stop() }()

	lines := make(chan string)
	go func() {
		sc := bufio.NewScanner(os.Stdin)
		for sc.Scan() {
			lines <- sc.Text()
		}
		stop() // stdin closed
	}()

	for {
		select {
		case <-quit:
			a.shutdown()
			return 0
		case line := <-lines:
			if !a.command(strings.TrimSpace(line)) {
				a.shutdown()
				return 0
			}
		}
	}
}

func (a *App) checkPermissions() {
	capOK, keysOK := a.p.CanCapture(), a.p.CanSendKeys()
	if capOK && keysOK {
		fmt.Println("Permissions: OK (Screen Recording and Accessibility).")
		return
	}
	a.p.AskForPermissions()
	fmt.Println("FluxFlow needs two permissions for the Terminal app (macOS may have just asked you):")
	if !capOK {
		fmt.Println("  - Screen Recording: System Settings > Privacy & Security > Screen Recording")
		fmt.Println("    (on newer macOS it is called \"Screen & System Audio Recording\"). Turn on Terminal.")
	}
	if !keysOK {
		fmt.Println("  - Accessibility: System Settings > Privacy & Security > Accessibility. Turn on Terminal.")
	}
	fmt.Println("  Then quit Terminal completely (Cmd+Q) and start FluxFlow again. macOS only applies it after a restart.")
	fmt.Println()
}

func (a *App) help() {
	s := a.cfg()
	onOff := func(b bool) string {
		if b {
			return "on"
		}
		return "off"
	}
	fmt.Println("Type a letter and press Enter:")
	fmt.Printf("  f   Auto-fish on/off                     (now %s)\n", onOff(a.fishStop != nil))
	fmt.Printf("  c   Auto-cast on/off                     (now %s)  presses the cast key when the \"Cast\" prompt shows\n", onOff(s.AutoCast))
	fmt.Printf("  r   reel key E or B                      (now %s)\n", s.ReelKey)
	fmt.Printf("  k   cast key E or B                      (now %s)\n", s.CastKey)
	fmt.Printf("  + / -   aim more / less ahead of the fish (now %d ms; + if presses land late, - if early)\n", s.LeadMs)
	fmt.Printf("  a   Anti-AFK on/off                      (now %s)\n", onOff(a.afkStop != nil))
	fmt.Printf("  m   Anti-AFK minutes, e.g. \"m 5\"         (now every %d min)\n", s.AfkMinutes)
	fmt.Printf("  s   Anti-AFK may bring Roblox to the front for a moment (now %s)\n", onOff(s.AfkSwitch))
	fmt.Println("  t   test: saves a picture of what FluxFlow sees, next to this program")
	fmt.Println("  i   status      h   this help      q   quit")
	fmt.Println("Auto-fish only works while Roblox is the app in front. To stop it, click this Terminal window (it pauses at once).")
	fmt.Println()
}

// command runs one typed command. Returns false to quit.
func (a *App) command(line string) bool {
	if line == "" {
		return true
	}
	switch strings.ToLower(line[:1]) {
	case "f":
		a.toggleFish()
	case "a":
		a.toggleAfk()
	case "c":
		a.change(func(s *Settings) { s.AutoCast = !s.AutoCast })
		if a.cfg().AutoCast {
			logLine("Auto-cast is on: it presses " + a.cfg().CastKey + " when the \"Cast\" prompt is on screen. Only use it at your fishing spot.")
		} else {
			logLine("Auto-cast is off.")
		}
	case "r":
		a.change(func(s *Settings) { s.ReelKey = flipKey(s.ReelKey) })
		logLine("Reel key: " + a.cfg().ReelKey)
	case "k":
		a.change(func(s *Settings) { s.CastKey = flipKey(s.CastKey) })
		logLine("Cast key: " + a.cfg().CastKey)
	case "+", "=":
		a.change(func(s *Settings) { s.LeadMs += 10 })
		logLine(fmt.Sprintf("Aiming %d ms ahead of the fish (helps if presses land too late).", a.cfg().LeadMs))
	case "-":
		a.change(func(s *Settings) { s.LeadMs -= 10 })
		logLine(fmt.Sprintf("Aiming %d ms ahead of the fish (helps if presses land too early).", a.cfg().LeadMs))
	case "m":
		n, err := strconv.Atoi(strings.TrimSpace(line[1:]))
		if err != nil || n < 1 || n > 15 {
			logLine("Type m and a number of minutes from 1 to 15, for example: m 5")
			break
		}
		a.change(func(s *Settings) { s.AfkMinutes = n })
		logLine(fmt.Sprintf("Anti-AFK presses at least every %d min.", n))
	case "s":
		a.change(func(s *Settings) { s.AfkSwitch = !s.AfkSwitch })
		if a.cfg().AfkSwitch {
			logLine("Anti-AFK may bring Roblox to the front for a moment when it is in the background.")
		} else {
			logLine("Anti-AFK only presses while Roblox is the app in front.")
		}
	case "t":
		a.testReport()
	case "i":
		a.status()
	case "h", "?":
		a.help()
	case "q":
		return false
	default:
		logLine("Unknown command. Type h for help.")
	}
	return true
}

func flipKey(k string) string {
	if k == "E" {
		return "B"
	}
	return "E"
}

func (a *App) toggleFish() {
	if a.fishStop != nil {
		close(a.fishStop)
		a.fishStop = nil
		logLine(fmt.Sprintf("Auto-fish is off (%d reels, %d casts).", a.fisher.Reels.Load(), a.fisher.Casts.Load()))
		return
	}
	if !a.p.CanSendKeys() {
		logLine("Warning: Terminal is not allowed to press keys yet (Accessibility). See the permission notes above.")
	}
	a.fishStop = make(chan struct{})
	a.fisher = &Fisher{P: a.p, Cfg: a.cfg, Log: logLine, GrabMu: &a.grabMu, OnKey: func(t time.Time) {
		if a.afk != nil {
			a.afk.NoteInput(t)
		}
	}}
	go a.fisher.Run(a.fishStop)
	logLine("Auto-fish is on. Click into Roblox. It presses " + a.cfg().ReelKey + " when the fish is in the gold zone.")
}

func (a *App) toggleAfk() {
	if a.afkStop != nil {
		close(a.afkStop)
		a.afkStop = nil
		logLine("Anti-AFK is off.")
		return
	}
	if !a.p.CanSendKeys() {
		logLine("Warning: Terminal is not allowed to press keys yet (Accessibility). See the permission notes above.")
	}
	a.afkStop = make(chan struct{})
	a.afk = &AntiAfk{P: a.p, Cfg: a.cfg, Log: logLine}
	go a.afk.Run(a.afkStop, 2*time.Second)
	logLine(fmt.Sprintf("Anti-AFK is on: Roblox gets a jump at least every %d min while you're away.", a.cfg().AfkMinutes))
}

func (a *App) status() {
	s := a.cfg()
	fmt.Println(a.p.Info())
	if a.fisher != nil {
		fmt.Printf("Auto-fish: %d reels, %d casts so far.\n", a.fisher.Reels.Load(), a.fisher.Casts.Load())
	}
	if a.afk != nil {
		fmt.Printf("Anti-AFK: %d jumps so far.\n", a.afk.Presses.Load())
	}
	if w, ok := a.p.Roblox(); ok {
		fmt.Printf("Roblox: window %.0fx%.0f points at %.0f,%.0f, %s.\n", w.Bounds.W, w.Bounds.H, w.Bounds.X, w.Bounds.Y,
			map[bool]string{true: "in front", false: "not in front"}[w.OnScreen && a.p.FrontPID() == w.PID])
	} else {
		fmt.Println("Roblox: not open.")
	}
	fmt.Printf("Settings: reel %s, cast %s, auto-cast %v, aim %d ms, Anti-AFK every %d min, may switch apps %v.\n",
		s.ReelKey, s.CastKey, s.AutoCast, s.LeadMs, s.AfkMinutes, s.AfkSwitch)
}

func (a *App) shutdown() {
	if a.fishStop != nil {
		close(a.fishStop)
		a.fishStop = nil
	}
	if a.afkStop != nil {
		close(a.afkStop)
		a.afkStop = nil
	}
	a.p.StopCapture()
	a.cfg().save()
	fmt.Println("Bye.")
}
