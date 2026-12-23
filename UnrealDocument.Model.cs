using System;
using System.Collections.Generic;

namespace TranslationEditor
{
    // Model helpers of UnrealDocument: normalization and cloning of InternalFormat,
    // plus record/translation access shared by queries, editing and storage.
    public sealed partial class UnrealDocument
    {
        private static void ValidateCultureLocked(InternalFormat data, string culture)
        {
            if (string.IsNullOrEmpty(culture) || !IsKnownCulture(data, culture))
                throw new DocumentException(DocumentErrorCode.UnknownCulture, "Unknown culture: " + culture);
        }

        private static RecordEntry ResolveEntryLocked(DocumentState current, RecordReference reference)
        {
            if (reference == null)
                throw new DocumentException(DocumentErrorCode.InvalidReference, "Record reference is required.");
            return FindEntryLocked(current, reference);
        }

        private static bool ApplyTranslationLocked(RecordEntry entry, string culture, string text)
        {
            string oldText = ReadTranslation(entry.Record, culture);
            if (string.Equals(oldText, text, StringComparison.Ordinal))
                return false;

            WriteTranslation(entry.Record, culture, text);
            return true;
        }

        private static bool IsKnownCulture(InternalFormat data, string culture)
        {
            if (string.IsNullOrEmpty(culture))
                return false;
            if (string.Equals(data.NativeCulture, culture, StringComparison.Ordinal))
                return true;
            return data.Cultures.Contains(culture);
        }

        private static string ReadTranslation(InternalRecord record, string culture)
        {
            if (record == null || record.Translations == null || string.IsNullOrEmpty(culture))
                return "";

            foreach (InternalText text in record.Translations)
            {
                if (text != null && string.Equals(text.Culture, culture, StringComparison.Ordinal))
                    return text.Text ?? "";
            }
            return "";
        }

        private static void WriteTranslation(InternalRecord record, string culture, string value)
        {
            if (record.Translations == null)
                record.Translations = new List<InternalText>();

            foreach (InternalText text in record.Translations)
            {
                if (text != null && string.Equals(text.Culture, culture, StringComparison.Ordinal))
                {
                    text.Text = value ?? "";
                    return;
                }
            }

            record.Translations.Add(new InternalText { Culture = culture, Text = value ?? "" });
        }

        private static DocumentState BuildState(InternalFormat data)
        {
            if (data == null)
                throw new DocumentException(DocumentErrorCode.InvalidDocument, "Documents data is empty.");

            Normalize(data);

            var entries = new List<RecordEntry>();
            var index = new Dictionary<RecordReference, RecordEntry>();
            foreach (InternalNamespace ns in data.Namespaces)
            {
                foreach (InternalRecord record in ns.Children)
                {
                    var reference = new RecordReference(ns.Name, record.Key);
                    if (index.ContainsKey(reference))
                        throw new DocumentException(DocumentErrorCode.InvalidDocument,
                            "Duplicate localization key: " + reference);

                    var entry = new RecordEntry
                    {
                        Ordinal = entries.Count,
                        Record = record,
                        Reference = reference
                    };
                    entries.Add(entry);
                    index.Add(reference, entry);
                }
            }

            return new DocumentState
            {
                Data = data,
                Entries = entries,
                Index = index
            };
        }

        private static void Normalize(InternalFormat data)
        {
            if (data.Namespaces == null)
                data.Namespaces = new List<InternalNamespace>();
            if (data.Cultures == null)
                data.Cultures = new List<string>();
            if (data.NativeCulture == null)
                data.NativeCulture = "";
            if (data.NativeLocRes == null)
                data.NativeLocRes = "";
            data.Namespaces.RemoveAll(ns => ns == null);

            var cultures = new List<string>();
            foreach (string culture in data.Cultures)
            {
                if (!string.IsNullOrEmpty(culture) && !cultures.Contains(culture))
                    cultures.Add(culture);
            }
            data.Cultures = cultures;

            var requiredCultures = new List<string>(cultures);
            if (!string.IsNullOrEmpty(data.NativeCulture) && !requiredCultures.Contains(data.NativeCulture))
                requiredCultures.Add(data.NativeCulture);

            foreach (InternalNamespace ns in data.Namespaces)
            {
                ns.Name = ns.Name ?? "";
                if (ns.Children == null)
                    ns.Children = new List<InternalRecord>();
                ns.Children.RemoveAll(r => r == null);

                foreach (InternalRecord record in ns.Children)
                {
                    record.Source = record.Source ?? "";
                    record.Key = record.Key ?? "";
                    record.Path = record.Path ?? "";
                    if (record.Translations == null)
                        record.Translations = new List<InternalText>();
                    record.Translations.RemoveAll(t => t == null);

                    foreach (InternalText translation in record.Translations)
                    {
                        translation.Culture = translation.Culture ?? "";
                        translation.Text = translation.Text ?? "";
                    }

                    foreach (string culture in requiredCultures)
                    {
                        bool exists = false;
                        foreach (InternalText translation in record.Translations)
                        {
                            if (string.Equals(translation.Culture, culture, StringComparison.Ordinal))
                            {
                                exists = true;
                                break;
                            }
                        }
                        if (!exists)
                            record.Translations.Add(new InternalText { Culture = culture, Text = "" });
                    }
                }
            }
        }

        private static InternalFormat CloneFormat(InternalFormat data)
        {
            var clone = new InternalFormat
            {
                NativeCulture = data.NativeCulture,
                NativeLocRes = data.NativeLocRes,
                Cultures = new List<string>(data.Cultures),
                Namespaces = new List<InternalNamespace>()
            };

            foreach (InternalNamespace ns in data.Namespaces)
            {
                var nsClone = new InternalNamespace
                {
                    Name = ns.Name,
                    Children = new List<InternalRecord>()
                };
                foreach (InternalRecord record in ns.Children)
                {
                    var recordClone = new InternalRecord
                    {
                        Source = record.Source,
                        Key = record.Key,
                        Path = record.Path,
                        Translations = new List<InternalText>()
                    };
                    foreach (InternalText text in record.Translations)
                    {
                        recordClone.Translations.Add(new InternalText
                        {
                            Culture = text.Culture,
                            Text = text.Text
                        });
                    }
                    nsClone.Children.Add(recordClone);
                }
                clone.Namespaces.Add(nsClone);
            }

            return clone;
        }
    }
}
