package main

import (
	"errors"
	"image/png"
	"math"
	"os"
	"testing"
)

func loadRaw(t *testing.T, name string) *Frame {
	t.Helper()
	file, err := os.Open("testdata/" + name + ".png")
	if errors.Is(err, os.ErrNotExist) {
		// The game screenshots are kept out of the public repository.
		t.Skipf("game screenshot %s is not in this copy", name)
	}
	if err != nil {
		t.Fatal(err)
	}
	defer file.Close()
	img, err := png.Decode(file)
	if err != nil {
		t.Fatal(err)
	}
	b := img.Bounds()
	f := NewFrame(b.Dx(), b.Dy())
	for y := 0; y < f.H; y++ {
		for x := 0; x < f.W; x++ {
			r, g, bl, _ := img.At(b.Min.X+x, b.Min.Y+y).RGBA()
			f.Set(x, y, int(r>>8), int(g>>8), int(bl>>8))
		}
	}
	return f
}

// Real screenshots: fishA1 is a Mac (Retina) screenshot shrunk to point scale, fishB a 1920x1018 screenshot.
var barCases = []struct {
	name         string
	bar          IRect // measured by hand (dark blue area)
	zoneL, zoneR int
	fishX        float64
}{
	{"fishB", IRect{740, 770, 1180, 804}, 883, 967, 873.6},
	{"fishA1", IRect{145, 414, 585, 448}, 512, 579, 288.9},
}

func TestFindBarOnRealScreenshots(t *testing.T) {
	for _, c := range barCases {
		f := loadRaw(t, c.name)
		bar, ok := FindBar(f)
		if !ok {
			t.Errorf("%s: bar not found", c.name)
			continue
		}
		if abs(bar.X0-c.bar.X0) > 3 || abs(bar.X1-c.bar.X1) > 3 || abs(bar.Y0-c.bar.Y0) > 3 || abs(bar.Y1-c.bar.Y1) > 3 {
			t.Errorf("%s: bar %+v, want about %+v", c.name, bar, c.bar)
		}
	}
}

func TestReadBarOnRealScreenshots(t *testing.T) {
	for _, c := range barCases {
		f := loadRaw(t, c.name)
		bar, ok := FindBar(f)
		if !ok {
			t.Fatalf("%s: bar not found", c.name)
		}
		r := ReadBar(f, bar.Inset(1, 2))
		if !r.ZoneOK || abs(r.ZoneL-c.zoneL) > 3 || abs(r.ZoneR-c.zoneR) > 3 {
			t.Errorf("%s: zone ok=%v %d-%d, want %d-%d", c.name, r.ZoneOK, r.ZoneL, r.ZoneR, c.zoneL, c.zoneR)
		}
		if !r.FishOK || math.Abs(r.FishX-c.fishX) > 3 {
			t.Errorf("%s: fish ok=%v x=%.1f (%d px), want %.1f", c.name, r.FishOK, r.FishX, r.FishPixels, c.fishX)
		}
	}
}

// Only the area where the bar can be is searched in the real program; make sure a crop of it works too
// (the crop starts and ends inside the gold frame around the minigame).
func TestFindBarInSearchArea(t *testing.T) {
	f := loadRaw(t, "fishB")
	roi := IRect{f.W * 15 / 100, f.H * 45 / 100, f.W * 85 / 100, f.H - 20}
	sub := f.Crop(roi)
	bar, ok := FindBar(sub)
	if !ok || abs(bar.X0+roi.X0-740) > 3 || abs(bar.Y0+roi.Y0-770) > 3 {
		t.Fatalf("bar in search area: ok=%v %+v", ok, bar)
	}
	if sub.X0 != float64(roi.X0) || sub.Y0 != float64(roi.Y0) {
		t.Fatalf("crop keeps its screen position: %v,%v", sub.X0, sub.Y0)
	}
}

func TestNoBarOnEmptyOrPlainPictures(t *testing.T) {
	if _, ok := FindBar(NewFrame(800, 400)); ok {
		t.Error("bar found in a black picture")
	}
	f := NewFrame(800, 400)
	for y := 0; y < 400; y++ {
		for x := 0; x < 800; x++ {
			f.Set(x, y, 7, 36, 62) // the whole picture bar-blue: no bar shape
		}
	}
	if _, ok := FindBar(f); ok {
		t.Error("bar found in a picture that is blue everywhere")
	}
}

// A drawn bar: zone and fish in known places, including the fish inside the zone.
func TestReadBarSynthetic(t *testing.T) {
	f := drawBar(440, 34, 300, 380, 340)
	r := ReadBar(f, IRect{0, 0, 440, 34}.Inset(1, 2))
	if !r.ZoneOK || abs(r.ZoneL-300) > 1 || abs(r.ZoneR-379) > 1 {
		t.Errorf("zone %v %d-%d", r.ZoneOK, r.ZoneL, r.ZoneR)
	}
	if !r.FishOK || math.Abs(r.FishX-340) > 1.5 {
		t.Errorf("fish %v %.1f", r.FishOK, r.FishX)
	}
}

// drawBar paints a 1x bar like the game's: dark blue, a gold zone [zl,zr), an orange fish 30 px wide at fishX.
func drawBar(w, h, zl, zr int, fishX float64) *Frame {
	f := NewFrame(w, h)
	for y := 0; y < h; y++ {
		for x := 0; x < w; x++ {
			f.Set(x, y, 7, 36+y/4, 62)
			if x >= zl && x < zr {
				f.Set(x, y, 187, 162, 83)
			}
			if math.Abs(float64(x)-fishX) <= 15 && y > h/4 && y < h*3/4 {
				f.Set(x, y, 217, 120, 40)
			}
		}
	}
	return f
}

// The dark night sea is blue too; it must never be taken for the bar.
func TestNoBarInNightSea(t *testing.T) {
	f := loadRaw(t, "fishA1")
	if bar, ok := FindBar(f.Crop(IRect{0, 0, f.W, 330})); ok {
		t.Fatalf("bar found in the sea: %+v", bar)
	}
}
