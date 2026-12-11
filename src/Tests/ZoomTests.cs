using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace ZoomHelper.Tests
{
    internal static class ZoomTests
    {
        internal static void Run()
        {
            TestRunner.Run("Zoom phone labels normalize numbers and masks", PhoneLabels);
            TestRunner.Run("Rename field rejects a different number with the same suffix", RenameField);
            TestRunner.Run("Unique, duplicate, partial and missing Zoom matches stay distinct", Matching);
            TestRunner.Run("Four visible digits disambiguate callers with the same last three", MixedSuffixes);
            TestRunner.Run("A shorter caller can invalidate a previously unique rename target", RecheckMixedSuffixes);
            TestRunner.Run("A revealed number must belong uniquely to the selected Zoom participant", UniqueDialogNumber);
            TestRunner.Run("Conflict rows display the full Zoom text and notify when more digits are revealed", ConflictNumbers);
            TestRunner.Run("Confirmed presence is tied to the same contact details", ConfirmedPresence);
            TestRunner.Run("The pulse uses an unambiguous participant area within the Zoom frame", PulseBounds);
            TestRunner.Run("Autopilot stops after three consecutive rename failures", RepeatedFailures);
            TestRunner.Run("Autopilot waits for a visible Zoom window before pulsing", PulseRequiresZoom);
            TestRunner.Run("Newer manual scan wins over a delayed window probe", DelayedProbe);
            TestRunner.Run("Profile changes invalidate a delayed automatic scan", DelayedAutomaticScan);
        }

        private static void PhoneLabels()
        {
            var masked = ZoomPhoneNumber.Read("Telefonteilnehmer +49 \u2022x 007, stummgeschaltet");
            Assert.Equal("49**007", masked.Value, "Zoom masks and label decorations are normalized for matching.");
            Assert.Equal("+49 \u2022x 007", masked.Display, "Keep Zoom's number spelling for display.");
            Assert.Equal("007", masked.Suffix, "Read three digits if the fourth digit is masked.");
            Assert.Equal("0007", ZoomPhoneNumber.Read("Phone user *0007").Suffix, "Prefer four readable trailing digits.");
            Assert.Equal("123", ZoomPhoneNumber.Read("Phone user 123").Suffix, "An explicit phone label can contain only the suffix.");
            Assert.Equal("123", ZoomPhoneNumber.Read("123, dial-in").Suffix, "Dial-in metadata also identifies a short suffix.");
            Assert.Equal<ZoomPhoneNumber>(null, ZoomPhoneNumber.Read("123, muted"), "An unlabelled short display name is not a phone number.");
            Assert.Equal<ZoomPhoneNumber>(null, ZoomPhoneNumber.Read("Phone user 4937**"), "The last three digits must be readable.");
            Assert.Equal<ZoomPhoneNumber>(null, ZoomPhoneNumber.Read("Ada Zimmer"), "Normal display names are ignored.");
        }

        private static void RenameField()
        {
            Assert.Equal("49123007", ZoomPhoneNumber.FromRenameField("+49 123 007", "Name: +49 999 007").Value,
                "The editable value takes precedence over the accessibility label.");
            Assert.Equal("+49 123 007", ZoomPhoneNumber.FromRenameField("", "Name: +49 123 007").Display,
                "An empty value can use the number in the native dialog label.");
            Assert.Equal("Name: Ada Zimmer", ZoomPhoneNumber.EnteredNameLabel(" Name: +49 123 007 ", "Ada Zimmer"),
                "Build the expected label after a successful entry.");
            var masked = ZoomPhoneNumber.Read("49***007");
            var full = ZoomPhoneNumber.Read("+49 123 007");
            Assert.True(ZoomPhoneNumber.MatchesRenameField(masked, full), "Accept a compatible unmasked number.");
            Assert.True(ZoomPhoneNumber.MatchesRenameField(masked, masked), "Accept the identical mask.");
            Assert.True(!ZoomPhoneNumber.MatchesRenameField(masked, ZoomPhoneNumber.Read("44123007")), "Reject a different prefix.");
            Assert.True(!ZoomPhoneNumber.MatchesRenameField(full, ZoomPhoneNumber.Read("49999007")), "A matching suffix alone is insufficient.");
            Assert.True(!ZoomPhoneNumber.MatchesRenameField(ZoomPhoneNumber.Read("49*2*007"), full), "Reject non-contiguous mask fallback.");
            Assert.True(!ZoomPhoneNumber.MatchesRenameField(masked, null), "Reject a missing dialog number.");
            var shortLabel = ZoomPhoneNumber.Read("Phone user 007");
            Assert.True(ZoomPhoneNumber.MatchesRenameField(shortLabel, full, "3007"), "A verified short label can reveal a compatible full number.");
            Assert.True(!ZoomPhoneNumber.MatchesRenameField(shortLabel, full, "9007"),
                "A full dialog number can disprove a three-digit fallback before writing the name.");
        }

        private static void Matching()
        {
            var unique = new Contact("007", "Ada Zimmer");
            var contacts = new List<Contact> {
                unique, new Contact("123", "Mia Lehmann"), new Contact("123", "Zoe Adler"), new Contact("456", "Eva Bauer")
            };
            var scan = Scan(true, "49***007", "49***123", "49***456", "33***456", "49***999");
            var matches = ZoomContactMatch.Build(scan, contacts).ToDictionary(match => match.Suffix);
            Assert.Equal(unique, matches["007"].Contact, "A unique caller can match a unique contact.");
            Assert.True(matches["007"].Target != null, "A unique match has a rename target.");
            Assert.Equal("MultipleContactMatches", matches["123"].ConflictKey, "Duplicate contacts produce a conflict.");
            Assert.Equal("MultiplePhoneMatches", matches["456"].ConflictKey, "Duplicate callers produce a conflict.");
            Assert.Equal("NoContactMatch", matches["999"].ConflictKey, "A missing contact produces a conflict.");
            Assert.True(new[] { "123", "456", "999" }.All(suffix => matches[suffix].Target == null),
                "Conflicts never become automatic rename targets.");

            var partial = Scan(false, "49***007");
            var partialMatches = ZoomContactMatch.Build(partial, contacts);
            var partialRow = ZoomConflictRow.Build(partialMatches, contacts, false, _ => false).Single();
            Assert.Equal("PartialParticipantList", partialMatches[0].ConflictKey, "Partial lists veto a unique match.");
            Assert.True(!partialRow.CanAssign, "Partial lists veto manual resolution too.");

            var sameNumber = Scan(true, "49***007", "49***007");
            var duplicates = ZoomConflictRow.Build(ZoomContactMatch.Build(sameNumber, contacts), contacts, true, _ => false);
            Assert.Equal(1, duplicates.Count, "Identical displayed numbers are grouped in the conflict view.");
            Assert.Equal(Localize.Get("DuplicateVisibleNumber"), duplicates[0].Description, "Explain the unresolved conflict.");
            Assert.True(!duplicates[0].CanAssign, "Ambiguous displayed numbers cannot be assigned.");
        }

        private static void MixedSuffixes()
        {
            var first = new Contact("1007", "Ada Zimmer");
            var second = new Contact("2007", "Zoe Adler");
            var legacy = new Contact("009", "Mia Lehmann");
            var contacts = new List<Contact> { first, second, legacy };

            var scan = Scan(true, "+49 111 1007", "+49 222 2007", "+49 333 8009");
            var matches = ZoomContactMatch.Build(scan, contacts).ToDictionary(match => match.Suffix);
            Assert.Equal(first, matches["1007"].Contact, "Use four known digits to distinguish the first caller.");
            Assert.Equal(second, matches["2007"].Contact, "Use four known digits to distinguish the other caller.");
            Assert.Equal(legacy, matches["8009"].Contact, "Three-digit profiles remain readable and match a full Zoom number.");

            var fallback = Scan(true, "49***007");
            var ambiguous = ZoomContactMatch.Build(fallback, contacts).Single();
            Assert.Equal("MultipleContactMatches", ambiguous.ConflictKey, "Three visible digits can match multiple contacts.");
            Assert.True(ambiguous.Target == null, "Automatic renaming stops for an ambiguous fallback.");
            var partial = Scan(true, "Phone user 009");
            Assert.Equal(legacy, ZoomContactMatch.Build(partial, contacts).Single().Contact, "A unique short-label match is supported.");

            var noMatch = Scan(true, "+49 111 9007");
            Assert.Equal("NoContactMatch", ZoomContactMatch.Build(noMatch, contacts).Single().ConflictKey,
                "Two known four-digit suffixes must match on all four digits.");

            var overlap = ZoomContactMatch.Build(Scan(true, "+49 111 1007", "49***007"), contacts);
            Assert.True(overlap.All(match => match.Target == null && match.ConflictKey == "MultiplePhoneMatches"),
                "A short caller competes with the full caller for the same contact.");
            var state = new ZoomContactPresence();
            state.ApplyManualScan(contacts, matches.Values.ToList());
            Assert.Equal(ContactPresence.Pending, state.GetPresence(legacy), "Presence uses the actual match even when suffix lengths differ.");
        }

        private static void RecheckMixedSuffixes()
        {
            var original = Scan(true, "+49 111 1007").Participants.Single();
            var settled = Scan(true, "+49 111 1007", "+49 222 2007");
            Assert.Equal(1, ZoomParticipantRename.FindCandidates(settled, original, "1007").Count(),
                "The other four-digit number cannot disqualify an exact four-digit match.");
            Assert.Equal(2, ZoomParticipantRename.FindCandidates(settled, original, "007").Count(),
                "A three-digit legacy match must recheck both otherwise distinct callers.");
            var current = Scan(true, "+49 111 1007", "Phone user 007");
            Assert.Equal(2, ZoomParticipantRename.FindCandidates(current, original, "1007").Count(),
                "A newly arrived three-digit candidate blocks the earlier match.");
            Assert.Equal(1, ZoomParticipantRename.FindCandidates(current, original, null).Count(),
                "Explicit conflict resolution rechecks the selected visible number.");
        }

        private static void UniqueDialogNumber()
        {
            var scan = Scan(true, "Phone user 007", "+49 111 1007");
            var shortened = scan.Participants[0];
            var longer = scan.Participants[1];
            Assert.True(!ZoomParticipantRename.MatchesUniqueDialogNumber(scan, shortened, longer.Number),
                "A dialog showing the other caller's complete number must not be used for the short caller.");
            Assert.True(!ZoomParticipantRename.MatchesUniqueDialogNumber(scan, shortened, shortened.Number),
                "A short dialog number that can describe both callers must not be used.");
            Assert.True(ZoomParticipantRename.MatchesUniqueDialogNumber(scan, shortened, ZoomPhoneNumber.Read("+49 111 2007")),
                "A full dialog number can identify the selected short caller when the other caller's number differs.");
        }

        private static void ConflictNumbers()
        {
            var contacts = new List<Contact> { new Contact("1007", "Ada Zimmer"), new Contact("1007", "Zoe Adler") };
            var scan = Scan(true, "+49 (111) 1007");
            var full = ZoomConflictRow.Build(ZoomContactMatch.Build(scan, contacts), contacts, true, _ => false).Single();
            Assert.Equal("+49 (111) 1007", full.Number, "Show the complete number with Zoom's formatting in the conflict list.");

            var shortened = Scan(true, "49***007");
            var row = ZoomConflictRow.Build(ZoomContactMatch.Build(shortened, contacts), contacts, true, _ => false).Single();
            Assert.Equal("49***007", row.Number, "Keep Zoom's mask when no complete number has been read.");
            int updates = 0;
            row.PropertyChanged += (sender, args) => { if (args.PropertyName == "Number") updates++; };
            row.ShowVerifiedNumber(ZoomPhoneNumber.Read("+49 (111) 1007"));
            Assert.Equal("+49 (111) 1007", row.Number, "Show the verified full number when the open dialog provides it.");
            Assert.Equal(1, updates, "WPF updates the number without losing its selected row.");
        }

        private static void ConfirmedPresence()
        {
            var contact = new Contact("007", "Ada Zimmer");
            var contacts = new List<Contact> { contact };
            var scan = Scan(true, "49***007");
            var state = new ZoomContactPresence();
            state.ApplyManualScan(contacts, ZoomContactMatch.Build(scan, contacts));
            Assert.Equal(ContactPresence.Pending, state.GetPresence(contact), "A unique match appears immediately.");
            state.Confirm(contact, scan.Participants[0], "confirmed-id");
            Assert.True(state.IsCurrentlyRenamed(contact), "Freshly confirmed rename is observed.");
            state.ClearObservations();
            Assert.Equal(ContactPresence.Renamed, state.GetPresence(contact), "Confirmed badge stays visible after Zoom disappears.");
            Assert.True(!state.IsCurrentlyRenamed(contact), "A remembered rename differs from current presence.");

            var newName = new Contact("007", "Ada Adler", contact.Id);
            var newNumber = new Contact("123", contact.Name, contact.Id);
            Assert.Equal(ContactPresence.Offline, state.GetPresence(newName), "Changing the name invalidates the remembered match.");
            Assert.Equal(ContactPresence.Offline, state.GetPresence(newNumber), "Changing the suffix invalidates the remembered match.");
            state.Reset();
            Assert.Equal(ContactPresence.Offline, state.GetPresence(contact), "Profile switch clears remembered matches.");
        }

        private static void RepeatedFailures()
        {
            Window window = Program.Load<Window>("Directory.xaml");
            try
            {
                var contacts = new List<Contact> { new Contact("007", "Ada Zimmer") };
                int failures = 0;
                int stops = 0;
                var monitor = new ZoomMonitor(window, () => contacts, () => true, () => { },
                    read: () => Scan(true, "49***007"),
                    rename: (participant, name) =>
                    {
                        failures++;
                        return new ZoomRenameResult("Synthetic rename failure.");
                    },
                    probe: () => ZoomWindowPresence.Visible, autopilotStopped: () => stops++);
                TestRunner.Wait(monitor.SetAutopilot(true));
                TestRunner.Wait(monitor.CheckAsync());
                Assert.True(monitor.IsEnabled, "Two failures leave Autopilot active.");
                TestRunner.Wait(monitor.CheckAsync());
                Assert.True(!monitor.IsEnabled && !monitor.IsRenaming, "Third failure disables Autopilot.");
                Assert.Equal(3, failures, "Exactly three rename attempts were made.");
                Assert.Equal(1, stops, "The stop callback fires once.");
            }
            finally { window.Close(); }
        }

        private static void PulseBounds()
        {
            var frame = new Rect(-1200, 40, 1000, 720);
            var expected = new Rect(-520, 80, 320, 620);
            var panel = new Rect(-520, 80, 350, 620);
            var list = new Rect(-510, 118, 280, 540);
            var detached = new Rect(160, 80, 330, 520);
            Assert.Equal(expected, new ZoomPulseTarget(IntPtr.Zero, frame, new[] { panel, list }).Outline,
                "The docked participant pane stays within the Zoom frame on a secondary display.");
            Assert.Equal(detached, new ZoomPulseTarget(IntPtr.Zero, detached, new Rect[0]).Outline,
                "An undocked list can use its own window frame.");
            Assert.Equal(frame, new ZoomPulseTarget(IntPtr.Zero, frame, new[] { list, new Rect(-1180, 80, 200, 320) }).Outline,
                "Conflicting regions fall back to the Zoom frame.");
            Assert.Equal(frame, new ZoomPulseTarget(IntPtr.Zero, frame, new[] { Rect.Empty, detached }).Outline,
                "An empty or stale region does not place the pulse outside Zoom.");
        }

        private static void PulseRequiresZoom()
        {
            Window window = Program.Load<Window>("Directory.xaml");
            try
            {
                var contacts = new List<Contact>();
                var indicator = (FrameworkElement)window.FindName("ZoomCheckIndicator");
                var status = (System.Windows.Controls.TextBlock)window.FindName("ZoomStatus");
                ZoomWindowPresence probed = ZoomWindowPresence.NotRunning;
                ZoomWindowPresence scanned = ZoomWindowPresence.Visible;
                ZoomMonitor monitor = null;
                int pulses = 0;
                int scans = 0;
                bool allowPulse = true;
                var target = new ZoomPulseTarget(IntPtr.Zero, new Rect(100, 100, 500, 300), new Rect[0]);
                ZoomPulseTarget scannedTarget = target;
                monitor = new ZoomMonitor(window, () => contacts, () => true, () => { },
                    probe: () => probed, read: () =>
                    {
                        scans++;
                        return new ZoomParticipantScan(windowPresence: scanned) { Status = "Mock participant list", PulseTarget = scannedTarget };
                    },
                    pulse: region =>
                    {
                        if (region != null)
                            Assert.Equal(target, region, "The monitor forwards the scan's pulse target.");
                        bool active = region != null && allowPulse;
                        if (active)
                            pulses++;
                        monitor.SetPulseActive(active);
                    });

                Assert.Equal<object>(null, indicator.Tag, "The indicator starts gray.");
                Assert.Equal(14d, status.FontSize, "The status text is larger.");
                TestRunner.Wait(monitor.SetAutopilot(true));
                Assert.Equal("Searching", (string)indicator.Tag, "Autopilot searches with the yellow-green indicator.");
                Assert.Equal(Localize.Get("AutopilotSearching"), status.Text, "The status explains the search.");
                Assert.Equal(0, pulses, "An absent Zoom process must not trigger the screen pulse.");
                Assert.Equal(0, scans, "A process search does not scan the participant list.");

                probed = ZoomWindowPresence.Hidden;
                TestRunner.Wait(monitor.CheckAsync());
                Assert.Equal("Ready", (string)indicator.Tag, "A detected process shows a blue indicator.");
                Assert.Equal(0, pulses, "A hidden window does not trigger a screen pulse.");
                Assert.Equal(0, scans, "A hidden window has no participant list to read.");

                probed = ZoomWindowPresence.Visible;
                TestRunner.Wait(monitor.CheckAsync());
                Assert.Equal("Pulsing", (string)indicator.Tag, "A live screen pulse gets a corona.");
                Assert.Equal(1, pulses, "A visible window triggers a single pulse.");
                Assert.Equal(1, scans, "A visible window triggers a scan.");
                monitor.SetPulseActive(false);
                Assert.Equal("Ready", (string)indicator.Tag, "The blue indicator stays after the pulse expires.");

                allowPulse = false;
                TestRunner.Wait(monitor.CheckAsync());
                Assert.Equal("Ready", (string)indicator.Tag, "A disabled pulse leaves the blue dot without corona.");
                Assert.Equal(1, pulses, "Disabling the pulse does not start another edge animation.");
                Assert.Equal(2, scans, "Disabling the effect leaves the Zoom check active.");

                allowPulse = true;
                scannedTarget = null;
                TestRunner.Wait(monitor.CheckAsync());
                Assert.Equal("Ready", (string)indicator.Tag, "A visible window without an outline stays blue.");
                Assert.Equal(1, pulses, "An ambiguous visible target does not trigger a pulse.");

                scannedTarget = target;
                scanned = ZoomWindowPresence.NotRunning;
                TestRunner.Wait(monitor.CheckAsync());
                Assert.Equal("Searching", (string)indicator.Tag, "A process lost mid-check returns to search.");
                Assert.Equal(1, pulses, "A window lost before the scan completes cannot pulse.");
                probed = ZoomWindowPresence.NotRunning;
                TestRunner.Wait(monitor.CheckAsync());
                Assert.Equal(1, pulses, "The next search for the vanished process stays quiet.");

                monitor.Stop();
                Assert.Equal<object>(null, indicator.Tag, "Turning Autopilot off makes the indicator gray again.");
                monitor.SetManualCheck(true);
                Assert.Equal<object>(null, indicator.Tag, "A manual check keeps the gray indicator.");
                Assert.Equal(Localize.Get("ZoomCheckActive"), (string)indicator.ToolTip, "Manual checking is still accessible.");
                monitor.SetManualCheck(false);
            }
            finally { window.Close(); }
        }

        private static void DelayedProbe()
        {
            Window window = Program.Load<Window>("Directory.xaml");
            try
            {
                var contact = new Contact("007", "Ada Zimmer");
                var contacts = new List<Contact> { contact };
                using (var allowProbe = new ManualResetEventSlim())
                {
                    var monitor = new ZoomMonitor(window, () => contacts, () => true, () => { }, probe: () =>
                    {
                        allowProbe.Wait();
                        return ZoomWindowPresence.NotRunning;
                    });
                    Task older = monitor.CheckAsync();
                    try
                    {
                        var scan = Scan(true, "49***007");
                        monitor.ReportManualScan(scan, ZoomContactMatch.Build(scan, contacts));
                    }
                    finally { allowProbe.Set(); }
                    TestRunner.Wait(older);
                    Assert.Equal(ContactPresence.Pending, monitor.GetPresence(contact), "Older probes cannot wipe newer matches.");
                }
            }
            finally { window.Close(); }
        }

        private static void DelayedAutomaticScan()
        {
            Window window = Program.Load<Window>("Directory.xaml");
            try
            {
                var previous = new Contact("007", "Ada Zimmer");
                var next = new Contact("007", "Zoe Adler");
                var contacts = new List<Contact> { previous };
                using (var allowScan = new ManualResetEventSlim())
                {
                    int renames = 0;
                    var readStarted = new TaskCompletionSource<bool>();
                    var monitor = new ZoomMonitor(window, () => contacts, () => true, () => { }, read: () =>
                    {
                        readStarted.SetResult(true);
                        allowScan.Wait();
                        return Scan(true, "49***007");
                    }, rename: (participant, name) =>
                    {
                        renames++;
                        return new ZoomRenameResult(null);
                    }, probe: () => ZoomWindowPresence.Visible);
                    Task older = monitor.SetAutopilot(true);
                    try
                    {
                        TestRunner.Wait(readStarted.Task);
                        contacts = new List<Contact> { next };
                        monitor.ChangeProfile(true, false);
                    }
                    finally { allowScan.Set(); }
                    TestRunner.Wait(older);
                    Assert.Equal(0, renames, "A deferred scan must not rename anyone after a profile switch.");
                    Assert.Equal(ContactPresence.Offline, monitor.GetPresence(next), "New profile has no stale Zoom match.");
                }
            }
            finally { window.Close(); }
        }

        internal static ZoomParticipantScan Scan(bool allowsRename, params string[] labels)
        {
            var scan = new ZoomParticipantScan(allowsRename) { Status = "Mock participant list" };
            foreach (string label in labels)
                scan.Participants.Add(new ZoomParticipant(null, IntPtr.Zero, ZoomPhoneNumber.Read(label)));
            return scan;
        }
    }
}
