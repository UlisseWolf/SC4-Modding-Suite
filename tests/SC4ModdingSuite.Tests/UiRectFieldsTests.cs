using System.Globalization;
using SC4ModdingSuite.Models;

namespace SC4ModdingSuite.Tests;

/// <summary>
/// A UI layout stores a rectangle as "(left,top,right,bottom)". The fields of the Properties
/// dialog show left, top, width and height, as Ilive Reader does.
/// </summary>
public sealed class UiRectFieldsTests
{
    private static UiLegacyProp Area(string value) => new() { Key = "area", Value = value };

    [Fact]
    public void The_size_is_shown_instead_of_the_right_and_bottom_edges()
    {
        var area = Area("(145,46,267,70)");

        Assert.Equal((145m, 46m, 122m, 24m), (area.RectLeft, area.RectTop, area.RectWidth, area.RectHeight));
    }

    [Fact]
    public void Left_and_top_move_the_rectangle_and_width_and_height_resize_it()
    {
        var area = Area("(18,46,140,70)");

        area.RectLeft = 145;
        Assert.Equal("(145,46,267,70)", area.Value);
        area.RectTop = 48;
        Assert.Equal("(145,48,267,72)", area.Value);
        area.RectWidth = 100;
        Assert.Equal("(145,48,245,72)", area.Value);
        area.RectHeight = 20;
        Assert.Equal("(145,48,245,68)", area.Value);
    }

    [Theory]
    [InlineData("(145,46,267,70)")]
    [InlineData("(-10,-20,30,40)")]
    // Right before left: unusual, but a file may have it, and showing it must not repair it.
    [InlineData("(50,60,20,10)")]
    public void Writing_back_the_fields_as_they_are_changes_nothing(string value)
    {
        var area = Area(value);
        var changes = 0;
        area.PropertyChanged += (_, _) => changes++;

        area.RectLeft = area.RectLeft;
        area.RectTop = area.RectTop;
        area.RectWidth = area.RectWidth;
        area.RectHeight = area.RectHeight;

        Assert.Equal(value, area.Value);
        Assert.Equal(0, changes);
    }

    [Fact]
    public void Every_field_is_told_about_a_new_value()
    {
        var area = Area("(0,0,1,1)");
        var told = new List<string?>();
        area.PropertyChanged += (_, e) => told.Add(e.PropertyName);

        area.Value = "(1,2,30,40)";

        foreach (var field in new[] { nameof(area.RectLeft), nameof(area.RectTop), nameof(area.RectWidth), nameof(area.RectHeight) })
        {
            Assert.Contains(field, told);
        }
    }

    [Fact]
    public void A_number_too_large_for_the_file_is_limited_and_not_wrapped_around()
    {
        var area = Area("(10,0,20,5)");

        area.RectWidth = int.MaxValue;
        Assert.Equal("(10,0,2147483647,5)", area.Value);
        area.RectTop = -99999999999m;
        Assert.StartsWith("(10,-2147483648,", area.Value);
    }

    [Theory]
    [InlineData(99999999999)]
    [InlineData(-99999999999)]
    public void A_position_too_large_keeps_the_size(long position)
    {
        var area = Area("(18,46,267,70)");
        area.RectLeft = position;
        area.RectTop = position;
        Assert.Equal((249m, 24m), (area.RectWidth, area.RectHeight));

        area.RectLeft = 18;
        area.RectTop = 46;
        Assert.Equal("(18,46,267,70)", area.Value);
    }

    [Fact]
    public void A_fraction_is_dropped_and_the_size_kept()
    {
        var area = Area("(18,46,267,70)");
        area.RectLeft = -1.5m;
        Assert.Equal("(-1,46,248,70)", area.Value);
    }

    [Fact]
    public void Numbers_are_written_the_same_way_in_every_culture()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            // Swedish writes a minus sign that is not the ASCII hyphen.
            CultureInfo.CurrentCulture = new CultureInfo("sv-SE");
            var area = Area("(0,0,20,5)");
            area.RectLeft = -3;
            Assert.Equal("(-3,0,17,5)", area.Value);
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }
}
