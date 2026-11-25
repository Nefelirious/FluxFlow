package main

import (
	"errors"
	"time"
)

// errNoPictureYet means "try again in a moment" (a new area was asked for and no picture of it has arrived yet).
// It is not a reason to switch capture methods.
var errNoPictureYet = errors.New("no picture yet")

// Rect is an area of the screen in macOS points (global coordinates: x to the right, y down from the top of the
// main display).
type Rect struct{ X, Y, W, H float64 }

// Window is a Roblox window as macOS reports it.
type Window struct {
	PID      int
	Owner    string
	Bounds   Rect
	OnScreen bool // visible right now (false when it is in another Space or minimised)
}

// Key is a Mac keyboard key code (the position on the keyboard, the same on every layout).
type Key uint16

const (
	KeyE     Key = 14
	KeyB     Key = 11
	KeySpace Key = 49
)

func keyByName(name string) Key {
	if name == "B" {
		return KeyB
	}
	return KeyE
}

// Platform is everything FluxFlow needs from the computer. The macOS version is in mac_darwin.go; on other systems
// there is a stand-in so the rest can be built and tested anywhere.
type Platform interface {
	// FrontPID is the process of the app whose window is in front (0 if unknown).
	FrontPID() int
	// Roblox finds Roblox's main window. ok is false when Roblox isn't running.
	Roblox() (w Window, ok bool)
	// Grab takes a picture of an area of the screen at point scale, and says when it was taken.
	Grab(r Rect) (*Frame, time.Time, error)
	// Tap presses and releases a key in the app that is in front.
	Tap(k Key, hold time.Duration) error
	// UserIdle is how long ago the keyboard, mouse or trackpad was last used.
	UserIdle() time.Duration
	// Activate brings an app to the front.
	Activate(pid int) error

	CanCapture() bool  // Screen Recording permission
	CanSendKeys() bool // Accessibility permission
	AskForPermissions()
	Info() string // macOS version and how the screen is captured, for the test report
	StopCapture()
}
