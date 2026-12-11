using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;

namespace ZoomHelper
{
    internal enum ZoomWindowPresence { NotRunning, Hidden, Visible }

    internal sealed class ZoomParticipantScan
    {
        private static readonly Regex PanelName = new Regex(
            @"^(?:Teilnehmer(?:liste)?|Teilnehmende|Participants?(?: List| Panel)?|Manage Participants)(?:\s*[:–-]?\s*(?:\(\d+\)|\d+))?$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex ParticipantStatus = new Regex(
            @"\b(?:muted|unmuted|stummgeschaltet|audio|mikrofon|microphone|dial-in)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private readonly Dictionary<IntPtr, List<AutomationElement>> panels = new Dictionary<IntPtr, List<AutomationElement>>();
        private readonly HashSet<string> rows = new HashSet<string>(StringComparer.Ordinal);
        internal readonly List<ZoomParticipant> Participants = new List<ZoomParticipant>();
        internal string Status { get; set; }
        internal ZoomWindowPresence WindowPresence { get; private set; }
        internal bool HasParticipantList { get { return panels.Count != 0; } }
        internal bool AllowsRename { get; private set; }
        internal ZoomPulseTarget PulseTarget { get; set; }

        internal ZoomParticipantScan(bool allowsRename = true, ZoomWindowPresence windowPresence = ZoomWindowPresence.Visible)
        {
            AllowsRename = allowsRename;
            WindowPresence = windowPresence;
        }

        internal static ZoomWindowPresence Probe()
        {
            var zoom = new ZoomWindows();
            if (!zoom.IsRunning)
                return ZoomWindowPresence.NotRunning;
            return zoom.TopLevel().Count == 0 ? ZoomWindowPresence.Hidden : ZoomWindowPresence.Visible;
        }

        internal static ZoomParticipantScan Read()
        {
            var scan = new ZoomParticipantScan();
            var zoom = new ZoomWindows();
            if (!zoom.IsRunning)
            {
                scan.WindowPresence = ZoomWindowPresence.NotRunning;
                scan.Status = Localize.Get("ZoomNotRunning");
                return scan;
            }

            List<IntPtr> windows = zoom.TopLevel();
            if (windows.Count == 0)
            {
                scan.WindowPresence = ZoomWindowPresence.Hidden;
                scan.Status = Localize.Get("ZoomRunningWithoutWindow");
                return scan;
            }

            bool contentAvailable = false;
            foreach (IntPtr window in windows)
            {
                int before = scan.Participants.Count;
                scan.ReadWindow(window, window, ref contentAvailable);
                if (scan.Participants.Count == before)
                {
                    foreach (IntPtr child in zoom.Children(window))
                        scan.ReadWindow(child, window, ref contentAvailable);
                }
            }

            int count = scan.Participants.Count;
            if (!scan.AllowsRename)
                scan.Status = Localize.Get("FoundPartialList");
            else if (count > 0)
                scan.Status = Localize.Format("FoundPhoneParticipants", count);
            else if (scan.HasParticipantList)
                scan.Status = Localize.Get("NoReadablePhoneSuffix");
            else
                scan.Status = Localize.Get(contentAvailable ? "OpenParticipantList" : "UnreadableWindowContent");
            scan.PulseTarget = scan.FindPulseTarget(windows);
            return scan;
        }

        private ZoomPulseTarget FindPulseTarget(List<IntPtr> windows)
        {
            var visiblePanels = panels.Where(pair => pair.Value.Any(panel => !panel.Cached.IsOffscreen))
                .Select(pair => pair.Key).ToList();
            List<IntPtr> candidates = visiblePanels.Count > 0 ? visiblePanels : windows;
            IntPtr target = candidates.Count == 1 ? candidates[0] : ZoomWindows.ForegroundWindow;
            if (!candidates.Contains(target))
                return null;

            Rect frame = ZoomWindows.VisibleBounds(target);
            if (frame.IsEmpty)
                return null;
            List<AutomationElement> found;
            var regions = panels.TryGetValue(target, out found)
                ? found.Where(panel => !panel.Cached.IsOffscreen).Select(panel => panel.Cached.BoundingRectangle)
                : Enumerable.Empty<Rect>();
            return new ZoomPulseTarget(target, frame, regions);
        }

        private void ReadWindow(IntPtr handle, IntPtr meeting, ref bool contentAvailable)
        {
            try
            {
                AutomationElement snapshot = ZoomAccessibility.Snapshot(handle);
                contentAvailable |= snapshot.CachedChildren.Count > 0;
                FindPanels(snapshot, meeting);
            }
            catch (Exception error)
            {
                if (!ZoomAccessibility.IsUnavailable(error))
                    throw;
            }
        }

        private bool FindPanels(AutomationElement node, IntPtr meeting)
        {
            ControlType type = node.Cached.ControlType;
            bool isList = IsList(type);
            if (isList || type == ControlType.Pane || type == ControlType.Group ||
                type == ControlType.Window || type == ControlType.Custom)
            {
                if (IsPanelName(node) || IsPanelMarker(node.Cached.AutomationId) ||
                    IsPanelMarker(node.Cached.ClassName) || (isList && HasParticipantRows(node)))
                {
                    int before = Participants.Count;
                    ReadPanel(node, meeting);
                    if (Participants.Count > before || isList || ZoomAccessibility.Elements(node)
                        .Any(child => IsList(child.Cached.ControlType) || IsRow(child.Cached.ControlType)))
                        return true;
                }
            }

            bool found = false;
            foreach (AutomationElement child in ZoomAccessibility.Children(node))
                found |= FindPanels(child, meeting);

            if (found || !HasHeading(node, 3))
                return found;

            // In the docked view, Zoom can put its heading and list in separate unnamed panes.
            var lists = FindLists(node).Take(2).ToList();
            if (lists.Count != 1)
                return false;
            ReadPanel(lists[0], meeting);
            return true;
        }

        private static bool IsPanelMarker(string value)
        {
            string marker = Regex.Replace(value ?? "", @"[^a-zA-Z]", "");
            return Regex.IsMatch(marker, @"participants?(?:list|panel|pane|view)", RegexOptions.IgnoreCase);
        }

        private static bool IsPanelName(AutomationElement node)
        {
            string name = ZoomAccessibility.Name(node);
            int comma = name.IndexOf(',');
            return PanelName.IsMatch((comma < 0 ? name : name.Substring(0, comma)).Trim());
        }

        private static bool HasHeading(AutomationElement node, int levels)
        {
            ControlType type = node.Cached.ControlType;
            if (!node.Cached.IsOffscreen && (type == ControlType.Text || type == ControlType.Header ||
                type == ControlType.Pane || type == ControlType.Group || type == ControlType.Custom) &&
                IsPanelName(node))
                return true;
            return levels > 0 && type != ControlType.Button && type != ControlType.ToolBar &&
                ZoomAccessibility.Children(node).Any(child => HasHeading(child, levels - 1));
        }

        private static IEnumerable<AutomationElement> FindLists(AutomationElement node)
        {
            if (IsList(node.Cached.ControlType))
                return new[] { node };
            return ZoomAccessibility.Children(node).SelectMany(FindLists);
        }

        private static bool HasParticipantRows(AutomationElement list)
        {
            foreach (AutomationElement node in ZoomAccessibility.Elements(list))
            {
                if (!IsRow(node.Cached.ControlType) || node.Cached.IsOffscreen)
                    continue;
                string name = ZoomAccessibility.Name(node);
                if (ParticipantStatus.IsMatch(name) && ZoomPhoneNumber.Read(name) != null)
                    return true;
            }
            return false;
        }

        private static bool IsList(ControlType type)
        {
            return type == ControlType.List || type == ControlType.Tree || type == ControlType.DataGrid;
        }

        private static bool IsRow(ControlType type)
        {
            return type == ControlType.ListItem || type == ControlType.DataItem || type == ControlType.TreeItem;
        }

        private void ReadPanel(AutomationElement node, IntPtr meeting)
        {
            List<AutomationElement> meetingPanels;
            if (!panels.TryGetValue(meeting, out meetingPanels))
                panels.Add(meeting, meetingPanels = new List<AutomationElement>());
            string identity = ZoomAccessibility.Identity(node);
            if (identity == null || !meetingPanels.Any(panel => ZoomAccessibility.Identity(panel) == identity))
            {
                meetingPanels.Add(node);
                // Zoom may expose only the current viewport when the participant list can scroll.
                if (ZoomAccessibility.Elements(node).Any(element =>
                    Equals(element.GetCachedPropertyValue(ScrollPattern.VerticallyScrollableProperty, true), true)))
                    AllowsRename = false;
                ReadRows(node, meeting);
            }
        }

        private void ReadRows(AutomationElement node, IntPtr meeting)
        {
            if (node.Cached.IsOffscreen && IsRow(node.Cached.ControlType) &&
                ZoomAccessibility.Elements(node).Any(label => ZoomPhoneNumber.Read(ZoomAccessibility.Name(label)) != null))
            {
                AllowsRename = false;
                return;
            }

            if (!node.Cached.IsOffscreen)
            {
                if (IsRow(node.Cached.ControlType))
                {
                    ZoomPhoneNumber found = null;
                    foreach (AutomationElement label in ZoomAccessibility.Elements(node))
                    {
                        if (label.Cached.IsOffscreen)
                            continue;
                        var candidate = ZoomPhoneNumber.Read(ZoomAccessibility.Name(label));
                        if (candidate == null)
                            continue;
                        if (found != null && found.Value != candidate.Value)
                            return;
                        if (found == null)
                            found = candidate;
                    }
                    if (found != null)
                        AddRow(node, meeting, found);
                    return;
                }

                ZoomPhoneNumber phone = ZoomPhoneNumber.Read(ZoomAccessibility.Name(node));
                if (phone != null)
                {
                    AddRow(node, meeting, phone);
                    return;
                }
            }
            foreach (AutomationElement child in ZoomAccessibility.Children(node))
                ReadRows(child, meeting);
        }

        private void AddRow(AutomationElement node, IntPtr meeting, ZoomPhoneNumber phone)
        {
            string identity = ZoomAccessibility.Identity(node);
            if (identity == null || rows.Add(identity))
                Participants.Add(new ZoomParticipant(node, meeting, phone));
        }

        internal HashSet<string> DisplayIds(IntPtr meeting, string name)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            List<AutomationElement> meetingPanels;
            if (!panels.TryGetValue(meeting, out meetingPanels))
                return ids;

            string prefix = name + ",";
            foreach (AutomationElement node in meetingPanels.SelectMany(ZoomAccessibility.Elements))
            {
                if (node.Cached.IsOffscreen)
                    continue;
                string label = ZoomAccessibility.Name(node);
                if (label != name && !label.StartsWith(prefix, StringComparison.Ordinal))
                    continue;
                string identity = ZoomAccessibility.Identity(node);
                if (identity != null)
                    ids.Add(identity);
            }
            return ids;
        }

        internal Dictionary<string, HashSet<string>> DisplayIds(IntPtr meeting, IEnumerable<string> names)
        {
            var uniqueNames = names.Distinct(StringComparer.Ordinal).ToArray();
            if (uniqueNames.Length == 1)
                return new Dictionary<string, HashSet<string>>(StringComparer.Ordinal)
                {
                    { uniqueNames[0], DisplayIds(meeting, uniqueNames[0]) }
                };

            var matches = uniqueNames.ToDictionary(name => name, name => new HashSet<string>(StringComparer.Ordinal),
                StringComparer.Ordinal);
            List<AutomationElement> meetingPanels;
            if (!panels.TryGetValue(meeting, out meetingPanels))
                return matches;

            foreach (AutomationElement node in meetingPanels.SelectMany(ZoomAccessibility.Elements))
            {
                if (node.Cached.IsOffscreen)
                    continue;
                string label = ZoomAccessibility.Name(node);
                string identity = null;
                int separator = label.IndexOf(',');
                while (true)
                {
                    string name = separator < 0 ? label : label.Substring(0, separator);
                    HashSet<string> ids;
                    if (matches.TryGetValue(name, out ids))
                    {
                        identity = identity ?? ZoomAccessibility.Identity(node);
                        if (identity == null)
                            break;
                        ids.Add(identity);
                    }
                    if (separator < 0)
                        break;
                    separator = label.IndexOf(',', separator + 1);
                }
            }
            return matches;
        }
    }

    internal sealed class ZoomParticipant
    {
        internal readonly AutomationElement Element;
        internal readonly IntPtr Meeting;
        internal readonly ZoomPhoneNumber Number;
        internal readonly uint Owner;
        internal string Phone { get { return Number.Value; } }
        internal string Suffix { get { return Number.Suffix; } }

        internal ZoomParticipant(AutomationElement element, IntPtr meeting, ZoomPhoneNumber number)
        {
            Element = element;
            Meeting = meeting;
            Number = number;
            Owner = ZoomWindows.ProcessId(meeting);
        }

        internal bool IsSame(ZoomParticipant other)
        {
            return Owner != 0 && Owner == other.Owner && Meeting == other.Meeting && Phone == other.Phone;
        }
    }
}
