using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Automation;

namespace ZoomHelper
{
    internal sealed class ZoomRenameResult
    {
        internal readonly string Error;
        internal readonly string DisplayId;

        internal ZoomRenameResult(string error, string displayId = null)
        {
            Error = error;
            DisplayId = displayId;
        }
    }

    internal static class ZoomParticipantRename
    {
        private const int DialogWaitMilliseconds = 3500;

        private static readonly Regex MoreName = new Regex(
            @"^(?:…|\.\.\.|(?:Mehr|More(?: options| actions)?|Weitere Optionen|Weitere Aktionen)(?:[\s:.…].*)?)$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly HashSet<string> RenameNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Umbenennen", "Rename", "Teilnehmer umbenennen", "Rename participant", "Anzeigenamen ändern", "Change display name"
        };

        private static readonly HashSet<string> ParticipantMenuHints = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Fixieren", "Pin", "In Warteraum stellen", "Put in Waiting Room", "Entfernen", "Remove",
            "Spotlight", "Spotlight for Everyone", "Meldung läuft", "Report"
        };

        private static readonly HashSet<string> SaveNames = new HashSet<string>(RenameNames, StringComparer.OrdinalIgnoreCase)
        {
            "OK", "Save", "Speichern", "Ändern", "Change"
        };

        internal static ZoomRenameResult Apply(ZoomParticipant selected, Contact contact)
        {
            return Apply(selected, contact.Name, false, contact.Suffix);
        }

        internal static ZoomRenameResult ApplyOpenDialog(ZoomParticipant selected, Contact contact)
        {
            return Apply(selected, contact.Name, true, contact.Suffix);
        }

        internal static ZoomRenameResult ApplyResolved(ZoomParticipant selected, string name, ZoomPhoneNumber revealedNumber)
        {
            return Apply(selected, name, revealedNumber != null, revealedNumber: revealedNumber);
        }

        internal static ZoomPhoneNumber ReadOpenDialogNumber(ZoomParticipant selected)
        {
            return Observe(() =>
            {
                ZoomParticipantScan scan = ZoomParticipantScan.Read();
                ZoomParticipant target = FindTarget(scan, selected, null);
                if (target == null)
                    return null;

                RenameDialog dialog = new RenameWindowScope(target).FindDialog();
                ValuePattern field = dialog == null ? null : GetField(dialog);
                ZoomPhoneNumber number = field == null ? null : ReadDialogPhone(dialog, field);
                return number != null && number.IsComplete && MatchesUniqueDialogNumber(scan, target, number)
                    ? number : null;
            });
        }

        private static ZoomRenameResult Apply(ZoomParticipant selected, string name, bool useOpenDialog,
            string contactSuffix = null, ZoomPhoneNumber revealedNumber = null)
        {
            string step = Localize.Get("FindParticipantStep");
            try
            {
                string displayId;
                string error = ApplyCore(selected, name, useOpenDialog, contactSuffix, revealedNumber, ref step, out displayId);
                return new ZoomRenameResult(error, displayId);
            }
            catch (Exception error)
            {
                if (!ZoomAccessibility.IsUnavailable(error))
                    throw;
                return new ZoomRenameResult(Localize.Format("RenameControlUnavailable", step));
            }
        }

        private static string ApplyCore(ZoomParticipant selected, string name, bool useOpenDialog,
            string contactSuffix, ZoomPhoneNumber revealedNumber, ref string step, out string displayId)
        {
            displayId = null;
            if (!useOpenDialog)
                ZoomWindows.BringToFront(selected.Meeting);
            ZoomParticipantScan before = ZoomParticipantScan.Read();
            if (!before.AllowsRename)
                return Localize.Get("RenamePartialList");
            if (contactSuffix != null && !PhoneSuffix.AreCompatible(contactSuffix, selected.Suffix))
                return Localize.Get("RenameTargetChanged");
            string comparisonSuffix = contactSuffix == null ? null : PhoneSuffix.LastDigits(selected.Suffix,
                Math.Min(selected.Suffix.Length, contactSuffix.Length));
            ZoomParticipant target = FindTarget(before, selected, comparisonSuffix);
            if (target == null)
                return Localize.Get("RenameTargetChanged");

            var scope = new RenameWindowScope(target);
            RenameDialog dialog;
            string openError = OpenRenameDialog(scope, useOpenDialog, comparisonSuffix, ref step, out dialog);
            if (openError != null)
                return openError;

            step = Localize.Get("CheckPrefilledNameStep");
            ValuePattern field = GetField(dialog);
            if (field == null || field.Current.IsReadOnly)
                return Localize.Get("RenameFieldUnavailable");
            Func<ZoomPhoneNumber, bool> matchesPhone = number =>
                MatchesUniqueDialogNumber(before, target, number, contactSuffix) &&
                (revealedNumber == null || number.Value == revealedNumber.Value);
            if (!matchesPhone(ReadDialogPhone(dialog, field)))
                return Localize.Get("RenameDialogMismatch");

            step = Localize.Get("EnterContactNameStep");
            var previousNames = before.DisplayIds(target.Meeting, name);
            string expectedFieldLabel = ExpectedFieldLabel(dialog, name);
            bool valuePatternAccepted = Observe(() =>
            {
                field.SetValue(name);
                return true;
            });
            Func<RenameDialog> refreshDialog = () => RefreshDialog(dialog, scope.FindDialog);
            Func<RenameDialog> filledDialog = () => ReadEnteredName(refreshDialog(), name, expectedFieldLabel);
            RenameDialog filled = valuePatternAccepted ? WaitFor(filledDialog, DialogWaitMilliseconds) : Observe(filledDialog);
            if (filled == null && Observe(() => TypeInRenameField(dialog, name, refreshDialog, matchesPhone)))
                filled = WaitFor(filledDialog, DialogWaitMilliseconds);
            if (filled == null)
                return Localize.Get("NameNotEntered");

            step = Localize.Get("ConfirmNameStep");
            if (!Observe(() => ZoomAccessibility.Activate(filled.Save)))
            {
                RenameDialog retry = Observe(filledDialog);
                if (retry != null && !Observe(() => Click(retry.Save, retry.Window)))
                    return Localize.Get("ConfirmButtonUnavailable");
            }

            step = Localize.Get("VerifyNewNameStep");
            var confirmed = WaitFor(() =>
            {
                ZoomParticipantScan after = ZoomParticipantScan.Read();
                var currentNames = after.DisplayIds(target.Meeting, name);
                return !after.Participants.Any(target.IsSame) && currentNames.Count > previousNames.Count ? currentNames : null;
            });
            if (confirmed != null)
            {
                string targetId = ZoomAccessibility.Identity(target.Element);
                var added = confirmed.Except(previousNames).ToList();
                displayId = targetId != null && added.Contains(targetId) ? targetId : Unique(added);
                return null;
            }
            return Localize.Get("RenameNotConfirmed");
        }

        private static string OpenRenameDialog(RenameWindowScope scope, bool useOpenDialog, string comparisonSuffix,
            ref string step, out RenameDialog dialog)
        {
            if (useOpenDialog)
            {
                step = Localize.Get("CheckOpenRenameDialogStep");
                dialog = scope.FindDialog();
                return dialog == null ? Localize.Get("OpenRenameDialogHint") : null;
            }

            dialog = null;
            step = Localize.Get("CheckExistingDialogsStep");
            var surfaces = scope.Surfaces().ToList();
            if (FindRenameActions(surfaces).Any() || FindDialogs(surfaces).Any() ||
                scope.MenuWindows().Any(ZoomWindows.IsZoomRenameWindow) ||
                ZoomLegacyMenu.Find(scope.Roots().Where(ZoomWindows.IsNativeMenu), IsRenameName).Count != 0)
                return Localize.Get("CloseExistingZoomDialog");

            step = Localize.Get("OpenParticipantOptionsStep");
            ZoomParticipant target = scope.Target;
            Func<ActionControl> findMore = () =>
            {
                ZoomParticipant fresh = FindTarget(ZoomParticipantScan.Read(), target, comparisonSuffix);
                return fresh == null ? null : FindMore(fresh);
            };
            ActionControl more = Observe(() => FindMore(target));
            if (more == null && Observe(() => HoverRow(target)))
                more = WaitFor(findMore);
            if (more == null)
                return Localize.Get("ParticipantOptionsMissing");

            var beforeMenu = new HashSet<IntPtr>(scope.MenuWindows());
            Func<IEnumerable<IntPtr>> newMenuWindows = () => scope.MenuWindows().Where(window => !beforeMenu.Contains(window));
            Func<IEnumerable<MenuCommand>> readMenu = () => ReadMenu(scope.Surfaces(), newMenuWindows(), scope.Roots);
            Func<MenuCommand> findRename = () => Unique(readMenu());
            MenuCommand rename = OpenAndFind(more, findMore, findRename, () => newMenuWindows().Any() || readMenu().Take(2).Count() > 1);
            if (rename == null)
            {
                if (readMenu().Take(2).Count() > 1)
                    return Localize.Get("MultipleRenameCommands");
                return Localize.Get("RenameCommandNotAccessible");
            }

            step = Localize.Get("OpenRenameDialogStep");
            IntPtr popup = rename.Control == null ? IntPtr.Zero : FindZoomPopup(rename.Control, target.Meeting);
            if (popup != IntPtr.Zero)
            {
                if (!Observe(() => ClickZoomPopupRename(popup, target.Meeting)))
                    return Localize.Get("UnsafeRenameClick");
                dialog = WaitFor(scope.FindDialog, DialogWaitMilliseconds);
            }
            else if (rename.Control == null)
                dialog = Observe(() => rename.Legacy.Activate(target.Meeting)) ? WaitFor(scope.FindDialog, DialogWaitMilliseconds) : null;
            else
                dialog = OpenAndFind(rename.Control, () =>
                {
                    MenuCommand current = findRename();
                    return current == null ? null : current.Control;
                }, scope.FindDialog);

            if (dialog != null)
                return null;
            return scope.NativeDialogVisible
                ? Localize.Get("AmbiguousRenameDialog")
                : Localize.Get("MissingRenameDialog");
        }

        private static RenameDialog ReadEnteredName(RenameDialog dialog, string name, string expectedLabel)
        {
            if (dialog == null)
                return null;

            ValuePattern field = GetField(dialog);
            if (field == null)
                return null;

            string value = field.Current.Value;
            bool entered = value == name || expectedLabel != null && string.IsNullOrWhiteSpace(value) &&
                string.Equals((dialog.Edit.Current.Name ?? "").Trim(), expectedLabel, StringComparison.Ordinal);
            return entered ? dialog : null;
        }

        private static ZoomParticipant FindTarget(ZoomParticipantScan scan, ZoomParticipant selected, string comparisonSuffix)
        {
            if (!scan.AllowsRename)
                return null;
            var match = Unique(FindCandidates(scan, selected, comparisonSuffix));
            return match != null && selected.IsSame(match) ? match : null;
        }

        internal static IEnumerable<ZoomParticipant> FindCandidates(ZoomParticipantScan scan, ZoomParticipant selected, string comparisonSuffix)
        {
            return scan.Participants.Where(row => comparisonSuffix == null ? row.Phone == selected.Phone :
                PhoneSuffix.AreCompatible(comparisonSuffix, row.Suffix));
        }

        internal static bool MatchesUniqueDialogNumber(ZoomParticipantScan scan, ZoomParticipant target, ZoomPhoneNumber number,
            string contactSuffix = null)
        {
            if (!ZoomPhoneNumber.MatchesRenameField(target.Number, number, contactSuffix))
                return false;

            return !scan.Participants.Any(other => !ReferenceEquals(other, target) &&
                (ZoomPhoneNumber.MatchesRenameField(other.Number, number) ||
                 !number.IsComplete && ZoomPhoneNumber.MatchesRenameField(number, other.Number)));
        }

        private static ValuePattern GetField(RenameDialog dialog)
        {
            object pattern;
            return dialog.Edit.TryGetCurrentPattern(ValuePattern.Pattern, out pattern) ? (ValuePattern)pattern : null;
        }

        private static RenameDialog RefreshDialog(RenameDialog expected, Func<RenameDialog> findDialog)
        {
            // The current native window can be read without rescanning the meeting and every popup.
            var snapshot = Observe(() => ZoomAccessibility.Snapshot(expected.Window));
            RenameDialog dialog = snapshot == null ? null : Unique(FindDialogs(new[] { new Surface(expected.Window, snapshot) }));
            if (dialog != null && expected.IsSame(dialog))
                return dialog;

            dialog = findDialog();
            return dialog != null && expected.IsSame(dialog) ? dialog : null;
        }

        private static bool TypeInRenameField(RenameDialog original, string name, Func<RenameDialog> findDialog,
            Func<ZoomPhoneNumber, bool> matchesPhone)
        {
            if (!ZoomWindows.IsZoomRenameWindow(original.Window) || !ZoomWindows.BringToFront(original.Window))
                return false;

            RenameDialog current = findDialog();
            if (current == null || !original.IsSame(current))
                return false;

            if (!IsFocused(current.Edit))
            {
                Observe(() =>
                {
                    current.Edit.SetFocus();
                    return true;
                });
                if (!IsFocused(current.Edit) && !ClickWithinWindow(current.Edit, current.Window, current.Window))
                    return false;
            }

            RenameDialog ready = WaitFor(() =>
            {
                RenameDialog fresh = findDialog();
                return fresh != null && original.IsSame(fresh) && IsFocused(fresh.Edit) ? fresh : null;
            }, 550);
            if (ready == null)
                return false;

            ValuePattern field = GetField(ready);
            return field != null && !field.Current.IsReadOnly &&
                matchesPhone(ReadDialogPhone(ready, field)) &&
                ZoomWindows.ReplaceFocusedText(ready.Window, name);
        }

        private static bool IsFocused(AutomationElement field)
        {
            return Observe(() =>
            {
                AutomationElement focused = AutomationElement.FocusedElement;
                return field.Current.HasKeyboardFocus || focused != null && focused.Equals(field);
            });
        }

        private static string ExpectedFieldLabel(RenameDialog dialog, string name)
        {
            if (!ZoomWindows.IsZoomRenameWindow(dialog.Window))
                return null;

            return ZoomPhoneNumber.EnteredNameLabel(dialog.Edit.Current.Name, name);
        }

        private static ZoomPhoneNumber ReadDialogPhone(RenameDialog dialog, ValuePattern field)
        {
            string value = field.Current.Value;
            string label = string.IsNullOrWhiteSpace(value) && ZoomWindows.IsZoomRenameWindow(dialog.Window)
                ? dialog.Edit.Current.Name : null;
            return ZoomPhoneNumber.FromRenameField(value, label);
        }

        private static ActionControl FindMore(ZoomParticipant target)
        {
            var actions = ZoomAccessibility.Elements(target.Element).Where(IsMore).Take(2).ToList();
            if (actions.Count > 0)
                return actions.Count == 1 ? new ActionControl(target.Meeting, actions[0]) : null;

            // Some Zoom versions expose the hover actions next to the row rather than under it.
            AutomationElement parent = TreeWalker.RawViewWalker.GetParent(target.Element);
            if (parent == null)
                return null;
            Rect bounds = target.Element.Cached.BoundingRectangle;
            if (bounds.IsEmpty)
                return null;
            AutomationElement nearby = Unique(ZoomAccessibility.Elements(ZoomAccessibility.Snapshot(parent)).Where(node =>
                IsMore(node) && WithinRow(node.Cached.BoundingRectangle, bounds)));
            return nearby == null ? null : new ActionControl(target.Meeting, nearby);
        }

        private static bool WithinRow(Rect button, Rect row)
        {
            return !button.IsEmpty && row.Contains(new Point(button.Left + button.Width / 2, button.Top + button.Height / 2));
        }

        private static bool IsMore(AutomationElement node)
        {
            return !node.Cached.IsOffscreen && IsAction(node.Cached.ControlType) && MoreName.IsMatch(ZoomAccessibility.Name(node));
        }

        private static bool HoverRow(ZoomParticipant target)
        {
            Rect bounds = target.Element.Cached.BoundingRectangle;
            if (bounds.IsEmpty || bounds.Width < 2 || bounds.Height < 2)
                return false;
            return ZoomWindows.MovePointerTo(target.Meeting, new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2));
        }

        private static T OpenAndFind<T>(ActionControl button, Func<ActionControl> findButton, Func<T> findNext,
            Func<bool> alreadyOpen = null) where T : class
        {
            bool invoked = Observe(() => ZoomAccessibility.Activate(button.Element));
            T next = WaitFor(findNext, invoked ? 1200 : 300);
            if (next != null || alreadyOpen != null && Observe(alreadyOpen))
                return next;

            ActionControl fresh = Observe(findButton);
            if (fresh != null && Observe(() => Click(fresh.Element, fresh.Window)))
                return WaitFor(findNext);
            return null;
        }

        private static IntPtr FindZoomPopup(ActionControl command, IntPtr meeting)
        {
            if (command.Element.Cached.ControlType != ControlType.MenuItem)
                return IntPtr.Zero;
            if (ZoomWindows.IsZoomPopup(command.Window, meeting))
                return command.Window;

            Rect bounds = command.Element.Cached.BoundingRectangle;
            if (bounds.IsEmpty)
                return IntPtr.Zero;
            IntPtr hit = ZoomWindows.TopWindowAt(new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2));
            return ZoomWindows.IsZoomPopup(hit, meeting) ? hit : IntPtr.Zero;
        }

        private static bool ClickZoomPopupRename(IntPtr popup, IntPtr meeting)
        {
            if (!ZoomWindows.IsZoomPopup(popup, meeting))
                return false;

            // Zoom exposes this item for reading, but Invoke disconnects its menu provider and dismisses the popup.
            var snapshot = ZoomAccessibility.Snapshot(popup);
            ActionControl current = Unique(FindRenameActions(new[] { new Surface(popup, snapshot) }));
            return current != null && current.Element.Cached.ControlType == ControlType.MenuItem &&
                ClickWithinWindow(current.Element, popup, meeting);
        }

        private static bool ClickWithinWindow(AutomationElement control, IntPtr window, IntPtr meeting)
        {
            Rect bounds = control.Cached.BoundingRectangle;
            if (!control.Cached.IsEnabled || bounds.IsEmpty || bounds.Width < 2 || bounds.Height < 2)
                return false;

            var point = new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2);
            return ZoomWindows.TopWindowAt(point) == window &&
                ZoomWindows.MovePointerToMenu(meeting, window, point) &&
                ZoomWindows.TopWindowAt(point) == window && ZoomWindows.ClickPointer();
        }

        private static bool Click(AutomationElement control, IntPtr window)
        {
            if (!ZoomWindows.BringToFront(window) || !control.Current.IsEnabled || control.Current.IsOffscreen)
                return false;
            Point point;
            if (!control.TryGetClickablePoint(out point))
            {
                Rect bounds = control.Cached.BoundingRectangle;
                if (bounds.IsEmpty || bounds.Width < 2 || bounds.Height < 2)
                    return false;
                point = new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2);
            }
            if (!ZoomWindows.MovePointerTo(window, point))
                return false;

            for (AutomationElement hit = AutomationElement.FromPoint(point); hit != null; hit = TreeWalker.RawViewWalker.GetParent(hit))
            {
                if (hit.Equals(control))
                    return ZoomWindows.ClickPointer();
            }
            return false;
        }

        private static IEnumerable<IntPtr> FindRelatedWindows(ZoomWindows windows, IntPtr meeting, uint owner, HashSet<IntPtr> previouslyOpen)
        {
            return windows.TopLevel().Where(window => window == meeting || ZoomWindows.HasMeetingOwner(window, meeting) ||
                !previouslyOpen.Contains(window) && ZoomWindows.ProcessId(window) == owner);
        }

        private static IEnumerable<Surface> ReadSurfaces(ZoomWindows windows, IEnumerable<IntPtr> roots)
        {
            foreach (IntPtr window in roots)
            {
                var represented = new HashSet<IntPtr>();
                foreach (IntPtr handle in new[] { window }.Concat(windows.Children(window)))
                {
                    if (!represented.Add(handle))
                        continue;

                    AutomationElement snapshot = Observe(() => ZoomAccessibility.Snapshot(handle));
                    if (snapshot == null)
                        continue;

                    yield return new Surface(window, snapshot);
                    foreach (AutomationElement node in ZoomAccessibility.Elements(snapshot))
                    {
                        IntPtr existing = ZoomAccessibility.NativeHandle(node);
                        if (existing != IntPtr.Zero && node.CachedChildren.Count > 0)
                            represented.Add(existing);
                    }
                }
            }
        }

        private static IEnumerable<MenuCommand> ReadMenu(IEnumerable<Surface> surfaces, IEnumerable<IntPtr> popupWindows,
            Func<IEnumerable<IntPtr>> windowHandles)
        {
            var controls = FindRenameActions(surfaces).Take(2).ToList();
            if (controls.Count != 0)
                return controls.Select(control => new MenuCommand(control, null));

            var popupHandles = popupWindows.ToList();
            var legacy = ZoomLegacyMenu.Find(popupHandles, IsRenameName);
            if (legacy.Count == 0)
                legacy = ZoomLegacyMenu.Find(windowHandles().Except(popupHandles), IsRenameName);
            return legacy.Select(command => new MenuCommand(null, command));
        }

        private static IEnumerable<ActionControl> FindRenameActions(IEnumerable<Surface> surfaces)
        {
            var actions = surfaces.SelectMany(surface => RenameItems(surface.Root, false, null)
                .Select(element => new ActionControl(surface.Window, element)));
            return DistinctControls(actions, action => action.Element);
        }

        private static IEnumerable<AutomationElement> RenameItems(AutomationElement node, bool inMenu, AutomationElement unnamedItem)
        {
            ControlType type = node.Cached.ControlType;
            bool visible = !node.Cached.IsOffscreen;
            bool action = IsAction(type);
            string name = CommandName(node);
            bool menuEntry = type == ControlType.Custom || type == ControlType.ListItem || type == ControlType.Text;
            if (visible && RenameNames.Contains(name) && (action || inMenu && menuEntry))
            {
                yield return unnamedItem ?? node;
                yield break;
            }

            inMenu |= visible && IsParticipantMenu(node);
            if (visible && action)
                unnamedItem = name.Length == 0 ? node : null;
            foreach (AutomationElement child in ZoomAccessibility.Children(node))
            {
                foreach (AutomationElement item in RenameItems(child, inMenu, unnamedItem))
                    yield return item;
            }
        }

        private static bool IsParticipantMenu(AutomationElement node)
        {
            if (node.Cached.ControlType == ControlType.Menu || node.Cached.ClassName == "#32768")
                return true;

            // Some Zoom popups expose only generic elements for the entries.
            return ZoomAccessibility.Children(node).Select(CommandName).Where(ParticipantMenuHints.Contains)
                .Distinct(StringComparer.OrdinalIgnoreCase).Take(2).Count() == 2;
        }

        private static IEnumerable<RenameDialog> ReadScopedDialogs(ZoomWindows windows, IEnumerable<IntPtr> roots, out bool nativeVisible)
        {
            var related = roots.ToList();
            var native = related.SelectMany(window => new[] { window }.Concat(windows.Children(window)))
                .Where(ZoomWindows.IsZoomRenameWindow).Distinct().Take(2).ToList();
            nativeVisible = native.Count != 0;
            if (!nativeVisible)
                return FindDialogs(ReadSurfaces(windows, related));
            if (native.Count > 1)
                return Enumerable.Empty<RenameDialog>();

            IntPtr handle = native[0];
            AutomationElement snapshot = Observe(() => ZoomAccessibility.Snapshot(handle));
            return snapshot == null ? Enumerable.Empty<RenameDialog>() : FindDialogs(new[] { new Surface(handle, snapshot) });
        }

        private static IEnumerable<RenameDialog> FindDialogs(IEnumerable<Surface> surfaces)
        {
            var dialogs = new List<RenameDialog>();
            foreach (Surface surface in surfaces)
            {
                foreach (AutomationElement root in ZoomAccessibility.Elements(surface.Root).Where(node => IsRenameDialog(node) ||
                    ReferenceEquals(node, surface.Root) && (ZoomWindows.IsZoomRenameWindow(surface.Window) ||
                        IsRenameTitle(ZoomWindows.Caption(ZoomAccessibility.NativeHandle(node))))))
                {
                    var contents = ZoomAccessibility.Elements(root).Where(node => !node.Cached.IsOffscreen).ToList();
                    AutomationElement input = Unique(contents.Where(IsNameField));
                    AutomationElement save = Unique(contents.Where(node => IsAction(node.Cached.ControlType) &&
                        SaveNames.Contains(CommandName(node))));
                    if (input != null && save != null)
                        dialogs.Add(new RenameDialog(surface.Window, root, input, save));
                }
            }
            return DistinctControls(dialogs, dialog => dialog.Edit);
        }

        private static bool IsNameField(AutomationElement node)
        {
            ControlType type = node.Cached.ControlType;
            return (type == ControlType.Edit || type == ControlType.Custom) &&
                Equals(node.GetCachedPropertyValue(AutomationElement.IsValuePatternAvailableProperty, true), true);
        }

        private static bool IsRenameDialog(AutomationElement node)
        {
            ControlType type = node.Cached.ControlType;
            return (type == ControlType.Window || type == ControlType.Pane || type == ControlType.Group || type == ControlType.Custom) &&
                (IsRenameTitle(CommandName(node)) || ZoomAccessibility.Children(node).Any(child =>
                    !child.Cached.IsOffscreen && (child.Cached.ControlType == ControlType.Text ||
                        child.Cached.ControlType == ControlType.TitleBar || child.Cached.ControlType == ControlType.Header) &&
                    IsRenameTitle(CommandName(child))));
        }

        private static bool IsRenameTitle(string name)
        {
            return RenameNames.Contains(name.Split(',')[0].Trim());
        }

        private static bool IsRenameName(string name)
        {
            return RenameNames.Contains(NormalizeCommandName(name));
        }

        private static string CommandName(AutomationElement node)
        {
            return NormalizeCommandName(ZoomAccessibility.Name(node));
        }

        private static string NormalizeCommandName(string name)
        {
            return (name ?? "").Split(new[] { '\t', '\r', '\n' }, 2)[0]
                .Trim().TrimStart('&').TrimEnd('.', '…').Trim();
        }

        private static bool IsAction(ControlType type)
        {
            return type == ControlType.Button || type == ControlType.MenuItem || type == ControlType.SplitButton;
        }

        private static T Observe<T>(Func<T> read)
        {
            try { return read(); }
            catch (Exception error)
            {
                if (!ZoomAccessibility.IsUnavailable(error))
                    throw;
                return default(T);
            }
        }

        private static T WaitFor<T>(Func<T> read, int milliseconds = 1800) where T : class
        {
            var timer = Stopwatch.StartNew();
            do
            {
                T value = Observe(read);
                if (value != null)
                    return value;
                Thread.Sleep(100);
            } while (timer.ElapsedMilliseconds < milliseconds);
            return null;
        }

        private sealed class RenameWindowScope
        {
            private readonly ZoomWindows windows;
            private readonly HashSet<IntPtr> previouslyOpen;
            private bool nativeDialogVisible;

            internal readonly ZoomParticipant Target;
            internal bool NativeDialogVisible { get { return nativeDialogVisible; } }

            internal RenameWindowScope(ZoomParticipant target)
            {
                Target = target;
                windows = new ZoomWindows();
                previouslyOpen = new HashSet<IntPtr>(windows.TopLevel());
            }

            internal IEnumerable<IntPtr> Roots()
            {
                return FindRelatedWindows(windows, Target.Meeting, Target.Owner, previouslyOpen);
            }

            internal IEnumerable<IntPtr> MenuWindows()
            {
                return Roots().SelectMany(window => new[] { window }.Concat(windows.Children(window)));
            }

            internal IEnumerable<Surface> Surfaces()
            {
                return ReadSurfaces(windows, Roots());
            }

            internal IEnumerable<RenameDialog> ReadDialogs()
            {
                return ReadScopedDialogs(windows, Roots(), out nativeDialogVisible);
            }

            internal RenameDialog FindDialog()
            {
                return Unique(ReadDialogs());
            }
        }

        private sealed class Surface
        {
            internal readonly IntPtr Window;
            internal readonly AutomationElement Root;

            internal Surface(IntPtr window, AutomationElement root) { Window = window; Root = root; }
        }

        private sealed class ActionControl
        {
            internal readonly IntPtr Window;
            internal readonly AutomationElement Element;

            internal ActionControl(IntPtr window, AutomationElement element) { Window = window; Element = element; }
        }

        private sealed class MenuCommand
        {
            internal readonly ActionControl Control;
            internal readonly ZoomLegacyMenu.Command Legacy;

            internal MenuCommand(ActionControl control, ZoomLegacyMenu.Command legacy)
            {
                Control = control;
                Legacy = legacy;
            }
        }

        private sealed class RenameDialog
        {
            internal readonly IntPtr Window;
            internal readonly AutomationElement Edit;
            internal readonly AutomationElement Save;
            private readonly string rootIdentity;

            internal RenameDialog(IntPtr window, AutomationElement root, AutomationElement edit, AutomationElement save)
            {
                Window = window;
                rootIdentity = ZoomAccessibility.Identity(root);
                Edit = edit;
                Save = save;
            }

            internal bool IsSame(RenameDialog other)
            {
                return Window == other.Window && rootIdentity != null && rootIdentity == other.rootIdentity;
            }
        }

        private static IEnumerable<T> DistinctControls<T>(IEnumerable<T> controls, Func<T, AutomationElement> element)
        {
            var seen = new HashSet<string>();
            foreach (T control in controls)
            {
                string identity = ZoomAccessibility.Identity(element(control));
                if (identity == null || seen.Add(identity))
                    yield return control;
            }
        }

        private static T Unique<T>(IEnumerable<T> values) where T : class
        {
            var candidates = values.Take(2).ToList();
            return candidates.Count == 1 ? candidates[0] : null;
        }
    }
}
