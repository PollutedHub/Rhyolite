using System.Net;
using System.Text;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Rhyolite.UI;
namespace Rhyolite;

/// Test mode only: drives the screen-less window over http://127.0.0.1:47830
///   /shot?path=...      save a screenshot     /click?x=&y=[&button=right]     /type?text=...
///   /key?name=Enter     /eval?what=view|tab   (answers with a bit of state)
static class TestHooks {
    public static void Attach(MainWindow? w) {
        if (w == null) return;
        w.Show();
        var l = new HttpListener(); l.Prefixes.Add("http://127.0.0.1:47830/"); l.Start();
        _ = Task.Run(async () => {
            while (true) {
                var c = await l.GetContextAsync();
                var q = c.Request.QueryString; string reply = "ok";
                try {
                    reply = await Dispatcher.UIThread.InvokeAsync(() => {
                        switch (c.Request.Url!.AbsolutePath) {
                            case "/shot": {
                                Dispatcher.UIThread.RunJobs();
                                var f = w.CaptureRenderedFrame(); f?.Save(q["path"] ?? "/tmp/shot.png"); return f == null ? "no frame" : "saved";
                            }
                            case "/builderexport": {
                                var stj = q["layout"] is { Length: > 0 } lp ? (System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse(System.IO.File.ReadAllText(lp))! : Core.UiBuild.Fresh();
                                return Core.UiBuild.Export(stj, q["target"] ?? "rhyolite");
                            }
                            case "/covershot": { // the WebClient loading screen, drawn off screen as WebClientCover does
                                var v = new LoadingView(withSkip: false, cover: true);
                                var st = new Core.Loading.State { Place = 72858262610964, Since = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - 4000, StepAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - 2000, Begun = DateTime.UtcNow };
                                st.To(1, "Joining the server");
                                for (int i = 0; i < 30; i++) v.Step(st, 0.04);
                                var size = new Avalonia.Size(1280, 720);
                                v.Measure(size); v.Arrange(new Rect(size));
                                var rtb = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(1280, 720), new Vector(96, 96));
                                var t0 = DateTime.UtcNow; rtb.Render(v); var ms = (DateTime.UtcNow - t0).TotalMilliseconds;
                                rtb.Save(q["path"] ?? "/tmp/covershot.png");
                                return $"saved in {ms:0} ms";
                            }
                            case "/dancer": { // the stickman in one move at one beat, drawn off screen: ?move=&beat=&path=  (no move: the list of moves)
                                if (q["move"] == null) return string.Join("\n", Enumerable.Range(0, Dancer.Moves).Select(i => $"{i} {Dancer.NameOf(i)} {Dancer.BeatsOf(i)}"));
                                var v = new StickmanAt(int.Parse(q["move"]!), double.Parse(q["beat"] ?? "0", System.Globalization.CultureInfo.InvariantCulture));
                                int px = int.Parse(q["size"] ?? "360");
                                var size = new Avalonia.Size(px, px);
                                v.Measure(size); v.Arrange(new Rect(size));
                                var rtb = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(px, px), new Vector(96, 96));
                                rtb.Render(v); rtb.Save(q["path"] ?? "/tmp/dancer.png");
                                return "saved";
                            }
                            case "/shotcover": {
                                Dispatcher.UIThread.RunJobs();
                                var f = LoadingWindow.I?.CaptureRenderedFrame(); f?.Save(q["path"] ?? "/tmp/cover.png"); return f == null ? "no cover" : "saved";
                            }
                            case "/click": {
                                var p = new Point(double.Parse(q["x"]!), double.Parse(q["y"]!));
                                var btn = q["button"] == "right" ? MouseButton.Right : MouseButton.Left;
                                w.MouseMove(p); w.MouseDown(p, btn); w.MouseUp(p, btn); Dispatcher.UIThread.RunJobs(); return "clicked";
                            }
                            case "/drag": {
                                var a = new Point(double.Parse(q["x"]!), double.Parse(q["y"]!)); var b = new Point(double.Parse(q["x2"]!), double.Parse(q["y2"]!));
                                w.MouseMove(a); w.MouseDown(a, MouseButton.Left);
                                for (int i = 1; i <= 8; i++) w.MouseMove(a + (b - a) * (i / 8.0));
                                w.MouseUp(b, MouseButton.Left); Dispatcher.UIThread.RunJobs(); return "dragged";
                            }
                            case "/type": w.KeyTextInput(q["text"] ?? ""); Dispatcher.UIThread.RunJobs(); return "typed";
                            case "/key": {
                                var k = Enum.Parse<Key>(q["name"] ?? "Enter");
                                var mods = q["ctrl"] == "1" ? RawInputModifiers.Control : RawInputModifiers.None;
                                w.KeyPress(k, mods, PhysicalKey.None, null); w.KeyRelease(k, mods, PhysicalKey.None, null); Dispatcher.UIThread.RunJobs(); return "pressed";
                            }
                            case "/eval": return q["what"] switch { "view" => w.S.View, "tab" => w.S.Tab ?? "", "values" => System.Text.Json.JsonSerializer.Serialize(w.S.Values.ToDictionary(kv => kv.Key, kv => kv.Value?.ToJsonString())), "space" => Rhyolite.UI.SpaceView.Current?.Where() ?? "",
                "stickman" => Rhyolite.UI.StickmanView.Current?.Where() ?? "", _ => "?" };
                            case "/pagetimes": {
                                // build + measure + arrange each settings page, timed (test only)
                                var sb = new System.Text.StringBuilder();
                                var mi = typeof(Options).GetMethod("PageBody", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
                                for (int rep = 0; rep < 2; rep++)
                                foreach (var (id, _, _) in Options.Pages) {
                                    var sw = System.Diagnostics.Stopwatch.StartNew();
                                    var c = (Avalonia.Controls.Control)mi.Invoke(null, new object[] { id })!;
                                    long build = sw.ElapsedMilliseconds;
                                    c.Measure(new Avalonia.Size(780, double.PositiveInfinity)); c.Arrange(new Avalonia.Rect(c.DesiredSize));
                                    sb.AppendLine($"{rep} {id,-10} build {build,4} ms  layout {sw.ElapsedMilliseconds - build,4} ms");
                                }
                                return sb.ToString();
                            }
                            case "/game": w.S.Game = true; w.S.View = q["view"] ?? "explorer"; if (q["probe"] == "1") { try { Explorer.Render(); } catch (Exception pe) { return pe.ToString(); } } w.RenderAll(); Dispatcher.UIThread.RunJobs(); return "game";
                            case "/msg": {
                                var m = System.Text.Json.Nodes.JsonNode.Parse(q["json"] ?? "{}")!.AsObject();
                                typeof(MainWindow).GetMethod("Handle", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(w, new object[] { m });
                                Dispatcher.UIThread.RunJobs(); return "handled";
                            }
                            case "/view": w.S.View = q["name"] ?? "loader"; w.RenderAll(); Dispatcher.UIThread.RunJobs(); return w.S.View;
                            case "/size": w.Width = double.Parse(q["w"]!); w.Height = double.Parse(q["h"]!); return "sized";
                        }
                        return "unknown";
                    });
                } catch (Exception ex) { reply = "error: " + ex.Message; }
                var buf = Encoding.UTF8.GetBytes(reply); c.Response.OutputStream.Write(buf); c.Response.Close();
            }
        });
    }
}
