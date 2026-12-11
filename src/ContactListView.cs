using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace ZoomHelper
{
    internal sealed class ContactListView
    {
        private readonly TextBox search;
        private readonly ListBox results;
        private readonly Button clear;
        private readonly TextBlock placeholder;
        private readonly TextBlock count;
        private readonly TextBlock empty;
        private List<ContactRow> alphabeticalRows = new List<ContactRow>();

        internal ContactListView(Window window)
        {
            search = (TextBox)window.FindName("Search");
            results = (ListBox)window.FindName("Results");
            clear = (Button)window.FindName("Clear");
            placeholder = (TextBlock)window.FindName("SearchPlaceholder");
            count = (TextBlock)window.FindName("ResultCount");
            empty = (TextBlock)window.FindName("Empty");
        }

        internal Contact Selected
        {
            get
            {
                var row = results.SelectedItem as ContactRow;
                return row == null ? null : row.Contact;
            }
        }

        internal void Refresh(List<Contact> contacts, Func<Contact, ContactPresence> presence, bool hasProfile)
        {
            alphabeticalRows = ContactSearch.Find(contacts, search.Text)
                .Select(contact => new ContactRow(contact, presence(contact))).ToList();
            ShowRows();

            bool filtering = !string.IsNullOrWhiteSpace(search.Text);
            clear.IsEnabled = search.Text.Length != 0;
            placeholder.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            count.Text = filtering ? Localize.Format("FilteredContactCount", alphabeticalRows.Count, contacts.Count)
                : Localize.Format("ContactCount", contacts.Count);
            empty.Text = !hasProfile ? Localize.Get("CreateProfileHint")
                : filtering ? Localize.Get("NoMatchingContacts") : Localize.Get("NoContacts");
            empty.Visibility = alphabeticalRows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        internal void UpdatePresence(Func<Contact, ContactPresence> presence)
        {
            bool orderChanged = false;
            foreach (ContactRow row in alphabeticalRows)
            {
                bool wasRecognized = row.IsRecognized;
                row.SetPresence(presence(row.Contact));
                orderChanged |= wasRecognized != row.IsRecognized;
            }

            if (orderChanged)
                ShowRows();
        }

        private void ShowRows()
        {
            Contact selected = Selected;
            var visible = alphabeticalRows.Where(row => row.IsRecognized)
                .Concat(alphabeticalRows.Where(row => !row.IsRecognized)).ToList();
            results.ItemsSource = visible;
            if (selected != null)
                results.SelectedItem = visible.Find(row => row.Contact.Id == selected.Id);
        }

        internal void SelectSavedContact(Contact contact)
        {
            ContactRow row = alphabeticalRows.Find(item => item.Contact == contact);
            if (row == null)
            {
                search.Clear();
                row = alphabeticalRows.Find(item => item.Contact == contact);
            }

            results.SelectedItem = row;
            if (row != null)
                results.ScrollIntoView(row);
        }
    }

    internal sealed class ContactRow : INotifyPropertyChanged
    {
        internal readonly Contact Contact;
        public string Number { get { return Contact.Suffix; } }
        public string Name { get { return Contact.Name; } }
        public ContactPresence Presence { get; private set; }
        internal bool IsRecognized { get { return Presence == ContactPresence.Pending || Presence == ContactPresence.Renamed; } }
        public string PresenceText
        {
            get
            {
                if (Presence == ContactPresence.Renamed)
                    return Localize.Get("RenamedPresence");
                if (Presence == ContactPresence.Pending)
                    return Localize.Get("PendingPresence");
                return Presence == ContactPresence.Online ? Localize.Get("OnlinePresence") : Localize.Get("OfflinePresence");
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        internal ContactRow(Contact contact, ContactPresence presence)
        {
            Contact = contact;
            Presence = presence;
        }

        internal void SetPresence(ContactPresence presence)
        {
            if (presence == Presence)
                return;
            Presence = presence;
            var handler = PropertyChanged;
            if (handler != null)
            {
                handler(this, new PropertyChangedEventArgs("Presence"));
                handler(this, new PropertyChangedEventArgs("PresenceText"));
            }
        }
    }
}
