using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace ZoomHelper
{
    internal sealed class ContactStore
    {
        private const string Prefix = "profile - ";
        private const string OldPrefix = "Profil - ";
        private const int MaxNameLength = 60;
        private const string Extension = ".json";
        private static readonly DataContractJsonSerializer ProfileJson = new DataContractJsonSerializer(typeof(ProfileSettings));
        private static readonly DataContractJsonSerializer SelectionJson = new DataContractJsonSerializer(typeof(string));
        private readonly string directory;
        private static readonly DataContractJsonSerializer LegacySettingsJson =
            new DataContractJsonSerializer(typeof(LegacySettings));

        internal ContactStore(string directory)
        {
            this.directory = directory;
        }

        internal List<string> Initialize()
        {
            MigrateFileNames();

            var profiles = Profiles();
            MigrateLegacySettings(profiles);
            return profiles;
        }

        internal List<string> Profiles()
        {
            return ProfileFiles(Prefix)
                .Select(file => DisplayName(NameFromFile(file, Prefix), TryReadProfileFile(file)))
                .OrderBy(name => name, StringComparer.Create(CultureInfo.GetCultureInfo("de-DE"), true))
                .ToList();
        }

        private void MigrateFileNames()
        {
            foreach (string file in ProfileFiles(OldPrefix).Concat(ProfileFiles(Prefix)).ToList())
            {
                string prefix = Path.GetFileName(file).StartsWith(OldPrefix, StringComparison.OrdinalIgnoreCase) ? OldPrefix : Prefix;
                string stem = NameFromFile(file, prefix);
                if (string.Equals(file, ProfilePath(stem), StringComparison.Ordinal))
                    continue;

                ProfileSettings settings = TryReadProfileFile(file);
                string name = DisplayName(stem, settings);
                MoveProfile(file, AvailableName(file, name), settings);
            }
        }

        private IEnumerable<string> ProfileFiles(string prefix)
        {
            return Directory.EnumerateFiles(directory, prefix + "*" + Extension)
                .Where(file => IsProfileName(NameFromFile(file, prefix)));
        }

        private static string NameFromFile(string path, string prefix)
        {
            string file = Path.GetFileName(path);
            if (!file.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
                !file.EndsWith(Extension, StringComparison.OrdinalIgnoreCase))
                return null;

            return file.Substring(prefix.Length, file.Length - prefix.Length - Extension.Length);
        }

        private string AvailableName(string source, string baseName)
        {
            string name = baseName;
            for (int index = 2; !string.Equals(source, ProfilePath(name), StringComparison.OrdinalIgnoreCase) &&
                 File.Exists(ProfilePath(name)); index++)
            {
                string suffix = " (" + index + ")";
                name = baseName.Substring(0, Math.Min(baseName.Length, MaxNameLength - suffix.Length)).TrimEnd() + suffix;
            }
            return name;
        }

        private static string DisplayName(string stem, ProfileSettings settings)
        {
            string stored = settings == null ? null : settings.Name;
            return string.Equals(stored, stem, StringComparison.OrdinalIgnoreCase) ? stored : stem;
        }

        internal static bool IsProfileName(string name)
        {
            return !string.IsNullOrWhiteSpace(name) && name.Length <= MaxNameLength &&
                name == name.Trim() && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
        }

        private void MigrateLegacySettings(List<string> profiles)
        {
            string path = Path.Combine(directory, "settings.json");
            string selection = Path.Combine(directory, "active-profile.json");
            string oldSelection = Path.Combine(directory, "Aktives-Profil.json");
            try
            {
                LegacySettings legacy = null;
                if (File.Exists(path))
                {
                    using (var stream = File.OpenRead(path))
                        legacy = (LegacySettings)LegacySettingsJson.ReadObject(stream);
                }
                if (legacy != null && (legacy.Autopilot.HasValue || legacy.ScreenPulse.HasValue))
                {
                    string selected = legacy.ActiveProfile;
                    if (string.IsNullOrEmpty(selected))
                        selected = ReadLegacySelection(selection) ?? ReadLegacySelection(oldSelection);

                    string name = profiles.Find(profile => string.Equals(profile, selected, StringComparison.OrdinalIgnoreCase));
                    if (name == null && string.IsNullOrEmpty(selected) && profiles.Count == 1)
                        name = profiles[0];
                    if (name != null)
                    {
                        ProfileSettings profile = Load(name);
                        bool? autopilot = profile.Autopilot ?? legacy.Autopilot;
                        bool? pulse = profile.ScreenPulse ?? legacy.ScreenPulse;
                        if (autopilot != profile.Autopilot || pulse != profile.ScreenPulse)
                        {
                            profile.Autopilot = autopilot;
                            profile.ScreenPulse = pulse;
                            Save(name, profile);
                        }
                    }
                }
            }
            catch (SerializationException) { return; }
            catch (IOException) { return; }
            catch (UnauthorizedAccessException) { return; }

            AtomicFile.TryDelete(path);
            AtomicFile.TryDelete(selection);
            AtomicFile.TryDelete(oldSelection);
        }

        private static string ReadLegacySelection(string path)
        {
            try
            {
                using (var stream = File.OpenRead(path))
                    return (string)SelectionJson.ReadObject(stream);
            }
            catch (FileNotFoundException) { return null; }
            catch (SerializationException) { return null; }
        }

        [DataContract]
        private sealed class LegacySettings
        {
            [DataMember(Name = "activeProfile")]
            internal string ActiveProfile { get; set; }

            [DataMember(Name = "autopilot")]
            internal bool? Autopilot { get; set; }

            [DataMember(Name = "screenPulse")]
            internal bool? ScreenPulse { get; set; }
        }

        internal ProfileSettings Load(string profile)
        {
            ProfileSettings settings = ReadProfile(profile);
            if (settings.NeedsUpgrade || settings.NeedsContactUpgrade)
                WriteProfileFile(ProfilePath(profile), true, settings);
            return settings;
        }

        private ProfileSettings ReadProfile(string profile)
        {
            return ReadProfileFile(ProfilePath(profile));
        }

        private static ProfileSettings TryReadProfileFile(string path)
        {
            try { return ReadProfileFile(path); }
            catch (SerializationException) { return null; }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        private static ProfileSettings ReadProfileFile(string path)
        {
            ProfileSettings settings;
            using (var stream = File.OpenRead(path))
                settings = (ProfileSettings)ProfileJson.ReadObject(stream);

            if (settings == null || !ValidContacts(settings.Contacts) ||
                !ValidDimension(settings.Width) || !ValidDimension(settings.Height))
            {
                throw new SerializationException(Localize.Format("InvalidProfileData", Path.GetFileName(path)));
            }

            return settings;
        }

        internal void Create(string profile, ProfileSettings settings)
        {
            WriteProfile(profile, settings, false);
        }

        internal void Save(string profile, ProfileSettings settings)
        {
            WriteProfile(profile, settings, true);
        }

        private void WriteProfile(string name, ProfileSettings settings, bool replace)
        {
            var stored = new ProfileSettings(settings.Contacts, settings.Width, settings.Height)
            {
                Name = StoredName(name),
                Language = settings.Language,
                Autopilot = settings.Autopilot,
                ScreenPulse = settings.ScreenPulse
            };
            WriteProfileFile(ProfilePath(name), replace, stored);
        }

        private static void WriteProfileFile(string path, bool replace, ProfileSettings settings)
        {
            AtomicFile.Write(path, replace, stream =>
            {
                using (var writer = JsonReaderWriterFactory.CreateJsonWriter(stream, Encoding.UTF8, false))
                    ProfileJson.WriteObject(writer, settings);
            });
        }

        private static string StoredName(string name)
        {
            return name == name.ToLowerInvariant() ? null : name;
        }

        internal void Rename(string previous, string current)
        {
            if (previous != current)
                MoveProfile(ProfilePath(previous), current, ReadProfile(previous));
        }

        private void MoveProfile(string before, string name, ProfileSettings settings)
        {
            string after = ProfilePath(name);
            bool moved = !string.Equals(before, after, StringComparison.Ordinal);
            if (moved)
                File.Move(before, after);

            if (settings == null || settings.Name == StoredName(name))
                return;

            try { Save(name, settings); }
            catch
            {
                if (moved)
                    File.Move(after, before);
                throw;
            }
        }

        internal void Delete(string profile)
        {
            File.Delete(ProfilePath(profile));
        }

        private string ProfilePath(string profile)
        {
            if (!IsProfileName(profile))
                throw new FormatException(Localize.Get("InvalidProfileName"));
            return Path.Combine(directory, Prefix + profile.ToLowerInvariant() + Extension);
        }

        private static bool ValidDimension(double value)
        {
            return value > 0 && !double.IsInfinity(value);
        }

        private static bool ValidContacts(List<Contact> contacts)
        {
            return contacts != null && contacts.All(contact => contact != null &&
                PhoneSuffix.IsValid(contact.Suffix) && !string.IsNullOrWhiteSpace(contact.Name));
        }
    }
}
