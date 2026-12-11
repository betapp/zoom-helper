using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace ZoomHelper
{
    internal sealed class Contact
    {
        internal readonly Guid Id;
        public string Suffix { get; private set; }
        public string Name { get; private set; }

        internal Contact(string suffix, string name, Guid? id = null)
        {
            Suffix = suffix;
            Name = name;
            Id = id ?? Guid.NewGuid();
        }
    }

    internal static class PhoneSuffix
    {
        internal const int MinimumLength = 3;
        internal const int PreferredLength = 4;

        internal static bool IsDigit(char value)
        {
            return value >= '0' && value <= '9';
        }

        internal static bool IsValid(string value)
        {
            return value != null && (value.Length == MinimumLength || value.Length == PreferredLength) &&
                value.All(IsDigit);
        }

        internal static string LastDigits(string value, int length)
        {
            return value.Substring(value.Length - length);
        }

        internal static string ReadVisible(string value)
        {
            if (value.Length < MinimumLength)
                return null;

            string shortSuffix = LastDigits(value, MinimumLength);
            if (!shortSuffix.All(IsDigit))
                return null;

            return value.Length >= PreferredLength && IsDigit(value[value.Length - PreferredLength])
                ? LastDigits(value, PreferredLength) : shortSuffix;
        }

        internal static bool AreCompatible(string first, string second)
        {
            return first.Length > second.Length ? first.EndsWith(second, StringComparison.Ordinal)
                : second.EndsWith(first, StringComparison.Ordinal);
        }
    }

    internal static class ContactSearch
    {
        private static readonly StringComparer NameOrder =
            StringComparer.Create(CultureInfo.GetCultureInfo("de-DE"), true);

        internal static List<Contact> Find(IEnumerable<Contact> contacts, string query)
        {
            var suffixTerms = new List<string>();
            var nameTerms = new List<string>();
            foreach (string term in query.Split((char[])null, StringSplitOptions.RemoveEmptyEntries))
            {
                if (term.All(PhoneSuffix.IsDigit))
                    suffixTerms.Add(term);
                else
                    nameTerms.Add(Fold(term));
            }

            if (suffixTerms.Count > 0)
                contacts = contacts.Where(contact => suffixTerms.All(contact.Suffix.Contains));
            if (nameTerms.Count > 0)
                contacts = contacts.Where(contact => MatchesName(contact.Name, nameTerms));

            return contacts.OrderBy(contact => LastWord(contact.Name), NameOrder)
                .ThenBy(contact => contact.Name, NameOrder)
                .ThenBy(contact => contact.Suffix, StringComparer.Ordinal)
                .ToList();
        }

        private static string LastWord(string name)
        {
            int start = name.Length;
            while (start > 0 && !char.IsWhiteSpace(name[start - 1]))
                start--;
            return name.Substring(start);
        }

        private static bool MatchesName(string name, List<string> terms)
        {
            string folded = Fold(name);
            if (terms.All(term => term.Length > 0 && folded.Contains(term)))
                return true;

            string german = Fold(name.ToLowerInvariant().Replace("ä", "ae").Replace("ö", "oe").Replace("ü", "ue"));
            return terms.All(term => term.Length > 0 && (folded.Contains(term) || german.Contains(term)));
        }

        private static string Fold(string value)
        {
            string normalized = value.ToLowerInvariant().Replace("ß", "ss").Normalize(NormalizationForm.FormD);
            return new string(normalized.Where(c => CharUnicodeInfo.GetUnicodeCategory(c) !=
                UnicodeCategory.NonSpacingMark).ToArray());
        }
    }

}
