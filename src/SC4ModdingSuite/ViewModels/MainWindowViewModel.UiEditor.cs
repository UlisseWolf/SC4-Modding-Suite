using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;
using csDBPF;
using SC4ModdingSuite.Models;
using SC4ModdingSuite.Views;

namespace SC4ModdingSuite.ViewModels;

/// <summary>
/// UI editor: element tree, properties and preview of a legacy dialog layout.
/// </summary>
public sealed partial class MainWindowViewModel
{
    private const int EmptyPreviewWidth = 400;
    private const int EmptyPreviewHeight = 300;

    private UiPreviewImages _uiPreviewImages = null!;

    private void InitializeUiEditorCommands()
    {
        _uiPreviewImages = new UiPreviewImages(FindImageEntry, UiElementIndex);
        UiProperties.CollectionChanged += OnUiPropertiesChanged;
        InitializeUiUndoCommands();

        AddUiChildNodeCommand = new RelayCommand(_ => AddUiChildNode());
        RemoveUiNodeCommand = new RelayCommand(_ => RemoveUiNode(), _ => SelectedUiNode is not null);
        AddUiPropertyCommand = new RelayCommand(_ => AddUiProperty(), _ => SelectedUiNode is not null);
        InsertUiPropertyBeforeCommand = new RelayCommand(_ => InsertUiPropertyBefore(), _ => SelectedUiNode is not null);
        RemoveUiPropertyCommand = new RelayCommand(_ => RemoveUiProperty(), _ => SelectedUiProperty is not null);
        RefreshUiPreviewCommand = new RelayCommand(_ => RefreshUiPreview());
        SaveUiEditorCommand = new RelayCommand(_ => SaveUiEditor(), _ => SelectedEntry is not null && _uiRoot is not null);
        SelectUiNodeCommand = new RelayCommand(param => SelectedUiNode = param is UiLegacyNode node ? FindUiNodeViewModel(node) : null);
        MoveUiNodeCommand = new RelayCommand(param =>
        {
            if (param is UiPreviewControl.MoveRequest move)
            {
                MoveUiNode(move.Node, move.Left, move.Top, move.IsKeyboard);
            }
        });
        ResizeUiNodeCommand = new RelayCommand(param =>
        {
            if (param is UiPreviewControl.ResizeRequest resize)
            {
                ResizeUiNode(resize.Node, resize.Edges, resize.DeltaX, resize.DeltaY);
            }
        });
    }

    // ---------------------------------------------------------------
    // UI Editor (Ilive Reader's FormUI/DlgUIProp/DlgUIProperties/DlgUIImport, only shown
    // while IsUiEditorMode is active): tree of the selected UI entry's element nodes,
    // an editable Prop/Value grid for the selected node (Ilive Reader's own property grid
    // is exactly this - a flat name/value list per node, see DlgUIProperties::Display/OnOK),
    // and a live 2D preview (UiPreviewControl) that also supports drag-to-reposition.
    // Entries in this mode are plain text (UiLegacyParser), not exemplars - a separate
    // panel from the Properties list used everywhere else, same reasoning as the LUA editor.
    // ---------------------------------------------------------------

    public ObservableCollection<UiLegacyNodeViewModel> UiRootNodes { get; } = new();

    /// <summary>
    /// "ALL ELEMENTS" grid data (see UiElementsGridDialog) - the whole tree flattened into
    /// one row per node, indentation-prefixed, matching what Ilive Reader's own CFormUI
    /// shows as a single spreadsheet-style view of every element at once. Populated on
    /// demand (see RefreshUiElementsGrid) rather than kept live like UiRootNodes, since it's
    /// only ever open in its own dialog, not always on screen.
    /// </summary>
    public ObservableCollection<UiElementGridRowViewModel> UiElementsGrid { get; } = new();

    /// <summary>Flattens the whole UI tree into <see cref="UiElementsGrid"/> - called right before opening UiElementsGridDialog, and again by that dialog's own REFRESH so edits made through the tree/preview/per-node dialog while it's open aren't stale.</summary>
    public void RefreshUiElementsGrid()
    {
        UiElementsGrid.Clear();
        foreach (var root in _uiRoot?.Children ?? Enumerable.Empty<UiLegacyNode>())
        {
            FlattenUiNode(root, 0);
        }
    }

    private void FlattenUiNode(UiLegacyNode node, int depth)
    {
        UiElementsGrid.Add(new UiElementGridRowViewModel(node, depth));
        foreach (var child in node.Children)
        {
            FlattenUiNode(child, depth + 1);
        }
    }

    private UiLegacyNodeViewModel? _selectedUiNode;
    public UiLegacyNodeViewModel? SelectedUiNode
    {
        get => _selectedUiNode;
        set
        {
            if (SetField(ref _selectedUiNode, value))
            {
                RefreshUiProperties();
                RemoveUiNodeCommand.RaiseCanExecuteChanged();
                AddUiChildNodeCommand.RaiseCanExecuteChanged();
                AddUiPropertyCommand.RaiseCanExecuteChanged();
                InsertUiPropertyBeforeCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public ObservableCollection<UiLegacyProp> UiProperties { get; } = new();

    private UiLegacyProp? _selectedUiProperty;
    public UiLegacyProp? SelectedUiProperty
    {
        get => _selectedUiProperty;
        set
        {
            if (SetField(ref _selectedUiProperty, value))
            {
                RemoveUiPropertyCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public ObservableCollection<UiPreviewControl.PreviewBox> UiPreviewBoxes { get; } = new();

    private double _uiPreviewContentWidth = 400;
    /// <summary>Full extent of the currently loaded dialog after CollectPreviewBoxes' top-left
    /// normalization - bound to UiPreviewControl's own Width/Height in Views/DbpfWorkspaceView.axaml
    /// so the ScrollViewer wrapping it knows how much room to actually make scrollable, instead of
    /// shrinking the control to nothing (a plain Control with no override reports zero desired
    /// size) or clipping a dialog bigger than the visible panel.</summary>
    public double UiPreviewContentWidth
    {
        get => _uiPreviewContentWidth;
        private set => SetField(ref _uiPreviewContentWidth, value);
    }

    private double _uiPreviewContentHeight = 300;
    public double UiPreviewContentHeight
    {
        get => _uiPreviewContentHeight;
        private set => SetField(ref _uiPreviewContentHeight, value);
    }

    private string _uiEditorStatusMessage = string.Empty;
    public string UiEditorStatusMessage
    {
        get => _uiEditorStatusMessage;
        set => SetField(ref _uiEditorStatusMessage, value);
    }

    private UiLegacyNode? _uiRoot;

    public RelayCommand AddUiChildNodeCommand { get; private set; } = null!;
    public RelayCommand RemoveUiNodeCommand { get; private set; } = null!;
    public RelayCommand AddUiPropertyCommand { get; private set; } = null!;
    public RelayCommand InsertUiPropertyBeforeCommand { get; private set; } = null!;
    public RelayCommand RemoveUiPropertyCommand { get; private set; } = null!;
    public RelayCommand RefreshUiPreviewCommand { get; private set; } = null!;
    public RelayCommand SaveUiEditorCommand { get; private set; } = null!;
    public RelayCommand SelectUiNodeCommand { get; private set; } = null!;
    public RelayCommand MoveUiNodeCommand { get; private set; } = null!;
    public RelayCommand ResizeUiNodeCommand { get; private set; } = null!;

    // ---------------------------------------------------------------
    // UI Finder: jumps to any UI element (TGI Type 0x00000000) found by the shared,
    // app-wide UiElementIndexService (see App.axaml.cs and that class) - the actual scan
    // across the SC4 installation folder and the Plugins folder runs once automatically in
    // the background shortly after the app starts, not per-tab, since it describes those
    // folders themselves rather than any one open document. This document only needs to
    // know how to jump to a hit once the person picks one from that shared list.
    // ---------------------------------------------------------------

    /// <summary>Jumps to a UI Finder hit the same way SelectAnalysisResult does (open a new tab
    /// if it's not the file already open here), and additionally switches the destination tab
    /// into UI Editor mode, since finding a UI element implies wanting to edit it.</summary>
    public void SelectUiFinderResult(AnalysisResultRowViewModel row)
    {
        if (_service.CurrentPath is { } currentPath &&
            string.Equals(Path.GetFullPath(currentPath), Path.GetFullPath(row.FilePath), StringComparison.OrdinalIgnoreCase))
        {
            IsUiEditorMode = true;
            SelectEntryByTgi(row.Tgi);
            return;
        }

        var newDoc = OpenDocumentInNewTab?.Invoke(row.FilePath);
        if (newDoc is null)
        {
            return;
        }

        newDoc.IsUiEditorMode = true;
        newDoc.SelectEntryByTgi(row.Tgi);
    }

    private UiLegacyNodeViewModel? FindUiNodeViewModel(UiLegacyNode node, IEnumerable<UiLegacyNodeViewModel>? roots = null)
    {
        foreach (var vm in roots ?? UiRootNodes)
        {
            if (vm.Node == node)
            {
                return vm;
            }

            if (FindUiNodeViewModel(node, vm.Children) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private void LoadUiEditorForSelectedEntry()
    {
        UiRootNodes.Clear();
        UiProperties.Clear();
        UiPreviewBoxes.Clear();
        SelectedUiNode = null;
        _uiRoot = null;
        StartUiHistory();
        _uiPreviewImages.Clear();
        SaveUiEditorCommand.RaiseCanExecuteChanged();

        if (SelectedEntry is null || SelectedEntry.Entry.TGI.TypeID != EntryTypeIds.Ui)
        {
            return;
        }

        try
        {
            var bytes = RawEntryBytes.GetDecompressed(SelectedEntry.Entry) ?? Array.Empty<byte>();
            var text = Encoding.UTF8.GetString(bytes);
            _uiRoot = UiLegacyParser.Parse(text);
            StartUiHistory();

            foreach (var child in _uiRoot.Children)
            {
                UiRootNodes.Add(new UiLegacyNodeViewModel(child, RefreshUiPreview));
            }

            UiEditorStatusMessage = $"{_uiRoot.Children.Count} top-level node(s) parsed.";
            RefreshUiPreview();
        }
        catch (Exception ex)
        {
            UiEditorStatusMessage = $"Error parsing UI entry: {ex.Message}";
        }

        SaveUiEditorCommand.RaiseCanExecuteChanged();
    }

    private void RefreshUiProperties()
    {
        UiProperties.Clear();
        SelectedUiProperty = null;

        if (SelectedUiNode is not null)
        {
            foreach (var prop in SelectedUiNode.Node.Properties)
            {
                UiProperties.Add(prop);
            }
        }
    }

    /// <summary>The properties in <see cref="UiProperties"/>, which can't be asked for them once it has been cleared.</summary>
    private readonly HashSet<UiLegacyProp> _followedUiProperties = new();

    /// <summary>
    /// Follows the properties shown for the selected node, so the preview changes with them.
    /// The properties themselves are followed, not the fields of the Properties dialog: a
    /// NumericUpDown raises ValueChanged before its binding has written the value, so the
    /// preview was always one key behind (typing 145 showed 14).
    /// </summary>
    private void OnUiPropertiesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        foreach (var gone in _followedUiProperties.Except(UiProperties).ToList())
        {
            gone.PropertyChanged -= OnUiPropertyEdited;
            _followedUiProperties.Remove(gone);
        }

        foreach (var added in UiProperties.Where(_followedUiProperties.Add))
        {
            added.PropertyChanged += OnUiPropertyEdited;
        }
    }

    /// <summary>Every edit changes the key or the value; the other notifications only follow from those two.</summary>
    private void OnUiPropertyEdited(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(UiLegacyProp.Key) or nameof(UiLegacyProp.Value))
        {
            RecordUiEdit(sender as UiLegacyProp);
            RefreshUiPreview();
        }
    }

    private void AddUiChildNode() => AddUiChildNode(null);

    /// <summary>
    /// "ADD CHILD": creates a new element under the selected node (or a new top-level
    /// element if nothing's selected). With <paramref name="template"/> null, this is the
    /// original bare-bones behavior (just a placeholder "clsid" prop - see
    /// <see cref="BuildUiElementTemplates"/>'s own doc comment for why that alone usually
    /// isn't useful enough to work with). With a template, every one of that node's own
    /// properties is copied onto the new node (a fresh <see cref="UiLegacyProp"/> per
    /// property - never the same instance, so editing the new node's copy can never mutate
    /// the template's original) - children are deliberately NOT copied, so picking, say, an
    /// existing "IGZWinText" as a template gives you a second, independently-editable label
    /// with the same starting font/color/area/etc., not an accidental duplicate of whatever
    /// happened to be nested under that original label.
    /// </summary>
    public void AddUiChildNode(UiLegacyNode? template)
    {
        var parent = SelectedUiNode?.Node ?? _uiRoot;
        if (parent is null)
        {
            return;
        }

        var node = new UiLegacyNode { Parent = parent };
        if (template is null)
        {
            node.Properties.Add(new UiLegacyProp { Key = "clsid", Value = "\"NewElement\"" });
        }
        else
        {
            foreach (var prop in template.Properties)
            {
                node.Properties.Add(new UiLegacyProp { Key = prop.Key, Value = prop.Value });
            }
        }

        parent.Children.Add(node);

        var nodeVm = new UiLegacyNodeViewModel(node, RefreshUiPreview);
        if (SelectedUiNode is not null)
        {
            SelectedUiNode.Children.Add(nodeVm);
        }
        else
        {
            UiRootNodes.Add(nodeVm);
        }

        SelectedUiNode = nodeVm;
        RefreshUiPreview();
    }

    /// <summary>
    /// Builds the "add child from template" picker's own catalog: one representative node
    /// per distinct "iid" (element type - IGZWinText, IGZWinBtn, IGZWinSlider, ...) found
    /// across every UI entry already open in this package (TGI Type ID 0 - see
    /// <see cref="LoadUiEditorForSelectedEntry"/>'s own check), not just the one currently
    /// being edited. A brand-new node's only property is a bare "clsid" - none of the
    /// dozens of props (area, fillcolor, font, winflag_*, ...) a given element type
    /// actually needs to look/behave right, so reusing an existing, correctly-authored node
    /// of that type is more reliable than guessing a "typical" property set from scratch.
    /// </summary>
    public IReadOnlyList<UiLegacyNode> BuildUiElementTemplates()
    {
        var bestByIid = new Dictionary<string, (UiLegacyNode Node, int PropertyCount)>();

        void Consider(UiLegacyNode node)
        {
            var iid = node.GetProp("iid");
            if (!string.IsNullOrEmpty(iid))
            {
                var count = node.Properties.Count;
                if (!bestByIid.TryGetValue(iid, out var current) || count > current.PropertyCount)
                {
                    bestByIid[iid] = (node, count);
                }
            }

            foreach (var child in node.Children)
            {
                Consider(child);
            }
        }

        foreach (var entryVm in Entries)
        {
            if (entryVm.Entry.TGI.TypeID != EntryTypeIds.Ui)
            {
                continue;
            }

            try
            {
                var bytes = RawEntryBytes.GetDecompressed(entryVm.Entry) ?? Array.Empty<byte>();
                var text = Encoding.UTF8.GetString(bytes);
                var root = UiLegacyParser.Parse(text);
                foreach (var child in root.Children)
                {
                    Consider(child);
                }
            }
            catch
            {
                // Not every "TypeID 0" entry necessarily parses as this text format - skip
                // it for the catalog rather than letting one bad entry block the whole picker.
            }
        }

        return bestByIid.Values.Select(v => v.Node).OrderBy(n => n.GetProp("iid"), StringComparer.OrdinalIgnoreCase).ToList();
    }

    private void RemoveUiNode()
    {
        if (SelectedUiNode is null || _uiRoot is null)
        {
            return;
        }

        var parentNode = SelectedUiNode.Node.Parent ?? _uiRoot;
        parentNode.Children.Remove(SelectedUiNode.Node);

        // The tree is fully rebuilt from the model rather than hunting for which
        // ObservableCollection<UiLegacyNodeViewModel> owns this node - the UI trees here
        // are small (hand-authored dialogs, not generated content), so this isn't worth
        // tracking a parent-VM pointer for.
        UiRootNodes.Clear();
        foreach (var child in _uiRoot.Children)
        {
            UiRootNodes.Add(new UiLegacyNodeViewModel(child, RefreshUiPreview));
        }

        SelectedUiNode = null;
        RefreshUiPreview();
    }

    private void AddUiProperty()
    {
        if (SelectedUiNode is null)
        {
            return;
        }

        var prop = new UiLegacyProp { Key = "prop", Value = "value" };
        SelectedUiNode.Node.Properties.Add(prop);
        UiProperties.Add(prop);
        SelectedUiNode.RefreshName();
        RefreshUiPreview();
    }

    /// <summary>
    /// "INSERT BEFORE": Ilive Reader's CDlgUIProp::OnInsertBefore - inserts a new blank
    /// property immediately above the selected one (Add above only ever appends to the
    /// end), matching Ilive Reader's own three property-list buttons (Add/Remove/Insert
    /// Before) exactly. With nothing selected, falls back to appending, same as ADD.
    /// </summary>
    private void InsertUiPropertyBefore()
    {
        if (SelectedUiNode is null)
        {
            return;
        }

        var prop = new UiLegacyProp { Key = "prop", Value = "value" };

        if (SelectedUiProperty is { } before)
        {
            var modelIndex = SelectedUiNode.Node.Properties.IndexOf(before);
            var uiIndex = UiProperties.IndexOf(before);
            SelectedUiNode.Node.Properties.Insert(Math.Max(0, modelIndex), prop);
            UiProperties.Insert(Math.Max(0, uiIndex), prop);
        }
        else
        {
            SelectedUiNode.Node.Properties.Add(prop);
            UiProperties.Add(prop);
        }

        SelectedUiProperty = prop;
        SelectedUiNode.RefreshName();
        RefreshUiPreview();
    }

    private void RemoveUiProperty()
    {
        if (SelectedUiNode is null || SelectedUiProperty is null)
        {
            return;
        }

        SelectedUiNode.Node.Properties.Remove(SelectedUiProperty);
        UiProperties.Remove(SelectedUiProperty);
        SelectedUiNode.RefreshName();
        RefreshUiPreview();
    }

    /// <summary>Same "area"/"caption"/"fillcolor" reading and parent-relative offsetting as Ilive Reader's BuildPreviewUI (ui_common.cpp) - see UiPreviewControl for the actual drawing. Every edit ends here, so this is also where it is recorded for UNDO.</summary>
    private void RefreshUiPreview()
    {
        RecordUiEdit();
        try
        {
            var collected = new List<UiPreviewControl.PreviewBox>();
            foreach (var child in _uiRoot?.Children ?? Enumerable.Empty<UiLegacyNode>())
            {
                CollectPreviewBoxes(child, new Avalonia.PixelRect(0, 0, 0, 0), true, collected);
            }

            ShowPreviewBoxes(collected);
        }
        catch (Exception ex)
        {
            // A UI entry's own data (or its referenced images) is arbitrary content someone
            // else authored, sometimes by hand - malformed "area"/"image" values, a corrupt
            // referenced PNG, or a pathological coordinate combination must never crash the
            // whole app. Every caller (entry selection, the node-properties dialog,
            // add/remove node/property) treats a rendering problem as "show what we can,
            // report the rest" instead.
            ShowPreviewBoxes(Array.Empty<UiPreviewControl.PreviewBox>());
            UiEditorStatusMessage = $"Preview error: {ex.Message}";
        }
    }

    /// <summary>
    /// Dialogs are authored with "area" coordinates relative to the game's own screen (e.g.
    /// anchored near the bottom-right of a 1024x768+ resolution), which could be far outside
    /// this much smaller panel. Every box is shifted by the whole dialog's top-left corner -
    /// all of them, with no exception for the box already sitting there, or the dialog's frame
    /// would come apart from its contents - and the control takes the dialog's full size, so
    /// what doesn't fit is reached by scrolling instead of being cut off.
    /// </summary>
    private void ShowPreviewBoxes(IReadOnlyCollection<UiPreviewControl.PreviewBox> boxes)
    {
        UiPreviewBoxes.Clear();
        if (boxes.Count == 0)
        {
            UiPreviewContentWidth = EmptyPreviewWidth;
            UiPreviewContentHeight = EmptyPreviewHeight;
            return;
        }

        var left = boxes.Min(b => b.Area.X);
        var top = boxes.Min(b => b.Area.Y);
        foreach (var box in boxes)
        {
            UiPreviewBoxes.Add(box with { Area = new Avalonia.PixelRect(box.Area.X - left, box.Area.Y - top, box.Area.Width, box.Area.Height) });
        }

        UiPreviewContentWidth = Math.Max(boxes.Max(b => b.Area.X + b.Area.Width) - left, 1);
        UiPreviewContentHeight = Math.Max(boxes.Max(b => b.Area.Y + b.Area.Height) - top, 1);
    }

    /// <summary>The image (PNG, BMP or JPEG) with this Group and Instance in the open package.</summary>
    private DBPFEntry? FindImageEntry(uint group, uint instance)
    {
        var tgi = TgiFactory.Exact(EntryTypeIds.Image, group, instance);
        return Entries.FirstOrDefault(e => e.Entry.TGI.IsExactly(tgi))?.Entry;
    }

    /// <summary>
    /// Builds a single-box preview list for one element on its own (see
    /// <see cref="UiPreviewControl.Boxes"/>) - used by AddUiElementDialog to show what a
    /// template actually looks like instead of just its type name, reusing the exact same
    /// rendering logic (image resolution, fill/text color, blttype 9-slicing) the real UI
    /// preview uses for this node inside its own tree. The node's own "area" position is
    /// normalized to (0,0) - only its size matters for a standalone preview, not wherever
    /// it happened to sit in the dialog it came from - and no children are included, same
    /// as AddUiChildNode itself only copying the template's own properties, not its subtree.
    /// </summary>
    public IReadOnlyList<UiPreviewControl.PreviewBox> BuildSingleElementPreview(UiLegacyNode node)
    {
        var area = ParseRect(node.GetProp("area"));
        var normalized = new Avalonia.PixelRect(0, 0, area.Width, area.Height);

        return new[] { BuildPreviewBox(node, normalized) };
    }

    private UiPreviewControl.PreviewBox BuildPreviewBox(UiLegacyNode node, Avalonia.PixelRect area)
    {
        var captionRaw = node.GetProp("caption");
        var caption = captionRaw is { Length: >= 2 } && captionRaw[0] == '"' && captionRaw[^1] == '"'
            ? captionRaw.Substring(1, captionRaw.Length - 2)
            : captionRaw ?? string.Empty;

        return new UiPreviewControl.PreviewBox(node, area, caption, node.GetProp("iid") ?? string.Empty,
            ParseColor(node.GetProp("fillcolor")), ParseColor(node.GetProp("colorfontnormal")) ?? ParseColor(node.GetProp("forecolor")),
            node.GetProp("blttype") ?? string.Empty, _uiPreviewImages.Resolve(node, area.Size),
            node.GetProp("style")?.Contains("radiocheck") ?? false);
    }

    private void CollectPreviewBoxes(UiLegacyNode node, Avalonia.PixelRect parentArea, bool isTopLevel, List<UiPreviewControl.PreviewBox> into)
    {
        var areaRaw = node.GetProp("area");

        // Not every node is a visual control - some are pure logical/grouping wrappers with
        // no "area" prop of their own. Skip drawing a box for these entirely; still recurse
        // into their children, inheriting the nearest real ancestor position unchanged
        // rather than snapping to (0,0)-of-parent.
        if (string.IsNullOrEmpty(areaRaw))
        {
            foreach (var missingAreaChild in node.Children)
            {
                CollectPreviewBoxes(missingAreaChild, parentArea, false, into);
            }

            return;
        }

        var area = ParseRect(areaRaw);
        if (!isTopLevel)
        {
            area = new Avalonia.PixelRect(area.X + parentArea.X, area.Y + parentArea.Y, area.Width, area.Height);
        }

        // The tree's own per-row checkbox (UiLegacyNodeViewModel.IsDisplayed) - matching
        // Ilive Reader's WorkspaceUILegacy.cpp tree checkboxes (_preview_ui::displayed): a
        // purely preview-time "hide this one box" toggle, independent per node (unchecking
        // a parent does not hide its children - they get their own checkbox each), so
        // children are still collected below even when this node's own box is skipped.
        var isDisplayed = FindUiNodeViewModel(node)?.IsDisplayed ?? true;

        if (isDisplayed)
        {
            into.Add(BuildPreviewBox(node, area));
        }

        foreach (var child in node.Children)
        {
            CollectPreviewBoxes(child, area, false, into);
        }
    }

    /// <summary>Parses Ilive Reader's "(left,top,right,bottom)" rect text (ui_common.cpp's TextToCRect) into an Avalonia-friendly X/Y/Width/Height rectangle.</summary>
    private static Avalonia.PixelRect ParseRect(string? text)
    {
        var (l, t, r, b) = UiValueFormat.ParseRect(text);
        return new Avalonia.PixelRect(l, t, r - l, b - t);
    }

    /// <summary>Parses Ilive Reader's "(r,g,b)" color text (ui_common.cpp's TextToColor).</summary>
    private static Avalonia.Media.Color? ParseColor(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        var (r, g, b) = UiValueFormat.ParseColor(text);
        return new Avalonia.Media.Color(255, r, g, b);
    }

    /// <summary>Called from UiPreviewControl when a box is dragged - writes the new position straight back into that node's "area" prop, live (Ilive Reader's own preview is read-only; this adds real drag-to-reposition on top).</summary>
    /// <param name="isKeyboard">Moved by an arrow key: a key held down is one step for UNDO, while every drag is its own.</param>
    public void MoveUiNode(UiLegacyNode node, int newLeft, int newTop, bool isKeyboard = false)
    {
        if (!isKeyboard)
        {
            _uiHistory?.StartNewStep();
        }

        var area = ParseRect(node.GetProp("area"));
        var width = area.Width;
        var height = area.Height;
        var newArea = UiValueFormat.FormatRect(newLeft, newTop, newLeft + width, newTop + height);

        var existing = node.Properties.FirstOrDefault(p => p.Key == "area");
        if (existing is not null)
        {
            existing.Value = newArea;
        }
        else
        {
            node.Properties.Add(new UiLegacyProp { Key = "area", Value = newArea });
        }

        if (SelectedUiNode?.Node == node)
        {
            RefreshUiProperties();
        }

        RefreshUiPreview();
        if (!isKeyboard)
        {
            _uiHistory?.StartNewStep();
        }
    }

    /// <summary>
    /// Called from UiPreviewControl when an edge of the selected box is dragged. It gets the
    /// distance and not a position, because the preview's coordinates are not the file's: there
    /// an area is relative to the parent (see <see cref="ShowPreviewBoxes"/>).
    /// </summary>
    public void ResizeUiNode(UiLegacyNode node, UiBoxEdges edges, int deltaX, int deltaY)
    {
        _uiHistory?.StartNewStep();
        var (left, top, right, bottom) = UiValueFormat.ParseRect(node.GetProp("area"));
        var area = UiBoxResize.Drag(new UiRect(left, top, right, bottom), edges, deltaX, deltaY);
        node.SetProp("area", UiValueFormat.FormatRect(area.Left, area.Top, area.Right, area.Bottom));
        RefreshUiPreview();
        _uiHistory?.StartNewStep();
    }

    /// <summary>Re-encodes the whole tree (Ilive Reader's CUIParse::Encode) and writes it back into the selected entry - the UI Editor's Save().</summary>
    private void SaveUiEditor()
    {
        if (SelectedEntry is null || _uiRoot is null)
        {
            return;
        }

        try
        {
            var text = UiLegacyParser.Encode(_uiRoot);
            var bytes = Encoding.UTF8.GetBytes(text);
            var newVm = ReplaceSelectedEntryBytes(bytes);
            UiEditorStatusMessage = "UI entry saved (remember to save the package).";
        }
        catch (Exception ex)
        {
            UiEditorStatusMessage = $"Error saving UI entry: {ex.Message}";
        }
    }
}
