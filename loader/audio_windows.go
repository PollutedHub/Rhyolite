package main

// Reads what Windows is playing (WASAPI loopback on the default speakers / headphones).

import (
	"fmt"
	"math"
	"runtime"
	"syscall"
	"time"
	"unsafe"
)

var (
	ole32                = syscall.NewLazyDLL("ole32.dll")
	procCoInitializeEx   = ole32.NewProc("CoInitializeEx")
	procCoUninitialize   = ole32.NewProc("CoUninitialize")
	procCoCreateInstance = ole32.NewProc("CoCreateInstance")
	procCoTaskMemFree    = ole32.NewProc("CoTaskMemFree")
)

type comGUID struct {
	Data1        uint32
	Data2, Data3 uint16
	Data4        [8]byte
}

func guidOf(d1 uint32, d2, d3 uint16, d4 ...byte) *comGUID {
	g := &comGUID{Data1: d1, Data2: d2, Data3: d3}
	copy(g.Data4[:], d4)
	return g
}

var (
	clsidMMDeviceEnumerator = guidOf(0xBCDE0395, 0xE52F, 0x467C, 0x8E, 0x3D, 0xC4, 0x57, 0x92, 0x91, 0x69, 0x2E)
	iidIMMDeviceEnumerator  = guidOf(0xA95664D2, 0x9614, 0x4F35, 0xA7, 0x46, 0xDE, 0x8D, 0xB6, 0x36, 0x17, 0xE6)
	iidIAudioClient         = guidOf(0x1CB9AD4C, 0xDBFA, 0x4C32, 0xB1, 0x78, 0xC2, 0xF5, 0x68, 0xA7, 0x03, 0xB2)
	iidIAudioCaptureClient  = guidOf(0xC8ADBD64, 0xE71E, 0x48A0, 0xA4, 0xDE, 0x18, 0x5C, 0x39, 0x5C, 0xD3, 0x17)
)

// calls method idx of a COM object (pointers passed as uintptr are kept on the heap and alive)
//
//go:uintptrescapes
func comCall(obj unsafe.Pointer, idx int, args ...uintptr) uint32 {
	vtbl := *(*unsafe.Pointer)(obj)
	fn := *(*uintptr)(unsafe.Add(vtbl, uintptr(idx)*unsafe.Sizeof(uintptr(0))))
	r, _, _ := syscall.SyscallN(fn, append([]uintptr{uintptr(obj)}, args...)...)
	return uint32(r)
}

func comRelease(obj unsafe.Pointer) {
	if obj != nil {
		comCall(obj, 2)
	}
}

func captureAudio(stop chan struct{}) error {
	runtime.LockOSThread()
	defer runtime.UnlockOSThread()
	procCoInitializeEx.Call(0, 0) // COINIT_MULTITHREADED
	defer procCoUninitialize.Call()

	var enum unsafe.Pointer
	if hr, _, _ := procCoCreateInstance.Call(uintptr(unsafe.Pointer(clsidMMDeviceEnumerator)), 0, 0x17, uintptr(unsafe.Pointer(iidIMMDeviceEnumerator)), uintptr(unsafe.Pointer(&enum))); uint32(hr) != 0 || enum == nil {
		return fmt.Errorf("no audio devices (%#x)", uint32(hr))
	}
	defer comRelease(enum)
	var device unsafe.Pointer
	if hr := comCall(enum, 4, 0, 0, uintptr(unsafe.Pointer(&device))); hr != 0 || device == nil { // GetDefaultAudioEndpoint(eRender, eConsole)
		return fmt.Errorf("no speakers / headphones (%#x)", hr)
	}
	defer comRelease(device)
	var client unsafe.Pointer
	if hr := comCall(device, 3, uintptr(unsafe.Pointer(iidIAudioClient)), 0x17, 0, uintptr(unsafe.Pointer(&client))); hr != 0 || client == nil { // Activate
		return fmt.Errorf("couldn't open the audio device (%#x)", hr)
	}
	defer comRelease(client)
	var format unsafe.Pointer
	if hr := comCall(client, 8, uintptr(unsafe.Pointer(&format))); hr != 0 || format == nil { // GetMixFormat
		return fmt.Errorf("couldn't read the audio format (%#x)", hr)
	}
	defer procCoTaskMemFree.Call(uintptr(format))
	tag := *(*uint16)(format)
	channels := int(*(*uint16)(unsafe.Add(format, 2)))
	rate := int(*(*uint32)(unsafe.Add(format, 4)))
	block := int(*(*uint16)(unsafe.Add(format, 12)))
	bits := int(*(*uint16)(unsafe.Add(format, 14)))
	float := tag == 3
	if tag == 0xFFFE { // WAVE_FORMAT_EXTENSIBLE: the sub format says float or whole numbers
		float = *(*uint32)(unsafe.Add(format, 24)) == 3
	}
	if channels < 1 || block < 1 || (float && bits != 32) || (!float && bits != 16 && bits != 32 && bits != 24) {
		return fmt.Errorf("unsupported audio format (%d bits)", bits)
	}
	// shared mode, loopback, 200 ms buffer
	if hr := comCall(client, 3, 0, 0x00020000, 2_000_000, 0, uintptr(format), 0); hr != 0 {
		return fmt.Errorf("couldn't start reading the sound (%#x)", hr)
	}
	var capture unsafe.Pointer
	if hr := comCall(client, 14, uintptr(unsafe.Pointer(iidIAudioCaptureClient)), uintptr(unsafe.Pointer(&capture))); hr != 0 || capture == nil { // GetService
		return fmt.Errorf("couldn't read the sound (%#x)", hr)
	}
	defer comRelease(capture)
	if hr := comCall(client, 10); hr != 0 { // Start
		return fmt.Errorf("couldn't start (%#x)", hr)
	}
	defer comCall(client, 11) // Stop

	mono := make([]float32, 0, 4096)
	for {
		select {
		case <-stop:
			return nil
		case <-time.After(10 * time.Millisecond):
		}
		for {
			var packet uint32
			if hr := comCall(capture, 5, uintptr(unsafe.Pointer(&packet))); hr != 0 { // GetNextPacketSize
				return fmt.Errorf("audio device changed (%#x)", hr)
			}
			if packet == 0 {
				break
			}
			var data unsafe.Pointer
			var frames, flags uint32
			if hr := comCall(capture, 3, uintptr(unsafe.Pointer(&data)), uintptr(unsafe.Pointer(&frames)), uintptr(unsafe.Pointer(&flags)), 0, 0); hr != 0 { // GetBuffer
				return fmt.Errorf("audio device changed (%#x)", hr)
			}
			mono = mono[:0]
			for f := 0; f < int(frames); f++ {
				sum := float32(0)
				if flags&2 == 0 && data != nil { // not silent
					for c := 0; c < channels; c++ {
						p := unsafe.Add(data, f*block+c*bits/8)
						switch {
						case float:
							v := *(*float32)(p)
							if math.IsNaN(float64(v)) {
								v = 0
							}
							sum += v
						case bits == 16:
							sum += float32(*(*int16)(p)) / 32768
						case bits == 32:
							sum += float32(*(*int32)(p)) / 2147483648
						default: // 24
							b := (*[3]byte)(p)
							v := int32(uint32(b[0])<<8|uint32(b[1])<<16|uint32(b[2])<<24) >> 8
							sum += float32(v) / 8388608
						}
					}
				}
				mono = append(mono, sum/float32(channels))
			}
			comCall(capture, 4, uintptr(frames)) // ReleaseBuffer
			audioPush(mono, rate)
		}
	}
}
