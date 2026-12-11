using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;

namespace ZoomHelper
{
    internal sealed class ZoomContactMatch
    {
        public string Suffix { get; private set; }
        public string Description { get; set; }
        internal readonly string ConflictKey;
        internal readonly IReadOnlyList<Contact> Candidates;
        internal readonly IReadOnlyList<ZoomParticipant> Participants;
        internal readonly Contact Contact;
        internal ZoomParticipant Target;

        private ZoomContactMatch(string suffix, List<Contact> candidates, List<ZoomParticipant> participants, bool allowsRename,
            bool hasCompetingCaller)
        {
            Suffix = suffix;
            Candidates = candidates;
            Participants = participants;

            if (participants.Count > 1 || hasCompetingCaller)
                ConflictKey = "MultiplePhoneMatches";
            else if (candidates.Count > 1)
                ConflictKey = "MultipleContactMatches";
            else if (candidates.Count == 0)
                ConflictKey = "NoContactMatch";
            else if (!allowsRename)
                ConflictKey = "PartialParticipantList";
            else
            {
                Contact = candidates[0];
                Target = participants[0];
            }

            string names = string.Join(" · ", candidates.Select(contact => contact.Name));
            Description = ConflictKey == null ? names : Localize.Get(ConflictKey);
            if (ConflictKey != null && names.Length != 0)
                Description += "\n" + names;
        }

        internal static List<ZoomContactMatch> Build(ZoomParticipantScan scan, IEnumerable<Contact> contacts)
        {
            var byLastThree = contacts.ToLookup(contact => PhoneSuffix.LastDigits(contact.Suffix, PhoneSuffix.MinimumLength));
            var groups = scan.Participants.GroupBy(row => row.Suffix).OrderBy(group => group.Key)
                .Select(group => new
                {
                    Suffix = group.Key,
                    Participants = group.ToList(),
                    Candidates = byLastThree[PhoneSuffix.LastDigits(group.Key, PhoneSuffix.MinimumLength)]
                        .Where(contact => PhoneSuffix.AreCompatible(contact.Suffix, group.Key)).ToList()
                }).ToList();

            // A shorter visible suffix can make otherwise separate rows compete for one contact.
            var competingContacts = new HashSet<Guid>(groups.SelectMany(group => group.Candidates)
                .GroupBy(contact => contact.Id).Where(group => group.Skip(1).Any()).Select(group => group.Key));
            return groups.Select(group => new ZoomContactMatch(group.Suffix, group.Candidates, group.Participants,
                scan.AllowsRename, group.Candidates.Any(contact => competingContacts.Contains(contact.Id)))).ToList();
        }
    }

    internal sealed class ZoomConflictRow : INotifyPropertyChanged
    {
        public string Number { get { return (RevealedNumber ?? Participant.Number).Display; } }
        public event PropertyChangedEventHandler PropertyChanged;
        internal ZoomPhoneNumber RevealedNumber { get; private set; }
        internal bool CanReadNumber { get { return CanAssign && !Participant.Number.IsComplete; } }
        public string Description { get; private set; }
        internal readonly ZoomParticipant Participant;
        internal readonly IReadOnlyList<Contact> Candidates;
        internal readonly bool CanAssign;

        private ZoomConflictRow(ZoomParticipant participant, IReadOnlyList<Contact> candidates, string description, bool canAssign)
        {
            Participant = participant;
            Candidates = candidates;
            Description = description;
            CanAssign = canAssign;
        }

        internal void ShowVerifiedNumber(ZoomPhoneNumber number)
        {
            RevealedNumber = number;
            var changed = PropertyChanged;
            if (changed != null)
                changed(this, new PropertyChangedEventArgs("Number"));
        }

        internal static List<ZoomConflictRow> Build(IEnumerable<ZoomContactMatch> matches, List<Contact> contacts,
            bool allowsRename, Func<Contact, bool> alreadyRenamed)
        {
            var rows = new List<ZoomConflictRow>();
            foreach (ZoomContactMatch match in matches)
            {
                string conflictKey = match.ConflictKey;
                if (match.Contact != null && alreadyRenamed(match.Contact))
                    conflictKey = "ContactAlreadyConfirmed";
                if (conflictKey == null)
                    continue;

                var candidates = match.Candidates.Count == 0 ? contacts : match.Candidates;
                foreach (var group in match.Participants.GroupBy(participant => participant.Phone))
                {
                    ZoomParticipant participant = group.First();
                    bool distinctNumber = group.Count() == 1;
                    string descriptionKey = !distinctNumber ? "DuplicateVisibleNumber" :
                        !allowsRename ? "PartialParticipantList" : conflictKey;
                    bool canAssign = allowsRename && distinctNumber && participant.Owner != 0 && candidates.Count != 0;
                    rows.Add(new ZoomConflictRow(participant, candidates, Localize.Get(descriptionKey), canAssign));
                }
            }
            return rows;
        }
    }
}
