//go:build darwin

package main

// macOS: RhyoliteLoader's own window. A small second copy of the program ("--window") is a normal
// Mac app: a window with WebKit (Safari's engine) showing the app's page, its own Dock icon and menu
// bar (Quit, Copy / Paste, Minimise...). No browser needed. Closing the window quits it, and the
// background part quits a few seconds later, as on Windows.
// If the window can't open for any reason, the page opens in a browser as before.

import (
	"encoding/json"
	"os"
	"os/exec"
	"runtime"
	"time"
	"unsafe"

	"github.com/ebitengine/purego"
	"github.com/ebitengine/purego/objc"
)

func init() {
	runtime.LockOSThread() // Cocoa only works on the main thread
}

type nsPoint struct{ X, Y float64 }
type nsSize struct{ Width, Height float64 }
type nsRect struct {
	Origin nsPoint
	Size   nsSize
}

// starts the window; falls back to a browser if it doesn't stay open
func macNativeWindow() *exec.Cmd {
	exe, err := os.Executable()
	if err != nil {
		return nil
	}
	cmd := exec.Command(exe, "--window")
	if cmd.Start() != nil {
		return nil
	}
	started := time.Now()
	go func() {
		err := cmd.Wait()
		if err != nil && time.Since(started) < 6*time.Second {
			coverNote("the app window couldn't open (%v): using a browser", err)
			if unixAppWindow() == nil {
				exec.Command("open", PageURL).Start()
			}
		}
	}()
	return cmd
}

var (
	selAlloc     = objc.RegisterName("alloc")
	selNew       = objc.RegisterName("new")
	selInitTitle = objc.RegisterName("initWithTitle:action:keyEquivalent:")
	selAddItem   = objc.RegisterName("addItem:")
	selSetSub    = objc.RegisterName("setSubmenu:")
	selUTF8      = objc.RegisterName("UTF8String")
)

func nsString(s string) objc.ID {
	return objc.ID(objc.GetClass("NSString")).Send(objc.RegisterName("stringWithUTF8String:"), s)
}

func goString(id objc.ID) string {
	if id == 0 {
		return ""
	}
	return objc.Send[string](id, selUTF8)
}

func menuItem(title, action, key string) objc.ID {
	var sel objc.SEL
	if action != "" {
		sel = objc.RegisterName(action)
	}
	return objc.ID(objc.GetClass("NSMenuItem")).Send(selAlloc).Send(selInitTitle, nsString(title), sel, nsString(key))
}

func menu(title string, items ...objc.ID) objc.ID {
	m := objc.ID(objc.GetClass("NSMenu")).Send(selAlloc).Send(objc.RegisterName("initWithTitle:"), nsString(title))
	for _, it := range items {
		m.Send(selAddItem, it)
	}
	return m
}

// runs the app window (the "--window" copy); returns when it's closed
func runNativeWindow(url string) {
	for _, fw := range []string{
		"/System/Library/Frameworks/Cocoa.framework/Cocoa",
		"/System/Library/Frameworks/WebKit.framework/WebKit",
	} {
		if _, err := purego.Dlopen(fw, purego.RTLD_GLOBAL|purego.RTLD_LAZY); err != nil {
			os.Exit(3)
		}
	}
	app := objc.ID(objc.GetClass("NSApplication")).Send(objc.RegisterName("sharedApplication"))
	app.Send(objc.RegisterName("setActivationPolicy:"), 0) // a normal app: Dock icon, menu bar

	// quit when the window is closed
	appDelegate, err := objc.RegisterClass("RhyoliteAppDelegate", objc.GetClass("NSObject"), protocols("NSApplicationDelegate"), nil, []objc.MethodDef{
		{Cmd: objc.RegisterName("applicationShouldTerminateAfterLastWindowClosed:"), Fn: func(self objc.ID, cmd objc.SEL, sender objc.ID) bool { return true }},
	})
	if err == nil {
		app.Send(objc.RegisterName("setDelegate:"), objc.ID(appDelegate).Send(selNew))
	}

	// menu bar: the app menu (Quit), Edit (so copy / paste work in the page) and Window
	sep := func() objc.ID { return objc.ID(objc.GetClass("NSMenuItem")).Send(objc.RegisterName("separatorItem")) }
	appItem, editItem, winItem := menuItem("", "", ""), menuItem("Edit", "", ""), menuItem("Window", "", "")
	appItem.Send(selSetSub, menu("RhyoliteLoader",
		menuItem("Hide RhyoliteLoader", "hide:", "h"), sep(),
		menuItem("Quit RhyoliteLoader", "terminate:", "q")))
	editItem.Send(selSetSub, menu("Edit",
		menuItem("Undo", "undo:", "z"), menuItem("Redo", "redo:", "Z"), sep(),
		menuItem("Cut", "cut:", "x"), menuItem("Copy", "copy:", "c"), menuItem("Paste", "paste:", "v"),
		menuItem("Select All", "selectAll:", "a")))
	winMenu := menu("Window",
		menuItem("Minimise", "performMiniaturize:", "m"), menuItem("Zoom", "performZoom:", ""),
		menuItem("Reload", "reload:", "r"), sep(), menuItem("Close", "performClose:", "w"))
	winItem.Send(selSetSub, winMenu)
	app.Send(objc.RegisterName("setMainMenu:"), menu("", appItem, editItem, winItem))
	app.Send(objc.RegisterName("setWindowsMenu:"), winMenu)

	// the window: dark title bar, remembers where it was
	const titled, closable, miniaturizable, resizable = 1, 2, 4, 8
	win := objc.ID(objc.GetClass("NSWindow")).Send(selAlloc).Send(objc.RegisterName("initWithContentRect:styleMask:backing:defer:"),
		nsRect{nsPoint{0, 0}, nsSize{1100, 760}}, titled|closable|miniaturizable|resizable, 2, false)
	win.Send(objc.RegisterName("setTitle:"), nsString("RhyoliteLoader"))
	win.Send(objc.RegisterName("setMinSize:"), nsSize{760, 520})
	win.Send(objc.RegisterName("center"))
	win.Send(objc.RegisterName("setFrameAutosaveName:"), nsString("RhyoliteLoaderWindow"))
	if dark := objc.ID(objc.GetClass("NSAppearance")).Send(objc.RegisterName("appearanceNamed:"), nsString("NSAppearanceNameDarkAqua")); dark != 0 {
		win.Send(objc.RegisterName("setAppearance:"), dark)
	}
	win.Send(objc.RegisterName("setBackgroundColor:"), objc.ID(objc.GetClass("NSColor")).Send(objc.RegisterName("colorWithSRGBRed:green:blue:alpha:"), 0.06, 0.06, 0.06, 1.0))

	// the page
	cfg := objc.ID(objc.GetClass("WKWebViewConfiguration")).Send(selNew)
	if handler := scriptHandler(); handler != 0 {
		cfg.Send(objc.RegisterName("userContentController")).Send(objc.RegisterName("addScriptMessageHandler:name:"), handler, nsString("rhyolite"))
	}
	web := objc.ID(objc.GetClass("WKWebView")).Send(selAlloc).Send(objc.RegisterName("initWithFrame:configuration:"), nsRect{nsPoint{0, 0}, nsSize{1100, 760}}, cfg)
	web.Send(objc.RegisterName("setAutoresizingMask:"), 18) // follows the window's size
	// no white flash while the page loads (only where this macOS's WebKit has the setting)
	responds := func(o objc.ID, name string) bool {
		return objc.Send[bool](o, objc.RegisterName("respondsToSelector:"), objc.RegisterName(name))
	}
	if responds(web, "_setDrawsBackground:") || responds(web, "setDrawsBackground:") {
		no := objc.ID(objc.GetClass("NSNumber")).Send(objc.RegisterName("numberWithBool:"), false)
		web.Send(objc.RegisterName("setValue:forKey:"), no, nsString("drawsBackground"))
	}
	if ui := uiDelegate(); ui != 0 {
		web.Send(objc.RegisterName("setUIDelegate:"), ui)
	}
	win.Send(objc.RegisterName("setContentView:"), web)
	nsURL := objc.ID(objc.GetClass("NSURL")).Send(objc.RegisterName("URLWithString:"), nsString(url))
	web.Send(objc.RegisterName("loadRequest:"), objc.ID(objc.GetClass("NSURLRequest")).Send(objc.RegisterName("requestWithURL:"), nsURL))

	win.Send(objc.RegisterName("makeKeyAndOrderFront:"), objc.ID(0))
	app.Send(objc.RegisterName("activateIgnoringOtherApps:"), true)
	app.Send(objc.RegisterName("run"))
}

// links that open a new window go to the default browser; file pickers use the Mac's open panel
func protocols(names ...string) []*objc.Protocol {
	var out []*objc.Protocol
	for _, n := range names {
		if p := objc.GetProtocol(n); p != nil {
			out = append(out, p)
		}
	}
	return out
}

func uiDelegate() objc.ID {
	class, err := objc.RegisterClass("RhyoliteUIDelegate", objc.GetClass("NSObject"), protocols("WKUIDelegate"), nil, []objc.MethodDef{
		{
			Cmd: objc.RegisterName("webView:createWebViewWithConfiguration:forNavigationAction:windowFeatures:"),
			Fn: func(self objc.ID, cmd objc.SEL, webView, config, action, features objc.ID) objc.ID {
				url := action.Send(objc.RegisterName("request")).Send(objc.RegisterName("URL"))
				if url != 0 {
					objc.ID(objc.GetClass("NSWorkspace")).Send(objc.RegisterName("sharedWorkspace")).Send(objc.RegisterName("openURL:"), url)
				}
				return 0
			},
		},
		{
			Cmd: objc.RegisterName("webView:runOpenPanelWithParameters:initiatedByFrame:completionHandler:"),
			Fn: func(self objc.ID, cmd objc.SEL, webView, params, frame, handler objc.ID) {
				panel := objc.ID(objc.GetClass("NSOpenPanel")).Send(objc.RegisterName("openPanel"))
				panel.Send(objc.RegisterName("setCanChooseFiles:"), true)
				panel.Send(objc.RegisterName("setCanChooseDirectories:"), false)
				multi := objc.Send[bool](params, objc.RegisterName("allowsMultipleSelection"))
				panel.Send(objc.RegisterName("setAllowsMultipleSelection:"), multi)
				var urls objc.ID
				if objc.Send[int](panel, objc.RegisterName("runModal")) == 1 { // NSModalResponseOK
					urls = panel.Send(objc.RegisterName("URLs"))
				}
				callBlock(handler, uintptr(urls))
			},
		},
	})
	if err != nil {
		return 0
	}
	return objc.ID(class).Send(selNew)
}

// calls an Objective-C block (WebKit's completion handler) with one argument
func callBlock(block objc.ID, arg uintptr) {
	if block == 0 {
		return
	}
	p := *(*unsafe.Pointer)(unsafe.Pointer(&block))
	invoke := *(*uintptr)(unsafe.Add(p, 16)) // isa, flags + reserved, then the function
	purego.SyscallN(invoke, uintptr(block), arg)
}

// messages from the page: window.webkit.messageHandlers.rhyolite.postMessage(JSON text)
//
//	{"action":"save","name":"Script.lua","text":"..."}: a Save panel, then the file is written
func scriptHandler() objc.ID {
	class, err := objc.RegisterClass("RhyoliteScriptHandler", objc.GetClass("NSObject"), protocols("WKScriptMessageHandler"), nil, []objc.MethodDef{
		{
			Cmd: objc.RegisterName("userContentController:didReceiveScriptMessage:"),
			Fn: func(self objc.ID, cmd objc.SEL, controller, message objc.ID) {
				var msg struct {
					Action string `json:"action"`
					Name   string `json:"name"`
					Text   string `json:"text"`
				}
				if json.Unmarshal([]byte(goString(message.Send(objc.RegisterName("body")))), &msg) != nil {
					return
				}
				if msg.Action == "save" {
					panel := objc.ID(objc.GetClass("NSSavePanel")).Send(objc.RegisterName("savePanel"))
					panel.Send(objc.RegisterName("setNameFieldStringValue:"), nsString(msg.Name))
					if objc.Send[int](panel, objc.RegisterName("runModal")) == 1 {
						if path := goString(panel.Send(objc.RegisterName("URL")).Send(objc.RegisterName("path"))); path != "" {
							os.WriteFile(path, []byte(msg.Text), 0o644)
						}
					}
				}
			},
		},
	})
	if err != nil {
		return 0
	}
	return objc.ID(class).Send(selNew)
}
