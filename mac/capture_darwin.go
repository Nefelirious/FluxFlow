//go:build darwin

package main

// Two ways to take pictures of the screen:
//
//  - legacyCapturer: CoreGraphics' CGDisplayCreateImageForRect. One call, one picture. Works up to macOS 15; Apple
//    removed it in macOS 26. Used on macOS 13 and older.
//  - sckCapturer: ScreenCaptureKit (macOS 12.3 and newer). macOS streams pictures of the display (shrunk to point
//    size) to us continuously; we keep the newest copy of the area that was asked for. Used on macOS 14 and newer.
//
// If the chosen one fails, the platform switches to the other one once (see macPlatform.Grab).

import (
	"errors"
	"fmt"
	"math"
	"sync"
	"sync/atomic"
	"time"
	"unsafe"

	"github.com/ebitengine/purego"
	"github.com/ebitengine/purego/objc"
)

// --------------------------------------------------------------------------------------------------- legacy

var (
	cgDisplayCreateImageForRect func(uint32, cgRect) uintptr
	cgImageGetWidth             func(uintptr) uint
	cgImageGetHeight            func(uintptr) uint
	cgImageGetBytesPerRow       func(uintptr) uint
	cgImageGetBitsPerPixel      func(uintptr) uint
	cgImageGetBitmapInfo        func(uintptr) uint32
	cgImageGetDataProvider      func(uintptr) uintptr
	cgDataProviderCopyData      func(uintptr) uintptr
	cgImageRelease              func(uintptr)
	legacyOK                    bool
)

func loadLegacyCapture(cf, cg uintptr) {
	legacyOK = optionalFunc(&cgDisplayCreateImageForRect, cg, "CGDisplayCreateImageForRect") &&
		optionalFunc(&cgImageGetWidth, cg, "CGImageGetWidth") &&
		optionalFunc(&cgImageGetHeight, cg, "CGImageGetHeight") &&
		optionalFunc(&cgImageGetBytesPerRow, cg, "CGImageGetBytesPerRow") &&
		optionalFunc(&cgImageGetBitsPerPixel, cg, "CGImageGetBitsPerPixel") &&
		optionalFunc(&cgImageGetBitmapInfo, cg, "CGImageGetBitmapInfo") &&
		optionalFunc(&cgImageGetDataProvider, cg, "CGImageGetDataProvider") &&
		optionalFunc(&cgDataProviderCopyData, cg, "CGDataProviderCopyData") &&
		optionalFunc(&cgImageRelease, cg, "CGImageRelease")
}

func legacyAvailable() bool { return legacyOK }

type legacyCapturer struct{}

func (*legacyCapturer) name() string { return "CoreGraphics (classic)" }
func (*legacyCapturer) stop()        {}

func (*legacyCapturer) grab(id uint32, db cgRect, local Rect) (*Frame, time.Time, error) {
	// Whole points, even sizes (odd sizes are known to fail on some Macs).
	x, y := math.Floor(local.X), math.Floor(local.Y)
	w, h := math.Ceil(local.W), math.Ceil(local.H)
	if int(w)%2 == 1 {
		w++
	}
	if int(h)%2 == 1 {
		h++
	}
	t0 := time.Now()
	img := cgDisplayCreateImageForRect(id, toCG(Rect{x, y, w, h}))
	t1 := time.Now()
	if img == 0 {
		return nil, time.Time{}, errors.New("macOS gave no picture of the screen (is Screen Recording allowed for Terminal?)")
	}
	defer cgImageRelease(img)

	iw, ih := int(cgImageGetWidth(img)), int(cgImageGetHeight(img))
	stride := int(cgImageGetBytesPerRow(img))
	if bpp := cgImageGetBitsPerPixel(img); bpp != 32 {
		return nil, time.Time{}, fmt.Errorf("unexpected screen picture format (%d bits per pixel)", bpp)
	}
	data := cgDataProviderCopyData(cgImageGetDataProvider(img))
	if data == 0 {
		return nil, time.Time{}, errors.New("could not read the screen picture")
	}
	defer cfRelease(data)
	n := cfDataGetLength(data)
	p := cfDataGetBytePtr(data)
	if p == nil || n < stride*ih {
		return nil, time.Time{}, errors.New("screen picture is incomplete")
	}
	src := unsafe.Slice((*byte)(p), n)
	ri, gi, bi := pixelOrder(cgImageGetBitmapInfo(img))
	f := shrinkToFrame(src, iw, ih, stride, ri, gi, bi, int(w), int(h))
	f.X0, f.Y0 = db.Origin.X+x, db.Origin.Y+y
	return f, t0.Add(t1.Sub(t0) / 2), nil
}

// --------------------------------------------------------------------------------------------------- ScreenCaptureKit

var (
	sckOnce   sync.Once
	sckOK     bool
	sinkClass objc.Class
	activeSCK atomic.Pointer[sckCapturer]

	cmSampleBufferGetImageBuffer   func(uintptr) uintptr
	cvPixelBufferLockBaseAddress   func(uintptr, uint64) int32
	cvPixelBufferUnlockBaseAddress func(uintptr, uint64) int32
	cvPixelBufferGetBaseAddress    func(uintptr) unsafe.Pointer
	cvPixelBufferGetBytesPerRow    func(uintptr) uint
	cvPixelBufferGetWidth          func(uintptr) uint
	cvPixelBufferGetHeight         func(uintptr) uint
	dispatchQueueCreate            func(*byte, uintptr) uintptr
)

var queueLabel = []byte("fluxflow.capture\x00") // kept alive for the whole run

const pixelFormatBGRA = 0x42475241 // 'BGRA'

func sckAvailable() bool {
	sckOnce.Do(func() {
		if _, err := openLib("/System/Library/Frameworks/ScreenCaptureKit.framework/ScreenCaptureKit"); err != nil {
			return
		}
		cm, err := openLib("/System/Library/Frameworks/CoreMedia.framework/CoreMedia")
		if err != nil {
			return
		}
		cv, err := openLib("/System/Library/Frameworks/CoreVideo.framework/CoreVideo")
		if err != nil {
			return
		}
		sys, err := openLib("/usr/lib/libSystem.B.dylib")
		if err != nil {
			return
		}
		if objc.GetClass("SCStream") == 0 || objc.GetClass("SCShareableContent") == 0 {
			return
		}
		purego.RegisterLibFunc(&cmSampleBufferGetImageBuffer, cm, "CMSampleBufferGetImageBuffer")
		purego.RegisterLibFunc(&cvPixelBufferLockBaseAddress, cv, "CVPixelBufferLockBaseAddress")
		purego.RegisterLibFunc(&cvPixelBufferUnlockBaseAddress, cv, "CVPixelBufferUnlockBaseAddress")
		purego.RegisterLibFunc(&cvPixelBufferGetBaseAddress, cv, "CVPixelBufferGetBaseAddress")
		purego.RegisterLibFunc(&cvPixelBufferGetBytesPerRow, cv, "CVPixelBufferGetBytesPerRow")
		purego.RegisterLibFunc(&cvPixelBufferGetWidth, cv, "CVPixelBufferGetWidth")
		purego.RegisterLibFunc(&cvPixelBufferGetHeight, cv, "CVPixelBufferGetHeight")
		purego.RegisterLibFunc(&dispatchQueueCreate, sys, "dispatch_queue_create")

		// Our receiver for the pictures: an Objective-C class with the one method ScreenCaptureKit calls.
		methods := []objc.MethodDef{{Cmd: objc.RegisterName("stream:didOutputSampleBuffer:ofType:"), Fn: onSample}}
		var cls objc.Class
		err = errors.New("no protocol")
		if p := objc.GetProtocol("SCStreamOutput"); p != nil {
			cls, err = objc.RegisterClass("FluxFlowFrameSink", objc.GetClass("NSObject"), []*objc.Protocol{p}, nil, methods)
		}
		if err != nil { // the method alone is what ScreenCaptureKit calls
			cls, err = objc.RegisterClass("FluxFlowFrameSink2", objc.GetClass("NSObject"), nil, nil, methods)
		}
		if err != nil {
			return
		}
		sinkClass = cls
		sckOK = true
	})
	return sckOK
}

// onSample is called by ScreenCaptureKit (on its own thread) for every new picture.
func onSample(self objc.ID, cmd objc.SEL, stream objc.ID, sampleBuffer uintptr, outputType int) {
	defer func() { _ = recover() }() // a Go panic here would take the whole program down
	if outputType != 0 {             // 0 = screen; anything else (audio) is not ours
		return
	}
	c := activeSCK.Load()
	if c == nil {
		return
	}
	c.alive()
	pb := cmSampleBufferGetImageBuffer(sampleBuffer)
	if pb == 0 {
		return // "nothing changed" frames come without a picture
	}
	if cvPixelBufferLockBaseAddress(pb, 1) != 0 {
		return
	}
	defer cvPixelBufferUnlockBaseAddress(pb, 1)
	base := cvPixelBufferGetBaseAddress(pb)
	stride := int(cvPixelBufferGetBytesPerRow(pb))
	w, h := int(cvPixelBufferGetWidth(pb)), int(cvPixelBufferGetHeight(pb))
	if base == nil || w <= 0 || h <= 0 || stride < w*4 {
		return
	}
	c.store(unsafe.Slice((*byte)(base), stride*h), w, h, stride)
}

type sckCapturer struct {
	mu          sync.Mutex
	queue       uintptr
	stream      objc.ID
	sink        objc.ID
	running     bool
	display     uint32
	origin      cgPoint
	roi         IRect // the area wanted, in stream pixels (= display points)
	buf         []byte
	bufReq      IRect // the area that was wanted when buf was filled
	bufROI      IRect // the part of it that is really in buf (cut to the picture's edges)
	bufT        time.Time
	seq         uint64 // pictures stored
	returnedSeq uint64
	frames      uint64 // pictures received (also when no area is wanted)
	lastFrameAt time.Time
	startedAt   time.Time
}

func newSCKCapturer() *sckCapturer { return &sckCapturer{} }

func (*sckCapturer) name() string { return "ScreenCaptureKit" }

// alive notes that ScreenCaptureKit is still sending (also "nothing changed" frames, which have no picture).
func (c *sckCapturer) alive() {
	c.mu.Lock()
	c.frames++
	c.lastFrameAt = time.Now()
	c.mu.Unlock()
}

func (c *sckCapturer) store(src []byte, w, h, stride int) {
	c.mu.Lock()
	defer c.mu.Unlock()
	r := IRect{max(0, c.roi.X0), max(0, c.roi.Y0), min(w, c.roi.X1), min(h, c.roi.Y1)}
	if r.Empty() {
		return
	}
	rowBytes := r.W() * 4
	need := rowBytes * r.H()
	if cap(c.buf) < need {
		c.buf = make([]byte, need)
	}
	c.buf = c.buf[:need]
	for y := 0; y < r.H(); y++ {
		s := (r.Y0+y)*stride + r.X0*4
		copy(c.buf[y*rowBytes:(y+1)*rowBytes], src[s:s+rowBytes])
	}
	c.bufReq = c.roi
	c.bufROI = r
	c.bufT = time.Now()
	c.seq++
}

func (c *sckCapturer) grab(id uint32, db cgRect, local Rect) (*Frame, time.Time, error) {
	c.mu.Lock()
	needStart := !c.running || c.display != id
	c.mu.Unlock()
	if needStart {
		if err := c.start(id, db); err != nil {
			return nil, time.Time{}, err
		}
	}

	roi := IRect{int(math.Floor(local.X)), int(math.Floor(local.Y)), int(math.Ceil(local.X + local.W)), int(math.Ceil(local.Y + local.H))}
	c.mu.Lock()
	c.roi = roi
	c.mu.Unlock()

	deadline := time.Now().Add(250 * time.Millisecond)
	for {
		c.mu.Lock()
		fresh := c.seq > c.returnedSeq
		have := c.seq > 0 && c.bufReq == roi
		if have && (fresh || time.Now().After(deadline)) {
			// a new picture, or (after waiting) the last one: the screen simply has not changed
			got := c.bufROI
			f := NewFrame(got.W(), got.H())
			copy(f.Pix, c.buf)
			f.X0, f.Y0 = c.origin.X+float64(got.X0), c.origin.Y+float64(got.Y0)
			t := c.bufT
			c.returnedSeq = c.seq
			c.mu.Unlock()
			return f, t, nil
		}
		silent := time.Since(c.lastFrameAt) > 10*time.Second && time.Since(c.startedAt) > 10*time.Second
		c.mu.Unlock()
		if silent {
			c.stop() // the next look starts a new stream
			return nil, time.Time{}, errNoPictureYet
		}
		if time.Now().After(deadline) {
			return nil, time.Time{}, errNoPictureYet
		}
		time.Sleep(2 * time.Millisecond)
	}
}

// waitBlock runs an Objective-C call that reports back through a completion block, and waits for the answer.
func waitBlock(timeout time.Duration, call func(objc.Block)) (objc.ID, objc.ID, bool) {
	type answer struct{ a, b objc.ID }
	ch := make(chan answer, 1)
	blk := objc.NewBlock(func(_ objc.Block, a objc.ID, b objc.ID) {
		// keep the objects alive after the block returns; released by the caller
		if a != 0 {
			a.Send(sel("retain"))
		}
		if b != 0 {
			b.Send(sel("retain"))
		}
		select {
		case ch <- answer{a, b}:
		default:
		}
	})
	defer blk.Release()
	call(blk)
	select {
	case r := <-ch:
		return r.a, r.b, true
	case <-time.After(timeout):
		return 0, 0, false
	}
}

// waitErrBlock is waitBlock for completion blocks that only get an error.
func waitErrBlock(timeout time.Duration, call func(objc.Block)) (objc.ID, bool) {
	ch := make(chan objc.ID, 1)
	blk := objc.NewBlock(func(_ objc.Block, e objc.ID) {
		if e != 0 {
			e.Send(sel("retain"))
		}
		select {
		case ch <- e:
		default:
		}
	})
	defer blk.Release()
	call(blk)
	select {
	case e := <-ch:
		return e, true
	case <-time.After(timeout):
		return 0, false
	}
}

func errText(e objc.ID) string {
	if e == 0 {
		return "unknown error"
	}
	return goString(e.Send(sel("localizedDescription")))
}

func (c *sckCapturer) start(id uint32, db cgRect) error {
	c.stop()
	if c.queue == 0 {
		c.queue = dispatchQueueCreate(&queueLabel[0], 0)
	}

	content, cErr, ok := waitBlock(8*time.Second, func(b objc.Block) {
		class("SCShareableContent").Send(sel("getShareableContentWithCompletionHandler:"), b)
	})
	if !ok {
		return errors.New("ScreenCaptureKit did not answer (is Screen Recording allowed for Terminal?)")
	}
	if content == 0 {
		msg := errText(cErr)
		if cErr != 0 {
			cErr.Send(sel("release"))
		}
		return errors.New("ScreenCaptureKit: " + msg)
	}
	defer content.Send(sel("release"))

	displays := content.Send(sel("displays"))
	var disp objc.ID
	for i := uint(0); i < objc.Send[uint](displays, sel("count")); i++ {
		d := displays.Send(sel("objectAtIndex:"), i)
		if objc.Send[uint32](d, sel("displayID")) == id {
			disp = d
			break
		}
	}
	if disp == 0 {
		return errors.New("ScreenCaptureKit does not list this display")
	}

	filter := class("SCContentFilter").Send(sel("alloc")).Send(sel("initWithDisplay:excludingWindows:"), disp, class("NSArray").Send(sel("array")))
	cfg := class("SCStreamConfiguration").Send(sel("alloc")).Send(sel("init"))
	if filter == 0 || cfg == 0 {
		return errors.New("ScreenCaptureKit could not be set up")
	}
	defer filter.Send(sel("release"))
	defer cfg.Send(sel("release"))
	// One pixel per point: the interface then has the same pixel sizes as on a PC, and there is 4x less to copy.
	cfg.Send(sel("setWidth:"), uint(db.Size.W))
	cfg.Send(sel("setHeight:"), uint(db.Size.H))
	cfg.Send(sel("setPixelFormat:"), uint32(pixelFormatBGRA))
	cfg.Send(sel("setShowsCursor:"), false)

	stream := class("SCStream").Send(sel("alloc")).Send(sel("initWithFilter:configuration:delegate:"), filter, cfg, objc.ID(0))
	if stream == 0 {
		return errors.New("ScreenCaptureKit could not make a stream")
	}
	sink := objc.ID(sinkClass).Send(sel("alloc")).Send(sel("init"))
	var addErr objc.ID
	if !objc.Send[bool](stream, sel("addStreamOutput:type:sampleHandlerQueue:error:"), sink, 0, c.queue, unsafe.Pointer(&addErr)) {
		stream.Send(sel("release"))
		sink.Send(sel("release"))
		return errors.New("ScreenCaptureKit: " + errText(addErr))
	}

	c.mu.Lock()
	c.stream, c.sink, c.display, c.origin = stream, sink, id, db.Origin
	c.frames, c.seq, c.returnedSeq = 0, 0, 0
	c.startedAt = time.Now()
	c.lastFrameAt = time.Time{}
	c.running = true
	c.mu.Unlock()
	activeSCK.Store(c)

	startErr, answered := waitErrBlock(8*time.Second, func(b objc.Block) {
		stream.Send(sel("startCaptureWithCompletionHandler:"), b)
	})
	if !answered {
		c.stop()
		return errors.New("ScreenCaptureKit did not start")
	}
	if startErr != 0 {
		msg := errText(startErr)
		startErr.Send(sel("release"))
		c.stop()
		return errors.New("ScreenCaptureKit: " + msg)
	}

	// Wait for the first picture.
	for i := 0; i < 150; i++ {
		c.mu.Lock()
		n := c.frames
		c.mu.Unlock()
		if n > 0 {
			return nil
		}
		time.Sleep(20 * time.Millisecond)
	}
	c.stop()
	return errors.New("ScreenCaptureKit started but sent no pictures (is Screen Recording allowed for Terminal?)")
}

func (c *sckCapturer) stop() {
	c.mu.Lock()
	stream, sink := c.stream, c.sink
	c.stream, c.sink, c.running = 0, 0, false
	c.mu.Unlock()
	if stream == 0 {
		return
	}
	waitErrBlock(3*time.Second, func(b objc.Block) {
		stream.Send(sel("stopCaptureWithCompletionHandler:"), b)
	})
	activeSCK.CompareAndSwap(c, nil)
	stream.Send(sel("release"))
	sink.Send(sel("release"))
}
