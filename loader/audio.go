package main

// Synthesiser theme: the app's background bars move with whatever is playing on this PC (any app).
// The sound Windows sends to your speakers is read (loopback, nothing is recorded or stored) only
// while the theme is on, and turned into bar heights 30 times a second.

import (
	"math"
	"math/cmplx"
	"net/http"
	"sync"
	"time"
)

const (
	audioBands = 48
	fftSize    = 4096
)

var audio = struct {
	sync.Mutex
	subs    map[chan []byte]bool
	stop    chan struct{}
	ring    [fftSize]float32
	pos     int
	rate    int
	fresh   time.Time // when sound last came in
	running bool
}{subs: map[chan []byte]bool{}}

// called by the capture with mono samples
func audioPush(samples []float32, rate int) {
	audio.Lock()
	for _, v := range samples {
		audio.ring[audio.pos] = v
		audio.pos = (audio.pos + 1) % fftSize
	}
	audio.rate = rate
	if len(samples) > 0 {
		audio.fresh = time.Now()
	}
	audio.Unlock()
}

func fft(a []complex128) {
	n := len(a)
	for i, j := 1, 0; i < n; i++ {
		bit := n >> 1
		for ; j&bit != 0; bit >>= 1 {
			j ^= bit
		}
		j ^= bit
		if i < j {
			a[i], a[j] = a[j], a[i]
		}
	}
	for size := 2; size <= n; size <<= 1 {
		w := cmplx.Exp(complex(0, -2*math.Pi/float64(size)))
		for start := 0; start < n; start += size {
			wk := complex(1, 0)
			for k := 0; k < size/2; k++ {
				u, v := a[start+k], a[start+k+size/2]*wk
				a[start+k], a[start+k+size/2] = u+v, u-v
				wk *= w
			}
		}
	}
}

var hann = func() []float64 {
	w := make([]float64, fftSize)
	for i := range w {
		w[i] = 0.5 - 0.5*math.Cos(2*math.Pi*float64(i)/float64(fftSize-1))
	}
	return w
}()

// bar heights 0-255, low notes to high (log spaced, 35 Hz - 16 kHz)
func audioBandsNow() []byte {
	audio.Lock()
	rate := audio.rate
	quiet := time.Since(audio.fresh) > 250*time.Millisecond
	buf := make([]complex128, fftSize)
	for i := 0; i < fftSize; i++ {
		buf[i] = complex(float64(audio.ring[(audio.pos+i)%fftSize])*hann[i], 0)
	}
	audio.Unlock()
	out := make([]byte, audioBands)
	if rate == 0 || quiet {
		return out
	}
	fft(buf)
	lo, hi := math.Log(35), math.Log(16000)
	binHz := float64(rate) / fftSize
	for b := 0; b < audioBands; b++ {
		f0 := math.Exp(lo + (hi-lo)*float64(b)/audioBands)
		f1 := math.Exp(lo + (hi-lo)*float64(b+1)/audioBands)
		i0, i1 := int(f0/binHz), int(f1/binHz)
		if i1 <= i0 {
			i1 = i0 + 1
		}
		peak := 0.0
		if i1-i0 <= 1 {
			// narrow band (low notes): read between the two nearest bins so neighbours differ
			c := math.Sqrt(f0*f1) / binHz
			k := int(c)
			if k+1 < fftSize/2 {
				fr := c - float64(k)
				peak = cmplx.Abs(buf[k])*(1-fr) + cmplx.Abs(buf[k+1])*fr
			}
		} else {
			for i := i0; i < i1 && i < fftSize/2; i++ {
				if m := cmplx.Abs(buf[i]); m > peak {
					peak = m
				}
			}
		}
		// to dB, with higher notes lifted a little (they're naturally quieter)
		db := 20*math.Log10(peak/(fftSize/4)+1e-9) + 3*math.Log2(f0/100+1)
		v := (db + 62) / 56
		v = math.Max(0, math.Min(1, v))
		out[b] = byte(v * 255)
	}
	return out
}

func audioSubscribe() chan []byte {
	ch := make(chan []byte, 4)
	audio.Lock()
	audio.subs[ch] = true
	start := !audio.running
	if start {
		audio.running = true
		audio.stop = make(chan struct{})
	}
	stop := audio.stop
	audio.Unlock()
	if start {
		go captureLoop(stop)
		go func() {
			t := time.NewTicker(33 * time.Millisecond)
			defer t.Stop()
			for {
				select {
				case <-stop:
					return
				case <-t.C:
				}
				levels := audioBandsNow()
				audio.Lock()
				for c := range audio.subs {
					select {
					case c <- levels:
					default: // a slow page skips a frame
					}
				}
				audio.Unlock()
			}
		}()
	}
	return ch
}

func audioUnsubscribe(ch chan []byte) {
	audio.Lock()
	delete(audio.subs, ch)
	if len(audio.subs) == 0 && audio.running {
		audio.running = false
		close(audio.stop) // nobody's watching: stop reading the sound
	}
	audio.Unlock()
}

// keeps the capture going (restarting it if the output device changes)
func captureLoop(stop chan struct{}) {
	for {
		err := captureAudio(stop)
		select {
		case <-stop:
			return
		default:
		}
		if err != nil {
			coverNote("synthesiser: %v", err)
		}
		select {
		case <-stop:
			return
		case <-time.After(2 * time.Second):
		}
	}
}

// GET /audio/levels: a stream of bar heights (server-sent events)
func serveAudio(w http.ResponseWriter, r *http.Request) {
	flusher, ok := w.(http.Flusher)
	if !ok {
		http.Error(w, "streaming not supported", http.StatusInternalServerError)
		return
	}
	w.Header().Set("Content-Type", "text/event-stream")
	w.Header().Set("Cache-Control", "no-cache")
	ch := audioSubscribe()
	defer audioUnsubscribe(ch)
	hexd := "0123456789abcdef"
	line := make([]byte, 0, 6+audioBands*2+2)
	for {
		select {
		case <-r.Context().Done():
			return
		case levels := <-ch:
			line = append(line[:0], "data: "...)
			for _, v := range levels {
				line = append(line, hexd[v>>4], hexd[v&15])
			}
			line = append(line, '\n', '\n')
			if _, err := w.Write(line); err != nil {
				return
			}
			flusher.Flush()
		}
	}
}
