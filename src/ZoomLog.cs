using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;

namespace ZoomHelper
{
    internal enum ZoomLogSeverity { Information, Warning, Error }

    internal sealed class ZoomLogEntry
    {
        public string Time { get; private set; }
        public string Message { get; private set; }
        public ZoomLogSeverity Severity { get; private set; }
        public string SeverityText
        {
            get { return Severity == ZoomLogSeverity.Error ? Localize.Get("Error") : Severity == ZoomLogSeverity.Warning ? Localize.Get("Warning") : ""; }
        }

        internal ZoomLogEntry(string message, ZoomLogSeverity severity)
        {
            Time = DateTime.Now.ToString("HH:mm:ss");
            Message = message;
            Severity = severity;
        }
    }

    internal sealed class ZoomLog
    {
        private const int EntryLimit = 150;
        private readonly ListBox entries;
        private readonly TabItem tab;
        private readonly TextBlock alert;
        private ZoomLogSeverity unreadSeverity;

        internal ZoomLog(Window window)
        {
            entries = (ListBox)window.FindName("ZoomLog");
            tab = (TabItem)window.FindName("ZoomLogTab");
            alert = (TextBlock)window.FindName("ZoomLogAlert");
            var tabs = (TabControl)window.FindName("WorkspaceTabs");
            tabs.SelectionChanged += delegate(object sender, SelectionChangedEventArgs args)
            {
                if (!ReferenceEquals(args.Source, tabs) || !tab.IsSelected)
                    return;

                unreadSeverity = ZoomLogSeverity.Information;
                UpdateLogAlert();
                entries.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
                {
                    if (tab.IsSelected && entries.Items.Count != 0)
                        entries.ScrollIntoView(entries.Items[entries.Items.Count - 1]);
                }));
            };
        }

        internal void Add(string message, ZoomLogSeverity severity = ZoomLogSeverity.Information)
        {
            if (entries.Items.Count == EntryLimit)
                entries.Items.RemoveAt(0);
            var entry = new ZoomLogEntry(message, severity);
            entries.Items.Add(entry);
            if (tab.IsSelected)
                entries.ScrollIntoView(entry);
            else if (severity > unreadSeverity)
            {
                unreadSeverity = severity;
                UpdateLogAlert();
            }
        }

        internal void RefreshLanguage()
        {
            UpdateLogAlert();
            entries.Items.Refresh();
        }

        private void UpdateLogAlert()
        {
            alert.Visibility = unreadSeverity == ZoomLogSeverity.Information ? Visibility.Collapsed : Visibility.Visible;
            string description = unreadSeverity == ZoomLogSeverity.Error ? Localize.Get("NewLogError") : Localize.Get("NewLogWarning");
            alert.ToolTip = description;
            AutomationProperties.SetItemStatus(tab,
                unreadSeverity == ZoomLogSeverity.Information ? "" : description);
            alert.SetResourceReference(TextBlock.ForegroundProperty, unreadSeverity == ZoomLogSeverity.Error ? "Error" : "Warning");
        }
    }
}
