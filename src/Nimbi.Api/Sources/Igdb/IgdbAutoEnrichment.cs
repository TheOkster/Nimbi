using System.Threading.Channels;
using Nimbi.Api.Libraries;
using Nimbi.Api.Models;

namespace Nimbi.Api.Sources.Igdb;

internal sealed class IgdbAutoEnrichment(IGameRepository library, IgdbEnricher igdb,
    ProviderCredentials credentials, LibraryUpdates updates, ILogger<IgdbAutoEnrichment> logger)
    : BackgroundService
{
    private readonly Channel<bool> _requests = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
    {
        SingleReader = true,
        FullMode = BoundedChannelFullMode.DropWrite
    });

    public void Request() => _requests.Writer.TryWrite(true);

    internal static bool ShouldEnrich(Game game, DateTimeOffset retryBefore) =>
        (game.Metadata is { IgdbMetadataComplete: true, IgdbId: > 0, IgdbStoreLinks: null }) ||
        IgdbEnricher.NeedsXboxReleasePlatforms(game) ||
        (game.Copies.Count > 0 &&
         game.Copies.All(copy => !copy.SourceId.Equals("steam", StringComparison.OrdinalIgnoreCase)) &&
         game.Metadata?.IgdbMetadataComplete != true &&
         (game.Metadata?.IgdbAutoLookupAt is not { } lastAttempt || lastAttempt <= retryBefore));

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        try
        {
            await foreach (var _ in _requests.Reader.ReadAllAsync(stoppingToken))
            {
                try
                {
                    // Check availability without reading the Keychain secret until work is needed.
                    if (!credentials.Status("igdb").Configured) continue;
                    var retryBefore = DateTimeOffset.UtcNow.AddDays(-30);
                    var games = await library.ListAsync(stoppingToken);
                    var ids = games.Where(game => ShouldEnrich(game, retryBefore)).Select(game => game.Id);
                    foreach (var batch in ids.Chunk(IgdbEnricher.MaxBatchSize))
                    {
                        var result = await igdb.EnrichAsync(batch, stoppingToken, retryBefore);
                        if (result.Enriched > 0) updates.NotifyUpdated();
                    }
                }
                catch (IgdbException error)
                {
                    logger.LogWarning("Automatic IGDB download stopped: {Reason}", error.Message);
                }
                catch (ArtworkException error)
                {
                    logger.LogWarning("Automatic IGDB download could not access saved credentials: {Reason}", error.Message);
                }
                catch (Exception error) when (!stoppingToken.IsCancellationRequested)
                {
                    logger.LogError(error, "Automatic IGDB download failed.");
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }
}
