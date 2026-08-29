using System.Text.Json;
using System.Text.Json.Serialization;
using Nimbi.Api.Models;

namespace Nimbi.Api.Libraries;

public interface ILibraryOverlayStore
{
    Task<IReadOnlyDictionary<Guid, Game>> LoadAsync(CancellationToken cancellationToken);
    Task SaveAsync(IReadOnlyDictionary<Guid, Game> games, CancellationToken cancellationToken);
}

public sealed class FileLibraryOverlayStore(IWebHostEnvironment environment) : ILibraryOverlayStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private string Path => System.IO.Path.Combine(environment.ContentRootPath, "Data", "library.overlay.json");

    public async Task<IReadOnlyDictionary<Guid, Game>> LoadAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(Path))
        {
            return new Dictionary<Guid, Game>();
        }

        await using var stream = File.OpenRead(Path);
        var parsed = await JsonSerializer.DeserializeAsync<LibraryOverlayDocument>(stream, JsonOptions, cancellationToken);
        return parsed?.Games.ToDictionary(game => game.Id) ?? new Dictionary<Guid, Game>();
    }

    public async Task SaveAsync(IReadOnlyDictionary<Guid, Game> games, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        await using var stream = File.Create(Path);
        await JsonSerializer.SerializeAsync(
            stream,
            new LibraryOverlayDocument(games.Values.ToList()),
            JsonOptions,
            cancellationToken);
    }

    private sealed record LibraryOverlayDocument(IReadOnlyList<Game> Games);
}
