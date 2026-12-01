//go:build windows

package main

import (
	"io"
	"os"
	"strconv"
	"strings"
	"syscall"
	"unsafe"
)

func openDiscordPipe(i int) (io.ReadWriteCloser, error) {
	return os.OpenFile(`\\.\pipe\discord-ipc-`+strconv.Itoa(i), os.O_RDWR, 0)
}

// is Roblox Studio open
func studioRunning() bool {
	snap, err := syscall.CreateToolhelp32Snapshot(syscall.TH32CS_SNAPPROCESS, 0)
	if err != nil {
		return false
	}
	defer syscall.CloseHandle(snap)
	var entry syscall.ProcessEntry32
	entry.Size = uint32(unsafe.Sizeof(entry))
	for err = syscall.Process32First(snap, &entry); err == nil; err = syscall.Process32Next(snap, &entry) {
		if strings.EqualFold(syscall.UTF16ToString(entry.ExeFile[:]), "RobloxStudioBeta.exe") {
			return true
		}
	}
	return false
}
