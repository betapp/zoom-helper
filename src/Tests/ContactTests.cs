using System.Linq;

namespace ZoomHelper.Tests
{
    internal static class ContactTests
    {
        internal static void Run()
        {
            TestRunner.Run("Phone suffixes support four ASCII digits and legacy three-digit contacts", PhoneSuffixes);
            TestRunner.Run("Contact search combines names and suffixes", Search);
            TestRunner.Run("Contacts are sorted by surname, full name, then suffix", Sort);
        }

        private static void PhoneSuffixes()
        {
            Assert.True(PhoneSuffix.IsValid("007"), "Leading zeroes are valid.");
            Assert.True(PhoneSuffix.IsValid("0007"), "Four digits retain leading zeroes.");
            string[] invalid = { null, "", "07", "00007", "12X", " 07", "１２３" };
            Assert.True(invalid.All(value => !PhoneSuffix.IsValid(value)), "Invalid suffixes must be rejected.");
        }

        private static void Search()
        {
            var maria = new Contact("007", "Maria Müller");
            var erik = new Contact("007", "Erik Müller");
            var lisa = new Contact("070", "Lísa Groß");
            var contacts = new[] { maria, erik, lisa };

            Assert.Sequence(new[] { maria }, ContactSearch.Find(contacts, "07  MARIA\tmueller"), "Mixed name and digit terms.");
            Assert.Sequence(new[] { erik, maria }, ContactSearch.Find(contacts, "muller 00"), "Accents and a shared suffix.");
            Assert.Sequence(new[] { lisa }, ContactSearch.Find(contacts, "lisa gross 70"), "Accents and sharp s.");
            Assert.Equal(0, ContactSearch.Find(contacts, "007 070").Count, "Each search term must match.");
        }

        private static void Sort()
        {
            var zimmer = new Contact("003", "Ada Zimmer");
            var adler = new Contact("019", "Zoe Adler");
            var first = new Contact("002", "Eva Müller");
            var second = new Contact("010", "Eva Müller");
            var third = new Contact("001", "Lena Müller");
            Assert.Sequence(new[] { adler, first, second, third, zimmer },
                ContactSearch.Find(new[] { second, zimmer, third, first, adler }, "  "),
                "Surname comes first; suffix breaks duplicate-name ties.");
        }
    }
}
