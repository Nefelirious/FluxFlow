package main

import (
	"math"
	"sync"
	"testing"
	"time"
)

// fakeMac is a pretend Mac with a Roblox window at (0,0), 1470x956 points, that draws the fishing minigame (and/or
// a prompt box) into the pictures it hands out, with the fish moving in real time.
type fakeMac struct {
	mu        sync.Mutex
	win       Window
	frontPID  int
	idle      time.Duration
	start     time.Time
	minigame  bool
	bar       IRect // where the bar is in the window
	zl, zr    int   // the zone, relative to the bar's left edge
	speed     float64
	prompt    string // "", "cast" or "reel"
	taps      []tapRec
	activated []int
}

type tapRec struct {
	key Key
	at  time.Time
	hit bool
}

func newFakeMac() *fakeMac {
	return &fakeMac{
		win:      Window{PID: 42, Owner: "Roblox", Bounds: Rect{0, 0, 1470, 956}, OnScreen: true},
		frontPID: 42,
		idle:     time.Hour,
		start:    time.Now(),
		bar:      IRect{515, 677, 955, 711},
		zl:       200, zr: 285,
		speed: 0.45,
	}
}

// fishAt: bar-relative position of the fish, bouncing between 30 and 410.
func (f *fakeMac) fishAt(t time.Time) float64 {
	d := float64(t.Sub(f.start).Milliseconds()) * f.speed
	span := 380.0
	p := math.Mod(d, 2*span)
	if p > span {
		p = 2*span - p
	}
	return 30 + p
}

func (f *fakeMac) FrontPID() int { f.mu.Lock(); defer f.mu.Unlock(); return f.frontPID }
func (f *fakeMac) Roblox() (Window, bool) {
	f.mu.Lock()
	defer f.mu.Unlock()
	return f.win, true
}
func (f *fakeMac) UserIdle() time.Duration { return f.idle }
func (f *fakeMac) Activate(pid int) error {
	f.mu.Lock()
	defer f.mu.Unlock()
	f.activated = append(f.activated, pid)
	f.frontPID = pid
	return nil
}
func (f *fakeMac) CanCapture() bool   { return true }
func (f *fakeMac) CanSendKeys() bool  { return true }
func (f *fakeMac) AskForPermissions() {}
func (f *fakeMac) Info() string       { return "fake" }
func (f *fakeMac) StopCapture()       {}

func (f *fakeMac) Tap(k Key, hold time.Duration) error {
	at := time.Now()
	x := f.fishAt(at.Add(40 * time.Millisecond)) // where the fish is when the game sees the key
	f.mu.Lock()
	f.taps = append(f.taps, tapRec{k, at, x >= float64(f.zl) && x <= float64(f.zr)})
	f.mu.Unlock()
	return nil
}

func (f *fakeMac) Grab(r Rect) (*Frame, time.Time, error) {
	now := time.Now()
	fr := NewFrame(int(r.W), int(r.H))
	fr.X0, fr.Y0 = r.X, r.Y
	put := func(gx, gy, cr, cg, cb int) { fr.Set(gx-int(r.X), gy-int(r.Y), cr, cg, cb) }
	for y := 0; y < fr.H; y++ { // dark grey panel everywhere
		for x := 0; x < fr.W; x++ {
			fr.Set(x, y, 37, 34, 44)
		}
	}
	f.mu.Lock()
	minigame, bar, zl, zr, prompt := f.minigame, f.bar, f.zl, f.zr, f.prompt
	f.mu.Unlock()
	if minigame {
		fx := float64(bar.X0) + f.fishAt(now)
		for y := bar.Y0; y < bar.Y1; y++ {
			for x := bar.X0; x < bar.X1; x++ {
				put(x, y, 7, 36, 62)
				if x-bar.X0 >= zl && x-bar.X0 < zr {
					put(x, y, 187, 162, 83)
				}
				if math.Abs(float64(x)-fx) <= 14 && y > bar.Y0+6 && y < bar.Y1-6 {
					put(x, y, 217, 120, 40)
				}
			}
		}
	}
	if prompt != "" { // a gold-framed box 200x70 at (600,300) with a white title block
		bx, by, bw, bh := 600, 300, 200, 70
		for x := bx; x < bx+bw; x++ {
			put(x, by, 200, 165, 90)
			put(x, by+bh, 200, 165, 90)
			for y := by + 1; y < by+bh; y++ {
				put(x, y, 25, 25, 30)
			}
		}
		ratio := 0.53
		if prompt == "reel" {
			ratio = 0.85
		}
		tx := bx + bw*22/100 + 5
		for x := tx; x < tx+int(ratio*float64(bh)); x++ {
			for y := by + bh/4; y < by+bh*45/100; y++ {
				put(x, y, 240, 235, 225)
			}
		}
	}
	return fr, now, nil
}

func (f *fakeMac) tapsOf(k Key) (n, hits int) {
	f.mu.Lock()
	defer f.mu.Unlock()
	for _, t := range f.taps {
		if t.key == k {
			n++
			if t.hit {
				hits++
			}
		}
	}
	return
}

func runFisher(t *testing.T, mac *fakeMac, cfg Settings, d time.Duration) *Fisher {
	t.Helper()
	fz := &Fisher{P: mac, Cfg: func() Settings { return cfg }, Log: func(s string) { t.Log(s) }, GrabMu: &sync.Mutex{}}
	stop := make(chan struct{})
	done := make(chan struct{})
	go func() { fz.Run(stop); close(done) }()
	time.Sleep(d)
	close(stop)
	<-done
	return fz
}

func TestFisherFindsMinigameAndReels(t *testing.T) {
	mac := newFakeMac()
	mac.minigame = true
	fz := runFisher(t, mac, defaultSettings(), 3*time.Second)
	n, hits := mac.tapsOf(KeyE)
	t.Logf("%d reels, %d hit", n, hits)
	if n < 3 || float64(hits) < 0.8*float64(n) {
		t.Fatalf("%d reels, %d hit", n, hits)
	}
	if fz.Reels.Load() != int64(n) {
		t.Fatalf("counted %d reels, pressed %d", fz.Reels.Load(), n)
	}
}

func TestFisherUsesChosenReelKey(t *testing.T) {
	mac := newFakeMac()
	mac.minigame = true
	cfg := defaultSettings()
	cfg.ReelKey = "B"
	runFisher(t, mac, cfg, 1500*time.Millisecond)
	if n, _ := mac.tapsOf(KeyB); n == 0 {
		t.Fatal("no B presses")
	}
	if n, _ := mac.tapsOf(KeyE); n != 0 {
		t.Fatalf("%d E presses although the reel key is B", n)
	}
}

func TestFisherDoesNothingWhenRobloxNotInFront(t *testing.T) {
	mac := newFakeMac()
	mac.minigame = true
	mac.frontPID = 7 // another app
	runFisher(t, mac, defaultSettings(), 1500*time.Millisecond)
	if len(mac.taps) != 0 {
		t.Fatalf("%d key presses while Roblox was in the background", len(mac.taps))
	}
}

func TestFisherCastsOnlyOnCastPrompt(t *testing.T) {
	mac := newFakeMac()
	mac.prompt = "cast"
	cfg := defaultSettings()
	cfg.AutoCast = true
	fz := runFisher(t, mac, cfg, 1500*time.Millisecond)
	if fz.Casts.Load() != 1 {
		t.Fatalf("%d casts on a Cast prompt in 1.5 s, want 1", fz.Casts.Load())
	}

	mac2 := newFakeMac()
	mac2.prompt = "reel"
	fz2 := runFisher(t, mac2, cfg, 1500*time.Millisecond)
	if fz2.Casts.Load() != 0 || len(mac2.taps) != 0 {
		t.Fatalf("cast on a 'Reel in' prompt (%d presses)", len(mac2.taps))
	}

	mac3 := newFakeMac()
	mac3.prompt = "cast"
	fz3 := runFisher(t, mac3, defaultSettings(), time.Second) // auto-cast off
	if fz3.Casts.Load() != 0 {
		t.Fatal("cast although auto-cast is off")
	}
}

func TestAntiAfkSwitchesToRobloxAndBack(t *testing.T) {
	mac := newFakeMac()
	mac.frontPID = 7
	a := &AntiAfk{P: mac, Cfg: defaultSettings, Log: func(s string) { t.Log(s) }}
	if err := a.switchAndPress(mac.win, 7); err != nil {
		t.Fatal(err)
	}
	if len(mac.activated) != 2 || mac.activated[0] != 42 || mac.activated[1] != 7 {
		t.Fatalf("switched %v, want Roblox (42) then back to 7", mac.activated)
	}
	if n, _ := mac.tapsOf(KeySpace); n != 1 {
		t.Fatalf("%d jumps, want 1", n)
	}
}

func TestAntiAfkLoopPressesWhenDue(t *testing.T) {
	mac := newFakeMac()
	cfg := defaultSettings()
	cfg.AfkMinutes = 1
	a := &AntiAfk{P: mac, Cfg: func() Settings { return cfg }, Log: func(s string) { t.Log(s) }}
	stop := make(chan struct{})
	done := make(chan struct{})
	go func() { a.Run(stop, 20*time.Millisecond); close(done) }()
	time.Sleep(100 * time.Millisecond)
	a.mu.Lock()
	a.brain.lastInput = time.Now().Add(-2 * time.Minute) // pretend 2 minutes passed without input
	a.mu.Unlock()
	time.Sleep(150 * time.Millisecond)
	close(stop)
	<-done
	if n, _ := mac.tapsOf(KeySpace); n != 1 {
		t.Fatalf("%d jumps, want 1", n)
	}
}
