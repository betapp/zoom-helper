using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace ZoomHelper
{
    internal sealed class ZoomConflictPanel
    {
        private readonly DialogHost dialogs;
        private readonly Border view;
        private readonly TextBlock status;
        private readonly ListBox numbers;
        private readonly ListBox candidates;
        private readonly Button apply;
        private readonly Button readNumber;
        private readonly Button refresh;
        private readonly Button close;
        private readonly List<Contact> contacts;
        private readonly Func<Contact, bool> alreadyRenamed;
        private readonly Action<Contact, ZoomParticipant, ZoomRenameResult> reportRename;
        private readonly Action<int> reportCount;
        private readonly Action<bool> reportChecking;
        private readonly Func<ZoomParticipantScan> read;
        private readonly Func<ZoomParticipant, ZoomPhoneNumber> readOpenDialogNumber;
        private readonly Func<ZoomParticipant, string, ZoomPhoneNumber, ZoomRenameResult> rename;
        private bool busy;

        internal ZoomConflictPanel(DialogHost dialogs, List<Contact> contacts, Func<Contact, bool> alreadyRenamed,
            Action<Contact, ZoomParticipant, ZoomRenameResult> reportRename, Action<int> reportCount, Action<bool> reportChecking,
            Func<ZoomParticipantScan> read = null, Func<ZoomParticipant, string, ZoomPhoneNumber, ZoomRenameResult> rename = null,
            Func<ZoomParticipant, ZoomPhoneNumber> readOpenDialogNumber = null)
        {
            this.dialogs = dialogs;
            this.contacts = ContactSearch.Find(contacts, "");
            this.alreadyRenamed = alreadyRenamed;
            this.reportRename = reportRename;
            this.reportCount = reportCount;
            this.reportChecking = reportChecking;
            this.read = read ?? ZoomParticipantScan.Read;
            this.rename = rename ?? ZoomParticipantRename.ApplyResolved;
            this.readOpenDialogNumber = readOpenDialogNumber ?? ZoomParticipantRename.ReadOpenDialogNumber;
            view = Program.Load<Border>("ZoomConflicts.xaml");
            status = (TextBlock)view.FindName("ConflictStatus");
            numbers = (ListBox)view.FindName("ConflictNumbers");
            candidates = (ListBox)view.FindName("ConflictCandidates");
            apply = (Button)view.FindName("ApplyConflict");
            readNumber = (Button)view.FindName("ReadConflictNumber");
            refresh = (Button)view.FindName("RefreshConflicts");
            close = (Button)view.FindName("CloseConflicts");
            numbers.SelectionChanged += delegate
            {
                var row = numbers.SelectedItem as ZoomConflictRow;
                candidates.ItemsSource = row == null ? null : row.Candidates;
                RefreshActions();
            };
            candidates.SelectionChanged += delegate { RefreshActions(); };
            refresh.Click += async delegate { await Refresh(); };
            apply.Click += async delegate { await Apply(); };
            readNumber.Click += async delegate { await ReadNumber(); };
            close.Click += delegate { dialogs.Close(); };
            RefreshActions();
        }

        internal async Task Show()
        {
            dialogs.Show(view, close);
            await Refresh();
        }

        private async Task Refresh(string message = null)
        {
            SetBusy(true);
            status.Text = Localize.Get("CheckingPhoneParticipants");
            try
            {
                ZoomParticipantScan scan = await Task.Run(read);
                var rows = ZoomConflictRow.Build(ZoomContactMatch.Build(scan, contacts), contacts, scan.AllowsRename, alreadyRenamed);
                numbers.ItemsSource = rows;
                numbers.SelectedIndex = rows.Count == 0 ? -1 : 0;
                reportCount(rows.Count);
                status.Text = message ?? (rows.Count == 0
                    ? (scan.HasParticipantList ? Localize.Get("NoMatchingConflicts") : scan.Status)
                    : Localize.Get("ChoosePhoneAndContact"));
            }
            catch (Exception error)
            {
                if (!ZoomAccessibility.IsUnavailable(error))
                    throw;
                numbers.ItemsSource = null;
                status.Text = Localize.Get("CannotReadParticipants");
            }
            finally
            {
                SetBusy(false);
            }
        }

        internal async Task ReadNumber()
        {
            var row = numbers.SelectedItem as ZoomConflictRow;
            if (busy || row == null || !row.CanReadNumber)
                return;

            SetBusy(true);
            status.Text = Localize.Get("RecheckingParticipant");
            try
            {
                ZoomPhoneNumber number = await Task.Run(() => readOpenDialogNumber(row.Participant));
                row.ShowVerifiedNumber(number);
                status.Text = Localize.Get(number == null ? "ReadFullNumberHint" : "FullNumberRead");
            }
            finally
            {
                SetBusy(false);
            }
        }

        private async Task Apply()
        {
            var row = numbers.SelectedItem as ZoomConflictRow;
            var contact = candidates.SelectedItem as Contact;
            if (busy || row == null || !row.CanAssign || contact == null)
                return;

            SetBusy(true);
            status.Text = Localize.Get("RecheckingParticipant");
            try
            {
                ZoomRenameResult result = await Task.Run(() => rename(row.Participant, contact.Name, row.RevealedNumber));
                reportRename(contact, row.Participant, result);
                if (result.Error == null)
                    await Refresh(Localize.Format("ContactConfirmed", contact.Name));
                else
                    status.Text = result.Error;
            }
            finally
            {
                SetBusy(false);
            }
        }

        private void SetBusy(bool value)
        {
            if (busy == value)
                return;
            busy = value;
            dialogs.IsBusy = value;
            reportChecking(value);
            RefreshActions();
        }

        private void RefreshActions()
        {
            var row = numbers.SelectedItem as ZoomConflictRow;
            refresh.IsEnabled = close.IsEnabled = numbers.IsEnabled = candidates.IsEnabled = !busy;
            apply.IsEnabled = !busy && row != null && row.CanAssign && candidates.SelectedItem is Contact;
            bool available = row != null && row.CanReadNumber;
            readNumber.IsEnabled = available && !busy;
            readNumber.Visibility = available ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}
