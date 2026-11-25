package main

import "testing"

func TestPixelOrder(t *testing.T) {
	cases := []struct {
		info       uint32
		ri, gi, bi int
	}{
		{0x2000 | 2, 2, 1, 0}, // 32-bit little endian, alpha first (premultiplied): memory B G R A (the usual Mac screen)
		{0x2000 | 6, 2, 1, 0}, // little endian, skip first
		{0x2000 | 1, 3, 2, 1}, // little endian, alpha last: A B G R
		{0x0000 | 2, 1, 2, 3}, // default (big) order, alpha first: A R G B
		{0x4000 | 1, 0, 1, 2}, // big endian, alpha last: R G B A
	}
	for _, c := range cases {
		ri, gi, bi := pixelOrder(c.info)
		if ri != c.ri || gi != c.gi || bi != c.bi {
			t.Errorf("info %#x: got %d %d %d, want %d %d %d", c.info, ri, gi, bi, c.ri, c.gi, c.bi)
		}
	}
}

func TestShrinkRetinaPicture(t *testing.T) {
	// 4x2 picture in R G B A order with padding at the end of each row (stride 20), shrunk to 2x1.
	src := make([]byte, 20*2)
	put := func(x, y int, r, g, b byte) { i := y*20 + x*4; src[i], src[i+1], src[i+2], src[i+3] = r, g, b, 255 }
	for y := 0; y < 2; y++ {
		put(0, y, 100, 0, 0)
		put(1, y, 200, 0, 0)
		put(2, y, 0, 50, 10)
		put(3, y, 0, 70, 30)
	}
	f := shrinkToFrame(src, 4, 2, 20, 0, 1, 2, 2, 1)
	if f.W != 2 || f.H != 1 {
		t.Fatalf("size %dx%d", f.W, f.H)
	}
	if r, g, b := f.RGB(0, 0); r != 150 || g != 0 || b != 0 {
		t.Errorf("left pixel %d %d %d, want 150 0 0", r, g, b)
	}
	if r, g, b := f.RGB(1, 0); r != 0 || g != 60 || b != 20 {
		t.Errorf("right pixel %d %d %d, want 0 60 20", r, g, b)
	}
	// Same size: a plain copy, now in B G R A order.
	g := shrinkToFrame(src, 4, 2, 20, 0, 1, 2, 4, 2)
	if r, _, _ := g.RGB(1, 1); r != 200 {
		t.Errorf("copy: red %d, want 200", r)
	}
}
