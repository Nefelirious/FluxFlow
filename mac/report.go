package main

import (
	"fmt"
	"image"
	"image/color"
	"image/png"
	"os"
	"path/filepath"
	"strings"
	"time"
)

// testReport waits 5 seconds (so you can click into Roblox), then saves what FluxFlow sees: a picture of the Roblox
// window with the search areas and findings drawn on it, and a short text file. Send both to get help.
func (a *App) testReport() {
	logLine("Test in 5 seconds: click into Roblox now (best with the fishing minigame or the Cast prompt on screen).")
	for i := 5; i >= 1; i-- {
		fmt.Printf("  %d...\n", i)
		time.Sleep(time.Second)
	}

	var rep []string
	add := func(format string, args ...any) { rep = append(rep, fmt.Sprintf(format, args...)) }
	add("FluxFlow for Mac %s test, %s", appVersion, time.Now().Format("2006-01-02 15:04:05"))
	add("%s", a.p.Info())
	add("permissions: screen recording %v, accessibility %v", a.p.CanCapture(), a.p.CanSendKeys())

	w, ok := a.p.Roblox()
	front := a.p.FrontPID()
	if !ok {
		add("Roblox: not found")
		a.saveReport(rep, nil)
		return
	}
	add("Roblox: pid %d (%q), window %.0fx%.0f at %.0f,%.0f, on screen %v, app in front: pid %d", w.PID, w.Owner,
		w.Bounds.W, w.Bounds.H, w.Bounds.X, w.Bounds.Y, w.OnScreen, front)

	a.grabMu.Lock()
	fr, _, err := a.p.Grab(w.Bounds)
	for tries := 0; err == errNoPictureYet && tries < 20; tries++ {
		time.Sleep(50 * time.Millisecond)
		fr, _, err = a.p.Grab(w.Bounds)
	}
	a.grabMu.Unlock()
	if err != nil {
		add("screen picture: FAILED: %v", err)
		add("%s", a.p.Info())
		a.saveReport(rep, nil)
		return
	}
	add("screen picture: %dx%d (one pixel per point)", fr.W, fr.H)

	toLocal := func(r Rect) IRect {
		return IRect{int(r.X - fr.X0), int(r.Y - fr.Y0), int(r.X - fr.X0 + r.W), int(r.Y - fr.Y0 + r.H)}
	}
	marks := fr.Crop(IRect{0, 0, fr.W, fr.H})
	search := toLocal(searchArea(w.Bounds))
	drawBox(marks, search, 0, 255, 255)
	if bar, found := FindBar(fr.Crop(search)); found {
		bar = IRect{bar.X0 + search.X0, bar.Y0 + search.Y0, bar.X1 + search.X0, bar.Y1 + search.Y0}
		drawBox(marks, bar.Inset(-2, -2), 0, 255, 0)
		rd := ReadBar(fr, bar.Inset(1, 2))
		add("minigame bar: FOUND at %d,%d size %dx%d", bar.X0, bar.Y0, bar.W(), bar.H())
		if rd.ZoneOK {
			add("gold zone: x %d-%d", rd.ZoneL, rd.ZoneR)
			drawVLine(marks, rd.ZoneL, bar.Y0-8, bar.Y1+8, 255, 255, 0)
			drawVLine(marks, rd.ZoneR, bar.Y0-8, bar.Y1+8, 255, 255, 0)
		} else {
			add("gold zone: not found")
		}
		if rd.FishOK {
			add("fish: x %.0f (%d orange pixels)", rd.FishX, rd.FishPixels)
			drawVLine(marks, int(rd.FishX), bar.Y0-12, bar.Y1+12, 255, 0, 255)
		} else {
			add("fish: not found (%d orange pixels)", rd.FishPixels)
		}
	} else {
		add("minigame bar: not found in the cyan area")
	}
	prompt := toLocal(promptArea(w.Bounds))
	drawBox(marks, prompt, 255, 128, 0)
	found, isCast, detail := FindCastPrompt(fr.Crop(prompt))
	add("cast prompt (orange area): found %v, says Cast %v: %s", found, isCast, detail)
	s := a.cfg()
	add("settings: reel %s, cast %s, auto-cast %v, aim %d ms", s.ReelKey, s.CastKey, s.AutoCast, s.LeadMs)
	a.saveReport(rep, marks)
}

func (a *App) saveReport(lines []string, pic *Frame) {
	dir := "."
	if exe, err := os.Executable(); err == nil {
		dir = filepath.Dir(exe)
	}
	stamp := time.Now().Format("20060102-150405")
	txt := filepath.Join(dir, "FluxFlow-test-"+stamp+".txt")
	text := strings.Join(lines, "\n") + "\n"
	fmt.Print(text)
	if err := os.WriteFile(txt, []byte(text), 0o644); err != nil {
		logLine("Couldn't save the test: " + err.Error())
		return
	}
	saved := txt
	if pic != nil {
		pngPath := filepath.Join(dir, "FluxFlow-test-"+stamp+".png")
		if err := savePNG(pngPath, pic); err == nil {
			saved += " and " + filepath.Base(pngPath)
		}
	}
	logLine("Test saved: " + saved + ". Send both files if something doesn't work.")
}

func savePNG(path string, f *Frame) error {
	img := image.NewNRGBA(image.Rect(0, 0, f.W, f.H))
	for y := 0; y < f.H; y++ {
		for x := 0; x < f.W; x++ {
			r, g, b := f.RGB(x, y)
			img.SetNRGBA(x, y, color.NRGBA{uint8(r), uint8(g), uint8(b), 255})
		}
	}
	out, err := os.Create(path)
	if err != nil {
		return err
	}
	defer out.Close()
	return png.Encode(out, img)
}

func drawBox(f *Frame, r IRect, cr, cg, cb int) {
	for x := r.X0; x < r.X1; x++ {
		f.Set(x, r.Y0, cr, cg, cb)
		f.Set(x, r.Y1-1, cr, cg, cb)
	}
	for y := r.Y0; y < r.Y1; y++ {
		f.Set(r.X0, y, cr, cg, cb)
		f.Set(r.X1-1, y, cr, cg, cb)
	}
}

func drawVLine(f *Frame, x, y0, y1, cr, cg, cb int) {
	for y := y0; y < y1; y++ {
		f.Set(x, y, cr, cg, cb)
	}
}
