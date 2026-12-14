using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using RatioConsole.Core.Input;
using RatioConsole.Core.Navigation;

namespace RatioConsole.App.Shell;

/// <summary>
/// Bewegt den Tastaturfokus räumlich innerhalb eines Bereichs (Seite, Blatt). Auch Elemente außerhalb des
/// sichtbaren Ausschnitts zählen, damit Reihen beim Weiterdrücken nachrollen.
/// </summary>
public static class FocusMover
{
    /// <summary>Elemente mit diesem Wert sind für das Steuerkreuz unsichtbar (z. B. ausgeblendete Hilfsknöpfe).</summary>
    public static readonly DependencyProperty SkipProperty = DependencyProperty.RegisterAttached(
        "Skip", typeof(bool), typeof(FocusMover), new FrameworkPropertyMetadata(false));

    public static bool GetSkip(DependencyObject element) => (bool)element.GetValue(SkipProperty);
    public static void SetSkip(DependencyObject element, bool value) => element.SetValue(SkipProperty, value);

    public static bool Move(FrameworkElement scope, UiAction direction)
    {
        var targets = Focusables(scope).ToList();
        if (targets.Count == 0) return false;
        if (Keyboard.FocusedElement is not FrameworkElement current || !scope.IsAncestorOf(current))
            return FocusFirst(scope);

        var from = BoundsIn(scope, current);
        var rects = targets.Select(t => BoundsIn(scope, t)).ToList();
        int? next = SpatialNavigator.FindNext(from, rects, ToNavDirection(direction));
        if (next is not { } index) return false;
        return targets[index].Focus();
    }

    public static bool FocusFirst(FrameworkElement scope)
    {
        var first = Focusables(scope)
            .OrderBy(e => BoundsIn(scope, e).Y)
            .ThenBy(e => BoundsIn(scope, e).X)
            .FirstOrDefault();
        return first?.Focus() ?? false;
    }

    public static IEnumerable<FrameworkElement> Focusables(DependencyObject root)
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            if (VisualTreeHelper.GetChild(root, i) is not FrameworkElement child || child.Visibility != Visibility.Visible) continue;
            if (GetSkip(child)) continue;
            if (child.Focusable && child.IsEnabled && child.IsVisible)
            {
                yield return child;
                continue;
            }
            foreach (var nested in Focusables(child)) yield return nested;
        }
    }

    private static RectD BoundsIn(FrameworkElement scope, FrameworkElement element)
    {
        var rect = element.TransformToAncestor(scope).TransformBounds(new Rect(element.RenderSize));
        return new RectD(rect.X, rect.Y, rect.Width, rect.Height);
    }

    private static NavDirection ToNavDirection(UiAction direction) => direction switch
    {
        UiAction.Up => NavDirection.Up,
        UiAction.Down => NavDirection.Down,
        UiAction.Left => NavDirection.Left,
        _ => NavDirection.Right,
    };
}
