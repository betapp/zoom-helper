using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace ZoomHelper
{
    internal sealed class StartupProfilePicker
    {
        private readonly DialogHost dialogs;
        private readonly ContactStore store;
        private readonly ListBox profiles;
        private readonly Action<string, ProfileSettings> opened;

        internal StartupProfilePicker(DialogHost dialogs, ContactStore store, List<string> names,
            Action<string, ProfileSettings> opened, Action cancel)
        {
            this.dialogs = dialogs;
            this.store = store;
            this.opened = opened;
            var view = Program.Load<Border>("StartupProfilePicker.xaml");
            profiles = (ListBox)view.FindName("Profiles");
            var open = (Button)view.FindName("OpenProfile");
            var create = (Button)view.FindName("NewProfile");

            profiles.ItemsSource = names;
            profiles.SelectedIndex = 0;
            open.IsEnabled = profiles.SelectedItem != null;
            profiles.SelectionChanged += delegate { open.IsEnabled = profiles.SelectedItem != null; };
            open.Click += delegate { OpenSelected(); };
            profiles.MouseDoubleClick += delegate(object sender, MouseButtonEventArgs args)
            {
                var source = args.OriginalSource as DependencyObject;
                if (source != null && ItemsControl.ContainerFromElement(profiles, source) is ListBoxItem)
                    OpenSelected();
            };
            create.Click += delegate
            {
                ProfileEditor.Show(dialogs, null, profiles.Items.Cast<string>().ToList(), name => Open(name, true));
            };
            dialogs.Show(view, profiles, cancel, allowsUpdate: true);
        }

        private void OpenSelected()
        {
            var name = profiles.SelectedItem as string;
            if (name != null)
                Open(name, false);
        }

        private void Open(string name, bool create)
        {
            try
            {
                ProfileSettings settings = create ? new ProfileSettings { Language = Localize.Language } : store.Load(name);
                if (create)
                {
                    store.Create(name, settings);
                    profiles.ItemsSource = store.Profiles();
                    profiles.SelectedItem = name;
                }
                dialogs.Close();
                opened(name, settings);
            }
            catch (Exception error)
            {
                if (!Program.IsFileError(error)) throw;
                dialogs.Notify(Localize.Get("OpenProfileError"), Program.DescribeFileError(error));
            }
        }
    }

    internal static class ProfileEditor
    {
        internal static void Show(DialogHost dialogs, string current, IEnumerable<string> profiles, Action<string> save)
        {
            var dialog = Program.Load<Border>("ProfileDialog.xaml");
            ((TextBlock)dialog.FindName("Heading")).Text = current == null ? Localize.Get("NewProfile") : Localize.Get("RenameProfile");
            var input = (TextBox)dialog.FindName("ProfileName");
            var hint = (TextBlock)dialog.FindName("Validation");
            input.Text = current ?? "";
            input.SelectAll();

            ((Button)dialog.FindName("Cancel")).Click += delegate { dialogs.Close(); };
            ((Button)dialog.FindName("Save")).Click += delegate
            {
                string name = input.Text.Trim();
                if (!ContactStore.IsProfileName(name))
                    hint.Text = Localize.Get("ValidFileNameHint");
                else if (profiles.Any(profile => !NamesEqual(profile, current) && NamesEqual(profile, name)))
                    hint.Text = Localize.Get("ProfileExists");
                else
                {
                    dialogs.Close();
                    save(name);
                    return;
                }
                hint.Visibility = Visibility.Visible;
                input.Focus();
            };
            dialogs.Show(dialog, input);
        }

        private static bool NamesEqual(string left, string right)
        {
            return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
        }
    }

    internal static class ContactEditor
    {
        internal static void Show(DialogHost dialogs, Contact existing, Action<Contact> saved)
        {
            var dialog = Program.Load<Border>("ContactDialog.xaml");

            var heading = (TextBlock)dialog.FindName("Heading");
            var suffix = (TextBox)dialog.FindName("Suffix");
            var nameField = (TextBox)dialog.FindName("ContactName");
            var hint = (TextBlock)dialog.FindName("Validation");
            var save = (Button)dialog.FindName("Save");
            heading.Text = existing == null ? Localize.Get("NewContact") : Localize.Get("EditContact");
            if (existing != null)
            {
                suffix.Text = existing.Suffix;
                nameField.Text = existing.Name;
            }

            suffix.PreviewTextInput += delegate(object sender, TextCompositionEventArgs args)
            {
                args.Handled = !args.Text.All(PhoneSuffix.IsDigit);
            };
            TextChangedEventHandler clearHint = delegate { hint.Visibility = Visibility.Collapsed; };
            suffix.TextChanged += clearHint;
            nameField.TextChanged += clearHint;
            suffix.SelectAll();
            ((Button)dialog.FindName("Cancel")).Click += delegate { dialogs.Close(); };
            save.Click += delegate
            {
                string number = suffix.Text.Trim();
                string name = nameField.Text.Trim();
                bool keepLegacy = existing != null && number == existing.Suffix && PhoneSuffix.IsValid(number);
                if (!keepLegacy && (number.Length != PhoneSuffix.PreferredLength || !PhoneSuffix.IsValid(number)))
                {
                    hint.Text = Localize.Get("EnterPhoneSuffix");
                    hint.Visibility = Visibility.Visible;
                    suffix.Focus();
                    suffix.SelectAll();
                    return;
                }
                if (name.Length == 0 || name.Any(char.IsControl))
                {
                    hint.Text = Localize.Get("EnterName");
                    hint.Visibility = Visibility.Visible;
                    nameField.Focus();
                    return;
                }

                var result = new Contact(number, name, existing == null ? (Guid?)null : existing.Id);
                dialogs.Close();
                saved(result);
            };
            dialogs.Show(dialog, suffix);
        }
    }
}


