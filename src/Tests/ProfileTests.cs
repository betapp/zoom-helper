using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;

namespace ZoomHelper.Tests
{
    internal static class ProfileTests
    {
        internal static void Run()
        {
            TestRunner.Run("Profiles start empty and preserve contacts and options across reopen", RoundTrip);
            TestRunner.Run("Old profile JSON and global preferences migrate once", LegacyMigration);
            TestRunner.Run("Profile collisions and malformed files preserve prior data", FileErrors);
            TestRunner.Run("An interrupted atomic write keeps the original file", InterruptedWrite);
        }

        private static void RoundTrip()
        {
            using (var folder = new TestFolder())
            {
                var store = new ContactStore(folder.Path);
                Assert.Equal(0, store.Initialize().Count, "First run starts with no profiles.");
                store.Create("Blue Team", new ProfileSettings { Language = "uk" });
                store.Create("Other", new ProfileSettings { Language = "de" });
                Assert.Equal(0, store.Load("Blue Team").Contacts.Count, "A new profile has no sample contacts.");
                Assert.True(File.Exists(folder.File("profile - blue team.json")), "The file name uses lowercase.");

                var contacts = new List<Contact>
                {
                    new Contact("007", "Ada Zimmer"), new Contact("007", "Zoe Adler"), new Contact("0007", "Eva Bauer")
                };
                store.Save("Blue Team", new ProfileSettings(contacts, 700, 900) {
                    Language = "es", Autopilot = true, ScreenPulse = false
                });
                store.Rename("Blue Team", "Night Team");
                store = new ContactStore(folder.Path);
                var reopened = store.Load("Night Team");
                Assert.Equal("es", reopened.Language, "Language belongs to the profile.");
                Assert.Equal((bool?)true, reopened.Autopilot, "Autopilot persists.");
                Assert.Equal((bool?)false, reopened.ScreenPulse, "Pulse persists independently.");
                Assert.Equal(700d, reopened.Width, "Window width persists.");
                Assert.Equal(900d, reopened.Height, "Window height persists.");
                Assert.Equal(3, reopened.Contacts.Count, "Legacy and four-digit entries can coexist with duplicate suffixes.");
                Assert.Equal("0007", reopened.Contacts[2].Suffix, "Four-digit leading zeroes survive serialization.");
                Assert.Equal("007", reopened.Contacts[0].Suffix, "Leading zeroes survive serialization.");
                Assert.Equal("Ada Zimmer", reopened.Contacts[0].Name, "Contact name survives serialization.");
                Assert.Equal("de", store.Load("Other").Language, "Other profile keeps its language.");
                Assert.Equal((bool?)null, store.Load("Other").Autopilot, "Other profile keeps its default options.");
                store.Delete("Night Team");
                Assert.Sequence(new[] { "Other" }, store.Profiles(), "Deleting one profile keeps the other.");
            }
        }

        private static void LegacyMigration()
        {
            using (var folder = new TestFolder())
            {
                File.WriteAllText(folder.File("Profil - Standard.json"),
                    "{\"kontakte\":[{\"endziffern\":\"007\",\"vorname\":\"Ada\",\"nachname\":\"Zimmer\"}],\"fensterbreite\":649,\"fensterhoehe\":810,\"autopilot\":false}");
                File.WriteAllText(folder.File("profile - other.json"), "{\"contacts\":[],\"width\":649,\"height\":810}");
                File.WriteAllText(folder.File("settings.json"), "{\"autopilot\":true,\"screenPulse\":false}");
                File.WriteAllText(folder.File("active-profile.json"), "\"Standard\"");

                var store = new ContactStore(folder.Path);
                Assert.Sequence(new[] { "other", "Standard" }, store.Initialize(), "Recognize and upgrade old file names.");
                ProfileSettings profile = store.Load("Standard");
                Assert.Equal("Ada Zimmer", profile.Contacts[0].Name, "Combine given name and surname.");
                Assert.Equal("007", profile.Contacts[0].Suffix, "Legacy zero-prefixed suffix survives.");
                Assert.Equal((bool?)false, profile.Autopilot, "Existing profile setting takes precedence.");
                Assert.Equal((bool?)false, profile.ScreenPulse, "Import a missing setting into the selected profile.");
                Assert.Equal((bool?)null, store.Load("other").ScreenPulse, "Other profiles are unaffected.");
                Assert.True(!File.Exists(folder.File("settings.json")) && !File.Exists(folder.File("active-profile.json")),
                    "Retire legacy settings only after successful migration.");
                string upgraded = File.ReadAllText(folder.File("profile - standard.json"));
                Assert.True(upgraded.Contains("\"name\":\"Ada Zimmer\"") && !upgraded.Contains("\"vorname\""),
                    "Profile JSON uses the current contact schema.");
                store.Initialize();
                Assert.Equal((bool?)false, store.Load("Standard").ScreenPulse, "Migration is safe to repeat.");

                File.WriteAllText(folder.File("profile - old.json"),
                    "{\"contacts\":[{\"suffix\":\"016\",\"first\":\"Mia\",\"last\":\"Lehmann\"}],\"width\":649,\"height\":810}");
                Assert.Equal("Mia Lehmann", store.Load("old").Contacts[0].Name, "Read former English contact keys.");
            }
        }

        private static void FileErrors()
        {
            using (var folder = new TestFolder())
            {
                var store = new ContactStore(folder.Path);
                store.Create("First", new ProfileSettings { Language = "en" });
                store.Create("Second", new ProfileSettings { Language = "ru" });
                Assert.Throws<IOException>(() => store.Create("First", new ProfileSettings()), "Creating a duplicate must fail.");
                Assert.Throws<IOException>(() => store.Rename("First", "Second"), "Renaming into an existing profile must fail.");
                Assert.Equal("en", store.Load("First").Language, "A collision preserves the source.");
                Assert.Equal("ru", store.Load("Second").Language, "A collision preserves the destination.");
                File.WriteAllText(folder.File("profile - broken.json"), "{\"contacts\":[],\"width\":0}");
                Assert.Throws<SerializationException>(() => store.Load("broken"), "Reject incomplete settings.");
                Assert.Equal(0, Directory.GetFiles(folder.Path, "*.tmp").Length, "Failed writes clean up their temporary files.");
            }
        }

        private static void InterruptedWrite()
        {
            using (var folder = new TestFolder())
            {
                string path = folder.File("atomic.txt");
                File.WriteAllText(path, "old");
                Assert.Throws<IOException>(() => AtomicFile.Write(path, true, stream =>
                {
                    stream.WriteByte(42);
                    throw new IOException("Synthetic mid-write failure.");
                }), "Propagate the write failure.");
                Assert.Equal("old", File.ReadAllText(path), "Original contents survive a write failure.");
                Assert.Equal(0, Directory.GetFiles(folder.Path, "*.tmp").Length, "Partial temporary contents are removed.");
                AtomicFile.Write(path, true, stream => stream.WriteByte(65));
                Assert.Equal("A", File.ReadAllText(path), "A retry can replace the original.");
            }
        }
    }
}
