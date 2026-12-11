using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace ZoomHelper
{
    internal sealed class ZoomMonitor
    {
        private const int FailureLimit = 3;
        private readonly TextBlock status;
        private readonly FrameworkElement checkIndicator;
        private readonly ZoomLog log;
        private readonly DispatcherTimer timer;
        private readonly Func<List<Contact>> getContacts;
        private readonly Func<bool> canCheck;
        private readonly Action changed;
        private readonly Action<ZoomPulseTarget> pulse;
        private readonly Action autopilotStopped;
        private readonly Func<ZoomParticipantScan> read;
        private readonly Func<ZoomParticipant, Contact, ZoomRenameResult> rename;
        private readonly Func<ZoomWindowPresence> probe;
        private readonly ZoomContactPresence contactPresence = new ZoomContactPresence();
        private HashSet<string> reportedConflicts = new HashSet<string>();
        private bool enabled;
        private bool checking;
        private bool automaticChecking;
        private bool pulseActive;
        private ZoomWindowPresence windowPresence;
        private int manualChecks;
        private int failureCount;
        private bool stoppedAfterErrors;
        private int generation;

        internal bool IsEnabled { get { return enabled; } }
        internal bool IsRenaming { get; private set; }
        internal int ConflictCount { get; private set; }

        internal ZoomMonitor(Window window, Func<List<Contact>> getContacts, Func<bool> canCheck, Action changed,
            Func<ZoomParticipantScan> read = null, Func<ZoomParticipant, Contact, ZoomRenameResult> rename = null,
            Func<ZoomWindowPresence> probe = null, Action<ZoomPulseTarget> pulse = null, Action autopilotStopped = null)
        {
            this.getContacts = getContacts;
            this.canCheck = canCheck;
            this.changed = changed;
            this.read = read ?? ZoomParticipantScan.Read;
            this.rename = rename ?? ZoomParticipantRename.Apply;
            this.probe = probe ?? ZoomParticipantScan.Probe;
            this.pulse = pulse;
            this.autopilotStopped = autopilotStopped;
            status = (TextBlock)window.FindName("ZoomStatus");
            checkIndicator = (FrameworkElement)window.FindName("ZoomCheckIndicator");
            log = new ZoomLog(window);
            timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
            timer.Tick += async delegate { await CheckAsync(); };
            window.Closed += delegate
            {
                timer.Stop();
                generation++;
            };
        }

        internal void ChangeProfile(bool hasProfile, bool autopilot)
        {
            generation++;
            enabled = hasProfile && autopilot;
            windowPresence = ZoomWindowPresence.NotRunning;
            failureCount = 0;
            stoppedAfterErrors = false;
            contactPresence.Reset();
            reportedConflicts.Clear();
            ConflictCount = 0;
            ShowInitialStatus(hasProfile);
            RefreshCheckIndicator();
            if (hasProfile)
                timer.Start();
            else
                timer.Stop();
        }

        internal void RefreshLanguage(bool hasProfile)
        {
            generation++;
            ShowInitialStatus(hasProfile);
            RefreshCheckIndicator();
            log.RefreshLanguage();
        }

        private void ShowInitialStatus(bool hasProfile)
        {
            status.Text = hasProfile
                ? (enabled ? AutopilotWindowStatus() : Localize.Get("AutopilotIdleChecking"))
                : Localize.Get("ChooseProfileForZoom");
        }

        internal async Task SetAutopilot(bool active)
        {
            if (!active)
            {
                Stop();
                return;
            }

            enabled = true;
            windowPresence = ZoomWindowPresence.NotRunning;
            failureCount = 0;
            stoppedAfterErrors = false;
            status.Text = AutopilotWindowStatus();
            RefreshCheckIndicator();
            changed();
            await CheckAsync();
        }

        internal void Stop()
        {
            if (!enabled)
                return;
            enabled = false;
            failureCount = 0;
            generation++;
            contactPresence.KeepConfirmedObservations();
            reportedConflicts.Clear();
            status.Text = IsRenaming ? Localize.Get("AutopilotStopping") : Localize.Get("AutopilotOff");
            if (pulse != null)
                pulse(null);
            RefreshCheckIndicator();
            changed();
        }

        internal ContactPresence GetPresence(Contact contact)
        {
            return contactPresence.GetPresence(contact);
        }

        internal bool IsCurrentlyRenamed(Contact contact)
        {
            return contactPresence.IsCurrentlyRenamed(contact);
        }

        internal void SetConflictCount(int count)
        {
            ConflictCount = count;
            changed();
        }

        internal void ReportManualScan(ZoomParticipantScan scan, List<ZoomContactMatch> matches)
        {
            generation++;
            List<Contact> contacts = getContacts();
            contactPresence.ApplyManualScan(contacts, matches);
            var rows = ZoomConflictRow.Build(matches, contacts, scan.AllowsRename, IsCurrentlyRenamed);
            SetConflictCount(rows.Count);
        }

        internal void ReportRename(Contact contact, ZoomParticipant participant, ZoomRenameResult result)
        {
            string person = Localize.Format("ContactAndPhone", contact.Name, participant.Phone);
            if (result.Error != null)
            {
                log.Add(Localize.Format("RenameFailureLog", person, result.Error), ZoomLogSeverity.Warning);
                return;
            }

            log.Add(Localize.Format("RenameSuccessLog", person));
            contactPresence.Confirm(contact, participant, result.DisplayId);
            changed();
        }

        internal async Task CheckAsync()
        {
            if (checking || !canCheck())
                return;

            checking = true;
            int current = generation;
            try
            {
                if (enabled)
                    await RunAutopilotAsync(current);
                else
                    await CheckWindowAsync(current);
            }
            catch (Exception error)
            {
                if (!ZoomAccessibility.IsUnavailable(error))
                    throw;
                if (current != generation)
                    return;
                if (enabled)
                {
                    log.Add(Localize.Get("CannotReadZoom"), ZoomLogSeverity.Warning);
                    HandleFailure(Localize.Get("ZoomUnavailable"));
                }
                else
                    status.Text = IdleStatus(Localize.Get("ZoomUnavailable"));
            }
            finally
            {
                SetCheckIndicator(false);
                IsRenaming = false;
                checking = false;
                changed();
            }
        }

        private bool IsCurrentScan(int scanGeneration, List<Contact> contacts)
        {
            return scanGeneration == generation && canCheck() && ReferenceEquals(contacts, getContacts());
        }

        private async Task CheckWindowAsync(int scanGeneration)
        {
            ZoomWindowPresence windowState = await Task.Run(probe);
            if (scanGeneration != generation || enabled)
                return;

            if (windowState != ZoomWindowPresence.Visible)
            {
                ConflictCount = 0;
                contactPresence.ClearObservations();
            }

            status.Text = IdleStatus(WindowStatus(windowState));
        }

        private async Task RunAutopilotAsync(int scanGeneration)
        {
            List<Contact> contacts = getContacts();
            ZoomWindowPresence latestPresence = await Task.Run(probe);
            if (!IsCurrentScan(scanGeneration, contacts) || !UpdateAutopilotWindow(latestPresence))
                return;

            SetCheckIndicator(true);
            status.Text = Localize.Format("RunningAutopilotStatus", Localize.Get("ZoomCheckActive"));
            ConfirmedName[] knownNames = contactPresence.CaptureConfirmedNames();
            var visibleNames = new HashSet<ConfirmedName>();
            ZoomParticipantScan scan = await Task.Run(() => ReadScan(knownNames, visibleNames));
            if (!IsCurrentScan(scanGeneration, contacts) || !UpdateAutopilotWindow(scan.WindowPresence))
                return;
            if (pulse != null)
                pulse(scan.PulseTarget);

            List<ZoomContactMatch> matches = ZoomContactMatch.Build(scan, contacts);
            List<ZoomContactMatch> pending = contactPresence.ApplyAutomaticScan(contacts, matches, visibleNames);
            UpdateAutomaticConflicts(scan, contacts, matches);
            string scannedStatus = Localize.Format("RunningAutopilotStatus", scan.Status);
            status.Text = scannedStatus;
            if (pending.Count == 0)
            {
                if (scan.HasParticipantList)
                    failureCount = 0;
                return;
            }

            IsRenaming = true;
            changed();
            foreach (ZoomContactMatch match in pending)
            {
                if (!IsCurrentScan(scanGeneration, contacts))
                    return;

                status.Text = Localize.Format("RenamingContact", match.Contact.Name);
                ZoomRenameResult result = await Task.Run(() => rename(match.Target, match.Contact));
                ReportRename(match.Contact, match.Target, result);
                if (!enabled)
                {
                    status.Text = IdleStatus(scan.Status);
                    return;
                }
                if (result.Error != null)
                {
                    HandleFailure(scan.Status);
                    return;
                }

                failureCount = 0;
                status.Text = scannedStatus;
            }
        }

        private bool UpdateAutopilotWindow(ZoomWindowPresence latestPresence)
        {
            windowPresence = latestPresence;
            RefreshCheckIndicator();
            if (windowPresence == ZoomWindowPresence.Visible)
                return true;

            if (pulse != null)
                pulse(null);
            ConflictCount = 0;
            contactPresence.ClearObservations();
            reportedConflicts.Clear();
            status.Text = AutopilotWindowStatus();
            return false;
        }

        private string AutopilotWindowStatus()
        {
            return windowPresence == ZoomWindowPresence.NotRunning ? Localize.Get("AutopilotSearching")
                : Localize.Format("RunningAutopilotStatus", WindowStatus(windowPresence));
        }

        private ZoomParticipantScan ReadScan(ConfirmedName[] knownNames, HashSet<ConfirmedName> visibleNames)
        {
            ZoomParticipantScan scan = read();
            foreach (var meeting in knownNames.GroupBy(known => known.Meeting))
            {
                var idsByName = scan.DisplayIds(meeting.Key, meeting.Select(known => known.Contact.Name));
                foreach (ConfirmedName known in meeting)
                {
                    var ids = idsByName[known.Contact.Name];
                    if (known.DisplayId == null ? ids.Count > 0 : ids.Contains(known.DisplayId))
                        visibleNames.Add(known);
                }
            }
            return scan;
        }

        private void UpdateAutomaticConflicts(ZoomParticipantScan scan, List<Contact> contacts, List<ZoomContactMatch> matches)
        {
            var rows = ZoomConflictRow.Build(matches, contacts, scan.AllowsRename, IsCurrentlyRenamed);
            ConflictCount = rows.Count;
            var conflicts = new HashSet<string>(rows.Select(row => Localize.Format("PhoneConflictLog", row.Number, row.Description)));
            if (scan.HasParticipantList && !scan.AllowsRename && rows.Count == 0)
                conflicts.Add(scan.Status);
            foreach (string conflict in conflicts.Where(item => !reportedConflicts.Contains(item)))
                log.Add(Localize.Format("UnresolvedMatchLog", conflict), ZoomLogSeverity.Warning);

            reportedConflicts = conflicts;
        }

        private void HandleFailure(string windowStatus)
        {
            failureCount++;
            if (failureCount < FailureLimit)
            {
                status.Text = Localize.Format("AutopilotAttemptFailed", failureCount, FailureLimit, windowStatus);
                return;
            }

            Stop();
            stoppedAfterErrors = true;
            log.Add(Localize.Format("AutopilotFailureLog", FailureLimit), ZoomLogSeverity.Error);
            status.Text = IdleStatus(windowStatus);
            if (autopilotStopped != null)
                autopilotStopped();
        }

        private static string WindowStatus(ZoomWindowPresence state)
        {
            if (state == ZoomWindowPresence.NotRunning)
                return Localize.Get("ZoomWindowNotFound");
            return state == ZoomWindowPresence.Hidden ? Localize.Get("NoVisibleZoomWindow") : Localize.Get("ZoomWindowFound");
        }

        private string IdleStatus(string windowStatus)
        {
            return Localize.Format(stoppedAfterErrors ? "StoppedAutopilotStatus" : "IdleAutopilotStatus", windowStatus);
        }

        private void SetCheckIndicator(bool active)
        {
            automaticChecking = active;
            RefreshCheckIndicator();
        }

        internal void SetManualCheck(bool active)
        {
            manualChecks += active ? 1 : -1;
            RefreshCheckIndicator();
        }

        internal void SetPulseActive(bool active)
        {
            pulseActive = active;
            RefreshCheckIndicator();
        }

        private void RefreshCheckIndicator()
        {
            bool searching = enabled && windowPresence == ZoomWindowPresence.NotRunning;
            checkIndicator.Tag = !enabled ? null : searching ? "Searching" : pulseActive ? "Pulsing" : "Ready";
            string description = searching ? Localize.Get("AutopilotSearching")
                : automaticChecking || manualChecks > 0 ? Localize.Get("ZoomCheckActive")
                : enabled ? WindowStatus(windowPresence) : Localize.Get("ZoomCheckInactive");
            checkIndicator.ToolTip = description;
            System.Windows.Automation.AutomationProperties.SetName(checkIndicator, description);
        }
    }
}
