using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;

namespace ZoomHelper
{
    internal static class Localize
    {
        private static readonly Dictionary<string, Lazy<Dictionary<string, string>>> Catalogs =
            new Dictionary<string, Lazy<Dictionary<string, string>>>(StringComparer.Ordinal)
            {
                { "en", new Lazy<Dictionary<string, string>>(() => Load("en.po")) },
                { "de", new Lazy<Dictionary<string, string>>(() => Load("de.po")) },
                { "ru", new Lazy<Dictionary<string, string>>(() => Load("ru.po")) },
                { "uk", new Lazy<Dictionary<string, string>>(() => Load("uk.po")) },
                { "es", new Lazy<Dictionary<string, string>>(() => Load("es.po")) }
            };
        private static readonly string DefaultLanguage = ResolveLanguage(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, "en");
        private static volatile Dictionary<string, string> translations;
        private static ResourceDictionary localizedResources;

        internal static string Language { get; private set; }

        internal static string Get(string key)
        {
            var catalog = translations;
            string translation;
            return catalog != null && catalog.TryGetValue(key, out translation) ? translation : Catalogs["en"].Value[key];
        }

        internal static string Format(string key, params object[] values)
        {
            return string.Format(CultureInfo.GetCultureInfo(Language ?? DefaultLanguage), Get(key), values);
        }

        internal static bool SetLanguage(string language, ResourceDictionary resources)
        {
            string selected = ResolveLanguage(language, DefaultLanguage);
            int index = resources.MergedDictionaries.IndexOf(localizedResources);
            if (selected == Language && index >= 0)
                return false;

            translations = Catalogs[selected].Value;
            Language = selected;
            var culture = CultureInfo.GetCultureInfo(selected);
            CultureInfo.DefaultThreadCurrentUICulture = culture;
            Thread.CurrentThread.CurrentUICulture = culture;

            localizedResources = new ResourceDictionary();
            foreach (string key in Catalogs["en"].Value.Keys)
                localizedResources.Add("Loc." + key, Get(key));
            if (index >= 0)
                resources.MergedDictionaries[index] = localizedResources;
            else
                resources.MergedDictionaries.Add(localizedResources);
            return true;
        }

        private static string ResolveLanguage(string language, string fallback)
        {
            return language != null && Catalogs.ContainsKey(language) ? language : fallback;
        }

        private static Dictionary<string, string> Load(string catalog)
        {
            using (var stream = typeof(Localize).Assembly.GetManifestResourceStream(catalog))
            {
                if (stream == null)
                    throw new InvalidOperationException("The PO catalog is missing: " + catalog);
                using (var reader = new StreamReader(stream))
                    return ReadCatalog(reader);
            }
        }

        internal static Dictionary<string, string> ReadCatalog(TextReader reader)
        {
            var messages = new Dictionary<string, string>(StringComparer.Ordinal);
            var entry = new Dictionary<string, string>(StringComparer.Ordinal);
            string field = null;
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                line = line.Trim();
                if (line.Length == 0)
                {
                    AddEntry(messages, entry);
                    field = null;
                    continue;
                }
                if (line[0] == '#')
                    continue;

                if (line[0] == '"')
                {
                    if (field == null)
                        throw new FormatException("Unexpected continuation in the PO catalog.");
                    entry[field] += Unquote(line);
                    continue;
                }

                int separator = line.IndexOf(' ');
                field = separator < 0 ? line : line.Substring(0, separator);
                if (field != "msgctxt" && field != "msgid" && field != "msgstr")
                    throw new FormatException("Unsupported PO field: " + field);
                if (field == "msgctxt" || field == "msgid" && entry.ContainsKey("msgid"))
                    AddEntry(messages, entry);

                entry.Add(field, Unquote(line.Substring(separator + 1).Trim()));
            }

            AddEntry(messages, entry);
            return messages;
        }

        private static void AddEntry(Dictionary<string, string> messages, Dictionary<string, string> entry)
        {
            string key;
            if (entry.TryGetValue("msgctxt", out key))
            {
                string translation = entry["msgstr"];
                messages.Add(key, translation.Length == 0 ? entry["msgid"] : translation);
            }
            entry.Clear();
        }

        private static string Unquote(string value)
        {
            if (value.Length < 2 || value[0] != '"' || value[value.Length - 1] != '"')
                throw new FormatException("Expected a quoted string in the PO catalog.");
            return Regex.Unescape(value.Substring(1, value.Length - 2));
        }
    }
}