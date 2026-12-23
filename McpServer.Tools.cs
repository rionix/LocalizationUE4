using System;
using System.Collections.Generic;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace TranslationEditor
{
    // MCP tool definitions, execution and JSON mapping of document DTOs.
    public partial class McpServer
    {
        //
        // Tool Definitions
        //

        private sealed class ToolDefinition
        {
            public string Name;
            public string Description;
            public JObject Arguments;
            public string[] Required;
            public Func<JObject, int, JObject> Handler;
        }

        private static ToolDefinition DefineTool(string name, string description, JObject arguments,
            Func<JObject, int, JObject> handler, params string[] required)
        {
            return new ToolDefinition
            {
                Name = name,
                Description = description,
                Arguments = arguments ?? new JObject(),
                Required = required,
                Handler = handler
            };
        }

        private static JObject StringProperty(string description)
        {
            return new JObject { ["type"] = "string", ["description"] = description };
        }

        private static JObject BoolProperty(string description)
        {
            return new JObject { ["type"] = "boolean", ["description"] = description };
        }

        private static JObject IntegerProperty(string description)
        {
            return new JObject { ["type"] = "integer", ["description"] = description };
        }

        private List<ToolDefinition> CreateTools()
        {
            var generationProperty = IntegerProperty("Document generation returned by get_document_info. If supplied, the call is rejected after the document is replaced.");
            const string namespaceDescription = "Localization namespace. Omit or pass an empty string for the root namespace.";

            var editProperties = new JObject
            {
                ["namespace"] = StringProperty(namespaceDescription),
                ["key"] = StringProperty("Localization key."),
                ["culture"] = StringProperty("Culture whose translation is changed."),
                ["text"] = StringProperty("New translation text. An empty string marks the row as untranslated.")
            };

            return new List<ToolDefinition>
            {
                DefineTool("ping_editor",
                    "Checks connection to the LocalizationUE4 document service.",
                    new JObject(),
                    (args, port) => new JObject
                    {
                        ["message"] = "LocalizationUE4 MCP Server is running on port " + port + ".",
                        ["document_loaded"] = _document.HasDocument
                    }),

                DefineTool("get_document_info",
                    "Returns the current document state, revision, generation, native culture, paths and per-culture statistics.",
                    new JObject(),
                    (args, port) => BuildDocumentInfoJson(_document.GetInfo())),

                DefineTool("list_cultures",
                    "Returns the native culture and all cultures with translated and empty row counts.",
                    new JObject(),
                    (args, port) => BuildCulturesJson(_document.GetInfo())),

                DefineTool("list_records",
                    "Returns localization rows with filtering and pagination. Set limit to 0 to return all matching rows.",
                    new JObject
                    {
                        ["culture"] = StringProperty("Culture whose translations are returned. Omit to read source rows only."),
                        ["namespace"] = StringProperty("Exact namespace filter."),
                        ["search"] = StringProperty("Substring to find in the source or translation."),
                        ["match_case"] = BoolProperty("Use case-sensitive search. Default false."),
                        ["whole_words"] = BoolProperty("Match whole words only. Default false."),
                        ["only_empty"] = BoolProperty("Return only rows with an empty translation for the selected culture."),
                        ["offset"] = IntegerProperty("Number of matching rows to skip. Default 0."),
                        ["limit"] = IntegerProperty("Maximum rows to return. Default 100; 0 returns all rows.")
                    },
                    (args, port) => BuildListRecordsResult(args)),

                DefineTool("get_record",
                    "Returns one localization row by namespace and key.",
                    new JObject
                    {
                        ["namespace"] = StringProperty(namespaceDescription),
                        ["key"] = StringProperty("Localization key."),
                        ["culture"] = StringProperty("Culture whose translation is returned."),
                        ["generation"] = generationProperty.DeepClone()
                    },
                    (args, port) =>
                    {
                        string culture = RequireString(args, "culture");
                        return BuildRecordJson(_document.GetRecord(ReadReference(args), culture,
                            GetOptionalLong(args, "generation")));
                    },
                    "key", "culture"),

                DefineTool("set_translation",
                    "Changes one translation in memory and marks the document dirty. Does not save files. The document is not changed when the text is already equal.",
                    new JObject
                    {
                        ["namespace"] = StringProperty(namespaceDescription),
                        ["key"] = StringProperty("Localization key."),
                        ["culture"] = StringProperty("Culture whose translation is changed."),
                        ["text"] = StringProperty("New translation text. An empty string marks the row as untranslated."),
                        ["generation"] = generationProperty.DeepClone()
                    },
                    (args, port) =>
                    {
                        RecordReference reference = ReadReference(args);
                        string culture = RequireString(args, "culture");
                        string text = RequireString(args, "text", allowEmpty: true);
                        TranslationUpdateResult update = _document.SetTranslation(reference, culture, text,
                            GetOptionalLong(args, "generation"));
                        return new JObject
                        {
                            ["changed"] = update.Changed,
                            ["revision"] = update.Revision,
                            ["generation"] = update.Generation,
                            ["is_dirty"] = update.IsDirty,
                            ["record"] = BuildRecordJson(update.Record)
                        };
                    },
                    "key", "culture", "text"),

                DefineTool("set_translations",
                    "Atomically changes several translations in memory. Either every edit is valid and applied, or none is applied. Does not save files.",
                    new JObject
                    {
                        ["edits"] = new JObject
                        {
                            ["type"] = "array",
                            ["description"] = "Translation edits to apply.",
                            ["items"] = new JObject
                            {
                                ["type"] = "object",
                                ["properties"] = editProperties,
                                ["required"] = new JArray("key", "culture", "text")
                            }
                        },
                        ["generation"] = generationProperty.DeepClone()
                    },
                    (args, port) => BuildSetTranslationsResult(args),
                    "edits"),

                DefineTool("save_document",
                    "Saves the current document to its manifest path, including culture archives.",
                    new JObject(),
                    (args, port) =>
                    {
                        _document.Save();
                        return BuildDocumentInfoJson(_document.GetInfo());
                    }),

                DefineTool("save_document_as",
                    "Saves the current document to a new manifest path. The locmeta file is copied from the loaded document or generated for an imported document.",
                    new JObject
                    {
                        ["path"] = StringProperty("Target manifest file path.")
                    },
                    (args, port) =>
                    {
                        _document.SaveAs(RequireString(args, "path"));
                        return BuildDocumentInfoJson(_document.GetInfo());
                    },
                    "path"),

                DefineTool("open_document",
                    "Loads a manifest with its locmeta and culture archives. Rejects documents with unsaved changes unless force is true.",
                    new JObject
                    {
                        ["path"] = StringProperty("Manifest file path."),
                        ["force"] = BoolProperty("Replace a dirty document and discard its unsaved changes.")
                    },
                    (args, port) =>
                    {
                        _document.Load(RequireString(args, "path"), GetBool(args, "force", false));
                        return BuildDocumentInfoJson(_document.GetInfo());
                    },
                    "path"),

                DefineTool("import_document",
                    "Imports an XLSX or CSV file as a new dirty document without a manifest path. Rejects a dirty document unless force is true.",
                    new JObject
                    {
                        ["path"] = StringProperty("Source .xlsx or .csv file path."),
                        ["force"] = BoolProperty("Replace a dirty document and discard its unsaved changes.")
                    },
                    (args, port) =>
                    {
                        _document.Import(RequireString(args, "path"), GetBool(args, "force", false));
                        return BuildDocumentInfoJson(_document.GetInfo());
                    },
                    "path"),

                DefineTool("export_document",
                    "Exports the current document to XLSX or CSV without changing it.",
                    new JObject
                    {
                        ["path"] = StringProperty("Target .xlsx or .csv file path.")
                    },
                    (args, port) =>
                    {
                        string path = RequireString(args, "path");
                        _document.Export(path);
                        return new JObject
                        {
                            ["exported"] = true,
                            ["path"] = path
                        };
                    },
                    "path")
            };
        }

        private JArray BuildToolsList()
        {
            var tools = new JArray();
            foreach (ToolDefinition tool in CreateTools())
            {
                tools.Add(new JObject
                {
                    ["name"] = tool.Name,
                    ["description"] = tool.Description,
                    ["inputSchema"] = new JObject
                    {
                        ["type"] = "object",
                        ["properties"] = tool.Arguments,
                        ["required"] = new JArray(tool.Required)
                    }
                });
            }
            return tools;
        }

        //
        // MCP Tools
        //

        private JObject ExecuteToolCall(JObject @params, int port, CancellationToken token)
        {
            string toolName = GetString(@params, "name");
            if (string.IsNullOrEmpty(toolName))
                throw InvalidParams("tools/call requires params.name (string)");

            JToken argsToken = @params["arguments"];
            if (argsToken != null && argsToken.Type != JTokenType.Object)
                throw InvalidParams("tools/call params.arguments must be an object");
            JObject args = (JObject)argsToken ?? new JObject();

            token.ThrowIfCancellationRequested();
            try
            {
                JObject result = ExecuteTool(toolName, args, port);
                return CreateToolResult(result.ToString(Formatting.Indented), isError: false);
            }
            catch (ProtocolException)
            {
                throw;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (DocumentException ex)
            {
                return CreateToolResult("Error [" + ex.Code + "]: " + ex.Message, isError: true);
            }
            catch (Exception ex)
            {
                return CreateToolResult("Error: " + ex.Message, isError: true);
            }
        }

        private JObject ExecuteTool(string toolName, JObject args, int port)
        {
            foreach (ToolDefinition tool in CreateTools())
            {
                if (string.Equals(tool.Name, toolName, StringComparison.Ordinal))
                    return tool.Handler(args, port);
            }
            throw InvalidParams("Unknown tool: " + toolName);
        }

        private JObject BuildListRecordsResult(JObject args)
        {
            var query = new RecordQuery
            {
                Culture = GetString(args, "culture"),
                Namespace = GetString(args, "namespace"),
                Search = GetString(args, "search"),
                MatchCase = GetBool(args, "match_case", false),
                WholeWords = GetBool(args, "whole_words", false),
                OnlyEmpty = GetBool(args, "only_empty", false),
                Offset = GetInt(args, "offset", 0),
                Limit = GetInt(args, "limit", 100)
            };

            RecordQueryResult result = _document.QueryRecords(query);
            var records = new JArray();
            foreach (DocumentRecord record in result.Records)
                records.Add(BuildRecordJson(record));

            return new JObject
            {
                ["total_count"] = result.TotalCount,
                ["offset"] = result.Offset,
                ["limit"] = result.Limit,
                ["generation"] = result.Generation,
                ["revision"] = result.Revision,
                ["records"] = records
            };
        }

        private JObject BuildSetTranslationsResult(JObject args)
        {
            JToken editsToken = args["edits"];
            if (editsToken == null || editsToken.Type != JTokenType.Array)
                throw InvalidParams("edits must be an array");

            var edits = new List<TranslationEdit>();
            foreach (JToken item in (JArray)editsToken)
            {
                if (item.Type != JTokenType.Object)
                    throw InvalidParams("Each edit must be an object");
                JObject edit = (JObject)item;
                edits.Add(new TranslationEdit(
                    ReadReference(edit),
                    RequireString(edit, "culture"),
                    RequireString(edit, "text", allowEmpty: true)));
            }

            BatchUpdateResult update = _document.SetTranslations(edits, GetOptionalLong(args, "generation"));
            var changedRecords = new JArray();
            foreach (RecordReference reference in update.ChangedRecords)
            {
                changedRecords.Add(new JObject
                {
                    ["namespace"] = reference.Namespace,
                    ["key"] = reference.Key
                });
            }

            return new JObject
            {
                ["changed_count"] = update.ChangedCount,
                ["revision"] = update.Revision,
                ["generation"] = update.Generation,
                ["is_dirty"] = update.IsDirty,
                ["changed_records"] = changedRecords
            };
        }

        //
        // JSON Mapping
        //

        private static JObject BuildDocumentInfoJson(DocumentInfo info)
        {
            return new JObject
            {
                ["has_document"] = info.HasDocument,
                ["manifest_path"] = info.ManifestPath != null ? new JValue(info.ManifestPath) : JValue.CreateNull(),
                ["is_dirty"] = info.IsDirty,
                ["revision"] = info.Revision,
                ["generation"] = info.Generation,
                ["native_culture"] = info.NativeCulture,
                ["namespace_count"] = info.NamespaceCount,
                ["record_count"] = info.RecordCount,
                ["cultures"] = BuildCultureStatisticsJson(info)
            };
        }

        private static JObject BuildCulturesJson(DocumentInfo info)
        {
            return new JObject
            {
                ["native_culture"] = info.NativeCulture,
                ["generation"] = info.Generation,
                ["revision"] = info.Revision,
                ["is_dirty"] = info.IsDirty,
                ["cultures"] = BuildCultureStatisticsJson(info)
            };
        }

        private static JArray BuildCultureStatisticsJson(DocumentInfo info)
        {
            var cultures = new JArray();
            foreach (CultureStatistics culture in info.Cultures)
            {
                cultures.Add(new JObject
                {
                    ["culture"] = culture.Culture,
                    ["total"] = culture.Total,
                    ["translated"] = culture.Translated,
                    ["empty"] = culture.Empty,
                    ["source_mismatch"] = culture.SourceMismatch
                });
            }
            return cultures;
        }

        private static JObject BuildRecordJson(DocumentRecord record)
        {
            return new JObject
            {
                ["index"] = record.Index,
                ["namespace"] = record.Namespace,
                ["key"] = record.Key,
                ["path"] = record.Path,
                ["source"] = record.Source,
                ["culture"] = record.Culture,
                ["translation"] = record.Translation,
                ["is_empty"] = record.IsEmpty,
                ["source_mismatch"] = record.SourceMismatch
            };
        }

        //
        // Argument Helpers
        //

        private static RecordReference ReadReference(JObject args)
        {
            return new RecordReference(ReadNamespace(args), RequireString(args, "key"));
        }

        private static string ReadNamespace(JObject args)
        {
            JToken token = args["namespace"];
            if (token == null || token.Type == JTokenType.Null)
                return "";
            if (token.Type != JTokenType.String)
                throw InvalidParams("namespace must be a string");
            return (string)token;
        }

        private static string RequireString(JObject obj, string property, bool allowEmpty = false)
        {
            JToken token = obj[property];
            if (token == null || token.Type == JTokenType.Null)
                throw InvalidParams(property + " is required");
            if (token.Type != JTokenType.String)
                throw InvalidParams(property + " must be a string");
            string value = (string)token;
            if (!allowEmpty && value.Length == 0)
                throw InvalidParams(property + " must not be empty");
            return value;
        }

        private static bool GetBool(JObject obj, string property, bool defaultValue)
        {
            JToken token = obj[property];
            if (token == null || token.Type == JTokenType.Null)
                return defaultValue;
            if (token.Type != JTokenType.Boolean)
                throw InvalidParams(property + " must be a boolean");
            return (bool)token;
        }

        private static int GetInt(JObject obj, string property, int defaultValue)
        {
            JToken token = obj[property];
            if (token == null || token.Type == JTokenType.Null)
                return defaultValue;
            if (token.Type != JTokenType.Integer)
                throw InvalidParams(property + " must be an integer");
            return (int)token;
        }

        private static long? GetOptionalLong(JObject obj, string property)
        {
            JToken token = obj[property];
            if (token == null || token.Type == JTokenType.Null)
                return null;
            if (token.Type != JTokenType.Integer)
                throw InvalidParams(property + " must be an integer");
            return (long)token;
        }
    }
}
