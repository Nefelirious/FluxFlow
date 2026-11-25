package main

import (
	"errors"
	"fmt"
	"sync"
	"sync/atomic"
	"time"
)

// The Auto-fish and Anti-AFK loops. They only talk to the computer through Platform, so they are tested with a
// pretend Mac (loops_test.go).

// searchArea is where the minigame bar can be: the lower middle of the Roblox window.
func searchArea(b Rect) Rect {
	return Rect{b.X + 0.15*b.W, b.Y + 0.45*b.H, 0.70 * b.W, 0.55*b.H - 8}
}

// promptArea is where the floating "Cast" prompt can be (same as the Windows version).
func promptArea(b Rect) Rect {
	return Rect{b.X + 0.15*b.W, b.Y + 0.10*b.H, 0.70 * b.W, 0.60 * b.H}
}

// ---------------------------------------------------------------------------------------------------- Auto-fish

type Fisher struct {
	P      Platform
	Cfg    func() Settings
	Log    func(string)
	OnKey  func(time.Time) // tells Anti-AFK that Roblox just got a key
	GrabMu *sync.Mutex     // shared with the test command, so they don't fight over the capture area

	Reels atomic.Int64
	Casts atomic.Int64
}

func (fz *Fisher) grab(r Rect) (*Frame, time.Time, error) {
	if fz.GrabMu != nil {
		fz.GrabMu.Lock()
		defer fz.GrabMu.Unlock()
	}
	return fz.P.Grab(r)
}

func (fz *Fisher) tap(k Key, hold time.Duration) error {
	err := fz.P.Tap(k, hold)
	if err == nil && fz.OnKey != nil {
		fz.OnKey(time.Now())
	}
	return err
}

// Run plays the minigame until stop is closed. It only acts while Roblox is the app in front.
func (fz *Fisher) Run(stop <-chan struct{}) {
	brain := NewReelBrain(40)
	var (
		bar        *Rect // the minigame bar on screen, once found
		win        Window
		front      bool
		nextLook   time.Time
		lastZone   time.Time
		nextPrompt time.Time
		nextCast   time.Time
		lastFrameT time.Time
		miss       int
		lastSaid   string
		lastPrompt string
	)
	say := func(s string) {
		if s != lastSaid {
			lastSaid = s
			fz.Log(s)
		}
	}
	sleep := func(d time.Duration) bool {
		select {
		case <-stop:
			return false
		case <-time.After(d):
			return true
		}
	}

	for {
		select {
		case <-stop:
			return
		default:
		}
		now := time.Now()
		if !now.Before(nextLook) {
			w, ok := fz.P.Roblox()
			win = w
			front = ok && w.OnScreen && fz.P.FrontPID() == w.PID
			nextLook = now.Add(300 * time.Millisecond)
			if !ok {
				say("Auto-fish is waiting: Roblox is not open.")
			} else if !front {
				say("Auto-fish is paused: Roblox is not the app in front. Click into Roblox to go on.")
			}
		}
		if !front {
			bar = nil
			brain.Reset()
			if !sleep(150 * time.Millisecond) {
				return
			}
			continue
		}
		cfg := fz.Cfg()
		brain.LeadMs = float64(cfg.LeadMs)

		// ---- no minigame known: look for it (and for the Cast prompt)
		if bar == nil {
			say("Auto-fish is watching for the fishing minigame.")
			fr, _, err := fz.grab(searchArea(win.Bounds))
			if err != nil {
				if !errors.Is(err, errNoPictureYet) {
					say("Auto-fish can't see the screen: " + err.Error())
					if !sleep(time.Second) {
						return
					}
				}
				continue
			}
			if r, ok := FindBar(fr); ok {
				bar = &Rect{fr.X0 + float64(r.X0), fr.Y0 + float64(r.Y0), float64(r.W()), float64(r.H())}
				miss = 0
				lastFrameT = time.Time{}
				brain.Reset()
				say(fmt.Sprintf("Minigame found (bar %dx%d).", r.W(), r.H()))
				continue
			}

			if cfg.AutoCast && now.Sub(lastZone) > 1500*time.Millisecond && !now.Before(nextPrompt) {
				nextPrompt = now.Add(350 * time.Millisecond)
				if pf, _, err := fz.grab(promptArea(win.Bounds)); err == nil {
					found, isCast, detail := FindCastPrompt(pf)
					state := "no prompt"
					if found && isCast {
						state = "Cast prompt: " + detail
					} else if found {
						state = "prompt, but not 'Cast' (line is out): " + detail
					}
					if state != lastPrompt {
						lastPrompt = state
						if found {
							fz.Log("Auto-cast sees a " + state)
						}
					}
					if isCast && !now.Before(nextCast) && fz.P.FrontPID() == win.PID {
						if err := fz.tap(keyByName(cfg.CastKey), 80*time.Millisecond); err != nil {
							say("Auto-cast can't press keys: " + err.Error())
						} else {
							n := fz.Casts.Add(1)
							nextCast = now.Add(8 * time.Second) // the prompt needs a moment to change to "Reel in"
							fz.Log(fmt.Sprintf("Cast #%d (key %s).", n, cfg.CastKey))
						}
					}
				}
			}
			if !sleep(40 * time.Millisecond) {
				return
			}
			continue
		}

		// ---- minigame on screen: read the bar as fast as pictures come
		fr, ft, err := fz.grab(Rect{bar.X - 2, bar.Y - 2, bar.W + 4, bar.H + 4})
		if err != nil {
			if !errors.Is(err, errNoPictureYet) {
				bar = nil
			}
			continue
		}
		if !ft.After(lastFrameT) {
			if !sleep(2 * time.Millisecond) {
				return
			}
			continue
		}
		lastFrameT = ft
		rd := ReadBar(fr, IRect{3, 4, fr.W - 3, fr.H - 4})
		if !rd.ZoneOK {
			if miss++; miss >= 8 {
				bar = nil
				brain.Reset()
				say("Minigame over.")
			}
			continue
		}
		miss = 0
		lastZone = time.Now()
		if brain.Observe(ft, time.Now(), rd.ZoneL, rd.ZoneR, rd.FishX, rd.FishOK) && fz.P.FrontPID() == win.PID {
			if err := fz.tap(keyByName(cfg.ReelKey), 50*time.Millisecond); err != nil {
				say("Auto-fish can't press keys: " + err.Error())
				continue
			}
			n := fz.Reels.Add(1)
			fz.Log(fmt.Sprintf("Reel #%d (fish %.0f, zone %d-%d, speed %.0f px/s).",
				n, rd.FishX, rd.ZoneL, rd.ZoneR, brain.Velocity()*1000))
		}
		if !sleep(4 * time.Millisecond) { // like the Windows version: steady timing without using a whole CPU core
			return
		}
	}
}

// ---------------------------------------------------------------------------------------------------- Anti-AFK

type AntiAfk struct {
	P   Platform
	Cfg func() Settings
	Log func(string)

	mu       sync.Mutex
	brain    *AfkBrain
	lastWarn time.Time
	Presses  atomic.Int64
}

// NoteInput tells Anti-AFK that Roblox just got a key from Auto-fish.
func (a *AntiAfk) NoteInput(t time.Time) {
	a.mu.Lock()
	defer a.mu.Unlock()
	if a.brain != nil {
		a.brain.NoteInput(t)
	}
}

// Run checks every 2 seconds whether Roblox needs a key press, until stop is closed.
func (a *AntiAfk) Run(stop <-chan struct{}, every time.Duration) {
	a.mu.Lock()
	a.brain = NewAfkBrain(time.Duration(a.Cfg().AfkMinutes) * time.Minute)
	a.mu.Unlock()
	tick := time.NewTicker(every)
	defer tick.Stop()
	for {
		select {
		case <-stop:
			return
		case <-tick.C:
		}
		cfg := a.Cfg()
		w, ok := a.P.Roblox()
		frontPID := a.P.FrontPID()
		front := ok && w.OnScreen && frontPID == w.PID
		now := time.Now()

		a.mu.Lock()
		a.brain.Interval = time.Duration(cfg.AfkMinutes) * time.Minute
		act := a.brain.Decide(now, ok, front, a.P.UserIdle(), cfg.AfkSwitch)
		a.mu.Unlock()

		switch act {
		case AfkPressHere:
			err := a.P.Tap(KeySpace, 120*time.Millisecond)
			a.done(err == nil, "a jump", err)
		case AfkSwitchAndPress:
			err := a.switchAndPress(w, frontPID)
			a.done(err == nil, "a jump (Roblox was brought to the front for a moment)", err)
		case AfkCannotSwitch:
			if now.Sub(a.lastWarn) > 5*time.Minute {
				a.lastWarn = now
				a.Log("Anti-AFK: Roblox is in the background, and bringing it to the front is switched off (s). It will be kicked after about 20 minutes unless you click into it.")
			}
		}
	}
}

func (a *AntiAfk) done(ok bool, what string, err error) {
	a.mu.Lock()
	a.brain.Done(time.Now(), ok)
	a.mu.Unlock()
	if ok {
		a.Presses.Add(1)
		a.Log(fmt.Sprintf("Anti-AFK %s: sent %s.", time.Now().Format("15:04"), what))
	} else {
		a.Log("Anti-AFK couldn't press: " + err.Error() + ". Trying again in 30 seconds.")
	}
}

// switchAndPress brings Roblox to the front, jumps, and gives you your app back.
func (a *AntiAfk) switchAndPress(w Window, prev int) error {
	if err := a.P.Activate(w.PID); err != nil {
		return err
	}
	deadline := time.Now().Add(3 * time.Second) // a full-screen game slides in from its own Space first
	for a.P.FrontPID() != w.PID {
		if time.Now().After(deadline) {
			return errors.New("Roblox didn't come to the front")
		}
		time.Sleep(100 * time.Millisecond)
	}
	time.Sleep(500 * time.Millisecond) // let the game notice it has focus
	err := a.P.Tap(KeySpace, 120*time.Millisecond)
	time.Sleep(300 * time.Millisecond)
	if prev != 0 && prev != w.PID {
		_ = a.P.Activate(prev)
	}
	return err
}
