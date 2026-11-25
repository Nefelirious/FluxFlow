//go:build darwin

package main

// The macOS side: finding the Roblox window, pressing keys, permissions. Everything is called through Apple's own
// system libraries (CoreGraphics, CoreFoundation, AppKit) with the purego library, so no developer tools are needed
// to build or run it. Screen capture is in capture_darwin.go.

import (
	"errors"
	"fmt"
	"os/exec"
	"strconv"
	"strings"
	"structs"
	"sync"
	"time"
	"unsafe"

	"github.com/ebitengine/purego"
	"github.com/ebitengine/purego/objc"
)

type cgPoint struct {
	_    structs.HostLayout
	X, Y float64
}

type cgSize struct {
	_    structs.HostLayout
	W, H float64
}

type cgRect struct {
	_      structs.HostLayout
	Origin cgPoint
	Size   cgSize
}

func toCG(r Rect) cgRect {
	return cgRect{Origin: cgPoint{X: r.X, Y: r.Y}, Size: cgSize{W: r.W, H: r.H}}
}

func fromCG(r cgRect) Rect { return Rect{r.Origin.X, r.Origin.Y, r.Size.W, r.Size.H} }

const (
	cfUTF8                         = 0x08000100
	cfNumberSInt64                 = 4
	cfNumberDouble                 = 13
	windowListOnScreenOnly         = 1
	windowListExcludeDesktop       = 16
	eventTapHID                    = 0
	sourceStateCombinedSession     = 0
	sourceStateHIDSystem           = 1
	anyInputEvent                  = 0xFFFFFFFF
	nsUTF8                         = 4
	nsApplicationActivateIgnoreApp = 2
)

// ---- CoreFoundation
var (
	cfRelease                 func(uintptr)
	cfArrayGetCount           func(uintptr) int
	cfArrayGetValueAtIndex    func(uintptr, int) uintptr
	cfDictionaryGetValue      func(uintptr, uintptr) uintptr
	cfNumberGetValue          func(uintptr, int, unsafe.Pointer) bool
	cfStringGetCString        func(uintptr, *byte, int, uint32) bool
	cfStringCreateWithCString func(uintptr, string, uint32) uintptr
	cfBooleanGetValue         func(uintptr) bool
	cfDataGetBytePtr          func(uintptr) unsafe.Pointer
	cfDataGetLength           func(uintptr) int
)

// ---- CoreGraphics
var (
	cgMainDisplayID                    func() uint32
	cgGetActiveDisplayList             func(uint32, *uint32, *uint32) int32
	cgDisplayBounds                    func(uint32) cgRect
	cgWindowListCopyWindowInfo         func(uint32, uint32) uintptr
	cgRectMakeWithDictionary           func(uintptr, *cgRect) bool
	cgEventSourceCreate                func(int32) uintptr
	cgEventCreateKeyboardEvent         func(uintptr, uint16, bool) uintptr
	cgEventSetFlags                    func(uintptr, uint64)
	cgEventPost                        func(uint32, uintptr)
	cgEventSourceSecondsSinceLastEvent func(int32, uint32) float64
	cgPreflightScreenCaptureAccess     func() bool
	cgRequestScreenCaptureAccess       func() bool
	axIsProcessTrusted                 func() bool
	axIsProcessTrustedWithOptions      func(uintptr) bool
)

var selCache sync.Map

// sel returns the Objective-C selector for a method name (cached: registering takes a global lock).
func sel(name string) objc.SEL {
	if s, ok := selCache.Load(name); ok {
		return s.(objc.SEL)
	}
	s := objc.RegisterName(name)
	selCache.Store(name, s)
	return s
}

func class(name string) objc.ID { return objc.ID(objc.GetClass(name)) }

// nsString makes an NSString.
func nsString(s string) objc.ID { return class("NSString").Send(sel("stringWithUTF8String:"), s) }

// goString reads an NSString.
func goString(s objc.ID) string {
	if s == 0 {
		return ""
	}
	n := objc.Send[uint](s, sel("lengthOfBytesUsingEncoding:"), uint(nsUTF8))
	p := objc.Send[*byte](s, sel("UTF8String"))
	if p == nil || n == 0 {
		return ""
	}
	return string(unsafe.Slice(p, n))
}

func openLib(path string) (uintptr, error) {
	return purego.Dlopen(path, purego.RTLD_NOW|purego.RTLD_GLOBAL)
}

// optionalFunc binds a function that may not exist on this macOS version. Returns false if it is missing.
func optionalFunc(fptr any, lib uintptr, name string) bool {
	addr, err := purego.Dlsym(lib, name)
	if err != nil || addr == 0 {
		return false
	}
	purego.RegisterFunc(fptr, addr)
	return true
}

var loadOnce sync.Once
var loadErr error

const (
	pathCF     = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation"
	pathCG     = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics"
	pathAS     = "/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices"
	pathAppKit = "/System/Library/Frameworks/AppKit.framework/AppKit"
)

func loadSystemLibraries() error {
	loadOnce.Do(func() {
		defer func() { // a missing system function would otherwise crash the program
			if r := recover(); r != nil {
				loadErr = fmt.Errorf("a macOS system function is missing: %v", r)
			}
		}()
		cf, err := openLib(pathCF)
		if err != nil {
			loadErr = fmt.Errorf("CoreFoundation: %w", err)
			return
		}
		cg, err := openLib(pathCG)
		if err != nil {
			loadErr = fmt.Errorf("CoreGraphics: %w", err)
			return
		}
		as, err := openLib(pathAS)
		if err != nil {
			loadErr = fmt.Errorf("ApplicationServices: %w", err)
			return
		}
		if _, err := openLib(pathAppKit); err != nil {
			loadErr = fmt.Errorf("AppKit: %w", err)
			return
		}

		purego.RegisterLibFunc(&cfRelease, cf, "CFRelease")
		purego.RegisterLibFunc(&cfArrayGetCount, cf, "CFArrayGetCount")
		purego.RegisterLibFunc(&cfArrayGetValueAtIndex, cf, "CFArrayGetValueAtIndex")
		purego.RegisterLibFunc(&cfDictionaryGetValue, cf, "CFDictionaryGetValue")
		purego.RegisterLibFunc(&cfNumberGetValue, cf, "CFNumberGetValue")
		purego.RegisterLibFunc(&cfStringGetCString, cf, "CFStringGetCString")
		purego.RegisterLibFunc(&cfStringCreateWithCString, cf, "CFStringCreateWithCString")
		purego.RegisterLibFunc(&cfBooleanGetValue, cf, "CFBooleanGetValue")
		purego.RegisterLibFunc(&cfDataGetBytePtr, cf, "CFDataGetBytePtr")
		purego.RegisterLibFunc(&cfDataGetLength, cf, "CFDataGetLength")

		purego.RegisterLibFunc(&cgMainDisplayID, cg, "CGMainDisplayID")
		purego.RegisterLibFunc(&cgGetActiveDisplayList, cg, "CGGetActiveDisplayList")
		purego.RegisterLibFunc(&cgDisplayBounds, cg, "CGDisplayBounds")
		purego.RegisterLibFunc(&cgWindowListCopyWindowInfo, cg, "CGWindowListCopyWindowInfo")
		purego.RegisterLibFunc(&cgRectMakeWithDictionary, cg, "CGRectMakeWithDictionaryRepresentation")
		purego.RegisterLibFunc(&cgEventSourceCreate, cg, "CGEventSourceCreate")
		purego.RegisterLibFunc(&cgEventCreateKeyboardEvent, cg, "CGEventCreateKeyboardEvent")
		purego.RegisterLibFunc(&cgEventSetFlags, cg, "CGEventSetFlags")
		purego.RegisterLibFunc(&cgEventPost, cg, "CGEventPost")
		purego.RegisterLibFunc(&cgEventSourceSecondsSinceLastEvent, cg, "CGEventSourceSecondsSinceLastEventType")
		purego.RegisterLibFunc(&cgPreflightScreenCaptureAccess, cg, "CGPreflightScreenCaptureAccess")
		purego.RegisterLibFunc(&cgRequestScreenCaptureAccess, cg, "CGRequestScreenCaptureAccess")
		purego.RegisterLibFunc(&axIsProcessTrusted, as, "AXIsProcessTrusted")
		purego.RegisterLibFunc(&axIsProcessTrustedWithOptions, as, "AXIsProcessTrustedWithOptions")

		loadLegacyCapture(cf, cg)

		// Talking to the window server once first prevents a known ScreenCaptureKit crash ("CGS_REQUIRE_INIT")
		// in programs that have no app window.
		cgMainDisplayID()
	})
	return loadErr
}

// runMainLoop keeps the main thread running macOS's event loop, like a normal app, so system callbacks that expect
// it are served. It never returns; the program ends with os.Exit.
func runMainLoop() {
	if err := loadSystemLibraries(); err != nil {
		select {}
	}
	if _, err := openLib("/System/Library/Frameworks/Foundation.framework/Foundation"); err != nil {
		select {}
	}
	loop := class("NSRunLoop").Send(sel("currentRunLoop"))
	port := class("NSMachPort").Send(sel("port")) // a run loop with nothing to watch would stop at once
	mode := nsString("kCFRunLoopDefaultMode")
	loop.Send(sel("addPort:forMode:"), port, mode)
	for {
		loop.Send(sel("run"))
		time.Sleep(time.Second) // "run" only returns if the loop has nothing left; don't spin
	}
}

// --------------------------------------------------------------------------------------------------- the platform

type macPlatform struct {
	keySource uintptr
	kLayer    uintptr
	kPID      uintptr
	kOwner    uintptr
	kBounds   uintptr
	kOnScreen uintptr

	osVersion string
	osMajor   int

	capMu        sync.Mutex
	cap          capturer
	forceCapture string // "", "sck" or "legacy"
	triedOther   bool
	capNote      string
}

func newPlatform(forceCapture string) (Platform, error) {
	if err := loadSystemLibraries(); err != nil {
		return nil, err
	}
	m := &macPlatform{forceCapture: forceCapture}
	key := func(s string) uintptr { return cfStringCreateWithCString(0, s, cfUTF8) }
	// The names of the window-list keys are the same as the constants Apple exports (kCGWindowLayer = "kCGWindowLayer").
	m.kLayer = key("kCGWindowLayer")
	m.kPID = key("kCGWindowOwnerPID")
	m.kOwner = key("kCGWindowOwnerName")
	m.kBounds = key("kCGWindowBounds")
	m.kOnScreen = key("kCGWindowIsOnscreen")
	m.keySource = cgEventSourceCreate(sourceStateHIDSystem)

	out, _ := exec.Command("/usr/bin/sw_vers", "-productVersion").Output()
	m.osVersion = strings.TrimSpace(string(out))
	m.osMajor, _ = strconv.Atoi(strings.SplitN(m.osVersion, ".", 2)[0])
	return m, nil
}

// ---- windows

type winInfo struct {
	pid      int
	layer    int
	owner    string
	bounds   Rect
	onScreen bool
}

func cfInt(v uintptr) int {
	if v == 0 {
		return 0
	}
	var out int64
	if !cfNumberGetValue(v, cfNumberSInt64, unsafe.Pointer(&out)) {
		return 0
	}
	return int(out)
}

func cfStr(v uintptr) string {
	if v == 0 {
		return ""
	}
	var buf [512]byte
	if !cfStringGetCString(v, &buf[0], len(buf), cfUTF8) {
		return ""
	}
	for i, b := range buf {
		if b == 0 {
			return string(buf[:i])
		}
	}
	return string(buf[:])
}

// windows lists windows front to back.
func (m *macPlatform) windows(onScreenOnly bool) []winInfo {
	opt := uint32(windowListExcludeDesktop)
	if onScreenOnly {
		opt |= windowListOnScreenOnly
	}
	arr := cgWindowListCopyWindowInfo(opt, 0)
	if arr == 0 {
		return nil
	}
	defer cfRelease(arr)
	n := cfArrayGetCount(arr)
	list := make([]winInfo, 0, n)
	for i := 0; i < n; i++ {
		d := cfArrayGetValueAtIndex(arr, i)
		if d == 0 {
			continue
		}
		w := winInfo{
			pid:   cfInt(cfDictionaryGetValue(d, m.kPID)),
			layer: cfInt(cfDictionaryGetValue(d, m.kLayer)),
			owner: cfStr(cfDictionaryGetValue(d, m.kOwner)),
		}
		if b := cfDictionaryGetValue(d, m.kBounds); b != 0 {
			var r cgRect
			if cgRectMakeWithDictionary(b, &r) {
				w.bounds = fromCG(r)
			}
		}
		if v := cfDictionaryGetValue(d, m.kOnScreen); v != 0 {
			w.onScreen = cfBooleanGetValue(v)
		}
		if onScreenOnly {
			w.onScreen = true
		}
		list = append(list, w)
	}
	return list
}

func isRoblox(owner string) bool {
	o := strings.ToLower(owner)
	return strings.Contains(o, "roblox") && !strings.Contains(o, "studio")
}

func (m *macPlatform) FrontPID() int {
	for _, w := range m.windows(true) {
		if w.layer == 0 && w.bounds.W > 60 && w.bounds.H > 60 {
			return w.pid
		}
	}
	return 0
}

func (m *macPlatform) Roblox() (Window, bool) {
	best := func(list []winInfo) (Window, bool) {
		var out Window
		area := 0.0
		for _, w := range list {
			if w.layer != 0 || !isRoblox(w.owner) {
				continue
			}
			if a := w.bounds.W * w.bounds.H; a > area && w.bounds.W > 200 && w.bounds.H > 150 {
				area = a
				out = Window{PID: w.pid, Owner: w.owner, Bounds: w.bounds, OnScreen: w.onScreen}
			}
		}
		return out, area > 0
	}
	if w, ok := best(m.windows(true)); ok {
		return w, true
	}
	return best(m.windows(false)) // running, but in another Space or minimised
}

// ---- keys, idle time, switching apps

var keyMu sync.Mutex

func (m *macPlatform) Tap(k Key, hold time.Duration) error {
	if !axIsProcessTrusted() {
		return errors.New("no permission to press keys (Accessibility)")
	}
	keyMu.Lock()
	defer keyMu.Unlock()
	post := func(down bool) {
		ev := cgEventCreateKeyboardEvent(m.keySource, uint16(k), down)
		if ev == 0 {
			return
		}
		cgEventSetFlags(ev, 0) // no Shift/Cmd/Option held by accident
		cgEventPost(eventTapHID, ev)
		cfRelease(ev)
	}
	post(true)
	time.Sleep(hold)
	post(false) // always let go
	return nil
}

func (m *macPlatform) UserIdle() time.Duration {
	s := cgEventSourceSecondsSinceLastEvent(sourceStateCombinedSession, anyInputEvent)
	if s < 0 || s > 1e7 {
		return 0
	}
	return time.Duration(s * float64(time.Second))
}

// Activate brings an app to the front. "open -b <bundle id>" (LaunchServices) is the most reliable way from a
// Terminal program on every macOS version; asking the app directly is the fallback.
func (m *macPlatform) Activate(pid int) error {
	if pid <= 0 {
		return errors.New("no app")
	}
	app := class("NSRunningApplication").Send(sel("runningApplicationWithProcessIdentifier:"), int32(pid))
	if app == 0 {
		return errors.New("that app is not running")
	}
	if id := goString(app.Send(sel("bundleIdentifier"))); id != "" {
		if err := exec.Command("/usr/bin/open", "-b", id).Run(); err == nil {
			return nil
		}
	}
	if objc.Send[bool](app, sel("activateWithOptions:"), uint(nsApplicationActivateIgnoreApp)) {
		return nil
	}
	return errors.New("macOS did not switch apps")
}

// ---- permissions

func (m *macPlatform) CanCapture() bool  { return cgPreflightScreenCaptureAccess() }
func (m *macPlatform) CanSendKeys() bool { return axIsProcessTrusted() }

func (m *macPlatform) AskForPermissions() {
	if !cgPreflightScreenCaptureAccess() {
		cgRequestScreenCaptureAccess() // shows macOS's own question once, and adds Terminal to the list
	}
	if !axIsProcessTrusted() {
		opts := class("NSDictionary").Send(sel("dictionaryWithObject:forKey:"),
			class("NSNumber").Send(sel("numberWithBool:"), true),
			nsString("AXTrustedCheckOptionPrompt"))
		axIsProcessTrustedWithOptions(uintptr(opts))
	}
}

func (m *macPlatform) Info() string {
	m.capMu.Lock()
	defer m.capMu.Unlock()
	method := "not started"
	if m.cap != nil {
		method = m.cap.name()
	}
	s := fmt.Sprintf("macOS %s, screen capture: %s", m.osVersion, method)
	if m.capNote != "" {
		s += " (" + m.capNote + ")"
	}
	return s
}

// ---- screen capture

// capturer takes pictures of one display. local is the area in that display's own points (0,0 = its top-left).
type capturer interface {
	name() string
	grab(display uint32, displayBounds cgRect, local Rect) (*Frame, time.Time, error)
	stop()
}

// displayFor finds the display that shows the middle of the area.
func displayFor(r Rect) (uint32, cgRect) {
	var ids [16]uint32
	var n uint32
	if cgGetActiveDisplayList(16, &ids[0], &n) == 0 {
		cx, cy := r.X+r.W/2, r.Y+r.H/2
		for i := 0; i < int(n) && i < 16; i++ {
			b := cgDisplayBounds(ids[i])
			if cx >= b.Origin.X && cx < b.Origin.X+b.Size.W && cy >= b.Origin.Y && cy < b.Origin.Y+b.Size.H {
				return ids[i], b
			}
		}
	}
	id := cgMainDisplayID()
	return id, cgDisplayBounds(id)
}

func (m *macPlatform) pickCapturer() capturer {
	switch m.forceCapture {
	case "legacy":
		if legacyAvailable() {
			return &legacyCapturer{}
		}
	case "sck":
		if sckAvailable() {
			return newSCKCapturer()
		}
	}
	// macOS 13 and older: the old CoreGraphics capture is simple and dependable there.
	// macOS 14 and newer: ScreenCaptureKit (the old one was removed in macOS 26).
	if m.osMajor > 0 && m.osMajor <= 13 && legacyAvailable() {
		return &legacyCapturer{}
	}
	if sckAvailable() {
		return newSCKCapturer()
	}
	if legacyAvailable() {
		return &legacyCapturer{}
	}
	return nil
}

func (m *macPlatform) other(c capturer) capturer {
	if _, isLegacy := c.(*legacyCapturer); isLegacy {
		if sckAvailable() {
			return newSCKCapturer()
		}
		return nil
	}
	if legacyAvailable() {
		return &legacyCapturer{}
	}
	return nil
}

func (m *macPlatform) Grab(r Rect) (*Frame, time.Time, error) {
	m.capMu.Lock()
	if m.cap == nil {
		m.cap = m.pickCapturer()
		if m.cap == nil {
			m.capMu.Unlock()
			return nil, time.Time{}, errors.New("this macOS has no screen capture this program can use")
		}
	}
	c := m.cap
	m.capMu.Unlock()

	id, db := displayFor(r)
	local := Rect{r.X - db.Origin.X, r.Y - db.Origin.Y, r.W, r.H}
	// keep the area on the display
	if local.X < 0 {
		local.W += local.X
		local.X = 0
	}
	if local.Y < 0 {
		local.H += local.Y
		local.Y = 0
	}
	local.W = minF(local.W, db.Size.W-local.X)
	local.H = minF(local.H, db.Size.H-local.Y)
	if local.W < 4 || local.H < 4 {
		return nil, time.Time{}, errors.New("that area is not on any screen")
	}

	f, t, err := c.grab(id, db, local)
	if err == nil || errors.Is(err, errNoPictureYet) {
		return f, t, err
	}

	// The first capture method failed: try the other one once (keeps working if one of them is broken on this Mac).
	m.capMu.Lock()
	if m.triedOther || m.forceCapture != "" || m.cap != c {
		m.capMu.Unlock()
		return nil, time.Time{}, err
	}
	m.triedOther = true
	alt := m.other(c)
	if alt == nil {
		m.capNote = fmt.Sprintf("%s failed: %v", c.name(), err)
		m.capMu.Unlock()
		return nil, time.Time{}, err
	}
	m.capNote = fmt.Sprintf("switched from %s, which failed: %v", c.name(), err)
	m.cap = alt
	m.capMu.Unlock()
	c.stop()
	return alt.grab(id, db, local)
}

func (m *macPlatform) StopCapture() {
	m.capMu.Lock()
	defer m.capMu.Unlock()
	if m.cap != nil {
		m.cap.stop()
	}
}

func minF(a, b float64) float64 {
	if a < b {
		return a
	}
	return b
}
