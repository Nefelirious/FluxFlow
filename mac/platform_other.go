//go:build !darwin

package main

import (
	"errors"
	"time"
)

// A stand-in for systems other than macOS: FluxFlow for Mac only works on a Mac, but the logic is tested anywhere.

var errNotMac = errors.New("this program only works on a Mac")

type otherPlatform struct{}

func newPlatform(forceCapture string) (Platform, error) { return nil, errNotMac }

func runMainLoop() { select {} }

func (otherPlatform) FrontPID() int                        { return 0 }
func (otherPlatform) Roblox() (Window, bool)               { return Window{}, false }
func (otherPlatform) Grab(Rect) (*Frame, time.Time, error) { return nil, time.Time{}, errNotMac }
func (otherPlatform) Tap(Key, time.Duration) error         { return errNotMac }
func (otherPlatform) UserIdle() time.Duration              { return 0 }
func (otherPlatform) Activate(int) error                   { return errNotMac }
func (otherPlatform) CanCapture() bool                     { return false }
func (otherPlatform) CanSendKeys() bool                    { return false }
func (otherPlatform) AskForPermissions()                   {}
func (otherPlatform) Info() string                         { return "not a Mac" }
func (otherPlatform) StopCapture()                         {}
