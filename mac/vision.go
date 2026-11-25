package main

// Reading the fishing minigame from a picture of the screen. Pure Go, no macOS calls, so it is tested on any computer.
//
// Everything works on pictures at "point" scale: one pixel per macOS point (on a Retina screen the capture is shrunk
// by 2 first). At that scale Roblox's interface has the same pixel sizes as on a Windows PC: the minigame bar is
// about 440 x 34. The code does not depend on that size, though: it finds the bar by its look and measures it.

// Frame is a picture: W x H pixels, 4 bytes per pixel in the order B, G, R, A, row after row.
// X0, Y0 is where its top-left corner is on the screen (global macOS points), so results can be mapped back.
type Frame struct {
	W, H   int
	Pix    []byte
	X0, Y0 float64
}

// NewFrame makes an empty (black) frame.
func NewFrame(w, h int) *Frame {
	return &Frame{W: w, H: h, Pix: make([]byte, w*h*4)}
}

// RGB returns the colour of one pixel. The caller stays inside the picture.
func (f *Frame) RGB(x, y int) (r, g, b int) {
	i := (y*f.W + x) * 4
	return int(f.Pix[i+2]), int(f.Pix[i+1]), int(f.Pix[i])
}

// Set changes the colour of one pixel (used by tests and the debug picture).
func (f *Frame) Set(x, y, r, g, b int) {
	if x < 0 || y < 0 || x >= f.W || y >= f.H {
		return
	}
	i := (y*f.W + x) * 4
	f.Pix[i], f.Pix[i+1], f.Pix[i+2], f.Pix[i+3] = byte(b), byte(g), byte(r), 255
}

// Crop copies a part of the frame (parts outside the frame stay black).
func (f *Frame) Crop(r IRect) *Frame {
	out := NewFrame(r.W(), r.H())
	out.X0, out.Y0 = f.X0+float64(r.X0), f.Y0+float64(r.Y0)
	for y := 0; y < out.H; y++ {
		sy := r.Y0 + y
		if sy < 0 || sy >= f.H {
			continue
		}
		for x := 0; x < out.W; x++ {
			sx := r.X0 + x
			if sx < 0 || sx >= f.W {
				continue
			}
			copy(out.Pix[(y*out.W+x)*4:(y*out.W+x)*4+4], f.Pix[(sy*f.W+sx)*4:(sy*f.W+sx)*4+4])
		}
	}
	return out
}

// IRect is a rectangle of pixels: X0 <= x < X1, Y0 <= y < Y1.
type IRect struct{ X0, Y0, X1, Y1 int }

func (r IRect) W() int      { return r.X1 - r.X0 }
func (r IRect) H() int      { return r.Y1 - r.Y0 }
func (r IRect) Empty() bool { return r.X1 <= r.X0 || r.Y1 <= r.Y0 }
func (r IRect) Inset(dx, dy int) IRect {
	return IRect{r.X0 + dx, r.Y0 + dy, r.X1 - dx, r.Y1 - dy}
}

// ---------------------------------------------------------------------------------------------------- colours

// The dark blue inside of the bar (a gradient from about (9,47,78) at the top to (3,20,39) at the bottom).
// It has clearly more green than red; the dark night sea, which is also dark blue, has about as much red as green.
func isNavy(r, g, b int) bool {
	return r <= 40 && g >= 12 && g <= 62 && b >= 30 && b <= 98 && b-r >= 25 && b > g && g-r >= 10
}

// The dark grey panel the minigame is drawn on (about (40,38,48) above the bar and (30,29,40) below it).
func isPanel(r, g, b int) bool {
	hi, lo := max(r, max(g, b)), min3(r, g, b)
	return hi-lo <= 22 && lo >= 14 && hi <= 75
}

// The gold "catch zone" (measured (187,162,83) on a PC and (182,163,94) on a Mac).
func isZoneGold(r, g, b int) bool {
	return abs(r-187) <= 22 && abs(g-163) <= 22 && abs(b-83) <= 26
}

// The orange fish.
func isFish(r, g, b int) bool {
	return r >= 185 && g >= 80 && g <= 155 && b <= 85 && r-b >= 110
}

// Light things that sit on the bar: the thin white line through the fish and the cream edge of the zone.
func isLight(r, g, b int) bool {
	return min3(r, g, b) >= 150
}

func barish(r, g, b int) bool {
	return isNavy(r, g, b) || isZoneGold(r, g, b) || isFish(r, g, b) || isLight(r, g, b)
}

// ---------------------------------------------------------------------------------------------------- finding the bar

// FindBar looks for the minigame bar anywhere in the frame: a wide, flat strip that is mostly dark blue, with the
// gold zone and the fish on it. Returns the bar (in frame pixels) or false.
//
// Every row is scanned for its longest stretch of "bar colours" (small gaps of up to 6 px, like the fish's dark
// outline, are bridged; the gold frame around the minigame is further away than that, so it is never joined on).
// Rows on top of each other whose stretches line up form a band; a band of the right shape is the bar.
func FindBar(f *Frame) (IRect, bool) {
	const maxGap = 6
	minLen := 160
	if f.W < minLen {
		return IRect{}, false
	}

	type seg struct{ x0, x1 int }
	rows := make([]seg, f.H)
	for y := 0; y < f.H; y++ {
		best := seg{-1, -1}
		start, last, navy := -1, -1, 0
		closeSeg := func() {
			if start < 0 {
				return
			}
			n := last - start + 1
			if n >= minLen && navy*10 >= n*4 && n > best.x1-best.x0+1 {
				best = seg{start, last}
			}
			start, navy = -1, 0
		}
		for x := 0; x < f.W; x++ {
			r, g, b := f.RGB(x, y)
			if barish(r, g, b) {
				if start < 0 {
					start = x
				} else if x-last > maxGap+1 {
					closeSeg()
					start = x
				}
				last = x
				if isNavy(r, g, b) {
					navy++
				}
			}
		}
		closeSeg()
		rows[y] = best
	}

	// Group rows into bands of lined-up stretches.
	bestArea := 0
	var bestRect IRect
	y := 0
	for y < f.H {
		if rows[y].x0 < 0 {
			y++
			continue
		}
		top := y
		x0s, x1s := []int{rows[y].x0}, []int{rows[y].x1}
		y++
		for y < f.H && rows[y].x0 >= 0 {
			// A row belongs to the band if it stays inside it and covers at least half of it. Rows where the fish's
			// dark outline cuts the stretch short still belong; only rows whose both ends line up set the edges.
			s, m0, m1 := rows[y], median(x0s), median(x1s)
			if s.x0 < m0-10 || s.x1 > m1+10 || (s.x1-s.x0+1)*2 < m1-m0+1 {
				break
			}
			if abs(s.x0-m0) <= 10 && abs(s.x1-m1) <= 10 {
				x0s = append(x0s, s.x0)
				x1s = append(x1s, s.x1)
			}
			y++
		}
		h := y - top
		w := median(x1s) - median(x0s) + 1
		if h < 12 || h > 100 || w < 8*h/2 || w > 30*h {
			continue
		}
		// The bar sits on the minigame's grey panel: just above and just below it, most of the row is panel.
		if !panelRow(f, median(x0s), median(x1s), top-3) || !panelRow(f, median(x0s), median(x1s), y+2) {
			continue
		}
		if w*h > bestArea {
			bestArea = w * h
			bestRect = IRect{median(x0s), top, median(x1s) + 1, y}
		}
	}
	return bestRect, bestArea > 0
}

// panelRow says whether most of row y between x0 and x1 is the grey minigame panel.
func panelRow(f *Frame, x0, x1, y int) bool {
	if y < 0 || y >= f.H {
		return false
	}
	n, hit := 0, 0
	for x := max(0, x0); x <= min(f.W-1, x1); x += 3 {
		r, g, b := f.RGB(x, y)
		n++
		if isPanel(r, g, b) {
			hit++
		}
	}
	return n > 0 && hit*10 >= n*6
}

// ---------------------------------------------------------------------------------------------------- reading the bar

// BarReading is what one look at the bar shows.
type BarReading struct {
	ZoneOK       bool    // the gold zone was found
	ZoneL, ZoneR int     // its left and right edge (frame pixels)
	FishOK       bool    // the fish was found
	FishX        float64 // the middle of the fish (frame pixels)
	FishPixels   int
}

// ReadBar finds the gold zone and the fish inside the bar rectangle (frame pixels; use the bar from FindBar,
// shrunk by a pixel or two so the bar's own edge is not included).
//
// The zone is found from columns that hold enough gold pixels. The threshold is low on purpose, because the
// fish covers part of the zone when it is inside. Neighbouring gold columns are grouped (bridging the part the fish
// covers) and the widest group is the zone, so stray gold specks can't stretch it.
func ReadBar(f *Frame, bar IRect) BarReading {
	var out BarReading
	if bar.Empty() || bar.X0 < 0 || bar.Y0 < 0 || bar.X1 > f.W || bar.Y1 > f.H {
		return out
	}
	w, h := bar.W(), bar.H()
	gold := make([]int, w)
	fishSum, fishN := 0, 0
	for y := bar.Y0; y < bar.Y1; y++ {
		for x := bar.X0; x < bar.X1; x++ {
			r, g, b := f.RGB(x, y)
			if isZoneGold(r, g, b) {
				gold[x-bar.X0]++
			} else if isFish(r, g, b) {
				fishSum += x
				fishN++
			}
		}
	}

	need := max(4, h*22/100)
	mergeGap := max(4, w/10)
	bestFirst, bestLast, groupFirst, groupLast := -1, -1, -1, -1
	for x := 0; x < w; x++ {
		if gold[x] < need {
			continue
		}
		if groupFirst >= 0 && x-groupLast <= mergeGap {
			groupLast = x
		} else {
			groupFirst, groupLast = x, x
		}
		if bestFirst < 0 || groupLast-groupFirst > bestLast-bestFirst {
			bestFirst, bestLast = groupFirst, groupLast
		}
	}
	if bestFirst >= 0 {
		zw := bestLast - bestFirst + 1
		if zw >= max(6, w*3/100) && zw <= w*9/10 {
			out.ZoneOK = true
			out.ZoneL, out.ZoneR = bar.X0+bestFirst, bar.X0+bestLast
		}
	}
	out.FishPixels = fishN
	if fishN >= max(12, h*h*5/100) {
		out.FishOK = true
		out.FishX = float64(fishSum) / float64(fishN)
	}
	return out
}

// ---------------------------------------------------------------------------------------------------- the "Cast" prompt

// FindCastPrompt looks for the floating prompt box (ported from the Windows version, where it was measured; the
// sizes are in Roblox interface pixels, which are points on a Mac). The box's top and bottom edges show up as two
// long horizontal lines of the frame colour (a light-blue frame in the older game look, an ornate gold frame in the
// newer one) around a dark panel. Then the width of the title word tells "Cast" (short) from "Reel in" (long),
// without reading letters. Returns: a box was found, it says "Cast", and a short description for the log.
func FindCastPrompt(f *Frame) (found bool, isCast bool, detail string) {
	const minRun = 100
	type line struct{ y, x, n int }
	var blue, gold []line
	for y := 0; y < f.H; y++ {
		bBest, bCur, bStart, bBestStart := 0, 0, 0, 0
		gBest, gCur, gStart, gBestStart := 0, 0, 0, 0
		for x := 0; x < f.W; x++ {
			r, g, b := f.RGB(x, y)
			if abs(r-120) <= 20 && abs(g-186) <= 20 && abs(b-214) <= 20 {
				if bCur == 0 {
					bStart = x
				}
				bCur++
				if bCur > bBest {
					bBest, bBestStart = bCur, bStart
				}
			} else {
				bCur = 0
			}
			if r >= 150 && g >= 115 && b >= 55 && r >= g && g >= b && r-b >= 55 && r-b <= 140 {
				if gCur == 0 {
					gStart = x
				}
				gCur++
				if gCur > gBest {
					gBest, gBestStart = gCur, gStart
				}
			} else {
				gCur = 0
			}
		}
		if bBest >= minRun {
			blue = append(blue, line{y, bBestStart, bBest})
		}
		if gBest >= minRun {
			gold = append(gold, line{y, gBestStart, gBest})
		}
	}

	pair := func(lines []line) (IRect, bool) {
		for a := 0; a < len(lines); a++ {
			for c := a + 1; c < len(lines); c++ {
				gap := lines[c].y - lines[a].y
				if gap < 40 || gap > 140 || abs(lines[a].x-lines[c].x) > 10 || abs(lines[a].n-lines[c].n) > 20 {
					continue
				}
				midY := (lines[a].y + lines[c].y) / 2
				sum, n := 0, 0
				for x := lines[a].x + lines[a].n*2/5; x < lines[a].x+lines[a].n*4/5; x += 4 {
					r, g, b := f.RGB(x, midY)
					sum += r + g + b
					n += 3
				}
				if n > 0 && sum/n > 110 {
					continue // not a dark panel between the lines
				}
				return IRect{lines[a].x, lines[a].y, lines[a].x + lines[a].n, lines[c].y}, true
			}
		}
		return IRect{}, false
	}

	for _, look := range []struct {
		name  string
		lines []line
	}{{"light-blue frame", blue}, {"gold frame", gold}} {
		box, ok := pair(look.lines)
		if !ok {
			continue
		}
		ratio := titleRatio(f, box)
		cast := ratio >= 0.25 && ratio < 0.70
		return true, cast, sprintf("%s %dx%d, title ratio %.2f", look.name, box.W(), box.H(), ratio)
	}
	return false, false, sprintf("no prompt (%d blue and %d gold long lines)", len(blue), len(gold))
}

// titleRatio is how wide the prompt's first title word is compared with the box height: "Cast" measured about
// 0.50-0.56 and "Reel in" about 0.82-0.88 on the Windows version. -1 when no title is found.
func titleRatio(f *Frame, box IRect) float64 {
	bw, bh := box.W(), box.H()
	y0 := max(0, box.Y0+bh*18/100)
	y1 := min(f.H, box.Y0+bh*50/100)
	x0 := max(0, box.X0+bw*22/100)
	x1 := min(f.W, box.X1-bw*5/100)
	mergeGap := max(2, bw*7/100)
	first, last := -1, -1
	for x := x0; x < x1; x++ {
		text := false
		for y := y0; y < y1; y++ {
			r, g, b := f.RGB(x, y)
			if min3(r, g, b) >= 150 {
				text = true
				break
			}
		}
		if !text {
			continue
		}
		if first < 0 {
			first, last = x, x
		} else if x-last <= mergeGap {
			last = x
		} else {
			break
		}
	}
	if first < 0 {
		return -1
	}
	return float64(last-first+1) / float64(bh)
}

// ---------------------------------------------------------------------------------------------------- small helpers

func abs(v int) int {
	if v < 0 {
		return -v
	}
	return v
}

func min3(a, b, c int) int { return min(a, min(b, c)) }

func median(v []int) int {
	c := append([]int(nil), v...)
	for i := 1; i < len(c); i++ { // insertion sort: the lists are short
		for j := i; j > 0 && c[j] < c[j-1]; j-- {
			c[j], c[j-1] = c[j-1], c[j]
		}
	}
	return c[len(c)/2]
}
