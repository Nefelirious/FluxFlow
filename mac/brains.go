package main

import "time"

// The decision parts of Auto-fish and Anti-AFK. They get what was seen and the time, and say what to do.
// They know nothing about macOS, so they are tested on any computer.

// ---------------------------------------------------------------------------------------------------- Auto-fish

// ReelBrain decides when to press the reel key during the minigame. Same rules as the Windows version:
// estimate how fast the fish moves, and press when the fish WILL be inside the gold zone by the time the key
// press reaches the game. After a press it waits until the fish leaves the zone (or 1.5 s) before pressing again.
type ReelBrain struct {
	LeadMs float64 // how far ahead to aim, for the time the key press needs to reach the game

	haveLast  bool
	lastX     float64
	lastT     time.Time
	velocity  float64 // pixels per millisecond, smoothed
	armed     bool
	rearmAt   time.Time
	nextPress time.Time
}

func NewReelBrain(leadMs float64) *ReelBrain {
	return &ReelBrain{LeadMs: leadMs, armed: true}
}

// Reset forgets the fish (call when the minigame is gone).
func (b *ReelBrain) Reset() {
	b.haveLast = false
	b.velocity = 0
	b.armed = true
}

// Velocity is the current speed estimate of the fish in pixels per millisecond.
func (b *ReelBrain) Velocity() float64 { return b.velocity }

// Observe takes one reading. frameTime is when the picture was taken, now is the time it was read (the delay in
// between is added to the aim). Returns true when the reel key should be pressed now.
func (b *ReelBrain) Observe(frameTime, now time.Time, zoneL, zoneR int, fishX float64, fishOK bool) bool {
	if !fishOK {
		return false
	}
	if b.haveLast && !frameTime.After(b.lastT) {
		return false // the same picture again: nothing new
	}
	// The speed is measured between pictures at least speedGap apart: the fish's measured position shakes by a
	// pixel or so, and over a millisecond that would look like a huge speed.
	switch dt := frameTime.Sub(b.lastT); {
	case !b.haveLast || dt >= 250*time.Millisecond:
		b.velocity = 0
		b.haveLast, b.lastX, b.lastT = true, fishX, frameTime
	case dt >= speedGap:
		instant := (fishX - b.lastX) / msOf(dt)
		b.velocity = 0.5*b.velocity + 0.5*instant
		b.lastX, b.lastT = fishX, frameTime
	}

	ahead := b.LeadMs + msOf(now.Sub(frameTime))
	predicted := fishX + b.velocity*ahead
	margin := max(3, 0.12*float64(zoneR-zoneL))
	inside := predicted >= float64(zoneL)+margin && predicted <= float64(zoneR)-margin

	if !inside || !now.Before(b.rearmAt) {
		b.armed = true
	}
	if inside && b.armed && !now.Before(b.nextPress) {
		b.armed = false
		b.rearmAt = now.Add(1500 * time.Millisecond)
		b.nextPress = now.Add(250 * time.Millisecond)
		return true
	}
	return false
}

const speedGap = 16 * time.Millisecond

func msOf(d time.Duration) float64 { return float64(d) / float64(time.Millisecond) }

// ---------------------------------------------------------------------------------------------------- Anti-AFK

// AfkAction is what Anti-AFK should do right now.
type AfkAction int

const (
	AfkNone           AfkAction = iota // nothing to do
	AfkPressHere                       // Roblox is in front: press the key
	AfkSwitchAndPress                  // bring Roblox to the front for a moment, press, go back
	AfkCannotSwitch                    // a press is due but Roblox is in the background and switching is off
)

func (a AfkAction) String() string {
	return [...]string{"nothing", "press", "switch and press", "cannot switch"}[a]
}

// AfkBrain keeps Roblox from kicking you for being idle (it does that after about 20 minutes without input).
// Same manners as the Windows version: it waits while you are using the computer, unless Roblox is getting close to
// the limit; a failed try is retried 30 seconds later, not every few seconds.
type AfkBrain struct {
	Interval time.Duration

	running   bool      // Roblox was running at the last look
	lastInput time.Time // last time Roblox got a key (from us, from Auto-fish, or from you playing)
	nextTry   time.Time
}

const (
	afkMustPressBy = 15 * time.Minute // never let Roblox go longer than this
	afkYouAreBusy  = 10 * time.Second // you used the computer this recently: wait
	afkYouPlay     = 5 * time.Second  // Roblox in front and you used it this recently: you are playing
	afkRetry       = 30 * time.Second
)

func NewAfkBrain(interval time.Duration) *AfkBrain { return &AfkBrain{Interval: interval} }

// NoteInput tells the brain Roblox just got a key press from somewhere else (Auto-fish).
func (a *AfkBrain) NoteInput(now time.Time) {
	if now.After(a.lastInput) {
		a.lastInput = now
	}
}

// Decide says what to do now. userIdle is how long ago you last touched the keyboard, mouse or trackpad.
func (a *AfkBrain) Decide(now time.Time, robloxRunning, robloxFront bool, userIdle time.Duration, allowSwitch bool) AfkAction {
	if !robloxRunning {
		a.running = false
		return AfkNone
	}
	if !a.running { // Roblox just appeared (or this is the first look): its idle clock starts now
		a.running = true
		a.NoteInput(now)
	}
	if robloxFront && userIdle < afkYouPlay {
		a.NoteInput(now) // you are playing
		return AfkNone
	}
	since := now.Sub(a.lastInput)
	if since < a.Interval || now.Before(a.nextTry) {
		return AfkNone
	}
	if userIdle < afkYouAreBusy && since < afkMustPressBy {
		return AfkNone // you're busy; check again in a few seconds
	}
	if robloxFront {
		return AfkPressHere
	}
	if !allowSwitch {
		return AfkCannotSwitch
	}
	return AfkSwitchAndPress
}

// Done reports how the press went.
func (a *AfkBrain) Done(now time.Time, ok bool) {
	if ok {
		a.NoteInput(now)
		a.nextTry = time.Time{}
	} else {
		a.nextTry = now.Add(afkRetry)
	}
}
