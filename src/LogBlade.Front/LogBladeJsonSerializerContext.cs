using System.Collections.Generic;
using System.Text.Json.Serialization;

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(DisplayParserRule))]
[JsonSerializable(typeof(List<DisplayParserRule>))]
[JsonSerializable(typeof(List<HighlightRule>))]
[JsonSerializable(typeof(List<ColumnList>))]
[JsonSerializable(typeof(DisplayParserRulesExportPackage))]
[JsonSerializable(typeof(HighlightRulesExportPackage))]
[JsonSerializable(typeof(ApplicationSettings))]
[JsonSerializable(typeof(ThemeSettings))]
[JsonSerializable(typeof(WindowStateSettings))]
[JsonSerializable(typeof(DocumentSessionBatch))]
[JsonSerializable(typeof(SavedFileSession))]
[JsonSerializable(typeof(SavedDetachedBranch))]
internal sealed partial class LogBladeJsonSerializerContext : JsonSerializerContext
{
}
