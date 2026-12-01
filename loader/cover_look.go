package main

// Roblox's loading screen is a blurred picture with one sharp panel in the middle (the game's icon
// and name). The game itself has sharp detail everywhere: Roblox's menu buttons at the top, the
// game's buttons, the world. So: count sharp edges outside the middle panel.
//
// pix is BGRA, top row first. Returns (loaded, known); known is false for a blank picture (the
// window couldn't be captured, or it's still black).
func looksLoaded(pix []byte, w, h int) (bool, bool) {
	lum := func(x, y int) int {
		i := (y*w + x) * 4
		return (int(pix[i])*1 + int(pix[i+1])*5 + int(pix[i+2])*2) / 8
	}
	// blank?
	lo, hi := 255, 0
	for y := 0; y < h; y += 16 {
		for x := 0; x < w; x += 16 {
			l := lum(x, y)
			if l < lo {
				lo = l
			}
			if l > hi {
				hi = l
			}
		}
	}
	if hi-lo < 10 {
		return false, false
	}
	// Only the top and bottom strips are looked at: Roblox's loading screen has nothing sharp there
	// (its panel is in the middle), while in game Roblox's own menu buttons are always at the top.
	edges := 0
	left, right := w*15/1000+1, w-w*15/1000-2
	for y := 1; y < h-1; y += 2 {
		if y > h*14/100 && y < h*86/100 {
			continue
		}
		for x := left; x < right; x += 2 {
			c := lum(x, y)
			if d := c - lum(x+1, y); d > 45 || d < -45 {
				edges++
			} else if d := c - lum(x, y+1); d > 45 || d < -45 {
				edges++
			}
		}
	}
	return edges >= 40, true
}
