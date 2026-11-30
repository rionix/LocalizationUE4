using System;
using System.IO;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace TranslationEditor
{
    public static class CsvSerializer
    {
        // The CSV format mirrors ExcelSerializer: the same columns, service data
        // marker and row order, but without any styling or cell formatting.
        private const string serviceData = "--== !!! DO NOT TRANSLATE THE TEXT BELOW !!! == SERVICE DATA ==--";

        private const char Delimiter = ',';
        private const string LineEnding = "\r\n";
        private static readonly char[] SpecialChars = { Delimiter, '"', '\r', '\n' };

        // ID column stores namespace and key separated by the delimiter.
        private static string MakeName(string Namespace, string Key)
        {
            return Namespace + Delimiter + Key;
        }

        // Only the key is required for translation rows. Split by the first
        // delimiter because the key itself may contain delimiters.
        private static string GetKey(string CsvName)
        {
            int separator = CsvName.IndexOf(Delimiter);
            if (separator < 0)
                throw new FormatException("Invalid CsvName: " + CsvName + "!");
            return CsvName.Substring(separator + 1);
        }

        private static string SafeMultilineText(string Value)
        {
            // replace \n to \r\n
            return Regex.Replace(Value, "(?<!\r)\n", "\r\n");
        }

        // Some rows may be shorter than the header (trailing empty cells are not written).
        private static string GetField(string[] Row, int Index)
        {
            if (Index < 0 || Index >= Row.Length)
                return "";
            return Row[Index];
        }

        // RFC 4180 escaping: wrap a value in quotes if it contains a delimiter,
        // a quote or a line break, and double all quotes inside it.
        private static string EscapeField(string Value)
        {
            if (Value == null)
                return "";
            if (Value.IndexOfAny(SpecialChars) < 0)
                return Value;
            return "\"" + Value.Replace("\"", "\"\"") + "\"";
        }

        private static void WriteRow(StringBuilder Output, params string[] Values)
        {
            for (int i = 0; i < Values.Length; i++)
            {
                if (i > 0)
                    Output.Append(Delimiter);
                Output.Append(EscapeField(Values[i]));
            }
            Output.Append(LineEnding);
        }

        private static void EndRow(List<string[]> Rows, List<string> Row, StringBuilder Field)
        {
            Row.Add(Field.ToString());
            Field.Clear();
            // skip completely empty lines
            if (Row.Count == 1 && Row[0].Length == 0)
            {
                Row.Clear();
                return;
            }
            Rows.Add(Row.ToArray());
            Row.Clear();
        }

        // Minimal RFC 4180 parser. Quoted fields may contain delimiters,
        // doubled quotes and line breaks, so the file cannot be split by lines.
        private static List<string[]> ParseCsv(string Text)
        {
            var rows = new List<string[]>();
            var row = new List<string>();
            var field = new StringBuilder();
            bool inQuotes = false;

            for (int i = 0; i < Text.Length; i++)
            {
                char c = Text[i];

                if (inQuotes)
                {
                    if (c == '"')
                    {
                        // doubled quote inside a quoted field
                        if (i + 1 < Text.Length && Text[i + 1] == '"')
                        {
                            field.Append('"');
                            i++;
                        }
                        else
                            inQuotes = false;
                    }
                    else
                        field.Append(c);
                }
                else if (c == '"' && field.Length == 0)
                    inQuotes = true;
                else if (c == Delimiter)
                {
                    row.Add(field.ToString());
                    field.Clear();
                }
                else if (c == '\r')
                {
                    if (i + 1 < Text.Length && Text[i + 1] == '\n')
                        i++;
                    EndRow(rows, row, field);
                }
                else if (c == '\n')
                    EndRow(rows, row, field);
                else
                    field.Append(c);
            }

            if (field.Length > 0 || row.Count > 0)
            {
                row.Add(field.ToString());
                rows.Add(row.ToArray());
            }

            return rows;
        }

        public static InternalFormat Import(string FileName)
        {
            var data = new InternalFormat();

            var rows = ParseCsv(File.ReadAllText(FileName));
            if (rows.Count < 1)
                throw new FormatException("CSV file is empty!");

            // Read the header. Column 1 is "#", column 2 is "ID", and the
            // remaining non-empty columns are cultures; the first one is native.
            var header = rows[0];
            var cultureColumns = new List<int>();
            data.Cultures = new List<string>();
            for (int col = 2; col < header.Length; col++)
            {
                string culture = header[col];
                if (string.IsNullOrEmpty(culture))
                    continue;
                if (col == 2)
                    data.NativeCulture = culture;
                data.Cultures.Add(culture);
                cultureColumns.Add(col);
            }
            if (data.Cultures.Count == 0)
                throw new FormatException("CSV file has no cultures!");
            if (string.IsNullOrEmpty(data.NativeCulture))
                throw new FormatException("CSV file has no native culture!");

            // Read translation rows up to the service data marker.
            int index = 1;
            int cultureCount = data.Cultures.Count;
            List<InternalRecord> records = new List<InternalRecord>();

            for (; index < rows.Count && GetField(rows[index], 0) != serviceData; index++)
            {
                var row = rows[index];
                InternalRecord record = new InternalRecord();
                record.Key = GetKey(GetField(row, 1));
                record.Translations = new List<InternalText>(cultureCount);
                for (int culture = 0; culture < cultureCount; culture++)
                {
                    InternalText translation = new InternalText();
                    translation.Culture = data.Cultures[culture];
                    translation.Text = SafeMultilineText(GetField(row, cultureColumns[culture]));
                    record.Translations.Add(translation);
                }
                records.Add(record);
            }

            if (index >= rows.Count || GetField(rows[index], 0) != serviceData)
                throw new FormatException("Service data marker not found!");

            // Read service data. It follows translation rows in the same order,
            // so records are attached to namespaces by their position.
            int indexOfServiceData = index;
            if (rows.Count - indexOfServiceData - 1 != records.Count)
                throw new FormatException("Unexpected number of service data rows!");

            data.Namespaces = new List<InternalNamespace>();
            InternalNamespace lastNS = null;

            index++;
            for (; index < rows.Count; index++)
            {
                var row = rows[index];
                string source = GetField(row, 0);
                string ns = GetField(row, 1);
                string key = GetField(row, 2);
                string path = GetField(row, 3);

                if (lastNS == null || lastNS.Name != ns)
                {
                    lastNS = new InternalNamespace();
                    lastNS.Name = ns;
                    lastNS.Children = new List<InternalRecord>();
                    data.Namespaces.Add(lastNS);
                }

                InternalRecord record = records[index - indexOfServiceData - 1];
                if (record.Key != key)
                    throw new FormatException("Unexpected key: " + key + "!");

                record.Source = SafeMultilineText(source);
                record.Path = path;
                lastNS.Children.Add(record);
            }

            return data;
        }

        public static void Export(InternalFormat data, string CsvName)
        {
            var output = new StringBuilder();

            // Header uses the same column layout as ExcelSerializer: row number,
            // ID, native culture, then all other cultures.
            var header = new List<string>();
            header.Add("#");
            header.Add("ID");
            header.Add(data.NativeCulture);
            foreach (var culture in data.Cultures)
            {
                if (culture == data.NativeCulture)
                    continue;
                header.Add(culture);
            }
            WriteRow(output, header.ToArray());

            // Translation rows, in the same order as the service data below.
            int index = 1;
            foreach (var ns in data.Namespaces)
                foreach (var rec in ns.Children)
                {
                    var row = new List<string>();
                    row.Add(index.ToString());
                    row.Add(MakeName(ns.Name, rec.Key));
                    row.Add(rec[data.NativeCulture]);
                    foreach (var culture in data.Cultures)
                    {
                        if (culture == data.NativeCulture)
                            continue;
                        row.Add(rec[culture]);
                    }
                    WriteRow(output, row.ToArray());
                    index++;
                }

            // Marker separating translated data from service information.
            WriteRow(output, serviceData);

            // Service data: source text, namespace, key and object path.
            foreach (var ns in data.Namespaces)
                foreach (var rec in ns.Children)
                    WriteRow(output, rec.Source, ns.Name, rec.Key, rec.Path);

            // UTF-8 with BOM is still UTF-8, but helps spreadsheet applications
            // detect the encoding and display non-ASCII text correctly.
            File.WriteAllText(CsvName, output.ToString(), new UTF8Encoding(true));
        }
    }
}
