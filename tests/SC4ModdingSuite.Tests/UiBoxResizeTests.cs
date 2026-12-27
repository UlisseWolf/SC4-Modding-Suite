using SC4ModdingSuite.Models;

namespace SC4ModdingSuite.Tests;

/// <summary>Which edge of a box the mouse is on, and where the edges end up when it is dragged.</summary>
public sealed class UiBoxResizeTests
{
    private static readonly UiRect Box = new(100, 50, 200, 90);

    [Theory]
    [InlineData(100, 70, UiBoxEdges.Left)]
    [InlineData(200, 70, UiBoxEdges.Right)]
    [InlineData(150, 50, UiBoxEdges.Top)]
    [InlineData(150, 90, UiBoxEdges.Bottom)]
    [InlineData(100, 50, UiBoxEdges.Left | UiBoxEdges.Top)]
    [InlineData(200, 50, UiBoxEdges.Right | UiBoxEdges.Top)]
    [InlineData(100, 90, UiBoxEdges.Left | UiBoxEdges.Bottom)]
    [InlineData(200, 90, UiBoxEdges.Right | UiBoxEdges.Bottom)]
    // Just outside and just inside still count: an edge is one pixel wide.
    [InlineData(97, 70, UiBoxEdges.Left)]
    [InlineData(103, 70, UiBoxEdges.Left)]
    [InlineData(203, 93, UiBoxEdges.Right | UiBoxEdges.Bottom)]
    [InlineData(150, 70, UiBoxEdges.None)]
    [InlineData(90, 70, UiBoxEdges.None)]
    // In line with an edge, but far from the box.
    [InlineData(100, 200, UiBoxEdges.None)]
    public void The_edge_under_the_mouse_is_found(double x, double y, UiBoxEdges expected) =>
        Assert.Equal(expected, UiBoxResize.EdgesAt(Box, x, y));

    /// <summary>Otherwise a small box could only be resized, never moved.</summary>
    [Theory]
    [InlineData(8, 8)]
    [InlineData(100, 8)]
    [InlineData(4, 4)]
    public void The_middle_of_a_small_box_is_not_an_edge(int width, int height) =>
        Assert.Equal(UiBoxEdges.None, UiBoxResize.EdgesAt(new UiRect(0, 0, width, height), width / 2.0, height / 2.0));

    [Theory]
    [InlineData(UiBoxEdges.Left, 90, 50, 200, 90)]
    [InlineData(UiBoxEdges.Right, 100, 50, 190, 90)]
    [InlineData(UiBoxEdges.Top, 100, 55, 200, 90)]
    [InlineData(UiBoxEdges.Bottom, 100, 50, 200, 95)]
    [InlineData(UiBoxEdges.Left | UiBoxEdges.Bottom, 90, 50, 200, 95)]
    [InlineData(UiBoxEdges.None, 100, 50, 200, 90)]
    public void Only_the_dragged_edges_move(UiBoxEdges edges, int left, int top, int right, int bottom) =>
        Assert.Equal(new UiRect(left, top, right, bottom), UiBoxResize.Drag(Box, edges, -10, 5));

    [Theory]
    [InlineData(UiBoxEdges.Left, 500, 0, 199, 50, 200, 90)]
    [InlineData(UiBoxEdges.Right, -500, 0, 100, 50, 101, 90)]
    [InlineData(UiBoxEdges.Top, 0, 500, 100, 89, 200, 90)]
    [InlineData(UiBoxEdges.Bottom, 0, -500, 100, 50, 200, 51)]
    public void An_edge_stops_before_the_opposite_one(UiBoxEdges edges, int x, int y, int left, int top, int right, int bottom) =>
        Assert.Equal(new UiRect(left, top, right, bottom), UiBoxResize.Drag(Box, edges, x, y));
}
