using Avalonia.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Styling;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Themes.Fluent;
using Rhyolite.Core;
using Rhyolite.UI;
namespace Rhyolite;

public class App : Application {
    public const string Version = "2.17.19";

    /// what this system can do (the window hides what isn't supported)
    public static object Features() {
        var os = Environment.GetEnvironmentVariable("RHYOLITELOADER_FAKE_PROCS") != null ? "windows" : Paths.Platform;
        return os switch {
            "windows" => new { platform = "windows", client = "Roblox", dock = true, cover = true, headless = true, ramLimit = true, cores = true, strict = true, smooth = true, audio = true, renderMode = true, tray = true, exclusive = true },
            "darwin" => new { platform = "darwin", client = "Roblox", strict = true, smooth = true, ramSaver = true },
            _ => (object)new { platform = "linux", client = "Sober", cores = true, strict = true, smooth = true, ramSaver = true, audio = true },
        };
    }

    public override void Initialize() {
        Styles.Add(new FluentTheme());
        Styles.Add(new StyleInclude(new Uri("avares://RhyoliteLoader/")) { Source = new Uri("avares://Avalonia.Controls.ColorPicker/Themes/Fluent/Fluent.xaml") });
        Styles.Add(new StyleInclude(new Uri("avares://RhyoliteLoader/")) { Source = new Uri("avares://AvaloniaEdit/Themes/Fluent/AvaloniaEdit.xaml") });
        RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
        // pop-ups (tooltips, menus) are their own windows: give them the app's font too
        var mono = new Avalonia.Media.FontFamily("avares://RhyoliteLoader/Assets#Roboto Mono");
        Styles.Add(new Avalonia.Styling.Style(x => x.OfType<ToolTip>()) { Setters = { new Avalonia.Styling.Setter(TemplatedControl.FontFamilyProperty, mono), new Avalonia.Styling.Setter(TemplatedControl.FontSizeProperty, 12.0) } });
        Resources[typeof(ScrollBar)] = UI.ThinScroll.Theme(); // slim scroll bars everywhere
        AppTheme.Apply(AppTheme.All["auto"]);
    }

    static DateTime lastErrorToast;
    public override void OnFrameworkInitializationCompleted() {
        // a mistake in the window's own code is written down and the app carries on, instead of closing
        Avalonia.Threading.Dispatcher.UIThread.UnhandledException += (_, e) => {
            e.Handled = true;
            var code = Program.LogCrash(2, "window", e.Exception);
            if ((DateTime.UtcNow - lastErrorToast).TotalSeconds > 10) { lastErrorToast = DateTime.UtcNow; try { UI.MainWindow.I?.Toast($"Error {code} ({Core.Errors.Area(e.Exception)}): Rhyolite kept running. Saved in crash-logs"); } catch { } }
        };
        Task.Run(Core.Errors.WriteGuide); // "Rhyolite Error Codes.txt" on the Desktop
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime d) {
            var args = Environment.GetCommandLineArgs();
            bool started = Core.Server.Start();
            // after an update the old version is still closing: wait for the port
            for (int i = 0; !started && args.Contains("--after-update") && i < 60; i++) { Thread.Sleep(250); started = Core.Server.Start(); }
            if (!started) {
                // already running: ask it to look for an update too, and show its window
                try {
                    using var h = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(2) };
                    foreach (var path in new[] { "check-update", "show" }) {
                        using var req = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Post, $"http://127.0.0.1:{Core.Server.Port}/{path}");
                        req.Headers.Add("X-Rhyolite", "1"); h.Send(req);
                    }
                } catch { }
                Environment.Exit(0);
            } else {
                // the loading screen first (painted before the rest of the start-up runs), then everything else
                Splash? splash = null;
                if (!Program.Testing) { splash = new Splash(); splash.Show(); splash.Status(args.Contains("--after-update") ? "Finishing the update…" : "Starting…"); }
                Dispatcher.UIThread.Post(() => {
                    try { StartUp(d, args, splash); }
                    catch (Exception e) { Program.LogCrash(1, "start-up", e); splash?.Close(); d.Shutdown(1); }
                }, DispatcherPriority.Background);
            }
        }
        base.OnFrameworkInitializationCompleted();
    }

    void StartUp(IClassicDesktopStyleApplicationLifetime d, string[] args, Splash? splash) {
        {
            {
                Core.Manager.Start();
                Core.WebClient.Init();
                Core.WebClient.Covered += (pid, place) => Avalonia.Threading.Dispatcher.UIThread.Post(() => UI.WebClientCover.Start(pid, place));
                Core.Lan.StartFromSaved();
                Core.Telegram.StartFromSaved();
                Core.Alerts.Start();
                Core.Loading.Start(); LoadingWindow.Hook();
                Core.Discord.Start();
                Core.Staff.Start();
                Core.Monitors.Start();
                Core.Farm.StartLoop();
                Core.History.Start();
                Core.Battery.Start();
                Core.FocusFps.Start();
                Core.CpuWatch.Start();
                Core.CloseWatch.Start();
                Core.AppFps.Start();
                Core.Hotkeys.Apply();
                Core.Silent.Start();
                Core.Update.Start();
                Task.Run(Core.Update.CleanOld);
                if (Environment.GetCommandLineArgs().Contains("--update-failed"))
                    DispatcherTimer.RunOnce(() => UI.MainWindow.I?.Toast("The update couldn't replace Rhyolite's file (something had it open). Try updating again, or close any app using RhyoliteMcp first"), TimeSpan.FromSeconds(4));
                Core.AccountServices.Start();
                Core.KeepAwake.Start();
                Core.AntiAfk.Start();
                Docking.Restore(Environment.GetCommandLineArgs().Contains("--keep-docked") || Environment.GetCommandLineArgs().Contains("--after-update"));
                Task.Run(async () => { Core.Installer.ClaimLinks(); try { await Core.Installer.CurrentPlayer(); } catch { } }); // Roblox links (joining from the website) open the current Roblox version
                Task.Run(() => { try { AccountLauncher.AllowMultiple(); } catch { } }); // Multi Roblox: take Roblox's mutex as soon as the app starts
                Core.Optimise.Start();
                Core.DecompService.Start();
                Core.TempGuard.Start();
                // every few minutes, the memory the app no longer uses is tidied up and handed back (big buffers left it
                // spread out, and the app's memory crept up over hours even though little of it was in use)
                new Thread(() => {
                    while (true) {
                        Thread.Sleep(TimeSpan.FromMinutes(4));
                        try { System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce; GC.Collect(2, GCCollectionMode.Forced, true, true); GC.WaitForPendingFinalizers(); } catch { }
                    }
                }) { IsBackground = true, Name = "memory tidy", Priority = ThreadPriority.BelowNormal }.Start();
                d.MainWindow = new MainWindow();
                d.Exit += (_, _) => { Core.CloseWatch.Clean(); MultiRoblox.BeforeExit(); Docking.UndockAllBounded(); Core.Procs.Os.ReleaseAll(); Core.Server.Stop(); };
                d.MainWindow.Opened += (_, _) => { if (d.MainWindow.TryGetPlatformHandle() is { } h) Docking.AppWindow = h.Handle; };
                // after an update with Robloxes docked: straight back to Instances, so they go back in place
                if (Docking.DockedPids.Count > 0 && d.MainWindow is UI.MainWindow mw0) d.MainWindow.Opened += (_, _) => { mw0.S.View = "robloxes"; mw0.RenderAll(); };
                // docked Roblox windows move with the app in the same moment
                if (OperatingSystem.IsWindows()) Win32Properties.AddWndProcHookCallback(d.MainWindow, (IntPtr hwnd, uint msg, IntPtr wp, IntPtr lp, ref bool handled) => { if (msg is 0x0216 or 0x0047 or 0x0231 or 0x0232) Docking.OnAppMessage(hwnd, msg, lp); return IntPtr.Zero; });
                Core.Update.Restart += () => Dispatcher.UIThread.Post(() => d.Shutdown());
                Core.Server.ShowRequested += () => Dispatcher.UIThread.Post(() => { var w = d.MainWindow; if (w == null) return; if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal; w.Show(); w.Activate(); });
                // the window shows (set after start-up, so it's shown here), then the loading screen goes
                d.MainWindow.Opened += (_, _) => Dispatcher.UIThread.Post(() => splash?.Close(), DispatcherPriority.Background);
                d.MainWindow.Show();
            }
            if (Program.Testing) TestHooks.Attach((MainWindow?)(d.MainWindow as MainWindow));
        }
    }
}
