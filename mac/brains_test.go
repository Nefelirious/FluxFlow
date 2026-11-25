package main

import (
	"math"
	"math/rand"
	"testing"
	"time"
)

var t0 = time.Date(2026, 11, 25, 12, 0, 0, 0, time.UTC)

func ms(v float64) time.Duration { return time.Duration(v * float64(time.Millisecond)) }

// fishPath: a fish bouncing between 20 and 420 at the given speed (px per ms), changing direction now and then.
type fishPath struct {
	rng        *rand.Rand
	x, v       float64
	lastT      float64
	speed      float64
	nextChange float64
}

func (p *fishPath) at(tms float64) float64 {
	for p.lastT < tms {
		step := math.Min(1, tms-p.lastT)
		p.x += p.v * step
		if p.x < 20 || p.x > 420 {
			p.v = -p.v
		}
		if p.lastT >= p.nextChange {
			p.v = -p.v
			p.nextChange = p.lastT + 300 + p.rng.Float64()*900
		}
		p.lastT += step
	}
	return p.x
}

// Simulates the whole chain: a frame shows the fish at capture time, the reading is ready a bit later, the key
// press reaches the game a bit after that. A press is good if the fish is in the zone when the game sees it.
func simulateReel(t *testing.T, speed float64, seed int64, zoneW int, lagMs, leadMs float64) (presses, hits int) {
	rng := rand.New(rand.NewSource(seed))
	fish := &fishPath{rng: rng, x: 50, v: speed, speed: speed, nextChange: 500}
	brain := NewReelBrain(leadMs)
	zl, zr := 250, 250+zoneW
	var lastPress float64 = -1e9
	for tc := 0.0; tc < 60000; tc += 16.7 {
		fx := fish.at(tc)
		ready := tc + 8 + rng.Float64()*14 // capture + reading delay
		if brain.Observe(t0.Add(ms(tc)), t0.Add(ms(ready)), zl, zr, fx, true) {
			if ready-lastPress < 249 {
				t.Fatalf("two presses %.0f ms apart", ready-lastPress)
			}
			lastPress = ready
			presses++
			arrive := ready + lagMs - 10 + rng.Float64()*20 // the key press travels to the game
			if x := fish.at(arrive); x >= float64(zl) && x <= float64(zr) {
				hits++
			}
		}
	}
	return
}

func TestReelHitsMovingFish(t *testing.T) {
	for _, speed := range []float64{0.2, 0.45, 0.7} {
		presses, hits := simulateReel(t, speed, 1, 85, 40, 40)
		t.Logf("speed %.0f px/s: %d of %d presses hit", speed*1000, hits, presses)
		if presses < 15 || float64(hits) < 0.9*float64(presses) {
			t.Errorf("speed %.0f px/s: %d of %d presses hit", speed*1000, hits, presses)
		}
	}
}

// A narrow zone and a slow key path: here pressing only when the fish is already in the zone would land too late.
func TestReelAimsAheadOnNarrowZone(t *testing.T) {
	for _, speed := range []float64{0.45, 0.7} {
		presses, hits := simulateReel(t, speed, 2, 50, 70, 70)
		t.Logf("narrow zone, speed %.0f px/s: %d of %d presses hit", speed*1000, hits, presses)
		if presses < 15 || float64(hits) < 0.85*float64(presses) {
			t.Errorf("narrow zone, speed %.0f px/s: %d of %d presses hit", speed*1000, hits, presses)
		}
	}
}

func TestReelNoPressWhileFishOutside(t *testing.T) {
	brain := NewReelBrain(40)
	for i := 0; i < 200; i++ {
		ft := t0.Add(time.Duration(i) * 16 * time.Millisecond)
		if brain.Observe(ft, ft.Add(10*time.Millisecond), 250, 335, 100, true) {
			t.Fatal("pressed while the fish was far from the zone")
		}
	}
}

func TestReelWaitsAfterPressWhenFishStaysInZone(t *testing.T) {
	brain := NewReelBrain(40)
	n := 0
	for i := 0; i < 250; i++ { // 4 seconds with the fish parked in the zone
		ft := t0.Add(time.Duration(i) * 16 * time.Millisecond)
		if brain.Observe(ft, ft.Add(10*time.Millisecond), 250, 335, 290, true) {
			n++
		}
	}
	if n < 2 || n > 3 {
		t.Fatalf("%d presses in 4 s with the fish parked in the zone; want one every 1.5 s", n)
	}
}

func TestReelSameFrameTwiceIsIgnored(t *testing.T) {
	brain := NewReelBrain(40)
	ft := t0
	if !brain.Observe(ft, ft, 250, 335, 290, true) {
		t.Fatal("first look at a fish in the zone should press")
	}
	brain2 := NewReelBrain(40)
	brain2.Observe(ft, ft, 250, 335, 100, true)
	brain2.Observe(ft, ft.Add(5*time.Millisecond), 250, 335, 100, true) // the same picture again
	if v := brain2.Velocity(); v != 0 {
		t.Fatalf("the same picture twice gave speed %v", v)
	}
}

func TestReelNoFishNoPress(t *testing.T) {
	brain := NewReelBrain(40)
	if brain.Observe(t0, t0, 250, 335, 0, false) {
		t.Fatal("pressed without a fish")
	}
}

// ------------------------------------------------------------------------------------------- Anti-AFK

func TestAfkNothingWhileYouPlay(t *testing.T) {
	a := NewAfkBrain(5 * time.Minute)
	now := t0
	for i := 0; i < 40; i++ { // 20 minutes of playing
		now = now.Add(30 * time.Second)
		if act := a.Decide(now, true, true, 2*time.Second, true); act != AfkNone {
			t.Fatalf("acted (%v) while you were playing", act)
		}
	}
}

func TestAfkPressesWhenRobloxInFrontAndIdle(t *testing.T) {
	a := NewAfkBrain(5 * time.Minute)
	a.Decide(t0, true, true, time.Hour, true)
	if act := a.Decide(t0.Add(3*time.Minute), true, true, time.Hour, true); act != AfkNone {
		t.Fatalf("acted too early: %v", act)
	}
	if act := a.Decide(t0.Add(5*time.Minute), true, true, time.Hour, true); act != AfkPressHere {
		t.Fatalf("got %v, want a press", act)
	}
	a.Done(t0.Add(5*time.Minute), true)
	if act := a.Decide(t0.Add(6*time.Minute), true, true, time.Hour, true); act != AfkNone {
		t.Fatalf("pressed again right after a press: %v", act)
	}
}

func TestAfkSwitchesWhenRobloxInBackground(t *testing.T) {
	a := NewAfkBrain(5 * time.Minute)
	a.Decide(t0, true, false, time.Hour, true)
	if act := a.Decide(t0.Add(5*time.Minute), true, false, time.Hour, true); act != AfkSwitchAndPress {
		t.Fatalf("got %v, want switch and press", act)
	}
	b := NewAfkBrain(5 * time.Minute)
	b.Decide(t0, true, false, time.Hour, false)
	if act := b.Decide(t0.Add(5*time.Minute), true, false, time.Hour, false); act != AfkCannotSwitch {
		t.Fatalf("got %v, want 'cannot switch' when switching is off", act)
	}
}

func TestAfkWaitsWhileYouUseAnotherAppUnlessUrgent(t *testing.T) {
	a := NewAfkBrain(5 * time.Minute)
	a.Decide(t0, true, false, time.Hour, true)
	if act := a.Decide(t0.Add(6*time.Minute), true, false, 2*time.Second, true); act != AfkNone {
		t.Fatalf("switched while you were typing: %v", act)
	}
	if act := a.Decide(t0.Add(15*time.Minute), true, false, 2*time.Second, true); act != AfkSwitchAndPress {
		t.Fatalf("after 15 minutes it must go ahead anyway, got %v", act)
	}
}

func TestAfkRetriesLaterAfterFailure(t *testing.T) {
	a := NewAfkBrain(5 * time.Minute)
	a.Decide(t0, true, false, time.Hour, true)
	now := t0.Add(5 * time.Minute)
	if a.Decide(now, true, false, time.Hour, true) != AfkSwitchAndPress {
		t.Fatal("expected a switch")
	}
	a.Done(now, false)
	if act := a.Decide(now.Add(10*time.Second), true, false, time.Hour, true); act != AfkNone {
		t.Fatalf("retried after 10 s: %v", act)
	}
	if act := a.Decide(now.Add(31*time.Second), true, false, time.Hour, true); act != AfkSwitchAndPress {
		t.Fatalf("did not retry after 30 s: %v", act)
	}
}

func TestAfkFishingKeysCount(t *testing.T) {
	a := NewAfkBrain(5 * time.Minute)
	a.Decide(t0, true, true, time.Hour, true)
	a.NoteInput(t0.Add(4 * time.Minute)) // Auto-fish pressed a key in Roblox
	if act := a.Decide(t0.Add(6*time.Minute), true, true, time.Hour, true); act != AfkNone {
		t.Fatalf("pressed although Auto-fish just did: %v", act)
	}
}

func TestAfkRobloxNotRunning(t *testing.T) {
	a := NewAfkBrain(5 * time.Minute)
	if act := a.Decide(t0.Add(time.Hour), false, false, time.Hour, true); act != AfkNone {
		t.Fatalf("got %v with Roblox closed", act)
	}
	// Roblox opened later: its idle clock starts then, not at the start of the program
	if act := a.Decide(t0.Add(time.Hour+time.Minute), true, false, time.Hour, true); act != AfkNone {
		t.Fatalf("got %v one minute after Roblox opened", act)
	}
}

// Pictures that come very close together (a fast Mac, a tiny capture area) must not make the speed estimate jumpy:
// the fish's measured position shakes by a pixel or so, which is a huge speed over a millisecond.
func TestReelSpeedStaysSaneWithRapidPictures(t *testing.T) {
	brain := NewReelBrain(40)
	rng := rand.New(rand.NewSource(3))
	worst := 0.0
	for i := 0; i < 2000; i++ { // a picture every 1 ms, fish at 0.45 px/ms, measured +-1 px
		tm := float64(i)
		x := 20 + 0.45*tm/4 + (rng.Float64()*2 - 1) // slow it down so it stays on the bar: 0.1125 px/ms
		ft := t0.Add(ms(tm))
		brain.Observe(ft, ft.Add(5*time.Millisecond), 900, 990, x, true)
		if i > 100 {
			worst = math.Max(worst, math.Abs(brain.Velocity()-0.1125))
		}
	}
	if worst > 0.05 {
		t.Fatalf("speed estimate off by up to %.3f px/ms (true speed 0.1125)", worst)
	}
}
