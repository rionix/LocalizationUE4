using System;
using System.Collections.Generic;

namespace TranslationEditor
{
    // Public data contracts of UnrealDocument. They describe the service API,
    // not the on-disk Unreal format (see UnrealFormat.cs) or the live model (InternalFormat.cs).

    public enum DocumentErrorCode
    {
        NoDocument,
        DirtyDocument,
        InvalidReference,
        UnknownCulture,
        StaleDocument,
        UnsupportedFormat,
        InvalidDocument,
        SaveTargetRequired,
        Io
    }

    public class DocumentException : Exception
    {
        public DocumentErrorCode Code { get; private set; }

        public DocumentException(DocumentErrorCode code, string message)
            : base(message)
        {
            Code = code;
        }

        public DocumentException(DocumentErrorCode code, string message, Exception innerException)
            : base(message, innerException)
        {
            Code = code;
        }
    }

    public sealed class RecordReference : IEquatable<RecordReference>
    {
        public string Namespace { get; private set; }
        public string Key { get; private set; }

        public RecordReference(string @namespace, string key)
        {
            Namespace = @namespace ?? "";
            Key = key ?? "";
        }

        public bool Equals(RecordReference other)
        {
            return other != null
                && string.Equals(Namespace, other.Namespace, StringComparison.Ordinal)
                && string.Equals(Key, other.Key, StringComparison.Ordinal);
        }

        public override bool Equals(object obj)
        {
            return Equals(obj as RecordReference);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                return (StringComparer.Ordinal.GetHashCode(Namespace) * 397)
                    ^ StringComparer.Ordinal.GetHashCode(Key);
            }
        }

        public override string ToString()
        {
            return Namespace.Length == 0 ? Key : Namespace + "." + Key;
        }
    }

    public sealed class DocumentRecord
    {
        public int Index { get; internal set; }
        public RecordReference Reference { get; internal set; }
        public string Namespace { get; internal set; }
        public string Key { get; internal set; }
        public string Path { get; internal set; }
        public string Source { get; internal set; }
        public string Culture { get; internal set; }
        public string Translation { get; internal set; }
        public bool IsEmpty { get; internal set; }
        public bool SourceMismatch { get; internal set; }
    }

    public sealed class CultureStatistics
    {
        public string Culture { get; internal set; }
        public int Total { get; internal set; }
        public int Translated { get; internal set; }
        public int Empty { get; internal set; }
        public int SourceMismatch { get; internal set; }
    }

    public sealed class DocumentInfo
    {
        public bool HasDocument { get; internal set; }
        public string ManifestPath { get; internal set; }
        public bool IsDirty { get; internal set; }
        public long Revision { get; internal set; }
        public long Generation { get; internal set; }
        public string NativeCulture { get; internal set; }
        public int NamespaceCount { get; internal set; }
        public int RecordCount { get; internal set; }
        public List<CultureStatistics> Cultures { get; internal set; }
    }

    public sealed class RecordQuery
    {
        public string Culture { get; set; }
        public string Namespace { get; set; }
        public string Search { get; set; }
        public bool MatchCase { get; set; }
        public bool WholeWords { get; set; }
        public bool OnlyEmpty { get; set; }
        public int Offset { get; set; }
        public int Limit { get; set; }
    }

    public sealed class RecordQueryResult
    {
        public int TotalCount { get; internal set; }
        public int Offset { get; internal set; }
        public int Limit { get; internal set; }
        public long Generation { get; internal set; }
        public long Revision { get; internal set; }
        public List<DocumentRecord> Records { get; internal set; }
    }

    public sealed class TranslationEdit
    {
        public RecordReference Reference { get; private set; }
        public string Culture { get; private set; }
        public string Text { get; private set; }

        public TranslationEdit(RecordReference reference, string culture, string text)
        {
            Reference = reference;
            Culture = culture;
            Text = text ?? "";
        }
    }

    public sealed class TranslationUpdateResult
    {
        public DocumentRecord Record { get; internal set; }
        public bool Changed { get; internal set; }
        public long Revision { get; internal set; }
        public long Generation { get; internal set; }
        public bool IsDirty { get; internal set; }
    }

    public sealed class BatchUpdateResult
    {
        public int ChangedCount { get; internal set; }
        public List<RecordReference> ChangedRecords { get; internal set; }
        public long Revision { get; internal set; }
        public long Generation { get; internal set; }
        public bool IsDirty { get; internal set; }
    }

    public enum DocumentChangeKind
    {
        DocumentReplaced,
        RecordsChanged,
        Saved
    }

    public sealed class DocumentChangedEventArgs : EventArgs
    {
        public DocumentChangeKind Kind { get; private set; }
        public IList<RecordReference> Records { get; private set; }
        public long Revision { get; private set; }
        public long Generation { get; private set; }
        public bool IsDirty { get; private set; }

        public DocumentChangedEventArgs(DocumentChangeKind kind, IList<RecordReference> records,
            long revision, long generation, bool isDirty)
        {
            Kind = kind;
            Records = records ?? new List<RecordReference>();
            Revision = revision;
            Generation = generation;
            IsDirty = isDirty;
        }
    }
}
