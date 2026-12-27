using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using SC4ModdingSuite.Models;
using AvColor = Avalonia.Media.Color;
using AvPoint = Avalonia.Point;

namespace SC4ModdingSuite.Views;

/// <summary>
/// Live 2D preview for the UI Editor (Ilive Reader's FormUIPrev, plus drag-to-reposition
/// that Ilive Reader's own read-only preview never had). Draws each <see cref="PreviewBox"/>
/// as a filled/outlined rect with its caption; click selects the node (same node the Lot
/// Grid Editor pattern uses - selection drives the Prop/Value grid), drag moves it and
/// writes the new position straight back into that node's "area" prop via MoveCommand.
/// Dragging an edge or a corner of the selected box resizes it, via ResizeCommand.
/// </summary>
public sealed class UiPreviewControl : Control
{
    public sealed record PreviewBox(UiLegacyNode Node, PixelRect Area, string Caption, string Iid, AvColor? FillColor, AvColor? TextColor,
        string BltType, Bitmap? Image, bool IsRadioCheckStyle);

    public static readonly StyledProperty<IReadOnlyList<PreviewBox>?> BoxesProperty =
        AvaloniaProperty.Register<UiPreviewControl, IReadOnlyList<PreviewBox>?>(nameof(Boxes));

    public IReadOnlyList<PreviewBox>? Boxes
    {
        get => GetValue(BoxesProperty);
        set => SetValue(BoxesProperty, value);
    }

    /// <summary>Executed with the clicked node (or null if empty space was clicked) on a plain click.</summary>
    public static readonly StyledProperty<ICommand?> SelectCommandProperty =
        AvaloniaProperty.Register<UiPreviewControl, ICommand?>(nameof(SelectCommand));

    public ICommand? SelectCommand
    {
        get => GetValue(SelectCommandProperty);
        set => SetValue(SelectCommandProperty, value);
    }

    /// <summary>Fired on a double-click on an actual box (not empty space, and not a single
    /// click - see UiPreviewControl.OnPointerReleased) - what the owning view uses to open
    /// that node's Properties dialog, kept separate from selection (SelectCommand above, on
    /// every click) so clicking something to select/move it doesn't also pop a dialog over it.</summary>
    public event EventHandler<UiLegacyNode>? NodeClicked;

    /// <summary>The node was moved to this position, by dragging it or with the arrow keys.</summary>
    public sealed record MoveRequest(UiLegacyNode Node, int Left, int Top, bool IsKeyboard);

    /// <summary>Executed with a <see cref="MoveRequest"/> once a drag ends, and for every arrow key.</summary>
    public static readonly StyledProperty<ICommand?> MoveCommandProperty =
        AvaloniaProperty.Register<UiPreviewControl, ICommand?>(nameof(MoveCommand));

    public ICommand? MoveCommand
    {
        get => GetValue(MoveCommandProperty);
        set => SetValue(MoveCommandProperty, value);
    }

    /// <summary>The selected node's box was resized: the edges that were dragged, and how far.</summary>
    public sealed record ResizeRequest(UiLegacyNode Node, UiBoxEdges Edges, int DeltaX, int DeltaY);

    /// <summary>Executed with a <see cref="ResizeRequest"/> once an edge of the selected box has been dragged.</summary>
    public static readonly StyledProperty<ICommand?> ResizeCommandProperty =
        AvaloniaProperty.Register<UiPreviewControl, ICommand?>(nameof(ResizeCommand));

    public ICommand? ResizeCommand
    {
        get => GetValue(ResizeCommandProperty);
        set => SetValue(ResizeCommandProperty, value);
    }

    /// <summary>
    /// The currently-selected node (bound from MainWindowViewModel.SelectedUiNode.Node) -
    /// drawn with a distinct highlighted box + corner handles (see <see cref="Render"/>),
    /// and the target of WASD/arrow-key nudging (see <see cref="OnKeyDown"/>). Selection
    /// itself still happens through <see cref="SelectCommand"/> on click - this property
    /// only controls what gets drawn/moved, so it stays in sync however the ViewModel's own
    /// selection changed (clicking a box here, picking a node in the tree elsewhere, ...).
    /// </summary>
    public static readonly StyledProperty<UiLegacyNode?> SelectedNodeProperty =
        AvaloniaProperty.Register<UiPreviewControl, UiLegacyNode?>(nameof(SelectedNode));

    public UiLegacyNode? SelectedNode
    {
        get => GetValue(SelectedNodeProperty);
        set => SetValue(SelectedNodeProperty, value);
    }

    private PreviewBox? _dragging;
    private AvPoint _dragStartPointer;
    private PixelRect _dragStartArea;
    private bool _dragged;

    /// <summary>The edges of the selected box being dragged; None while a box is moved instead.</summary>
    private UiBoxEdges _resizedEdges;
    private AvPoint _resizeDelta;

    static UiPreviewControl()
    {
        // ponytail: AffectsRender only repaints when the *reference* assigned to Boxes
        // changes - it does NOT watch for the bound ObservableCollection's own contents
        // changing in place (Clear()+Add(), which is exactly what
        // MainWindowViewModel.RefreshUiPreview does every time - same collection instance,
        // refilled). Left registered anyway (harmless, covers the "a brand new list gets
        // bound" case too) - OnPropertyChanged below does the actual work by subscribing to
        // INotifyCollectionChanged directly, which is what makes this control genuinely
        // reactive to switching UI entries, adding/removing nodes, or editing "area"/
        // "caption"/"fillcolor" props, instead of only ever painting whatever was loaded
        // the first time.
        AffectsRender<UiPreviewControl>(BoxesProperty, SelectedNodeProperty);
    }

    public UiPreviewControl()
    {
        ClipToBounds = true;
        Focusable = true;
    }

    /// <summary>
    /// The control's own size must always come from this - the exact
    /// same Boxes collection Render() below paints from - never from a separately-bound
    /// Width/Height. An earlier version relied on the ViewModel computing the dialog's
    /// extent (RefreshUiPreview) and binding that to this control's own Width/Height
    /// properties in XAML - two independent AvaloniaProperty bindings (Boxes, and Width/
    /// Height) updated together in the same C# method call, but with no guarantee Avalonia's
    /// layout/render pipeline applies both atomically in the same pass. That's the most
    /// likely explanation for a dialog's chrome (the outer/child GZWinGen background,
    /// 9-sliced to fit its own area) rendering at a different apparent size/position than
    /// its content (text/sliders/icons) even though CollectPreviewBoxes computes coordinates
    /// for all of them consistently - the two bound properties could legitimately reach the
    /// screen a frame apart. Measuring intrinsically from Boxes removes that risk entirely:
    /// there is only one source of truth for both what gets drawn and how big the control is.
    /// </summary>
    protected override Size MeasureOverride(Size availableSize)
    {
        var boxes = Boxes;
        double maxRight = 1;
        double maxBottom = 1;
        if (boxes is not null)
        {
            foreach (var box in boxes)
            {
                maxRight = Math.Max(maxRight, box.Area.X + box.Area.Width);
                maxBottom = Math.Max(maxBottom, box.Area.Y + box.Area.Height);
            }
        }

        return new Size(maxRight, maxBottom);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == BoxesProperty)
        {
            if (change.OldValue is INotifyCollectionChanged oldObservable)
            {
                oldObservable.CollectionChanged -= OnBoxesCollectionChanged;
            }

            if (change.NewValue is INotifyCollectionChanged newObservable)
            {
                newObservable.CollectionChanged += OnBoxesCollectionChanged;
            }

            InvalidateMeasure();
            InvalidateVisual();
        }
    }

    private void OnBoxesCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        InvalidateMeasure();
        InvalidateVisual();
    }

    private PreviewBox? HitTest(AvPoint p)
    {
        var boxes = Boxes;
        if (boxes is null)
        {
            return null;
        }

        // Later entries are drawn on top (children after their parent - see
        // MainWindowViewModel.CollectPreviewBoxes), so hit-test from the end for the
        // topmost box under the pointer.
        for (var i = boxes.Count - 1; i >= 0; i--)
        {
            var box = boxes[i];
            if (p.X >= box.Area.X && p.X <= box.Area.X + box.Area.Width &&
                p.Y >= box.Area.Y && p.Y <= box.Area.Y + box.Area.Height)
            {
                return box;
            }
        }

        return null;
    }

    private int _pressClickCount = 1;

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var pos = e.GetPosition(this);
        _resizedEdges = e.GetCurrentPoint(this).Properties.IsLeftButtonPressed ? SelectedEdgesAt(pos) : UiBoxEdges.None;
        // The control is as large as its boxes: enlarging the outermost one draws outside it.
        ClipToBounds = _resizedEdges == UiBoxEdges.None;
        _resizeDelta = default;
        _dragging = _resizedEdges == UiBoxEdges.None ? HitTest(pos) : SelectedBox();
        _dragStartPointer = pos;
        _dragStartArea = _dragging?.Area ?? default;
        _dragged = false;
        // Avalonia's own multi-click tracking (time/distance threshold between presses) -
        // 2 here means this press was recognized as the second half of a double-click.
        _pressClickCount = e.ClickCount;
        e.Pointer.Capture(this);

        // Needed for WASD/arrow-key nudging (see OnKeyDown) to receive input right after a
        // click - a Control doesn't get keyboard focus automatically just from a pointer
        // press the way a real input element would.
        Focus();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var pos = e.GetPosition(this);
        if (_dragging is null)
        {
            Cursor = CursorFor(SelectedEdgesAt(pos));
            return;
        }

        var delta = pos - _dragStartPointer;
        if (Math.Abs(delta.X) > 1 || Math.Abs(delta.Y) > 1)
        {
            _dragged = true;
        }

        _resizeDelta = delta;
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);

        if (_resizedEdges != UiBoxEdges.None && !_dragged)
        {
            // A click on an edge selects like any other click: another box may lie there.
            _dragging = HitTest(e.GetPosition(this));
        }

        if (_dragging is { } box)
        {
            if (_dragged && _resizedEdges != UiBoxEdges.None)
            {
                var request = new ResizeRequest(box.Node, _resizedEdges, Pixels(_resizeDelta.X), Pixels(_resizeDelta.Y));
                if (ResizeCommand?.CanExecute(request) == true)
                {
                    ResizeCommand.Execute(request);
                }
            }
            else if (_dragged)
            {
                var pos = e.GetPosition(this);
                var delta = pos - _dragStartPointer;
                var newLeft = _dragStartArea.X + (int)delta.X;
                var newTop = _dragStartArea.Y + (int)delta.Y;
                var parameter = new MoveRequest(box.Node, newLeft, newTop, IsKeyboard: false);
                if (MoveCommand?.CanExecute(parameter) == true)
                {
                    MoveCommand.Execute(parameter);
                }
            }
            else
            {
                // One click selects only; NodeClicked (which opens the Properties dialog -
                // see OnUiPreviewNodeClicked in DbpfWorkspaceView.axaml.cs) fires only on an
                // actual double-click, matching how a file/desktop icon behaves - selecting
                // something to inspect/move it shouldn't also immediately pop a dialog over it.
                if (SelectCommand?.CanExecute(box.Node) == true)
                {
                    SelectCommand.Execute(box.Node);
                }

                if (_pressClickCount >= 2)
                {
                    NodeClicked?.Invoke(this, box.Node);
                }
            }
        }
        else if (!_dragged && SelectCommand?.CanExecute(null) == true)
        {
            SelectCommand.Execute(null);
        }

        EndDrag();
        e.Pointer.Capture(null);
    }

    /// <summary>The mouse was taken away in the middle of a drag, for example by another window: nothing is changed.</summary>
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        EndDrag();
    }

    private void EndDrag()
    {
        _dragging = null;
        _dragged = false;
        _resizedEdges = UiBoxEdges.None;
        ClipToBounds = true;
        InvalidateVisual();
    }

    private static int Pixels(double distance) => (int)Math.Round(distance);

    private PreviewBox? SelectedBox() =>
        SelectedNode is { } node ? Boxes?.FirstOrDefault(b => b.Node == node) : null;

    private UiBoxEdges SelectedEdgesAt(AvPoint p) =>
        SelectedBox() is { } box ? UiBoxResize.EdgesAt(EdgesOf(box), p.X, p.Y) : UiBoxEdges.None;

    private static UiRect EdgesOf(PreviewBox box) =>
        new(box.Area.X, box.Area.Y, box.Area.X + box.Area.Width, box.Area.Y + box.Area.Height);

    // Created once: a Cursor holds a resource of the operating system.
    private static readonly Cursor WidthCursor = new(StandardCursorType.SizeWestEast);
    private static readonly Cursor HeightCursor = new(StandardCursorType.SizeNorthSouth);
    private static readonly Cursor FallingCornerCursor = new(StandardCursorType.TopLeftCorner);
    private static readonly Cursor RisingCornerCursor = new(StandardCursorType.TopRightCorner);

    private static Cursor? CursorFor(UiBoxEdges edges) => edges switch
    {
        UiBoxEdges.None => null,
        UiBoxEdges.Left or UiBoxEdges.Right => WidthCursor,
        UiBoxEdges.Top or UiBoxEdges.Bottom => HeightCursor,
        UiBoxEdges.Left | UiBoxEdges.Top or UiBoxEdges.Right | UiBoxEdges.Bottom => FallingCornerCursor,
        _ => RisingCornerCursor,
    };

    /// <summary>
    /// WASD/arrow-key nudging of <see cref="SelectedNode"/> - 1px per press, or 10px with
    /// Shift held (a common "fine vs. coarse" convention, e.g. most vector/layout editors).
    /// Reuses the exact same <see cref="MoveCommand"/> a mouse drag ends with
    /// (MainWindowViewModel.MoveUiNode), so both paths write to the node's "area" prop
    /// identically - keyboard nudging is just a drag with the mouse in the loop.
    /// </summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        if (SelectedNode is not { } node || Boxes is not { } boxes)
        {
            return;
        }

        var (dx, dy) = e.Key switch
        {
            Key.Left or Key.A => (-1, 0),
            Key.Right or Key.D => (1, 0),
            Key.Up or Key.W => (0, -1),
            Key.Down or Key.S => (0, 1),
            _ => (0, 0),
        };

        if (dx == 0 && dy == 0)
        {
            return;
        }

        var step = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 10 : 1;

        var box = boxes.FirstOrDefault(b => b.Node == node);
        if (box is null)
        {
            return;
        }

        var newLeft = box.Area.X + dx * step;
        var newTop = box.Area.Y + dy * step;
        var parameter = new MoveRequest(node, newLeft, newTop, IsKeyboard: true);
        if (MoveCommand?.CanExecute(parameter) == true)
        {
            MoveCommand.Execute(parameter);
        }

        e.Handled = true;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        var bounds = Bounds;
        context.FillRectangle(new SolidColorBrush(AvColor.Parse("#2B2B2B")), new Rect(bounds.Size));

        var boxes = Boxes;
        if (boxes is null)
        {
            return;
        }

        foreach (var box in boxes)
        {
            var rect = RectOf(box);
            if (box.Image is { } image)
            {
                DrawBoxImage(context, box, image, rect);
            }
            else
            {
                DrawBoxShape(context, box, rect);
            }

            DrawBoxCaption(context, box, rect);
        }

        // Faint outline for every box, regardless of iid/kind - drawn LAST, after every
        // element's own image/fill/text above, so it's always visible on top instead of
        // being painted over by an opaque image or filled rect that exactly fills the same
        // area (that was the bug in an earlier version of this: drawing the outlines first
        // meant any element with an image - most icons, badges, sliders, button/panel
        // backgrounds - completely hid its own outline underneath itself). Several kinds
        // (IGZWinText/IGZWinBtn/IGZWinTextEdit especially) otherwise draw no box at all
        // normally - fine for a read-only preview, but makes it hard to see what's actually
        // there to click/select/nudge into place when editing a layout with several
        // overlapping or caption-less elements.
        //
        // Drawn as a black stroke directly under a white dashed one ("marching ants", the
        // same technique image editors use for a selection outline) rather than a single
        // gray line - a single mid-tone color has poor contrast against either a light UI
        // skin (like the light-blue/gray panel this was reported against) or the dark
        // canvas background showing through anywhere the panel doesn't cover, and this app
        // can't know in advance which one any given box will sit on top of.
        foreach (var outlineBox in boxes)
        {
            var outlineRect = RectOf(outlineBox);
            context.DrawRectangle(DimOutlinePenDark, outlineRect);
            context.DrawRectangle(DimOutlinePenLight, outlineRect);
        }

        DrawSelectionHighlight(context);
    }

    private static Rect RectOf(PreviewBox box) =>
        new(box.Area.X, box.Area.Y, Math.Max(1, box.Area.Width), Math.Max(1, box.Area.Height));

    /// <summary>
    /// Ilive Reader's own priority order for drawing an image (ui_common.cpp::Preview, right
    /// where it checks pData-&gt;img): the first case that fits wins.
    ///
    /// <para>
    /// The image's raw PixelSize is used, never its Size: that one depends on the DPI metadata
    /// embedded in the file (often not 96 for older game art), and would draw some images at
    /// the wrong scale - including an "edge" image, already stretched to exactly this box's
    /// size in pixels (see UiPreviewImages).
    /// </para>
    /// </summary>
    private void DrawBoxImage(DrawingContext context, PreviewBox box, Bitmap image, Rect rect)
    {
        var size = new Size(image.PixelSize.Width, image.PixelSize.Height);
        var source = new Rect(size);
        if (box.BltType is "normal" or "edge")
        {
            // Native size, not stretched.
            context.DrawImage(image, source, new Rect(rect.Position, size));
        }
        else if (box.BltType == "tiled")
        {
            var tile = new RelativeRect(source, RelativeUnit.Absolute);
            var brush = new ImageBrush(image) { TileMode = TileMode.Tile, Stretch = Stretch.None, SourceRect = tile, DestinationRect = tile };
            context.FillRectangle(brush, rect);
        }
        else if (box.IsRadioCheckStyle)
        {
            // Native size as well, reached through another condition in the original.
            context.DrawImage(image, source, new Rect(rect.Position, size));
        }
        else if (box.Iid == "IGZWinBMP")
        {
            DrawRepeated(context, box, image, rect);
        }
        else
        {
            // Anything else is stretched to fill the box.
            context.DrawImage(image, source, rect);
        }

        if (box == _dragging)
        {
            context.DrawRectangle(new Pen(Brushes.White, 2), rect);
        }
    }

    /// <summary>
    /// An IGZWinBMP repeats its image across the control's own area, stepping by the image's
    /// size and clipped to the area. That is how a rating (e.g. a school's Grade, or Police's
    /// Effectiveness) becomes a row of icons: a 120-wide area with a 24-wide icon gives 5 of
    /// them, and a 22-tall area shows only the top half of a 44-tall, 2-frame image.
    /// </summary>
    private static void DrawRepeated(DrawingContext context, PreviewBox box, Bitmap image, Rect rect)
    {
        var size = new Size(image.PixelSize.Width, image.PixelSize.Height);
        using (context.PushClip(rect))
        {
            for (var x = box.Area.X; x < box.Area.X + box.Area.Width; x += Math.Max(1, image.PixelSize.Width))
            {
                for (var y = box.Area.Y; y < box.Area.Y + box.Area.Height; y += Math.Max(1, image.PixelSize.Height))
                {
                    context.DrawImage(image, new Rect(size), new Rect(x, y, size.Width, size.Height));
                }
            }
        }
    }

    /// <summary>
    /// A box with no image, port of Ilive Reader's ui_common.cpp::Preview(): what is drawn
    /// depends on the "iid", the control's kind. Panels and lists are filled (lists also get
    /// their kind as a label, since their real content is only known at runtime), a flat
    /// rectangle is only an outline, and text, buttons and unknown kinds have no rectangle.
    /// </summary>
    private void DrawBoxShape(DrawingContext context, PreviewBox box, Rect rect)
    {
        var isDragged = box == _dragging;
        var thickness = isDragged ? 2 : 1;
        switch (box.Iid)
        {
            case "IGZWinGen":
                DrawFilledBox(context, box, rect, thickness);
                break;

            case "IGZWinTreeView":
            case "IGZWinCombo":
            case "IGZWinListBox":
            case "IGZWinGrid":
                DrawFilledBox(context, box, rect, thickness);
                var label = PreviewText(box.Iid, Brushes.White);
                context.DrawText(label, new AvPoint(
                    rect.X + Math.Max(0, (rect.Width - label.Width) / 2),
                    rect.Y + Math.Max(0, (rect.Height - label.Height) / 2)));
                break;

            case "IGZWinFlatRect":
                context.DrawRectangle(new Pen(new SolidColorBrush(box.FillColor ?? AvColor.Parse("#808080")), thickness), rect);
                break;

            default:
                // Only while being dragged, so there's some feedback for what's being moved.
                if (isDragged)
                {
                    context.DrawRectangle(new Pen(Brushes.White, 1), rect);
                }

                break;
        }
    }

    private static void DrawFilledBox(DrawingContext context, PreviewBox box, Rect rect, int thickness)
    {
        var fill = box.FillColor is { } color ? new SolidColorBrush(color) : new SolidColorBrush(AvColor.Parse("#4472C4"), 0.35);
        context.FillRectangle(fill, rect);
        context.DrawRectangle(new Pen(Brushes.White, thickness), rect);
    }

    private static void DrawBoxCaption(DrawingContext context, PreviewBox box, Rect rect)
    {
        if (string.IsNullOrEmpty(box.Caption) || box.Iid is not ("IGZWinText" or "IGZWinBtn" or "IGZWinTextEdit"))
        {
            return;
        }

        var text = PreviewText(box.Caption, new SolidColorBrush(box.TextColor ?? Colors.White));
        text.MaxTextWidth = Math.Max(1, rect.Width - 4);
        context.DrawText(text, new AvPoint(rect.X + 3, rect.Y + 2));
    }

    private static FormattedText PreviewText(string text, IBrush brush) =>
        new(text, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, 11, brush);

    private static readonly IPen SelectionPen = new Pen(new SolidColorBrush(AvColor.Parse("#3B82F6")), 2);
    private static readonly IBrush SelectionHandleBrush = new SolidColorBrush(AvColor.Parse("#3B82F6"));
    private const double HandleSize = 7;

    // "Marching ants" pair for the faint per-box outline drawn near the end of Render() -
    // black underneath, white dashed on top, offset by half a dash so neither line's own
    // gaps line up with the other's, giving a continuous-looking outline against any
    // background color it happens to cross.
    private static readonly IPen DimOutlinePenDark = new Pen(new SolidColorBrush(AvColor.Parse("#000000"), 0.55), 1.5);
    private static readonly IPen DimOutlinePenLight = new Pen(new SolidColorBrush(AvColor.Parse("#FFFFFF"), 0.85), 1) { DashStyle = DashStyle.Dash };

    /// <summary>
    /// The selected element's own box, outlined and with a small square "handle" at each
    /// corner (same look as a selected shape/textbox in a layout editor - see the reference
    /// screenshot this was requested from). Drawn last, on top of everything else, so it's
    /// never obscured by another element's own fill/image.
    /// </summary>
    private void DrawSelectionHighlight(DrawingContext context)
    {
        if (SelectedBox() is not { } selected)
        {
            return;
        }

        var rect = RectOf(selected);
        if (_dragged && _resizedEdges != UiBoxEdges.None)
        {
            // Shows the size the box will get when the button is released.
            var area = UiBoxResize.Drag(EdgesOf(selected), _resizedEdges, Pixels(_resizeDelta.X), Pixels(_resizeDelta.Y));
            rect = new Rect(area.Left, area.Top, area.Right - area.Left, area.Bottom - area.Top);
        }

        context.DrawRectangle(SelectionPen, rect);

        var half = HandleSize / 2;
        foreach (var corner in new[] { rect.TopLeft, rect.TopRight, rect.BottomLeft, rect.BottomRight })
        {
            context.FillRectangle(SelectionHandleBrush, new Rect(corner.X - half, corner.Y - half, HandleSize, HandleSize));
        }
    }
}
