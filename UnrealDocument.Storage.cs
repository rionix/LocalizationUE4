using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace TranslationEditor
{
    // Loading, saving and import/export of UnrealDocument.
    // All methods that touch files take ioLock before sync.
    public sealed partial class UnrealDocument
    {
        //
        // Load, Save and Import/Export
        //

        public void Load(string path, bool force = false)
        {
            if (string.IsNullOrEmpty(path))
                throw new ArgumentException("Manifest path is required.", "path");

            lock (ioLock)
            {
                lock (sync)
                    EnsureCanReplaceLocked(force);

                string fullPath = Path.GetFullPath(path);
                InternalFormat loaded = ReadManifestSet(fullPath);
                DocumentState newState = BuildState(loaded);

                DocumentChangedEventArgs args;
                lock (sync)
                {
                    EnsureCanReplaceLocked(force);
                    state = newState;
                    manifestPath = fullPath;
                    dirty = false;
                    generation++;
                    revision++;
                    args = new DocumentChangedEventArgs(DocumentChangeKind.DocumentReplaced,
                        new List<RecordReference>(), revision, generation, dirty);
                }

                RaiseChanged(args);
            }
        }

        public void Import(string path, bool force = false)
        {
            if (string.IsNullOrEmpty(path))
                throw new ArgumentException("Import path is required.", "path");

            lock (ioLock)
            {
                lock (sync)
                    EnsureCanReplaceLocked(force);

                string fullPath = Path.GetFullPath(path);
                string extension = Path.GetExtension(fullPath).ToLowerInvariant();
                if (extension != ".xlsx" && extension != ".csv")
                    throw new DocumentException(DocumentErrorCode.UnsupportedFormat, "Unsupported file format: " + extension);

                InternalFormat imported;
                try
                {
                    if (extension == ".xlsx")
                        imported = ExcelSerializer.Import(fullPath);
                    else
                        imported = CsvSerializer.Import(fullPath);
                }
                catch (Exception ex)
                {
                    throw new DocumentException(DocumentErrorCode.InvalidDocument,
                        "Failed to import '" + fullPath + "': " + ex.Message, ex);
                }

                DocumentState newState = BuildState(imported);

                DocumentChangedEventArgs args;
                lock (sync)
                {
                    EnsureCanReplaceLocked(force);
                    state = newState;
                    manifestPath = null;
                    dirty = true;
                    generation++;
                    revision++;
                    args = new DocumentChangedEventArgs(DocumentChangeKind.DocumentReplaced,
                        new List<RecordReference>(), revision, generation, dirty);
                }

                RaiseChanged(args);
            }
        }

        public void Save()
        {
            lock (ioLock)
            {
                SaveCore(null);
            }
        }

        public void SaveAs(string path)
        {
            if (string.IsNullOrEmpty(path))
                throw new ArgumentException("Manifest path is required.", "path");

            lock (ioLock)
            {
                SaveCore(Path.GetFullPath(path));
            }
        }

        public void Export(string path)
        {
            if (string.IsNullOrEmpty(path))
                throw new ArgumentException("Export path is required.", "path");

            lock (ioLock)
            {
                InternalFormat snapshot;
                lock (sync)
                {
                    RequireStateLocked();
                    snapshot = CloneFormat(state.Data);
                }

                string fullPath = Path.GetFullPath(path);
                string extension = Path.GetExtension(fullPath).ToLowerInvariant();
                if (extension != ".xlsx" && extension != ".csv")
                    throw new DocumentException(DocumentErrorCode.UnsupportedFormat, "Unsupported file format: " + extension);

                try
                {
                    string directory = Path.GetDirectoryName(fullPath);
                    if (!string.IsNullOrEmpty(directory))
                        Directory.CreateDirectory(directory);

                    if (extension == ".xlsx")
                        ExcelSerializer.Export(snapshot, fullPath);
                    else
                        CsvSerializer.Export(snapshot, fullPath);
                }
                catch (Exception ex)
                {
                    throw new DocumentException(DocumentErrorCode.Io,
                        "Failed to export '" + fullPath + "': " + ex.Message, ex);
                }
            }
        }

        private void SaveCore(string targetPath)
        {
            InternalFormat snapshot;
            string currentPath;
            string target;
            long savedRevision;

            lock (sync)
            {
                DocumentState current = RequireStateLocked();
                currentPath = manifestPath;
                target = targetPath ?? currentPath;
                if (string.IsNullOrEmpty(target))
                    throw new DocumentException(DocumentErrorCode.SaveTargetRequired,
                        "The document has no manifest path. Use Save As first.");

                snapshot = CloneFormat(current.Data);
                savedRevision = revision;
            }

            var files = new List<KeyValuePair<string, string>>();
            try
            {
                string directory = Path.GetDirectoryName(target);
                string title = Path.GetFileNameWithoutExtension(target);

                files.Add(new KeyValuePair<string, string>(target, JsonSerializer.SaveToManifest(snapshot)));
                foreach (string culture in snapshot.Cultures)
                {
                    string archivePath = Path.Combine(Path.Combine(directory, culture), title + ".archive");
                    files.Add(new KeyValuePair<string, string>(archivePath, JsonSerializer.SaveToArchive(snapshot, culture)));
                }
            }
            catch (DocumentException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new DocumentException(DocumentErrorCode.InvalidDocument,
                    "Failed to prepare document for saving: " + ex.Message, ex);
            }

            // Save As writes the locmeta next to the new manifest: copy it from the
            // loaded document or generate it for an imported document without a source.
            string locMetaTarget = null;
            byte[] locMetaBytes = null;
            if (targetPath != null)
            {
                try
                {
                    locMetaTarget = Path.ChangeExtension(target, "locmeta");
                    string sourceLocMeta = string.IsNullOrEmpty(currentPath)
                        ? null
                        : Path.ChangeExtension(currentPath, "locmeta");
                    bool hasSource = sourceLocMeta != null && File.Exists(sourceLocMeta);
                    bool sameTarget = hasSource && string.Equals(Path.GetFullPath(sourceLocMeta),
                        Path.GetFullPath(locMetaTarget), StringComparison.OrdinalIgnoreCase);

                    if (hasSource && !sameTarget)
                        locMetaBytes = File.ReadAllBytes(sourceLocMeta);
                    else if (!hasSource)
                        locMetaBytes = JsonSerializer.SaveToLocMeta(snapshot);
                }
                catch (Exception ex)
                {
                    throw new DocumentException(DocumentErrorCode.Io,
                        "Failed to prepare locmeta for '" + target + "': " + ex.Message, ex);
                }
            }

            try
            {
                if (locMetaBytes != null)
                    WriteAtomic(locMetaTarget, locMetaBytes);

                // The manifest is written last so that it acts as a commit marker.
                for (int i = files.Count - 1; i >= 0; i--)
                    WriteAtomic(files[i].Key, EncodeText(files[i].Value, Encoding.Unicode));
            }
            catch (Exception ex)
            {
                throw new DocumentException(DocumentErrorCode.Io,
                    "Failed to save document to '" + target + "': " + ex.Message, ex);
            }

            DocumentChangedEventArgs args;
            lock (sync)
            {
                // Edits made while the files were being written are not part of the snapshot.
                manifestPath = target;
                if (revision == savedRevision)
                    dirty = false;
                args = new DocumentChangedEventArgs(DocumentChangeKind.Saved,
                    new List<RecordReference>(), revision, generation, dirty);
            }

            RaiseChanged(args);
        }

        private static InternalFormat ReadManifestSet(string fullPath)
        {
            try
            {
                var data = new InternalFormat();
                string directory = Path.GetDirectoryName(fullPath);
                string title = Path.GetFileNameWithoutExtension(fullPath);

                string manifestText = File.ReadAllText(fullPath);
                JsonSerializer.LoadFromManifest(data, fullPath, manifestText);

                string locMetaPath = Path.ChangeExtension(fullPath, "locmeta");
                if (!File.Exists(locMetaPath))
                {
                    throw new FileNotFoundException("Can't find file: '" + Path.GetFileName(locMetaPath) +
                        "'. Please compile translations in Unreal Engine before using this utility.", locMetaPath);
                }
                JsonSerializer.LoadFromLocMeta(data, File.ReadAllBytes(locMetaPath));

                string[] directories = Directory.GetDirectories(directory);
                Array.Sort(directories, StringComparer.Ordinal);
                foreach (string subdirectory in directories)
                {
                    string culture = Path.GetFileName(subdirectory);
                    string archivePath = Path.Combine(subdirectory, title + ".archive");
                    if (!File.Exists(archivePath))
                    {
                        throw new FileNotFoundException("Can't find archive for culture '" + culture + "': " +
                            archivePath, archivePath);
                    }
                    JsonSerializer.LoadFromArchive(data, culture, File.ReadAllText(archivePath));
                }

                return data;
            }
            catch (DocumentException)
            {
                throw;
            }
            catch (Exception ex)
            {
                DocumentErrorCode code = ex is FormatException || ex is Newtonsoft.Json.JsonException
                    ? DocumentErrorCode.InvalidDocument
                    : DocumentErrorCode.Io;
                throw new DocumentException(code, "Failed to load '" + fullPath + "': " + ex.Message, ex);
            }
        }

        private static byte[] EncodeText(string text, Encoding encoding)
        {
            byte[] preamble = encoding.GetPreamble();
            byte[] body = encoding.GetBytes(text);
            if (preamble.Length == 0)
                return body;

            byte[] result = new byte[preamble.Length + body.Length];
            Buffer.BlockCopy(preamble, 0, result, 0, preamble.Length);
            Buffer.BlockCopy(body, 0, result, preamble.Length, body.Length);
            return result;
        }

        private static void WriteAtomic(string path, byte[] bytes)
        {
            string directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(temp, bytes);
                if (File.Exists(path))
                {
                    try
                    {
                        File.Replace(temp, path, null);
                    }
                    catch (PlatformNotSupportedException)
                    {
                        File.Copy(temp, path, true);
                        File.Delete(temp);
                    }
                }
                else
                {
                    File.Move(temp, path);
                }
            }
            finally
            {
                if (File.Exists(temp))
                {
                    try { File.Delete(temp); } catch { }
                }
            }
        }
    }
}
