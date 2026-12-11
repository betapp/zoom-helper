using System;
using System.Collections.Generic;
using System.Linq;

namespace ZoomHelper
{
    internal enum ContactPresence { Offline, Online, Pending, Renamed }

    internal sealed class ZoomContactPresence
    {
        private readonly Dictionary<Guid, ConfirmedName> confirmed = new Dictionary<Guid, ConfirmedName>();
        private Dictionary<Guid, ContactPresence> presence = new Dictionary<Guid, ContactPresence>();

        internal void Reset()
        {
            confirmed.Clear();
            ClearObservations();
        }

        internal void ClearObservations()
        {
            presence.Clear();
        }

        internal void KeepConfirmedObservations()
        {
            presence = presence.Where(pair => pair.Value == ContactPresence.Renamed)
                .ToDictionary(pair => pair.Key, pair => pair.Value);
        }

        internal ConfirmedName[] CaptureConfirmedNames()
        {
            return confirmed.Values.ToArray();
        }

        internal void Confirm(Contact contact, ZoomParticipant participant, string displayId)
        {
            confirmed[contact.Id] = new ConfirmedName(contact, participant.Meeting, displayId);
            presence[contact.Id] = ContactPresence.Renamed;
        }

        internal void ApplyManualScan(List<Contact> contacts, List<ZoomContactMatch> matches)
        {
            UpdatePresence(contacts, matches, IsCurrentlyRenamed);
        }

        internal List<ZoomContactMatch> ApplyAutomaticScan(List<Contact> contacts, List<ZoomContactMatch> matches,
            HashSet<ConfirmedName> visibleNames)
        {
            return UpdatePresence(contacts, matches, contact => visibleNames.Contains(FindConfirmation(contact)));
        }

        internal ContactPresence GetPresence(Contact contact)
        {
            if (FindConfirmation(contact) != null)
                return ContactPresence.Renamed;

            ContactPresence current = ReadPresence(contact);
            return current == ContactPresence.Renamed ? ContactPresence.Offline : current;
        }

        internal bool IsCurrentlyRenamed(Contact contact)
        {
            return ReadPresence(contact) == ContactPresence.Renamed && FindConfirmation(contact) != null;
        }

        private ContactPresence ReadPresence(Contact contact)
        {
            ContactPresence value;
            return presence.TryGetValue(contact.Id, out value) ? value : ContactPresence.Offline;
        }

        private ConfirmedName FindConfirmation(Contact contact)
        {
            ConfirmedName match;
            return confirmed.TryGetValue(contact.Id, out match) && match.Contact.Name == contact.Name &&
                match.Contact.Suffix == contact.Suffix ? match : null;
        }

        private List<ZoomContactMatch> UpdatePresence(List<Contact> contacts, List<ZoomContactMatch> matches,
            Func<Contact, bool> isRenamed)
        {
            var nextPresence = new Dictionary<Guid, ContactPresence>();
            var targets = matches.Where(match => match.Target != null).ToDictionary(match => match.Contact.Id);
            var observed = new HashSet<Guid>(matches.SelectMany(match => match.Candidates).Select(contact => contact.Id));
            var readyToRename = new List<ZoomContactMatch>();
            foreach (Contact contact in contacts)
            {
                if (isRenamed(contact))
                {
                    nextPresence[contact.Id] = ContactPresence.Renamed;
                    continue;
                }

                ZoomContactMatch match;
                if (targets.TryGetValue(contact.Id, out match))
                {
                    nextPresence[contact.Id] = ContactPresence.Pending;
                    readyToRename.Add(match);
                }
                else if (observed.Contains(contact.Id))
                    nextPresence[contact.Id] = ContactPresence.Online;
            }

            presence = nextPresence;
            return readyToRename;
        }
    }

    internal sealed class ConfirmedName
    {
        internal readonly Contact Contact;
        internal readonly IntPtr Meeting;
        internal readonly string DisplayId;

        internal ConfirmedName(Contact contact, IntPtr meeting, string displayId)
        {
            Contact = contact;
            Meeting = meeting;
            DisplayId = displayId;
        }
    }
}
