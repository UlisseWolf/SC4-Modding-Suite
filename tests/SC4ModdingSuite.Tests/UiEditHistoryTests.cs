using SC4ModdingSuite.Models;

namespace SC4ModdingSuite.Tests;

/// <summary>Undo and redo of the UI editor, on the element tree alone.</summary>
public sealed class UiEditHistoryTests
{
    private const long Now = 1_000_000;

    private readonly UiLegacyNode _root = UiLegacyParser.Parse(
        "<LEGACY iid=A area=(0,0,9,9) >\r\n<CHILDREN>\r\n<LEGACY iid=B id=1 >\r\n<LEGACY iid=C id=2 >\r\n</CHILDREN>\r\n");

    private UiLegacyNode Dialog => _root.Children[0];

    private string Text => UiLegacyParser.Encode(_root);

    [Fact]
    public void Every_kind_of_edit_is_undone_and_redone_in_order()
    {
        var history = new UiEditHistory(_root);
        var texts = new List<string> { Text };
        var edits = new Action[]
        {
            () => Dialog.SetProp("area", "(1,2,3,4)"),
            () => Dialog.Properties[0].Key = "renamed",
            () => Dialog.Properties.RemoveAt(1),
            () => Dialog.Properties.Insert(0, new UiLegacyProp { Key = "new", Value = "a b" }),
            () => Dialog.Children.RemoveAt(0),
            () => Dialog.Children.Add(new UiLegacyNode { Parent = Dialog, Properties = { new UiLegacyProp { Key = "iid", Value = "D" } } }),
            () => _root.Children.Clear(),
        };
        foreach (var edit in edits)
        {
            edit();
            history.Record(null, Now);
            texts.Add(Text);
        }

        for (var i = texts.Count - 2; i >= 0; i--)
        {
            Assert.True(history.Undo());
            Assert.Equal(texts[i], Text);
        }

        Assert.False(history.CanUndo || history.Undo());
        foreach (var text in texts.Skip(1))
        {
            Assert.True(history.Redo());
            Assert.Equal(text, Text);
        }

        Assert.False(history.CanRedo || history.Redo());
    }

    /// <summary>The window refers to these objects, for example for the selected element.</summary>
    [Fact]
    public void Undo_brings_back_the_same_objects()
    {
        var history = new UiEditHistory(_root);
        var removed = Dialog.Children[0];
        var id = removed.Properties[1];
        id.Value = "7";
        history.Record(null, Now);
        Dialog.Children.RemoveAt(0);
        history.Record(null, Now);

        history.Undo();
        history.Undo();

        Assert.Same(removed, Dialog.Children[0]);
        Assert.Same(id, removed.Properties[1]);
        Assert.Equal("1", id.Value);
    }

    [Fact]
    public void Recording_without_a_change_adds_no_step()
    {
        var history = new UiEditHistory(_root);
        history.Record(null, Now);
        Assert.False(history.CanUndo);

        Dialog.SetProp("area", "(1,2,3,4)");
        history.Record(null, Now);
        history.Undo();
        history.Record(null, Now);
        Assert.True(history.CanRedo);
    }

    [Fact]
    public void A_new_edit_forgets_what_was_undone()
    {
        var history = new UiEditHistory(_root);
        Dialog.SetProp("area", "(1,2,3,4)");
        history.Record(null, Now);
        history.Undo();
        Dialog.SetProp("area", "(5,6,7,8)");
        history.Record(null, Now);

        Assert.False(history.CanRedo);
        history.Undo();
        Assert.Equal("(0,0,9,9)", Dialog.GetProp("area"));
    }

    [Theory]
    [InlineData(200, true)] // typed in one go
    [InlineData(5000, false)] // changed again after a pause
    public void Keys_typed_quickly_in_one_property_are_one_step(int pause, bool isOneStep)
    {
        var history = new UiEditHistory(_root);
        var area = Dialog.Properties[1];
        var time = Now;
        foreach (var typed in new[] { 1, 14, 145 })
        {
            area.RectLeft = typed;
            history.Record(area, time);
            time += pause;
        }

        history.Undo();
        Assert.Equal(isOneStep ? 0 : 14, area.RectLeft);
        Assert.Equal(!isOneStep, history.CanUndo);
        history.Redo();
        Assert.Equal(145, area.RectLeft);
    }

    [Fact]
    public void A_new_step_can_be_asked_for()
    {
        var history = new UiEditHistory(_root);
        var area = Dialog.Properties[1];
        foreach (var left in new[] { 1, 2 })
        {
            history.StartNewStep();
            area.RectLeft = left;
            history.Record(area, Now);
        }

        history.Undo();
        Assert.Equal(1, area.RectLeft);
        Assert.True(history.CanUndo);
    }

    /// <summary>For example a check box clicked twice: UNDO must not be a button that does nothing.</summary>
    [Fact]
    public void A_value_put_back_at_once_leaves_no_step()
    {
        var history = new UiEditHistory(_root);
        var area = Dialog.Properties[1];
        foreach (var left in new[] { 5, 0 })
        {
            area.RectLeft = left;
            history.Record(area, Now);
        }

        Assert.False(history.CanUndo);
        area.RectLeft = 7;
        history.Record(area, Now);
        history.Undo();
        Assert.Equal(0, area.RectLeft);
    }

    [Fact]
    public void Edits_of_different_properties_are_different_steps()
    {
        var history = new UiEditHistory(_root);
        foreach (var prop in Dialog.Children.Select(child => child.Properties[1]))
        {
            prop.Value = "9";
            history.Record(prop, Now);
        }

        history.Undo();
        Assert.Equal("9", Dialog.Children[0].GetProp("id"));
        Assert.Equal("2", Dialog.Children[1].GetProp("id"));
    }

    [Fact]
    public void Only_the_latest_steps_are_kept()
    {
        var history = new UiEditHistory(_root);
        for (var i = 1; i <= UiEditHistory.MaximumSteps + 5; i++)
        {
            Dialog.SetProp("id", i.ToString());
            history.Record(null, Now);
        }

        var undone = 0;
        while (history.Undo())
        {
            undone++;
        }

        Assert.Equal(UiEditHistory.MaximumSteps, undone);
        Assert.Equal("5", Dialog.GetProp("id"));
    }
}
