using System.Numerics;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Windows.UI.ViewManagement;

namespace WidgetHost;

public sealed partial class CopilotView
{
    // Room for the shadow.
    internal const int Halo = 24;
    private const int Radius = 16, Tallest = 600, Frame = 2 * Halo + 2;
    private readonly List<ResizeEdge> edges = [];
    private double? chosen;

    internal bool CardsOnLeft { get; set; } = true;
    internal event Action<double>? Fitted;
    internal event Action<Sides, Pull>? Resized;
    internal bool CanResize { set => edges.ForEach(edge => edge.IsHitTestVisible = value); }

    // Null follows the list.
    internal double? ChosenHeight { set { if (chosen != value) { chosen = value; FitToList(); } } }

    // Windows omits rounded corners and shadows in remote sessions and some virtual machines, so draw both here.
    private void Float()
    {
        Surface.Margin = Backdrop.Margin = new Thickness(Halo);
        Surface.Style = (Style)Resources["Surface"];
        foreach (var sides in new[] { Sides.Left, Sides.Right, Sides.Top, Sides.Bottom,
            Sides.Top | Sides.Left, Sides.Top | Sides.Right, Sides.Bottom | Sides.Left, Sides.Bottom | Sides.Right })
        {
            var edge = new ResizeEdge(sides, Halo);
            edge.Pulled += pull =>
            {
                CloseCard();
                Resized?.Invoke(sides, pull);
            };
            edges.Add(edge);
            ((Grid)Content).Children.Add(edge);
        }

        ActualThemeChanged += (_, _) => CastShadow();
        Backdrop.SizeChanged += (_, _) => CastShadow();
        Body.SizeChanged += (_, _) => FitToList();
    }

    private void FitToList()
    {
        if (open != null) return; // Resizing the window would close the menu.
        double? set = Compact ? null : chosen;
        double room = set - Frame ?? Tallest;
        EmptyPanel.MinHeight = set == null ? 0 : Math.Max(0, room - Header.ActualHeight - Body.Padding.Top - Body.Padding.Bottom - 4);
        Scroller.VerticalScrollBarVisibility = Body.ActualHeight > room ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden;
        Fitted?.Invoke(set ?? Math.Min(Tallest, Body.ActualHeight) + Frame);
    }

    private string Theme => new AccessibilitySettings().HighContrast ? "HighContrast" : ActualTheme == ElementTheme.Dark ? "Dark" : "Light";

    private Brush Themed(string key)
    {
        var brushes = (ResourceDictionary)Resources.ThemeDictionaries[Theme];
        return (Brush)(brushes.ContainsKey(key) ? brushes[key] : brushes["RestBrush"]);
    }

    private void CastShadow()
    {
        var size = new Vector2((float)Backdrop.ActualWidth, (float)Backdrop.ActualHeight);
        if (size.X < 1 || size.Y < 1) return;
        var compositor = ElementCompositionPreview.GetElementVisual(Backdrop).Compositor;
        var outline = compositor.CreateRoundedRectangleGeometry();
        outline.Size = size;
        outline.CornerRadius = new Vector2(Radius);
        var shape = compositor.CreateSpriteShape(outline);
        shape.FillBrush = compositor.CreateColorBrush(Microsoft.UI.Colors.Black);
        var silhouette = compositor.CreateShapeVisual();
        silhouette.Size = size;
        silhouette.Shapes.Add(shape);
        var picture = compositor.CreateVisualSurface();
        picture.SourceVisual = silhouette;
        picture.SourceSize = size;

        var layers = compositor.CreateContainerVisual();
        float strength = ActualTheme == ElementTheme.Dark ? 2.2f : 1;
        foreach (var (blur, drop, opacity) in new[] { (4f, 1f, 0.08f), (22f, 8f, 0.20f) })
        {
            var shadow = compositor.CreateDropShadow();
            shadow.Mask = compositor.CreateSurfaceBrush(picture);
            shadow.BlurRadius = blur;
            shadow.Offset = new Vector3(0, drop, 0);
            shadow.Color = Microsoft.UI.Colors.Black;
            shadow.Opacity = opacity * strength;
            var caster = compositor.CreateSpriteVisual();
            caster.Size = size;
            caster.Shadow = shadow;
            layers.Children.InsertAtBottom(caster);
        }
        ElementCompositionPreview.SetElementChildVisual(Backdrop, layers);
    }
}

[Flags]
internal enum Sides { Left = 1, Top = 2, Right = 4, Bottom = 8 }

internal enum Pull { Start, Move }

internal sealed partial class ResizeEdge : Grid
{
    internal event Action<Pull>? Pulled;

    internal ResizeEdge(Sides sides, double halo)
    {
        const double outside = 7, inside = 3, corner = 18;
        bool left = sides.HasFlag(Sides.Left), right = sides.HasFlag(Sides.Right), top = sides.HasFlag(Sides.Top), bottom = sides.HasFlag(Sides.Bottom);
        bool across = left || right, along = top || bottom;
        double near = halo - outside, clear = near + corner;
        HorizontalAlignment = left ? HorizontalAlignment.Left : right ? HorizontalAlignment.Right : HorizontalAlignment.Stretch;
        VerticalAlignment = top ? VerticalAlignment.Top : bottom ? VerticalAlignment.Bottom : VerticalAlignment.Stretch;
        if (across) Width = along ? corner : outside + inside;
        if (along) Height = across ? corner : outside + inside;
        Margin = new Thickness(across ? near : clear, along ? near : clear, across ? near : clear, along ? near : clear);
        Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        ProtectedCursor = InputSystemCursor.Create(!along ? InputSystemCursorShape.SizeWestEast : !across ? InputSystemCursorShape.SizeNorthSouth
            : left == top ? InputSystemCursorShape.SizeNorthwestSoutheast : InputSystemCursorShape.SizeNortheastSouthwest);
        PointerPressed += (_, e) => { if (e.Handled = CapturePointer(e.Pointer)) Pulled?.Invoke(Pull.Start); };
        PointerReleased += (_, e) => ReleasePointerCapture(e.Pointer);
        PointerMoved += (_, _) => { if (PointerCaptures?.Count > 0) Pulled?.Invoke(Pull.Move); };
    }
}
