//go:build !windows

package main

import (
	"math"
	"os"
	"time"
)

// Not Windows: no system sound to read. With RHYOLITELOADER_FAKE_AUDIO set, a made-up beat (tests).
func captureAudio(stop chan struct{}) error {
	if os.Getenv("RHYOLITELOADER_FAKE_AUDIO") == "" {
		<-stop
		return nil
	}
	const rate = 48000
	t := 0.0
	buf := make([]float32, rate/100)
	for {
		select {
		case <-stop:
			return nil
		case <-time.After(10 * time.Millisecond):
		}
		for i := range buf {
			beat := math.Exp(-math.Mod(t, 0.5) * 9)
			buf[i] = float32(0.6*beat*math.Sin(2*math.Pi*60*t) + 0.15*math.Sin(2*math.Pi*440*t) + 0.08*math.Sin(2*math.Pi*2500*t)*(0.5+0.5*math.Sin(t)))
			t += 1.0 / rate
		}
		audioPush(buf, rate)
	}
}
