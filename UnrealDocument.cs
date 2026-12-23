using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace TranslationEditor
{

    /// <summary>
    /// Owns the currently loaded localization document and all operations on it.
    /// The class has no dependency on WinForms and can be used from background threads.
    /// </summary>
    public sealed partial class UnrealDocument
    {
        private sealed class RecordEntry
        {
            public int Ordinal;
            public InternalRecord Record;
            public RecordReference Reference;
        }

        private sealed class DocumentState
        {
            public InternalFormat Data;
            public List<RecordEntry> Entries;
            public Dictionary<RecordReference, RecordEntry> Index;
        }

        private sealed class PendingEdit
        {
            public RecordEntry Entry;
            public string Culture;
            public string Text;
        }

        // Lock order: ioLock is always acquired before sync (see UnrealDocument.Storage.cs).
        private readonly object sync = new object();
        private readonly object ioLock = new object();

        private DocumentState state;
        private string manifestPath;
        private bool dirty;
        private long revision;
        private long generation;

        public event EventHandler<DocumentChangedEventArgs> Changed;

        //
        // State
        //

        public bool HasDocument
        {
            get { lock (sync) return state != null; }
        }

        public bool IsDirty
        {
            get { lock (sync) return dirty; }
        }

        public string ManifestPath
        {
            get { lock (sync) return manifestPath; }
        }

        public long Revision
        {
            get { lock (sync) return revision; }
        }

        public long Generation
        {
            get { lock (sync) return generation; }
        }

        //
        // Information and queries
        //

        public DocumentInfo GetInfo()
        {
            lock (sync)
            {
                var info = new DocumentInfo
                {
                    HasDocument = state != null,
                    ManifestPath = manifestPath,
                    IsDirty = dirty,
                    Revision = revision,
                    Generation = generation,
                    NativeCulture = "",
                    NamespaceCount = 0,
                    RecordCount = 0,
                    Cultures = new List<CultureStatistics>()
                };

                if (state == null)
                    return info;

                InternalFormat data = state.Data;
                info.NativeCulture = data.NativeCulture ?? "";
                info.NamespaceCount = data.Namespaces.Count(ns => ns.Name.Length > 0 || ns.Children.Count > 0);
                info.RecordCount = state.Entries.Count;

                foreach (string culture in data.Cultures)
                {
                    var stats = new CultureStatistics { Culture = culture, Total = state.Entries.Count };
                    bool isNative = !string.IsNullOrEmpty(data.NativeCulture)
                        && string.Equals(data.NativeCulture, culture, StringComparison.Ordinal);

                    foreach (RecordEntry entry in state.Entries)
                    {
                        string text = ReadTranslation(entry.Record, culture);
                        if (string.IsNullOrEmpty(text))
                            stats.Empty++;
                        else
                            stats.Translated++;

                        if (isNative && !string.Equals(entry.Record.Source, text, StringComparison.Ordinal))
                            stats.SourceMismatch++;
                    }
                    info.Cultures.Add(stats);
                }

                return info;
            }
        }

        public RecordQueryResult QueryRecords(RecordQuery query)
        {
            if (query == null)
                query = new RecordQuery();

            lock (sync)
            {
                DocumentState current = RequireStateLocked();
                InternalFormat data = current.Data;

                if (!string.IsNullOrEmpty(query.Culture) && !IsKnownCulture(data, query.Culture))
                    throw new DocumentException(DocumentErrorCode.UnknownCulture, "Unknown culture: " + query.Culture);

                int offset = Math.Max(0, query.Offset);
                int limit = Math.Max(0, query.Limit);
                int total = 0;
                var resultRecords = new List<DocumentRecord>();

                Regex searchRegex = null;
                if (!string.IsNullOrEmpty(query.Search))
                {
                    string pattern = Regex.Escape(query.Search);
                    if (query.WholeWords)
                        pattern = @"\b" + pattern + @"\b";
                    RegexOptions options = query.MatchCase ? RegexOptions.None : RegexOptions.IgnoreCase;
                    searchRegex = new Regex(pattern, options);
                }

                foreach (RecordEntry entry in current.Entries)
                {
                    if (!string.IsNullOrEmpty(query.Namespace)
                        && !string.Equals(entry.Reference.Namespace, query.Namespace, StringComparison.Ordinal))
                        continue;

                    string culture = query.Culture ?? "";
                    string translation = ReadTranslation(entry.Record, culture);

                    if (query.OnlyEmpty && !string.IsNullOrEmpty(translation))
                        continue;

                    if (searchRegex != null)
                    {
                        bool matches = searchRegex.IsMatch(entry.Record.Source ?? "")
                            || (!string.IsNullOrEmpty(culture) && searchRegex.IsMatch(translation));
                        if (!matches)
                            continue;
                    }

                    if (total >= offset && (limit == 0 || resultRecords.Count < limit))
                        resultRecords.Add(CreateSnapshot(entry, culture, data.NativeCulture));

                    total++;
                }

                return new RecordQueryResult
                {
                    TotalCount = total,
                    Offset = offset,
                    Limit = limit,
                    Generation = generation,
                    Revision = revision,
                    Records = resultRecords
                };
            }
        }

        public DocumentRecord GetRecord(RecordReference reference, string culture, long? expectedGeneration = null)
        {
            if (reference == null)
                throw new DocumentException(DocumentErrorCode.InvalidReference, "Record reference is required.");

            lock (sync)
            {
                DocumentState current = RequireStateLocked();
                CheckGenerationLocked(expectedGeneration);

                if (!string.IsNullOrEmpty(culture) && !IsKnownCulture(current.Data, culture))
                    throw new DocumentException(DocumentErrorCode.UnknownCulture, "Unknown culture: " + culture);

                RecordEntry entry = FindEntryLocked(current, reference);
                return CreateSnapshot(entry, culture ?? "", current.Data.NativeCulture);
            }
        }

        //
        // Editing
        //

        public TranslationUpdateResult SetTranslation(RecordReference reference, string culture, string text,
            long? expectedGeneration = null)
        {
            if (reference == null)
                throw new DocumentException(DocumentErrorCode.InvalidReference, "Record reference is required.");

            text = text ?? "";
            TranslationUpdateResult result;
            DocumentChangedEventArgs args = null;

            lock (sync)
            {
                DocumentState current = RequireStateLocked();
                CheckGenerationLocked(expectedGeneration);
                ValidateCultureLocked(current.Data, culture);
                RecordEntry entry = FindEntryLocked(current, reference);

                bool changed = ApplyTranslationLocked(entry, culture, text);
                if (changed)
                {
                    dirty = true;
                    revision++;
                    args = new DocumentChangedEventArgs(DocumentChangeKind.RecordsChanged,
                        new List<RecordReference> { reference }, revision, generation, dirty);
                }

                result = new TranslationUpdateResult
                {
                    Record = CreateSnapshot(entry, culture, current.Data.NativeCulture),
                    Changed = changed,
                    Revision = revision,
                    Generation = generation,
                    IsDirty = dirty
                };
            }

            if (args != null)
                RaiseChanged(args);

            return result;
        }

        public BatchUpdateResult SetTranslations(IList<TranslationEdit> edits, long? expectedGeneration = null)
        {
            if (edits == null)
                throw new ArgumentNullException("edits");

            BatchUpdateResult result;
            DocumentChangedEventArgs args = null;

            lock (sync)
            {
                DocumentState current = RequireStateLocked();
                CheckGenerationLocked(expectedGeneration);

                // Validate the whole batch before changing anything.
                var pending = new List<PendingEdit>(edits.Count);
                foreach (TranslationEdit edit in edits)
                {
                    if (edit == null)
                        throw new DocumentException(DocumentErrorCode.InvalidReference, "Translation edit is required.");
                    ValidateCultureLocked(current.Data, edit.Culture);

                    pending.Add(new PendingEdit
                    {
                        Entry = ResolveEntryLocked(current, edit.Reference),
                        Culture = edit.Culture,
                        Text = edit.Text ?? ""
                    });
                }

                var changed = new List<RecordReference>();
                var seen = new HashSet<RecordReference>();
                foreach (PendingEdit edit in pending)
                {
                    if (!ApplyTranslationLocked(edit.Entry, edit.Culture, edit.Text))
                        continue;
                    if (seen.Add(edit.Entry.Reference))
                        changed.Add(edit.Entry.Reference);
                }

                if (changed.Count > 0)
                {
                    dirty = true;
                    revision++;
                    args = new DocumentChangedEventArgs(DocumentChangeKind.RecordsChanged, changed, revision, generation, dirty);
                }

                result = new BatchUpdateResult
                {
                    ChangedCount = changed.Count,
                    ChangedRecords = changed,
                    Revision = revision,
                    Generation = generation,
                    IsDirty = dirty
                };
            }

            if (args != null)
                RaiseChanged(args);

            return result;
        }

        //
        // Internal helpers
        //

        private DocumentState RequireStateLocked()
        {
            if (state == null)
                throw new DocumentException(DocumentErrorCode.NoDocument, "No document is loaded.");
            return state;
        }

        private void CheckGenerationLocked(long? expectedGeneration)
        {
            if (expectedGeneration.HasValue && expectedGeneration.Value != generation)
                throw new DocumentException(DocumentErrorCode.StaleDocument,
                    "The document has been replaced. Reload its information before editing.");
        }

        private void EnsureCanReplaceLocked(bool force)
        {
            if (!force && state != null && dirty)
                throw new DocumentException(DocumentErrorCode.DirtyDocument,
                    "The current document has unsaved changes.");
        }

        private static RecordEntry FindEntryLocked(DocumentState current, RecordReference reference)
        {
            RecordEntry entry;
            if (!current.Index.TryGetValue(reference, out entry))
                throw new DocumentException(DocumentErrorCode.InvalidReference, "Record not found: " + reference);
            return entry;
        }

        private static DocumentRecord CreateSnapshot(RecordEntry entry, string culture, string nativeCulture)
        {
            string translation = ReadTranslation(entry.Record, culture);
            bool mismatch = !string.IsNullOrEmpty(nativeCulture)
                && !string.Equals(entry.Record.Source, ReadTranslation(entry.Record, nativeCulture), StringComparison.Ordinal);

            return new DocumentRecord
            {
                Index = entry.Ordinal + 1,
                Reference = entry.Reference,
                Namespace = entry.Reference.Namespace,
                Key = entry.Reference.Key,
                Path = entry.Record.Path ?? "",
                Source = entry.Record.Source ?? "",
                Culture = culture ?? "",
                Translation = translation,
                IsEmpty = string.IsNullOrEmpty(translation),
                SourceMismatch = mismatch
            };
        }

        private void RaiseChanged(DocumentChangedEventArgs args)
        {
            EventHandler<DocumentChangedEventArgs> handler = Changed;
            if (handler != null)
                handler(this, args);
        }
    }
}
