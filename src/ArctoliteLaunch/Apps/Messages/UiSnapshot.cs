using System.Windows;
using System.Windows.Automation;
using Arctolite.Core.Apps.Messages;

namespace Arctolite.UI.Apps.Messages;

/// <summary>
/// A snapshot of part of Phone Link's window in UI Automation's raw view, fetched in one cross-process call (a cache
/// request over the subtree) and turned into <see cref="UiNode"/>s so <see cref="PhoneLinkUiTree"/> can make sense of
/// it. The raw view matters: WinUI hides some elements (templated item content, group headers) from the control view
/// that FindAll uses. Each node's <see cref="UiNode.Key"/> finds its live element again to act on it.
/// </summary>
internal sealed class UiSnapshot
{
    public UiNode Root { get; }
    public int Count => _elements.Count;
    /// <summary>The fetch fell back to walking element by element (the one-call cache failed).</summary>
    public bool Walked { get; }
    readonly List<AutomationElement> _elements;

    UiSnapshot(UiNode root, List<AutomationElement> elements, bool walked) { Root = root; _elements = elements; Walked = walked; }

    public AutomationElement Element(UiNode n) => _elements[n.Key];

    const int MaxNodes = 8000;
    const int MaxDepth = 40;

    static CacheRequest Request(TreeScope scope)
    {
        var cr = new CacheRequest { TreeScope = scope, TreeFilter = Automation.RawViewCondition, AutomationElementMode = AutomationElementMode.Full };
        cr.Add(AutomationElement.ControlTypeProperty);
        cr.Add(AutomationElement.NameProperty);
        cr.Add(AutomationElement.AutomationIdProperty);
        cr.Add(AutomationElement.ClassNameProperty);
        cr.Add(AutomationElement.BoundingRectangleProperty);
        cr.Add(AutomationElement.IsOffscreenProperty);
        cr.Add(AutomationElement.IsEnabledProperty);
        cr.Add(AutomationElement.IsKeyboardFocusableProperty);
        cr.Add(AutomationElement.IsValuePatternAvailableProperty);
        cr.Add(AutomationElement.IsTextPatternAvailableProperty);
        cr.Add(ValuePattern.IsReadOnlyProperty);
        cr.Add(SelectionItemPattern.IsSelectedProperty);
        return cr;
    }

    /// <summary>Snapshots <paramref name="root"/> and everything below it. Null when it went away.</summary>
    public static UiSnapshot? Take(AutomationElement root)
    {
        try
        {
            var cached = root.GetUpdatedCache(Request(TreeScope.Subtree));
            var elements = new List<AutomationElement>();
            var node = Convert(cached, elements, 0, e => e.CachedChildren.Cast<AutomationElement>());
            return new UiSnapshot(node, elements, false);
        }
        catch (ElementNotAvailableException) { return null; }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException or ArgumentException)
        {
            PhoneLinkSender.Note("snapshot", "one-call fetch failed (" + ex.GetType().Name + "): walking the tree instead");
        }
        try
        {
            var cr = Request(TreeScope.Element);
            var walker = TreeWalker.RawViewWalker;
            var elements = new List<AutomationElement>();
            var start = root.GetUpdatedCache(cr);
            var node = Convert(start, elements, 0, e => WalkChildren(walker, e, cr));
            return new UiSnapshot(node, elements, true);
        }
        catch (ElementNotAvailableException) { return null; }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException or ArgumentException)
        {
            PhoneLinkSender.Note("snapshot", "walking failed: " + ex.GetType().Name);
            return null;
        }
    }

    static IEnumerable<AutomationElement> WalkChildren(TreeWalker walker, AutomationElement e, CacheRequest cr)
    {
        AutomationElement? c;
        try { c = walker.GetFirstChild(e, cr); } catch (ElementNotAvailableException) { yield break; }
        while (c is not null)
        {
            yield return c;
            try { c = walker.GetNextSibling(c, cr); } catch (ElementNotAvailableException) { yield break; }
        }
    }

    static UiNode Convert(AutomationElement e, List<AutomationElement> elements, int depth, Func<AutomationElement, IEnumerable<AutomationElement>> children)
    {
        int key = elements.Count;
        elements.Add(e);
        var type = Get<ControlType>(e, AutomationElement.ControlTypeProperty)?.ProgrammaticName.Replace("ControlType.", "") ?? "";
        bool valueAvail = Get<bool?>(e, AutomationElement.IsValuePatternAvailableProperty) == true;
        bool textAvail = Get<bool?>(e, AutomationElement.IsTextPatternAvailableProperty) == true;
        bool enabled = Get<bool?>(e, AutomationElement.IsEnabledProperty) != false;
        bool focusable = Get<bool?>(e, AutomationElement.IsKeyboardFocusableProperty) == true;
        bool readOnly = Get<bool?>(e, ValuePattern.IsReadOnlyProperty) == true;
        var r = Get<Rect?>(e, AutomationElement.BoundingRectangleProperty) ?? Rect.Empty;
        var node = new UiNode
        {
            Key = key,
            Type = type,
            Name = Get<string>(e, AutomationElement.NameProperty) ?? "",
            AutomationId = Get<string>(e, AutomationElement.AutomationIdProperty) ?? "",
            ClassName = Get<string>(e, AutomationElement.ClassNameProperty) ?? "",
            Bounds = r.IsEmpty ? UiRect.Empty : new UiRect(r.X, r.Y, r.Width, r.Height),
            Offscreen = Get<bool?>(e, AutomationElement.IsOffscreenProperty) == true,
            Selected = Get<bool?>(e, SelectionItemPattern.IsSelectedProperty),
            Editable = type is "Edit" or "Document" && enabled && (valueAvail ? !readOnly : textAvail && focusable),
        };
        if (depth >= MaxDepth) return node;
        foreach (var c in children(e))
        {
            if (elements.Count >= MaxNodes) break;
            node.Add(Convert(c, elements, depth + 1, children));
        }
        return node;
    }

    static T? Get<T>(AutomationElement e, AutomationProperty p)
    {
        try
        {
            var v = e.GetCachedPropertyValue(p, false);
            if (v is null || ReferenceEquals(v, AutomationElement.NotSupported)) return default;
            return v is T t ? t : default;
        }
        catch (Exception) { return default; }
    }
}
