//go:build !windows

package main

import (
	"encoding/binary"
	"fmt"
	"io"
	"math"
	"os"
	"os/exec"
	"runtime"
	"time"
)

// Linux: what's playing, from PulseAudio / PipeWire's "monitor" of the speakers (parec, or
// pw-record on PipeWire without the Pulse tools). macOS has no way to hear other apps without
// installing an audio driver, so the bars just breathe there.
// With RHYOLITELOADER_FAKE_AUDIO set, a made-up beat (tests).
func captureAudio(stop chan struct{}) error {
	if os.Getenv("RHYOLITELOADER_FAKE_AUDIO") != "" {
		return fakeAudio(stop)
	}
	if runtime.GOOS != "linux" {
		<-stop
		return nil
	}
	const rate = 48000
	var cmd *exec.Cmd
	if path, err := exec.LookPath("parec"); err == nil {
		cmd = exec.Command(path, "--device=@DEFAULT_MONITOR@", "--format=float32le", "--rate=48000", "--channels=1", "--latency-msec=20")
	} else if path, err := exec.LookPath("pw-record"); err == nil {
		cmd = exec.Command(path, "-P", "{ stream.capture.sink=true }", "--format", "f32", "--rate", "48000", "--channels", "1", "-")
	} else {
		<-stop
		return fmt.Errorf("no parec or pw-record to hear what's playing")
	}
	out, err := cmd.StdoutPipe()
	if err != nil {
		return err
	}
	if err := cmd.Start(); err != nil {
		return err
	}
	go func() {
		<-stop
		cmd.Process.Kill()
	}()
	defer cmd.Wait()
	buf := make([]byte, 4*rate/100)
	samples := make([]float32, rate/100)
	for {
		if _, err := io.ReadFull(out, buf); err != nil {
			select {
			case <-stop:
				return nil
			default:
				return err
			}
		}
		for i := range samples {
			samples[i] = math.Float32frombits(binary.LittleEndian.Uint32(buf[i*4:]))
		}
		audioPush(samples, rate)
	}
}

func fakeAudio(stop chan struct{}) error {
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
