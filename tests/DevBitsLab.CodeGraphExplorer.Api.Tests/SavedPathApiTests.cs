using System.Net;
using System.Net.Http.Json;
using DevBitsLab.CodeGraphExplorer.Contracts;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;

namespace DevBitsLab.CodeGraphExplorer.Api.Tests;

public sealed class SavedPathApiTests
{
    [Fact]
    public async Task SavedPathCrudAndPrivacy_useVersionedEndpoints()
    {
        var root = Path.Join(
            Path.GetTempPath(),
            $"saved-path-api-{Guid.NewGuid():N}");
        var database = Path.Join(root, "app.db");
        Directory.CreateDirectory(root);
        try
        {
            await using var factory = new WebApplicationFactory<Program>()
                .WithWebHostBuilder(builder =>
                    builder.UseSetting(
                        "Desktop:Data:DatabasePath",
                        database));
            using var client = factory.CreateClient();
            var save = new SavePathRequestDto(
                "API path",
                EmptyPath(),
                "index-1",
                null,
                "notes",
                null,
                false,
                [new ManualRelationDto("a", "b", "manual")]);

            var response = await client.PostAsJsonAsync(
                "/api/v1/saved-paths",
                save,
                ContractJsonContext.Default.SavePathRequestDto);
            response.StatusCode.Should().Be(HttpStatusCode.Created);
            var saved = await response.Content.ReadFromJsonAsync(
                ContractJsonContext.Default.SavedPathDto);
            saved!.ManualRelations.Should().ContainSingle();

            var list = await client.GetFromJsonAsync(
                "/api/v1/saved-paths",
                ContractJsonContext.Default
                    .IReadOnlyListSavedPathSummaryDto);
            list.Should().ContainSingle()
                .Which.Name.Should().Be("API path");

            var privacyResponse = await client.PutAsJsonAsync(
                "/api/v1/privacy",
                new DesktopPrivacySettingsDto(false),
                ContractJsonContext.Default.DesktopPrivacySettingsDto);
            (await privacyResponse.Content.ReadFromJsonAsync(
                ContractJsonContext.Default.DesktopPrivacySettingsDto))!
                .HistoryEnabled.Should().BeFalse();

            (await client.DeleteAsync(
                $"/api/v1/saved-paths/{saved.Summary.Id}"))
                .StatusCode.Should().Be(HttpStatusCode.NoContent);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(root, recursive: true);
        }
    }

    private static PathResultDto EmptyPath() =>
        new(
            "query",
            new PathQueryDto(
                "default",
                new SymbolSelectorDto("a", null),
                new SymbolSelectorDto("b", null),
                PathStrategyDto.Shortest,
                8,
                5,
                [],
                []),
            [],
            null,
            new CompletenessDto(
                "complete",
                false,
                false,
                true,
                false,
                [],
                []));
}
