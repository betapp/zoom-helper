using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;

namespace ZoomHelper
{
    [DataContract]
    internal sealed class ProfileSettings
    {
        internal ProfileSettings() : this(new List<Contact>(), 649, 810) { }

        internal ProfileSettings(List<Contact> contacts, double width, double height)
        {
            Contacts = contacts;
            Width = width;
            Height = height;
        }

        internal List<Contact> Contacts { get; private set; }

        [DataMember(Name = "contacts", Order = 0)]
        private List<StoredContact> JsonContacts
        {
            get
            {
                return Contacts.Select(contact => new StoredContact { Suffix = contact.Suffix, Name = contact.Name }).ToList();
            }
            set
            {
                Contacts = StoredContact.ToContacts(value);
                NeedsContactUpgrade = value != null && value.Any(contact => contact != null && contact.UsesLegacyFields);
            }
        }

        [DataMember(Name = "width", Order = 1)]
        internal double Width { get; private set; }

        [DataMember(Name = "height", Order = 2)]
        internal double Height { get; private set; }

        [DataMember(Name = "name", Order = 3, EmitDefaultValue = false)]
        internal string Name { get; set; }

        [DataMember(Name = "language", Order = 4, EmitDefaultValue = false)]
        internal string Language { get; set; }

        [DataMember(Name = "autopilot", Order = 5, EmitDefaultValue = false)]
        internal bool? Autopilot { get; set; }

        [DataMember(Name = "screenPulse", Order = 6, EmitDefaultValue = false)]
        internal bool? ScreenPulse { get; set; }

        internal bool NeedsUpgrade { get; private set; }
        internal bool NeedsContactUpgrade { get; private set; }

        [DataMember(Name = "kontakte", EmitDefaultValue = false)]
        private List<StoredContact> LegacyContacts
        {
            get { return null; }
            set
            {
                if (Contacts == null)
                    JsonContacts = value;
                NeedsUpgrade = true;
            }
        }

        [DataMember(Name = "fensterbreite", EmitDefaultValue = false)]
        private double LegacyWidth
        {
            get { return 0; }
            set
            {
                if (Width == 0)
                    Width = value;
                NeedsUpgrade = true;
            }
        }

        [DataMember(Name = "fensterhoehe", EmitDefaultValue = false)]
        private double LegacyHeight
        {
            get { return 0; }
            set
            {
                if (Height == 0)
                    Height = value;
                NeedsUpgrade = true;
            }
        }
    }

    [DataContract]
    internal sealed class StoredContact
    {
        [DataMember(Name = "suffix", Order = 0)]
        internal string Suffix { get; set; }

        [DataMember(Name = "name", Order = 1)]
        internal string Name { get; set; }

        [DataMember(Name = "first", EmitDefaultValue = false)]
        private string First { get; set; }

        [DataMember(Name = "last", EmitDefaultValue = false)]
        private string Last { get; set; }

        [DataMember(Name = "vorname", EmitDefaultValue = false)]
        private string LegacyFirst { get; set; }

        [DataMember(Name = "nachname", EmitDefaultValue = false)]
        private string LegacyLast { get; set; }

        [DataMember(Name = "endziffern", EmitDefaultValue = false)]
        private string LegacySuffix { get; set; }

        internal bool UsesLegacyFields
        {
            get { return First != null || Last != null || LegacyFirst != null || LegacyLast != null || LegacySuffix != null; }
        }

        internal static List<Contact> ToContacts(List<StoredContact> stored)
        {
            return stored == null ? null : stored.Select(contact => contact == null ? null : contact.ToContact()).ToList();
        }

        private Contact ToContact()
        {
            string name = (Name ?? "").Trim();
            if (name.Length == 0)
            {
                string first = (First ?? LegacyFirst ?? "").Trim();
                string last = (Last ?? LegacyLast ?? "").Trim();
                name = (first + " " + last).Trim();
            }
            return new Contact(Suffix ?? LegacySuffix, name);
        }
    }
}
