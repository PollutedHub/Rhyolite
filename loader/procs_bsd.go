//go:build !windows && !linux && !darwin

package main

func robloxProcs() []rawProc           { return nil }
func coresSupported() bool             { return false }
func setCores(pid uint32, cores []int) {}
