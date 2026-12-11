using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace ZoomHelper
{
    internal static class ZoomAccessibility
    {
        internal static AutomationElement Snapshot(IntPtr handle)
        {
            return Snapshot(AutomationElement.FromHandle(handle));
        }

        internal static AutomationElement Snapshot(AutomationElement root)
        {
            var cache = new CacheRequest { TreeScope = TreeScope.Subtree, TreeFilter = Automation.RawViewCondition };
            cache.Add(AutomationElement.NameProperty);
            cache.Add(AutomationElement.AutomationIdProperty);
            cache.Add(AutomationElement.ClassNameProperty);
            cache.Add(AutomationElement.ControlTypeProperty);
            cache.Add(AutomationElement.IsOffscreenProperty);
            cache.Add(AutomationElement.IsEnabledProperty);
            cache.Add(AutomationElement.BoundingRectangleProperty);
            cache.Add(AutomationElement.RuntimeIdProperty);
            cache.Add(AutomationElement.NativeWindowHandleProperty);
            cache.Add(AutomationElement.IsValuePatternAvailableProperty);
            cache.Add(ScrollPattern.VerticallyScrollableProperty);
            return root.GetUpdatedCache(cache);
        }

        internal static IEnumerable<AutomationElement> Children(AutomationElement node)
        {
            return node.CachedChildren.Cast<AutomationElement>();
        }

        internal static IEnumerable<AutomationElement> Elements(AutomationElement node)
        {
            yield return node;
            foreach (AutomationElement child in Children(node))
            {
                foreach (AutomationElement descendant in Elements(child))
                    yield return descendant;
            }
        }

        internal static string Name(AutomationElement node)
        {
            return (node.Cached.Name ?? "").Trim();
        }

        internal static string Identity(AutomationElement node)
        {
            var id = node.GetCachedPropertyValue(AutomationElement.RuntimeIdProperty, true) as int[];
            return id == null || id.Length == 0 ? null : string.Join("-", id);
        }

        internal static IntPtr NativeHandle(AutomationElement node)
        {
            object handle = node.GetCachedPropertyValue(AutomationElement.NativeWindowHandleProperty, true);
            return handle is int ? new IntPtr((int)handle) : IntPtr.Zero;
        }

        internal static bool Activate(AutomationElement node)
        {
            object pattern;
            if (!node.Current.IsEnabled || node.Current.IsOffscreen)
                return false;
            if (node.TryGetCurrentPattern(InvokePattern.Pattern, out pattern))
                ((InvokePattern)pattern).Invoke();
            else if (node.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out pattern) &&
                ((ExpandCollapsePattern)pattern).Current.ExpandCollapseState == ExpandCollapseState.Collapsed)
                ((ExpandCollapsePattern)pattern).Expand();
            else
                return false;
            return true;
        }

        internal static bool IsUnavailable(Exception error)
        {
            return error is ElementNotAvailableException || error is ElementNotEnabledException ||
                error is InvalidOperationException || error is COMException || error is UnauthorizedAccessException ||
                error is ArgumentException;
        }
    }
}
