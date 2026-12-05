using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Rhyolite.Core;
namespace Rhyolite.UI;

/// Rhyolite Decomp's window over the app: the rebuilt source (or the raw bytecode), copy it or open it in the editor
public static class DecompView {
    static MainWindow W => MainWindow.I!;
    static Border? open;

    public static void Show(string title, byte[] bytecode) {
        Close();
        var body = new Panel();
        body.Children.Add(Center(U.V(10, U.T("Decompiling " + title + "…", 14, .8), U.T("Rhyolite Decomp", 11, .45))));
        string source = "", asm = "";
        bool showAsm = false;
        Border? copy = null, edit = null, view = null;
        void Draw() {
            body.Children.Clear();
            body.Children.Add(new Border { CornerRadius = new CornerRadius(10), ClipToBounds = true, Child = Editor.Viewer(showAsm ? asm : source) });
        }
        copy = U.Btn("Copy", () => { _ = W.Clipboard?.SetTextAsync(showAsm ? asm : source); W.Toast("Copied"); }, height: 30, icon: "copy");
        edit = U.Btn("Open in Editor", () => { Editor.OpenCode(title, source); Close(); W.S.View = "editor"; W.RenderAll(); }, primary: true, height: 30, icon: "file-code");
        view = U.Btn("Bytecode", () => { showAsm = !showAsm; if (FindText(view!) is { } vt) vt.Text = showAsm ? "Source" : "Bytecode"; Draw(); }, height: 30, icon: "binary", tip: "Switch between the rebuilt source and the raw instructions");
        copy.IsEnabled = edit.IsEnabled = view.IsEnabled = false;
        var head = U.Row(10, Icons.Make("braces", 18, "Acc"), U.V(1, U.T(title, 15, bold: true), U.T("Rhyolite Decomp", 11, .5)).Star(), view, copy, edit, U.Btn("Close", Close, height: 30));
        var dock = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(head, Dock.Top); head.Margin = new Thickness(0, 0, 0, 12);
        dock.Children.Add(head); dock.Children.Add(body);
        var box = U.Box(dock, "BgSolid", "Out", 16, 16);
        box.Margin = new Thickness(40, 30); box.MaxWidth = 1100;
        var o = new Border { Background = new SolidColorBrush(Color.FromArgb(160, 0, 0, 0)), Child = box };
        o.PointerPressed += (_, e) => { if (e.Source == o) Close(); };
        open = o;
        W.AddOverlay(o);
        Anim.In(box, 8, 1, 160);
        Task.Run(() => {
            var s = DecompService.Run(bytecode, title);
            var a = Decompiler.Disassemble(bytecode);
            Dispatcher.UIThread.Post(() => {
                if (open != o) return;
                source = s; asm = a; copy.IsEnabled = edit.IsEnabled = view.IsEnabled = true; Draw();
            });
        });
    }
    public static void Error(string title, string text) {
        Close();
        W.Toast(title + ": " + text);
    }
    static TextBlock? FindText(Control c) => c is TextBlock t ? t : c is Decorator d && d.Child != null ? FindText(d.Child) : c is Panel p ? p.Children.Select(FindText).FirstOrDefault(x => x != null) : null;
    static Control Center(Control c) { c.HorizontalAlignment = HorizontalAlignment.Center; c.VerticalAlignment = VerticalAlignment.Center; return c; }
    public static void Close() { if (open != null) { W.RootPanel.Children.Remove(open); open = null; } }
}
