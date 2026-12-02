using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
namespace Rhyolite.UI;

/// Slim scroll bars (a thin rounded thumb, no arrows or grey track), used for every ScrollViewer in the app.
public static class ThinScroll {
    public static ControlTheme Theme() => new(typeof(ScrollBar)) {
        Setters = {
            new Setter(ScrollBar.TemplateProperty, new FuncControlTemplate<ScrollBar>((sb, _) => {
                bool vertical = sb.Orientation == Orientation.Vertical;
                var thumbBox = new Border { CornerRadius = new CornerRadius(3), Opacity = .35 };
                thumbBox.Bind(Border.BackgroundProperty, thumbBox.GetResourceObservable("Font"));
                var thumb = new Thumb { Template = new FuncControlTemplate<Thumb>((_, _) => thumbBox) };
                thumb.PointerEntered += (_, _) => thumbBox.Opacity = .6;
                thumb.PointerExited += (_, _) => thumbBox.Opacity = .35;
                var track = new Track {
                    Name = "track", Thumb = thumb, Orientation = sb.Orientation, IsDirectionReversed = vertical,
                    [!Track.MinimumProperty] = sb[!RangeBase.MinimumProperty],
                    [!Track.MaximumProperty] = sb[!RangeBase.MaximumProperty],
                    [!!Track.ValueProperty] = sb[!!RangeBase.ValueProperty],
                    [!Track.ViewportSizeProperty] = sb[!ScrollBar.ViewportSizeProperty],
                };
                return new Border {
                    Background = Brushes.Transparent, Child = track,
                    Width = vertical ? 10 : double.NaN, Height = vertical ? double.NaN : 10, Padding = new Thickness(2),
                };
            })),
        },
    };
}
