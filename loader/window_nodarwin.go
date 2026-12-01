//go:build !darwin

package main

import "os/exec"

func macNativeWindow() *exec.Cmd { return nil }
func runNativeWindow(url string) {}
