using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading.Tasks;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;

namespace ZoomHelper
{
    internal sealed class DirectoryWindow
    {
        internal readonly Window Window;

        private readonly ContactStore store;
        private readonly DialogHost dialogs;
        private readonly FrameworkElement body;
        private readonly TextBox search;
        private readonly ListBox results;
        private readonly Button add;
        private readonly Button profileButton;
        private readonly ContextMenu profileMenu;
        private readonly TextBlock profileName;
        private string activeProfile;
        private readonly Button edit;
        private readonly Button remove;
        private readonly Button checkZoom;
        private readonly Button conflicts;
        private readonly ZoomMonitor zoomMonitor;
        private readonly ToggleButton autopilotToggle;
        private readonly AppMenu appMenu;
        private readonly UpdatePrompt updates;
        private readonly ContactListView contactList;
        private readonly ScreenPulse screenPulse = new ScreenPulse();
        private readonly TabItem contactsTab;
        private ProfileSettings profile = new ProfileSettings();
        private bool closeWithoutSaving;
        private List<Contact> Contacts { get { return profile.Contacts; } }

        internal DirectoryWindow(ContactStore store)
        {
            this.store = store;
            Window = Program.Load<Window>("Directory.xaml");
            Window.Title = Localize.Format("AppTitle", Program.AppVersion);
            Program.UseDarkCaption(Window);
            dialogs = new DialogHost(Window);
            body = (FrameworkElement)Window.FindName("DirectoryBody");
            body.SizeChanged += (sender, args) => body.Tag = args.NewSize.Width < 500;
            search = (TextBox)Window.FindName("Search");
            results = (ListBox)Window.FindName("Results");
            edit = (Button)Window.FindName("Edit");
            remove = (Button)Window.FindName("Remove");
            add = (Button)Window.FindName("Add");
            profileButton = (Button)Window.FindName("ProfileButton");
            profileName = (TextBlock)Window.FindName("ActiveProfile");
            profileMenu = profileButton.ContextMenu;
            checkZoom = (Button)Window.FindName("CheckZoom");
            conflicts = (Button)Window.FindName("OpenZoomConflicts");
            contactsTab = (TabItem)Window.FindName("ContactsTab");
            autopilotToggle = (ToggleButton)Window.FindName("ToggleZoom");
            contactList = new ContactListView(Window);
            zoomMonitor = new ZoomMonitor(Window, () => Contacts,
                () => activeProfile != null && !dialogs.IsOpen && !profileMenu.IsOpen && !appMenu.IsOpen,
                UpdateZoomControls, pulse: ShowZoomPulse, autopilotStopped: AutopilotStopped);
            updates = new UpdatePrompt(Window, dialogs, () => zoomMonitor.IsRenaming, SaveWindowSize, RestartToUpdate);
            appMenu = new AppMenu((Button)Window.FindName("AppMenuButton"), dialogs, () => updates.Check(true), updates.ShowAbout,
                () => activeProfile != null, () => profile.ScreenPulse != false, SetScreenPulse);
            screenPulse.ActivityChanged += zoomMonitor.SetPulseActive;
            autopilotToggle.Click += async delegate { await ToggleAutopilot(); };
            Window.Closed += delegate { screenPulse.Dispose(); };
            checkZoom.Click += async delegate { await CheckZoom(); };
            conflicts.Click += async delegate { await OpenConflicts(); };
            profileButton.Click += delegate { ShowProfileMenu(); };
            profileButton.ContextMenuOpening += delegate(object sender, ContextMenuEventArgs args)
            {
                args.Handled = !TryProfileChange(PopulateProfileMenu);
            };

            ApplyWindowSize();
            Window.Closing += OnClosing;
            search.TextChanged += delegate
            {
                if (search.IsKeyboardFocusWithin)
                    contactsTab.IsSelected = true;
                Refresh();
            };
            ((Button)Window.FindName("Clear")).Click += delegate { ClearSearch(); };
            add.Click += delegate { EditContact(null); };
            edit.Click += delegate { EditContact(Selected); };
            remove.Click += delegate { RemoveContact(); };
            results.SelectionChanged += delegate { UpdateActions(); };
            results.MouseDoubleClick += OnDoubleClick;
            Window.PreviewKeyDown += OnKeyDown;
            Refresh();
        }

        internal void Start(string folder)
        {
            try
            {
                ApplyLanguage("en");
                List<string> names = store.Initialize();
                if (names.Count == 0)
                {
                    DisplayProfile(null, new ProfileSettings());
                    CreateProfile(Enumerable.Empty<string>());
                    return;
                }

                new StartupProfilePicker(dialogs, store, names,
                    delegate(string name, ProfileSettings profileSettings)
                    {
                        DisplayProfile(name, profileSettings);
                        search.Focus();
                    }, Window.Close);
            }
            catch (Exception error)
            {
                if (!Program.IsFileError(error)) throw;
                dialogs.Notify(Localize.Get("LoadContactsError"), Localize.Format("ErrorWithFolder", Program.DescribeFileError(error), folder), Window.Close);
            }
        }

        internal Task CheckForUpdatesOnStartup()
        {
            return updates.Check(false);
        }

        private void RestartToUpdate()
        {
            closeWithoutSaving = true;
            Window.Close();
        }

        private async Task ToggleAutopilot()
        {
            bool enable = autopilotToggle.IsChecked == true;
            if (!SaveProfileOptions(enable, profile.ScreenPulse) && enable)
            {
                UpdateActions();
                return;
            }
            if (!enable)
                profile.Autopilot = false;
            await zoomMonitor.SetAutopilot(enable);
        }

        private Task CheckZoom()
        {
            List<Contact> checkedContacts = Contacts;
            return new ZoomScanPanel(dialogs, activeProfile, checkedContacts, zoomMonitor.ReportRename, zoomMonitor.SetManualCheck,
                (scan, matches) =>
                {
                    if (ReferenceEquals(Contacts, checkedContacts) && !zoomMonitor.IsEnabled)
                        zoomMonitor.ReportManualScan(scan, matches);
                }).Show();
        }

        private Task OpenConflicts()
        {
            return new ZoomConflictPanel(dialogs, Contacts, zoomMonitor.IsCurrentlyRenamed,
                zoomMonitor.ReportRename, zoomMonitor.SetConflictCount, zoomMonitor.SetManualCheck).Show();
        }

        private void SetScreenPulse(bool enabled)
        {
            SaveProfileOptions(profile.Autopilot, enabled);
            if (!enabled)
            {
                profile.ScreenPulse = false;
                screenPulse.Stop();
            }
        }

        private bool SaveProfileOptions(bool? autopilot, bool? pulse)
        {
            if (activeProfile == null)
                return false;

            var next = CurrentSettings(Contacts);
            next.Autopilot = autopilot;
            next.ScreenPulse = pulse;
            return TryFileAction(() => SaveProfile(next), Localize.Get("SaveSettingsError"));
        }

        private void ShowZoomPulse(ZoomPulseTarget target)
        {
            if (target != null && profile.ScreenPulse != false)
                screenPulse.Play(target);
            else
                screenPulse.Stop();
        }

        private void AutopilotStopped()
        {
            if (!SaveProfileOptions(false, profile.ScreenPulse))
                profile.Autopilot = false;
        }

        private Contact Selected { get { return contactList.Selected; } }

        private void Refresh()
        {
            contactList.Refresh(Contacts, zoomMonitor.GetPresence, activeProfile != null);
            profileName.Text = activeProfile ?? Localize.Get("CreateProfile");
            UpdateActions();
        }

        private void ShowProfileMenu()
        {
            if (!TryProfileChange(PopulateProfileMenu))
                return;

            profileMenu.PlacementTarget = profileButton;
            profileMenu.IsOpen = true;
        }

        private void PopulateProfileMenu()
        {
            List<string> names = store.Profiles();
            profileMenu.Items.Clear();
            foreach (string name in names)
            {
                var item = new MenuItem
                {
                    Header = name,
                    IsCheckable = true,
                    IsChecked = name == activeProfile
                };
                AddProfileItem(item, () => SwitchProfile(name));
            }

            if (names.Count > 0)
                profileMenu.Items.Add(new Separator
                {
                    Style = (Style)profileMenu.FindResource("ProfileMenuSeparator")
                });
            AddProfileItem(new MenuItem { Header = Localize.Get("NewProfileMenu") }, () => CreateProfile(names));
            AddProfileItem(new MenuItem { Header = Localize.Get("RenameProfileMenu"), IsEnabled = activeProfile != null },
                () => RenameProfile(names));
            AddProfileItem(new MenuItem { Header = Localize.Get("DeleteProfileMenu"), IsEnabled = activeProfile != null }, DeleteProfile);
            if (activeProfile != null)
            {
                profileMenu.Items.Add(new Separator { Style = (Style)profileMenu.FindResource("ProfileMenuSeparator") });
                AddLanguageItem("en", "ProfileLanguageEnglish");
                AddLanguageItem("de", "ProfileLanguageGerman");
                AddLanguageItem("ru", "ProfileLanguageRussian");
                AddLanguageItem("uk", "ProfileLanguageUkrainian");
                AddLanguageItem("es", "ProfileLanguageSpanish");
            }
        }

        private void AddLanguageItem(string language, string label)
        {
            var item = new MenuItem
            {
                Header = Localize.Get(label),
                IsCheckable = true,
                IsChecked = Localize.Language == language
            };
            AddProfileItem(item, () => ChangeProfileLanguage(language));
        }

        private void ChangeProfileLanguage(string language)
        {
            if (activeProfile == null || zoomMonitor.IsRenaming || profile.Language == language)
                return;

            var updated = CurrentSettings(Contacts);
            updated.Language = language;
            SaveProfile(updated);
            ApplyLanguage(language);
            Refresh();
        }

        private void ApplyLanguage(string language)
        {
            bool changed = Localize.SetLanguage(language, Application.Current.Resources);
            Window.Language = XmlLanguage.GetLanguage(Localize.Language);
            Window.Title = Localize.Format("AppTitle", Program.AppVersion);
            if (changed)
            {
                appMenu.RefreshLanguage();
                updates.RefreshText();
                zoomMonitor.RefreshLanguage(activeProfile != null);
            }
        }

        private void AddProfileItem(MenuItem item, Action action)
        {
            item.Click += delegate { TryProfileChange(action); };
            profileMenu.Items.Add(item);
        }

        private void SwitchProfile(string name)
        {
            if (name == activeProfile)
                return;

            ProfileSettings next = store.Load(name);
            SaveWindowSize();
            DisplayProfile(name, next);
        }

        private void CreateProfile(IEnumerable<string> names)
        {
            ProfileEditor.Show(dialogs, null, names, name => TryProfileChange(delegate
            {
                SaveWindowSize();
                var settings = new ProfileSettings { Language = Localize.Language };
                store.Create(name, settings);
                DisplayProfile(name, settings);
            }));
        }

        private void RenameProfile(List<string> names)
        {
            ProfileEditor.Show(dialogs, activeProfile, names, name => TryProfileChange(delegate
            {
                if (name == activeProfile)
                    return;
                SaveWindowSize();
                store.Rename(activeProfile, name);
                DisplayProfile(name, profile);
            }));
        }

        private void DisplayProfile(string name, ProfileSettings settings)
        {
            screenPulse.Stop();
            activeProfile = name;
            profile = settings;
            ApplyLanguage(name == null ? "en" : settings.Language);
            zoomMonitor.ChangeProfile(name != null, settings.Autopilot == true);
            body.Visibility = Visibility.Visible;
            ApplyWindowSize();
            results.SelectedIndex = -1;
            Refresh();
        }

        private void ApplyWindowSize()
        {
            Window.Width = Math.Max(Window.MinWidth, profile.Width);
            Window.Height = Math.Max(Window.MinHeight, profile.Height);
        }

        private ProfileSettings CurrentSettings(List<Contact> contacts)
        {
            Rect restored = Window.RestoreBounds;
            bool useRestored = Window.WindowState != WindowState.Normal && !restored.IsEmpty;
            double width = useRestored ? restored.Width : Window.Width;
            double height = useRestored ? restored.Height : Window.Height;
            return new ProfileSettings(contacts, width, height)
            {
                Language = profile.Language,
                Autopilot = profile.Autopilot,
                ScreenPulse = profile.ScreenPulse
            };
        }

        private void SaveWindowSize()
        {
            if (activeProfile == null)
                return;

            var current = CurrentSettings(profile.Contacts);
            if (current.Width == profile.Width && current.Height == profile.Height)
                return;

            SaveProfile(current);
        }

        private void OnClosing(object sender, CancelEventArgs args)
        {
            if (dialogs.IsBusy || zoomMonitor.IsRenaming)
            {
                args.Cancel = true;
                return;
            }
            if (closeWithoutSaving)
                return;
            try { SaveWindowSize(); }
            catch (Exception error)
            {
                if (!Program.IsFileError(error)) throw;
                args.Cancel = true;
                dialogs.Confirm(Localize.Get("SaveWindowSizeError"), Program.DescribeFileError(error), Localize.Get("CloseAnyway"), delegate
                {
                    closeWithoutSaving = true;
                    Window.Close();
                });
            }
        }

        private void DeleteProfile()
        {
            string next = store.Profiles().FirstOrDefault(name => name != activeProfile);
            string confirmation = Localize.Format("ConfirmDeleteProfile", activeProfile, Contacts.Count);
            dialogs.Confirm(Localize.Get("DeleteProfile"), confirmation, Localize.Get("Delete"), () => TryProfileChange(() => DeleteProfile(next)));
        }

        private void DeleteProfile(string next)
        {
            ProfileSettings remaining = next == null ? new ProfileSettings() : store.Load(next);
            store.Delete(activeProfile);
            DisplayProfile(next, remaining);
            if (next == null)
                CreateProfile(Enumerable.Empty<string>());
        }

        private bool TryProfileChange(Action action)
        {
            return TryFileAction(action, Localize.Get("ProfileActionError"));
        }

        private void UpdateZoomControls()
        {
            updates.ShowImportantWhenReady();
            contactList.UpdatePresence(zoomMonitor.GetPresence);
            UpdateActions();
        }

        private void UpdateActions()
        {
            bool available = activeProfile != null && !zoomMonitor.IsRenaming;
            add.IsEnabled = available;
            checkZoom.IsEnabled = available && !zoomMonitor.IsEnabled;
            autopilotToggle.IsChecked = zoomMonitor.IsEnabled;
            autopilotToggle.IsEnabled = activeProfile != null && (!zoomMonitor.IsRenaming || zoomMonitor.IsEnabled);
            int conflictCount = zoomMonitor.ConflictCount;
            conflicts.IsEnabled = available && conflictCount > 0;
            conflicts.Tag = conflictCount > 0 ? "HasConflicts" : null;
            conflicts.Content = conflictCount > 0 ? Localize.Format("ConflictCount", conflictCount) : Localize.Get("Conflicts");
            profileButton.IsEnabled = !zoomMonitor.IsRenaming;
            edit.IsEnabled = remove.IsEnabled = available && Selected != null;
        }

        private void ClearSearch()
        {
            search.Clear();
            search.Focus();
        }

        private void OnDoubleClick(object sender, MouseButtonEventArgs args)
        {
            var source = args.OriginalSource as DependencyObject;
            if (args.ChangedButton == MouseButton.Left && source != null &&
                ItemsControl.ContainerFromElement(results, source) is ListBoxItem && Selected != null)
            {
                EditContact(Selected);
            }
        }

        private void OnKeyDown(object sender, KeyEventArgs args)
        {
            if (dialogs.IsOpen || zoomMonitor.IsRenaming)
                return;
            if (args.Key == Key.F1 && Keyboard.Modifiers == ModifierKeys.None)
                appMenu.ShowHelp();
            else if (Keyboard.Modifiers == ModifierKeys.Control && args.Key == Key.F)
            {
                contactsTab.IsSelected = true;
                search.Focus();
                search.SelectAll();
            }
            else if (Keyboard.Modifiers == ModifierKeys.Control && args.Key == Key.N)
                EditContact(null);
            else if (args.Key == Key.Escape && search.Text.Length != 0)
                ClearSearch();
            else if (args.Key == Key.Down && search.IsKeyboardFocusWithin && results.Items.Count > 0)
            {
                contactsTab.IsSelected = true;
                results.SelectedIndex = 0;
                results.ScrollIntoView(results.SelectedItem);
                var item = results.ItemContainerGenerator.ContainerFromIndex(0) as ListBoxItem;
                if (item != null)
                    item.Focus();
                else
                    results.Focus();
            }
            else if (results.IsKeyboardFocusWithin && Selected != null && (args.Key == Key.Enter || args.Key == Key.F2))
                EditContact(Selected);
            else if (results.IsKeyboardFocusWithin && Selected != null && args.Key == Key.Delete)
                RemoveContact();
            else
                return;

            args.Handled = true;
        }

        private void EditContact(Contact existing)
        {
            if (zoomMonitor.IsRenaming)
                return;
            if (activeProfile == null)
            {
                ShowProfileMenu();
                return;
            }

            ContactEditor.Show(dialogs, existing, contact => SaveContact(existing, contact));
        }

        private void SaveContact(Contact existing, Contact updated)
        {
            var next = new List<Contact>(Contacts);
            if (existing == null)
                next.Add(updated);
            else
                next[next.FindIndex(contact => contact.Id == existing.Id)] = updated;

            if (!TrySave(next))
                return;

            Refresh();
            contactList.SelectSavedContact(updated);
        }

        private void RemoveContact()
        {
            Contact contact = Selected;
            if (contact == null)
                return;

            dialogs.Confirm(Localize.Get("DeleteContact"), Localize.Format("ConfirmDeleteContact", contact.Name), Localize.Get("Delete"), delegate
            {
                if (TrySave(Contacts.Where(item => item.Id != contact.Id).ToList()))
                    Refresh();
            });
        }

        private bool TrySave(List<Contact> next)
        {
            return TryFileAction(() => SaveProfile(CurrentSettings(next)),
                Localize.Get("SaveChangeError"));
        }

        private void SaveProfile(ProfileSettings settings)
        {
            store.Save(activeProfile, settings);
            profile = settings;
        }

        private bool TryFileAction(Action action, string message)
        {
            try
            {
                action();
                return true;
            }
            catch (Exception error)
            {
                if (!Program.IsFileError(error)) throw;
                dialogs.Notify(message, Program.DescribeFileError(error));
                return false;
            }
        }
    }
}

