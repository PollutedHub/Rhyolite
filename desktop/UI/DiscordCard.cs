using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Rhyolite.Core;
namespace Rhyolite.UI;

/// The bottom of the sidebar: the Discord account signed in on this PC (picture, name, @username), read from
/// Discord itself over its local connection, the same one Rich Presence uses. Clicking it opens the Discord options.
public static class DiscordCard {
    static readonly Dictionary<string, Task<byte[]?>> pics = new();
    static Task<byte[]?> Pic(string url) {
        lock (pics) {
            if (!pics.TryGetValue(url, out var t)) pics[url] = t = Task.Run(async () => { try { return (byte[]?)await RobloxWeb.Http.GetByteArrayAsync(url); } catch { return null; } });
            return t;
        }
    }

    public static Control Build() {
        var host = new Border { Margin = new Thickness(6), Padding = new Thickness(10, 8), CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1) };
        host.Bg("Main"); host.Edge("Out"); host.Hand();
        host.PointerEntered += (_, _) => host.Edge("Acc");
        host.PointerExited += (_, _) => host.Edge("Out");
        string sig = "#";
        void Draw() {
            var m = Discord.User;
            var staff = Staff.Of(m?.Id);
            var s = m == null ? "" : m.Id + m.Name + m.Username + m.Avatar + "|" + staff;
            if (s == sig) return; sig = s;
            if (m == null) {
                var ic = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(17), Child = Icons.Make("message-circle", 16, "Font") };
                ic.Bg("MainHalf"); ic.Child.HorizontalAlignment = HorizontalAlignment.Center; ic.Child.VerticalAlignment = VerticalAlignment.Center;
                host.Child = U.Row(10, ic, U.V(1, U.T("Discord", 13, bold: true), U.T("Not open on this PC", 11, .5)).Star());
                ToolTip.SetTip(host, "Open Discord and your account shows here");
                return;
            }
            var letter = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(17), Child = U.T(m.Name.Length > 0 ? m.Name[..1].ToUpperInvariant() : "?", 14, bold: true) };
            letter.Bg("AccSoft"); letter.Child.HorizontalAlignment = HorizontalAlignment.Center; letter.Child.VerticalAlignment = VerticalAlignment.Center;
            var av = Launched.RemoteImageOr(Pic(m.AvatarUrl), 34, 17, letter);
            var dot = new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Background = new SolidColorBrush(Color.Parse("#23A55A")), BorderThickness = new Thickness(2), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };
            dot.Edge("Main");
            var pic = new Panel { Width = 34, Height = 34, Children = { av, dot } };
            var name = U.T(U.Clean(m.Name), 13, bold: true); name.TextTrimming = TextTrimming.CharacterEllipsis;
            var user = U.T("@" + U.Clean(m.Username), 11, .55); user.TextTrimming = TextTrimming.CharacterEllipsis;
            var info = U.V(1, name, user).Star(); info.ClipToBounds = true;
            if (staff != null) info.Children.Add(Badge(staff));
            host.Child = U.Row(10, pic, info);
            ToolTip.SetTip(host, staff != null ? $"Rhyolite {staff.Role} · click for Discord options" : "Signed in to Discord · click for Discord options");
        }
        host.Click(() => { Options.Page = "discord"; Settings.Open(); });
        Draw();
        Discord.UserChanged += () => Dispatcher.UIThread.Post(Draw);
        Staff.Changed += () => Dispatcher.UIThread.Post(Draw);
        return host;
    }

    /// the staff role pill: the role's colour, its icon and name
    static Control Badge(Staff.Member st) {
        var c = Color.Parse(st.Color);
        var fg = new SolidColorBrush(c);
        var icon = Icons.Make(st.Icon, 11, brush: fg);
        var text = new TextBlock { Text = st.Role, FontSize = 10, FontWeight = FontWeight.Bold, Foreground = fg, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { icon, text } };
        return new Border {
            Child = row, Padding = new Thickness(6, 1, 7, 1), Margin = new Thickness(0, 3, 0, 0), CornerRadius = new CornerRadius(999),
            Background = new SolidColorBrush(Color.FromArgb(0x26, c.R, c.G, c.B)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x66, c.R, c.G, c.B)), BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
    }
}
