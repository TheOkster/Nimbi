using System.Text.Json;

namespace Nimbi.Api.Sources.Steam;

public interface ISteamConnectionStore
{
    Task<SteamConnectionDocument> LoadAsync(CancellationToken cancellationToken);
    Task SaveAsync(SteamConnectionDocument document, CancellationToken cancellationToken);
}

public sealed class FileSteamConnectionStore(IWebHostEnvironment environment) : ISteamConnectionStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private string Path => System.IO.Path.Combine(environment.ContentRootPath, "Data", "connections.user.json");

    public async Task<SteamConnectionDocument> LoadAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(Path))
        {
            return new SteamConnectionDocument();
        }

        await using var stream = File.OpenRead(Path);
        var parsed = await JsonSerializer.DeserializeAsync<SteamConnectionDocument>(stream, JsonOptions, cancellationToken);
        return parsed ?? new SteamConnectionDocument();
    }

    public async Task SaveAsync(SteamConnectionDocument document, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        await using var stream = File.Create(Path);
        await JsonSerializer.SerializeAsync(stream, document, JsonOptions, cancellationToken);
    }
}
