using System;
using System.Threading.Tasks;
using System.Windows.Controls;

namespace ZoomHelper
{
    internal sealed class AppMenu
    {
        private readonly ContextMenu menu;
        private readonly DialogHost dialogs;
        private readonly MenuItem help = new MenuItem { InputGestureText = "F1" };
        private readonly MenuItem about = new MenuItem();
        private readonly MenuItem updates = new MenuItem();
        private readonly MenuItem pulse = new MenuItem { IsCheckable = true };

        internal AppMenu(Button button, DialogHost dialogs, Func<Task> checkForUpdates, Action showAbout,
            Func<bool> hasProfile, Func<bool> screenPulseEnabled, Action<bool> setScreenPulse)
        {
            this.dialogs = dialogs;
            menu = button.ContextMenu;
            menu.Items.Add(pulse);
            menu.Items.Add(updates);
            menu.Items.Add(help);
            menu.Items.Add(about);

            help.Click += delegate { ShowHelp(); };
            about.Click += delegate { showAbout(); };
            updates.Click += async delegate { await checkForUpdates(); };
            pulse.Click += delegate { if (hasProfile()) setScreenPulse(pulse.IsChecked); };
            menu.Opened += delegate
            {
                pulse.IsEnabled = hasProfile();
                pulse.IsChecked = pulse.IsEnabled && screenPulseEnabled();
            };
            button.Click += delegate
            {
                menu.PlacementTarget = button;
                menu.IsOpen = true;
            };
            RefreshLanguage();
        }

        internal bool IsOpen { get { return menu.IsOpen; } }

        internal void RefreshLanguage()
        {
            help.Header = Localize.Get("Help");
            about.Header = Localize.Get("About");
            updates.Header = Localize.Get("CheckUpdates");
            pulse.Header = Localize.Get("ScreenPulseOption");
        }

        internal void ShowHelp()
        {
            var view = Program.Load<Border>("Help.xaml");
            var close = (Button)view.FindName("CloseHelp");
            close.Click += delegate { dialogs.Close(); };
            dialogs.Show(view, close);
        }

    }
}
