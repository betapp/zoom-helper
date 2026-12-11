using Accessibility;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;

namespace ZoomHelper
{
    internal static class ZoomLegacyMenu
    {
        private const int ClientObject = -4;
        private const int WindowObject = 0;
        private const int Self = 0;
        private const int MenuPopup = 11;
        private const int MenuItem = 12;
        private const int Unavailable = 0x0001;
        private const int Invisible = 0x8000;
        private const int Offscreen = 0x10000;
        private static readonly Guid AccessibleId = typeof(IAccessible).GUID;

        internal static List<Command> Find(IEnumerable<IntPtr> windows, Func<string, bool> matches)
        {
            var commands = new List<Command>();
            foreach (IntPtr window in windows.Distinct())
            {
                var inWindow = Find(window, ClientObject, matches);
                if (inWindow.Count == 0)
                    inWindow = Find(window, WindowObject, matches);
                foreach (Command command in inWindow)
                {
                    if (!commands.Any(existing => existing.IsSame(command)))
                        commands.Add(command);
                }
                if (commands.Count > 1)
                    break;
            }
            return commands;
        }

        private static List<Command> Find(IntPtr window, int objectId, Func<string, bool> matches)
        {
            var commands = new List<Command>();
            var interfaceId = AccessibleId;
            IAccessible root = null;
            TryRead(() => AccessibleObjectFromWindow(window, objectId, ref interfaceId, out root) == 0);
            if (root != null)
            {
                int remaining = 240;
                ReadChildren(window, root, Self, matches, false, 0, ref remaining, commands);
            }
            return commands;
        }

        private static void ReadChildren(IntPtr window, IAccessible accessible, int child, Func<string, bool> matches,
            bool inMenu, int depth, ref int remaining, List<Command> commands)
        {
            if (depth > 10 || remaining-- <= 0 || commands.Count > 1)
                return;

            int state = 0;
            int role = 0;
            if (!TryRead(() =>
            {
                state = AsInt(accessible.get_accState(child));
                role = AsInt(accessible.get_accRole(child));
                return true;
            }) || (state & (Invisible | Offscreen | Unavailable)) != 0)
                return;

            if (role == MenuItem || inMenu)
            {
                var command = new Command(window, accessible, child, matches, role == MenuItem);
                if (command.IsCurrent())
                {
                    commands.Add(command);
                    return;
                }
            }

            if (child != Self)
                return;

            int count = 0;
            int limit = remaining;
            if (!TryRead(() => (count = Math.Min(limit, accessible.accChildCount)) > 0))
                return;
            var children = new object[count];
            int actual = 0;
            if (!TryRead(() => AccessibleChildren(accessible, 0, count, children, out actual) >= 0))
                return;

            for (int index = 0; index < actual && remaining > 0 && commands.Count < 2; index++)
            {
                var item = children[index] as IAccessible;
                if (item != null)
                    ReadChildren(window, item, Self, matches, inMenu || role == MenuPopup, depth + 1, ref remaining, commands);
                else if (children[index] is int && (int)children[index] > Self)
                    ReadChildren(window, accessible, (int)children[index], matches, inMenu || role == MenuPopup,
                        depth + 1, ref remaining, commands);
            }
        }

        private static bool TryRead(Func<bool> read)
        {
            try { return read(); }
            catch (Exception error)
            {
                if (!ZoomAccessibility.IsUnavailable(error) && !(error is NotImplementedException))
                    throw;
                return false;
            }
        }

        private static int AsInt(object value)
        {
            return value is int ? (int)value : 0;
        }

        internal sealed class Command
        {
            private readonly IntPtr window;
            private readonly IAccessible accessible;
            private readonly int child;
            private readonly Func<string, bool> matches;
            private readonly bool hasMenuRole;
            private Rect? position;

            internal Command(IntPtr window, IAccessible accessible, int child, Func<string, bool> matches, bool hasMenuRole)
            {
                this.window = window;
                this.accessible = accessible;
                this.child = child;
                this.matches = matches;
                this.hasMenuRole = hasMenuRole;
            }

            internal bool IsSame(Command other)
            {
                return ReferenceEquals(accessible, other.accessible) && child == other.child ||
                    window == other.window && !Position.IsEmpty && Position == other.Position;
            }

            private Rect Position
            {
                get
                {
                    if (!position.HasValue)
                        position = Bounds();
                    return position.Value;
                }
            }

            internal bool IsCurrent()
            {
                return TryRead(() =>
                {
                    if ((AsInt(accessible.get_accState(child)) & (Unavailable | Invisible | Offscreen)) != 0)
                        return false;
                    if (!matches(accessible.get_accName(child)))
                        return false;
                    return hasMenuRole || !string.IsNullOrEmpty(accessible.get_accDefaultAction(child));
                });
            }

            internal bool Activate(IntPtr meeting)
            {
                if (!IsCurrent())
                    return false;
                return Click(meeting) || TryRead(() =>
                {
                    if (!hasMenuRole && string.IsNullOrEmpty(accessible.get_accDefaultAction(child)))
                        return false;
                    accessible.accDoDefaultAction(child);
                    return true;
                });
            }

            private bool Click(IntPtr meeting)
            {
                Rect bounds = Bounds();
                if (bounds.IsEmpty)
                    return false;
                var point = new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2);
                return ZoomWindows.MovePointerToMenu(meeting, window, point) && TryRead(() =>
                {
                    IAccessible hit;
                    object hitChild;
                    return AccessibleObjectFromPoint(new ScreenPoint { X = (int)point.X, Y = (int)point.Y },
                        out hit, out hitChild) == 0 && hit != null && hitChild is int &&
                        AsInt(hit.get_accRole(hitChild)) == MenuItem &&
                        (AsInt(hit.get_accState(hitChild)) & (Unavailable | Invisible | Offscreen)) == 0 &&
                        matches(hit.get_accName(hitChild)) && ZoomWindows.ClickPointer();
                });
            }

            private Rect Bounds()
            {
                Rect bounds = Rect.Empty;
                TryRead(() =>
                {
                    int x, y, width, height;
                    accessible.accLocation(out x, out y, out width, out height, child);
                    if (width > 0 && height > 0)
                        bounds = new Rect(x, y, width, height);
                    return true;
                });
                return bounds;
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ScreenPoint
        {
            internal int X;
            internal int Y;
        }

        [DllImport("oleacc.dll", ExactSpelling = true)]
        private static extern int AccessibleObjectFromWindow(IntPtr window, int objectId, ref Guid interfaceId,
            [MarshalAs(UnmanagedType.Interface)] out IAccessible accessible);

        [DllImport("oleacc.dll", ExactSpelling = true)]
        private static extern int AccessibleChildren(IAccessible accessible, int start, int count,
            [Out, MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.Struct, SizeParamIndex = 2)] object[] children,
            out int actualCount);

        [DllImport("oleacc.dll", ExactSpelling = true)]
        private static extern int AccessibleObjectFromPoint(ScreenPoint point,
            [MarshalAs(UnmanagedType.Interface)] out IAccessible accessible, [MarshalAs(UnmanagedType.Struct)] out object child);
    }
}
