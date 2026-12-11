using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Controls;

namespace ZoomHelper
{
    internal sealed class ZoomScanPanel
    {
        private readonly DialogHost dialogs;
        private readonly Border view;
        private readonly Button refresh;
        private readonly Button apply;
        private readonly Button useDialog;
        private readonly Button close;
        private readonly TextBlock status;
        private readonly ListBox results;
        private readonly List<Contact> contacts;
        private readonly Action<Contact, ZoomParticipant, ZoomRenameResult> reportRename;
        private readonly Action<bool> reportChecking;
        private readonly Action<ZoomParticipantScan, List<ZoomContactMatch>> reportScan;
        private readonly Func<ZoomParticipantScan> read;
        private List<ZoomContactMatch> rows = new List<ZoomContactMatch>();

        internal ZoomScanPanel(DialogHost dialogs, string profile, List<Contact> contacts,
            Action<Contact, ZoomParticipant, ZoomRenameResult> reportRename, Action<bool> reportChecking,
            Action<ZoomParticipantScan, List<ZoomContactMatch>> reportScan, Func<ZoomParticipantScan> read = null)
        {
            this.dialogs = dialogs;
            this.contacts = ContactSearch.Find(contacts, "");
            this.reportRename = reportRename;
            this.reportChecking = reportChecking;
            this.reportScan = reportScan;
            this.read = read ?? ZoomParticipantScan.Read;
            view = Program.Load<Border>("ZoomScan.xaml");
            ((TextBlock)view.FindName("ProfileLabel")).Text = Localize.Format("CurrentProfile", profile);
            status = (TextBlock)view.FindName("ScanStatus");
            results = (ListBox)view.FindName("ScanResults");
            refresh = (Button)view.FindName("RefreshScan");
            apply = (Button)view.FindName("ApplyNames");
            useDialog = (Button)view.FindName("ApplyOpenDialog");
            close = (Button)view.FindName("CloseScan");
            refresh.Click += async delegate { await Refresh(); };
            apply.Click += async delegate { await Apply(rows.Where(row => row.Target != null), false); };
            useDialog.Click += async delegate
            {
                var selected = results.SelectedItem as ZoomContactMatch;
                if (selected != null && selected.Target != null)
                    await Apply(new[] { selected }, true);
            };
            results.SelectionChanged += delegate { UpdateDialogButton(); };
            close.Click += delegate { dialogs.Close(); };
        }

        internal async Task Show()
        {
            dialogs.Show(view, close);
            await Refresh();
        }

        private async Task Refresh()
        {
            refresh.IsEnabled = apply.IsEnabled = useDialog.IsEnabled = false;
            results.ItemsSource = null;
            status.Text = Localize.Get("ReadingParticipantList");
            reportChecking(true);
            try
            {
                ZoomParticipantScan scan = await Task.Run(read);
                rows = ZoomContactMatch.Build(scan, contacts);
                reportScan(scan, rows);
                results.ItemsSource = rows;
                UpdateApplyButton();
                status.Text = scan.Status;
            }
            catch (Exception error)
            {
                if (!ZoomAccessibility.IsUnavailable(error))
                    throw;
                status.Text = Localize.Get("CannotReadParticipantsRetry");
            }
            finally
            {
                reportChecking(false);
                refresh.IsEnabled = true;
                UpdateDialogButton();
            }
        }

        private void UpdateApplyButton()
        {
            int remaining = rows.Count(row => row.Target != null);
            apply.IsEnabled = remaining > 0;
            apply.Content = remaining > 0 ? Localize.Format("RenameCount", remaining) : Localize.Get("Rename");
        }

        private void UpdateDialogButton()
        {
            var selected = results.SelectedItem as ZoomContactMatch;
            useDialog.IsEnabled = refresh.IsEnabled && selected != null && selected.Target != null;
        }

        private async Task Apply(IEnumerable<ZoomContactMatch> targets, bool useOpenDialog)
        {
            dialogs.IsBusy = true;
            reportChecking(true);
            refresh.IsEnabled = apply.IsEnabled = useDialog.IsEnabled = close.IsEnabled = false;
            int renamed = 0;
            string error = null;
            try
            {
                foreach (ZoomContactMatch row in targets)
                {
                    string name = row.Contact.Name;
                    status.Text = Localize.Format("RenamingContact", name);
                    ZoomRenameResult result = await Task.Run(() => useOpenDialog
                        ? ZoomParticipantRename.ApplyOpenDialog(row.Target, row.Contact)
                        : ZoomParticipantRename.Apply(row.Target, row.Contact));
                    reportRename(row.Contact, row.Target, result);
                    error = result.Error;
                    if (error == null)
                    {
                        row.Description = Localize.Format("ContactRenamed", name);
                        row.Target = null;
                        renamed++;
                    }
                    else
                        row.Description = name + "\n" + error;
                    results.Items.Refresh();
                    if (error != null)
                        break;
                }
                status.Text = error == null ? Localize.Format("ConfirmedRenameCount", renamed) :
                    Localize.Format("ConfirmedRenameCountWithError", renamed);
            }
            finally
            {
                dialogs.IsBusy = false;
                reportChecking(false);
                refresh.IsEnabled = close.IsEnabled = true;
                if (useOpenDialog)
                    UpdateApplyButton();
                UpdateDialogButton();
            }
        }

    }
}
