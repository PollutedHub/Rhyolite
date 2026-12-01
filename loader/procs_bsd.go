//go:build !windows && !linux && !darwin

package main

func robloxProcs() []rawProc           { return nil }
func coresSupported() bool             { return false }
func setCores(pid uint32, cores []int) {}

func setBackground(pid uint32, on bool) {}

func robloxProc(pid uint32) (rawProc, bool) { return rawProc{}, false }
