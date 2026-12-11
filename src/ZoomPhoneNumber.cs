using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace ZoomHelper
{
    internal sealed class ZoomPhoneNumber
    {
        private static readonly Regex PhoneLabel = new Regex(
            @"^(?<label>(?:phone(?: user| number)?|caller|dial-in|telefon(?:teilnehmer|nummer)?)\b[\s:–-]*)?" +
            @"(?<number>\+?\(?[0-9*xX•●][0-9*xX•● ().-]*)(?:\s*(?<annotation>\((?:phone(?: user)?|telefon)\)))?$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex PhoneAtEndOfFieldLabel = new Regex(
            @"(?:^|[\s:])(?<phone>\+?\(?[0-9*xX•●][0-9*xX•● ().-]*)$",
            RegexOptions.CultureInvariant);

        internal readonly string Value;
        internal readonly string Display;
        internal readonly string Suffix;
        internal bool IsComplete { get { return Value.Length >= 7 && !Value.Contains("*"); } }

        private ZoomPhoneNumber(string value, string display, string suffix)
        {
            Value = value;
            Display = display;
            Suffix = suffix;
        }

        internal static ZoomPhoneNumber Read(string label)
        {
            return Read(label, false);
        }

        private static ZoomPhoneNumber Read(string label, bool isRenameField)
        {
            if (string.IsNullOrWhiteSpace(label))
                return null;

            // Zoom can append microphone and video state to the accessible row name.
            string[] parts = label.Split(new[] { ',', '\r', '\n' }, 2);
            Match match = PhoneLabel.Match(parts[0].Trim());
            if (!match.Success)
                return null;

            string display = match.Groups["number"].Value.Trim();
            string compact = new string(display.Where(character =>
                PhoneSuffix.IsDigit(character) || "*xX•●".Contains(character)).Select(character =>
                PhoneSuffix.IsDigit(character) ? character : '*').ToArray());
            bool identifiedAsPhone = isRenameField || match.Groups["label"].Success || match.Groups["annotation"].Success ||
                (parts.Length == 2 && Regex.IsMatch(parts[1], @"^\s*dial-in\b", RegexOptions.IgnoreCase));
            if (!identifiedAsPhone && compact.Length < 7 && !compact.Contains("*"))
                return null;

            string suffix = PhoneSuffix.ReadVisible(compact);
            return suffix == null ? null : new ZoomPhoneNumber(compact, display, suffix);
        }

        internal static string EnteredNameLabel(string label, string name)
        {
            label = (label ?? "").Trim();
            Match original = PhoneAtEndOfFieldLabel.Match(label);
            if (!original.Success)
                return null;

            string expected = label.Substring(0, original.Groups["phone"].Index) + name;
            return expected == label ? null : expected;
        }

        internal static ZoomPhoneNumber FromRenameField(string value, string label)
        {
            if (!string.IsNullOrWhiteSpace(value))
                return Read(value, true);

            // This Zoom dialog exposes the prefilled number in the Edit label even though ValuePattern is empty.
            Match match = PhoneAtEndOfFieldLabel.Match((label ?? "").Trim());
            return match.Success ? Read(match.Groups["phone"].Value, true) : null;
        }

        internal static bool MatchesRenameField(ZoomPhoneNumber expected, ZoomPhoneNumber actual, string contactSuffix = null)
        {
            if (actual == null || contactSuffix != null && !PhoneSuffix.AreCompatible(contactSuffix, actual.Suffix))
                return false;
            if (expected.Value == actual.Value)
                return true;
            if (PhoneSuffix.IsValid(expected.Value))
                return actual.Value.Length >= expected.Value.Length &&
                    actual.Suffix.EndsWith(expected.Value, StringComparison.Ordinal);

            return MatchesMaskedNumber(expected.Value, actual.Value);
        }

        private static bool MatchesMaskedNumber(string expected, string actual)
        {
            // Zoom may show the full number in the dialog while masking the middle digits in the list.
            int mask = expected.IndexOf('*');
            int lastMask = expected.LastIndexOf('*');
            if (mask < 0 || lastMask - mask + 1 != expected.Count(character => character == '*') || actual.Contains("*"))
                return false;
            string prefix = expected.Substring(0, mask);
            string suffix = expected.Substring(lastMask + 1);
            return actual.Length > prefix.Length + suffix.Length && actual.StartsWith(prefix, StringComparison.Ordinal) &&
                actual.EndsWith(suffix, StringComparison.Ordinal);
        }
    }
}
