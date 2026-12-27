using System.Collections.Generic;
using System.Linq;

namespace SC4ModdingSuite.Models;

/// <summary>
/// Undo and redo for the UI editor. The whole element tree is remembered after every edit,
/// instead of teaching each kind of edit how to reverse itself: a layout is small (some dozens
/// of elements), and an edit added later is covered without writing anything for it.
///
/// <para>
/// Going back restores the contents of the same <see cref="UiLegacyNode"/> and
/// <see cref="UiLegacyProp"/> objects, because the window refers to them: the selected element,
/// the rows of the tree, the fields of the Properties dialog.
/// </para>
/// </summary>
public sealed class UiEditHistory
{
    public const int MaximumSteps = 100;

    /// <summary>Changes of one property closer than this are one step: typing 145 is one edit, not three.</summary>
    private const long SameEditMilliseconds = 1000;

    private readonly UiLegacyNode _root;

    // Last item = next step to take.
    private readonly List<NodeState> _undo = new();
    private readonly List<NodeState> _redo = new();

    private NodeState _current;
    private UiLegacyProp? _lastProperty;
    private long _lastTime;

    public UiEditHistory(UiLegacyNode root)
    {
        _root = root;
        _current = new NodeState(root);
    }

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    /// <summary>Remembers the tree after an edit. Does nothing if the tree has not changed.</summary>
    /// <param name="property">The property that was changed, if the edit was only that; otherwise null.</param>
    /// <param name="milliseconds">Any clock that only goes forward, such as Environment.TickCount64.</param>
    public void Record(UiLegacyProp? property, long milliseconds)
    {
        if (_current.Matches(_root))
        {
            return;
        }

        var continuesLastEdit = property is not null && property == _lastProperty
            && milliseconds - _lastTime < SameEditMilliseconds;
        if (continuesLastEdit && _undo[^1].Matches(_root))
        {
            // The value is back to what it was before this edit: there is nothing to undo.
            _current = _undo[^1];
            _undo.RemoveAt(_undo.Count - 1);
            StartNewStep();
            return;
        }

        if (!continuesLastEdit)
        {
            _undo.Add(_current);
            if (_undo.Count > MaximumSteps)
            {
                _undo.RemoveAt(0);
            }
        }

        _redo.Clear();
        _current = new NodeState(_root);
        _lastProperty = property;
        _lastTime = milliseconds;
    }

    /// <summary>The next edit is a step of its own, even if it quickly follows another one of the same property.</summary>
    public void StartNewStep() => _lastProperty = null;

    /// <summary>Goes back one step; false if there is none.</summary>
    public bool Undo() => Step(_undo, _redo);

    /// <summary>Makes the last undone edit again; false if there is none.</summary>
    public bool Redo() => Step(_redo, _undo);

    private bool Step(List<NodeState> from, List<NodeState> to)
    {
        if (from.Count == 0)
        {
            return false;
        }

        to.Add(_current);
        _current = from[^1];
        from.RemoveAt(from.Count - 1);
        _current.Restore();
        StartNewStep();
        return true;
    }

    /// <summary>What one element and everything under it contained at some moment.</summary>
    private sealed class NodeState
    {
        private readonly UiLegacyNode _node;
        private readonly List<(UiLegacyProp Property, string Key, string Value)> _properties;
        private readonly List<NodeState> _children;

        public NodeState(UiLegacyNode node)
        {
            _node = node;
            _properties = node.Properties.Select(p => (p, p.Key, p.Value)).ToList();
            _children = node.Children.Select(child => new NodeState(child)).ToList();
        }

        public bool Matches(UiLegacyNode node) =>
            node == _node
            && _properties.SequenceEqual(node.Properties.Select(p => (p, p.Key, p.Value)))
            && _children.Count == node.Children.Count
            && _children.Zip(node.Children).All(pair => pair.First.Matches(pair.Second));

        public void Restore()
        {
            _node.Properties.Clear();
            foreach (var (property, key, value) in _properties)
            {
                property.Key = key;
                property.Value = value;
                _node.Properties.Add(property);
            }

            _node.Children.Clear();
            foreach (var child in _children)
            {
                child.Restore();
                _node.Children.Add(child._node);
            }
        }
    }
}
