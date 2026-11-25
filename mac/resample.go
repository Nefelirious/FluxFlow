package main

// Turning a screen picture from macOS into a Frame at point scale.

// pixelOrder gives the byte positions of red, green and blue inside one 32-bit pixel, from a CoreGraphics
// "bitmap info" value. A Mac screen picture is normally little-endian with alpha first, which is B G R A in memory.
func pixelOrder(info uint32) (ri, gi, bi int) {
	alpha := info & 0x1F
	alphaFirst := alpha == 2 || alpha == 4 || alpha == 6 // premultiplied first, first, skip first
	little := info&0x7000 == 0x2000
	switch {
	case little && alphaFirst:
		return 2, 1, 0 // B G R A
	case little:
		return 3, 2, 1 // A B G R
	case alphaFirst:
		return 1, 2, 3 // A R G B
	default:
		return 0, 1, 2 // R G B A
	}
}

// shrinkToFrame makes an outW x outH frame from a w x h picture (stride bytes per row, colour bytes at ri, gi, bi)
// by averaging the source pixels that fall into each new pixel. On a Retina screen this halves the size.
func shrinkToFrame(src []byte, w, h, stride, ri, gi, bi, outW, outH int) *Frame {
	f := NewFrame(outW, outH)
	if w <= 0 || h <= 0 || outW <= 0 || outH <= 0 {
		return f
	}
	for oy := 0; oy < outH; oy++ {
		y0 := oy * h / outH
		y1 := max(y0+1, (oy+1)*h/outH)
		for ox := 0; ox < outW; ox++ {
			x0 := ox * w / outW
			x1 := max(x0+1, (ox+1)*w/outW)
			var sr, sg, sb, n int
			for y := y0; y < y1 && y < h; y++ {
				row := y * stride
				for x := x0; x < x1 && x < w; x++ {
					i := row + x*4
					if i+3 >= len(src) {
						continue
					}
					sr += int(src[i+ri])
					sg += int(src[i+gi])
					sb += int(src[i+bi])
					n++
				}
			}
			if n > 0 {
				f.Set(ox, oy, (sr+n/2)/n, (sg+n/2)/n, (sb+n/2)/n)
			}
		}
	}
	return f
}
