using System;

namespace SC4ModdingSuite.Models;

/// <summary>A rectangle as a UI layout stores it: "(left,top,right,bottom)".</summary>
public readonly record struct UiRect(int Left, int Top, int Right, int Bottom);

/// <summary>The edges of a box held by the mouse: two of them at a corner.</summary>
[Flags]
public enum UiBoxEdges
{
    None = 0,
    Left = 1,
    Top = 2,
    Right = 4,
    Bottom = 8,
}

/// <summary>
/// Resizing a box of the UI preview by dragging its edges. Only the arithmetic is here, so it
/// can be tested without a window; the mouse is handled by UiPreviewControl.
/// </summary>
public static class UiBoxResize
{
    /// <summary>How far from an edge the mouse still holds it, in pixels.</summary>
    private const double GrabDistance = 4;

    /// <summary>A box smaller than this can't be seen or grabbed again.</summary>
    private const int MinimumSize = 1;

    /// <summary>The edges at this point, or None if it is well inside the box or away from it.</summary>
    public static UiBoxEdges EdgesAt(UiRect box, double x, double y)
    {
        if (x < box.Left - GrabDistance || x > box.Right + GrabDistance ||
            y < box.Top - GrabDistance || y > box.Bottom + GrabDistance)
        {
            return UiBoxEdges.None;
        }

        return EdgeAlong(x, box.Left, box.Right, UiBoxEdges.Left, UiBoxEdges.Right)
            | EdgeAlong(y, box.Top, box.Bottom, UiBoxEdges.Top, UiBoxEdges.Bottom);
    }

    private static UiBoxEdges EdgeAlong(double position, int start, int end, UiBoxEdges startEdge, UiBoxEdges endEdge)
    {
        // Inside a small box the edges take a quarter of it each, so its middle still moves it.
        var inside = Math.Min(GrabDistance, (end - start) / 4.0);
        if (position <= start + inside)
        {
            return startEdge;
        }

        return position >= end - inside ? endEdge : UiBoxEdges.None;
    }

    /// <summary>Moves the held edges by this distance; each stops just before the opposite one.</summary>
    public static UiRect Drag(UiRect box, UiBoxEdges edges, int deltaX, int deltaY)
    {
        if (edges.HasFlag(UiBoxEdges.Left))
        {
            box = box with { Left = Math.Min(box.Left + deltaX, box.Right - MinimumSize) };
        }

        if (edges.HasFlag(UiBoxEdges.Right))
        {
            box = box with { Right = Math.Max(box.Right + deltaX, box.Left + MinimumSize) };
        }

        if (edges.HasFlag(UiBoxEdges.Top))
        {
            box = box with { Top = Math.Min(box.Top + deltaY, box.Bottom - MinimumSize) };
        }

        if (edges.HasFlag(UiBoxEdges.Bottom))
        {
            box = box with { Bottom = Math.Max(box.Bottom + deltaY, box.Top + MinimumSize) };
        }

        return box;
    }
}
