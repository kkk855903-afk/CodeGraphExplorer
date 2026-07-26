using System.Text.Json;
using System.Text.Json.Serialization;

namespace DevBitsLab.CodeGraphExplorer.Contracts;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = false,
    WriteIndented = false)]
[JsonSerializable(typeof(AppInfoDto))]
[JsonSerializable(typeof(McpHealthDto))]
[JsonSerializable(typeof(ScopeStatusDto))]
[JsonSerializable(typeof(IReadOnlyList<ScopeStatusDto>))]
[JsonSerializable(typeof(SymbolSearchResultDto))]
[JsonSerializable(typeof(PathQueryDto))]
[JsonSerializable(typeof(PathResultDto))]
[JsonSerializable(typeof(PathProgressEventDto))]
[JsonSerializable(typeof(PathSessionDto))]
[JsonSerializable(typeof(SourceSegmentDto))]
[JsonSerializable(typeof(SourceSegmentRequestDto))]
[JsonSerializable(typeof(SavePathRequestDto))]
[JsonSerializable(typeof(UpdateSavedPathRequestDto))]
[JsonSerializable(typeof(SavedPathSummaryDto))]
[JsonSerializable(typeof(IReadOnlyList<SavedPathSummaryDto>))]
[JsonSerializable(typeof(SavedPathDto))]
[JsonSerializable(typeof(RevalidateSavedPathRequestDto))]
[JsonSerializable(typeof(SavedPathRevalidationDto))]
[JsonSerializable(typeof(ExportSavedPathRequestDto))]
[JsonSerializable(typeof(MarkdownExportDto))]
[JsonSerializable(typeof(QueryHistoryEntryDto))]
[JsonSerializable(typeof(IReadOnlyList<QueryHistoryEntryDto>))]
[JsonSerializable(typeof(DesktopPrivacySettingsDto))]
[JsonSerializable(typeof(DesktopMetricsDto))]
[JsonSerializable(typeof(ProblemDetailsDto))]
public partial class ContractJsonContext : JsonSerializerContext
{
    public static JsonSerializerOptions WebOptions { get; } = new(JsonSerializerDefaults.Web)
    {
        TypeInfoResolver = Default,
    };
}
