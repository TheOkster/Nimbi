using System.Text.Json.Serialization;
using Microsoft.Extensions.FileProviders;
using Nimbi.Api.Libraries;
using Nimbi.Api.Libraries.Sqlite;
using Nimbi.Api.Models;
using Nimbi.Api.Sources;
using Nimbi.Api.Sources.Epic;
using Nimbi.Api.Sources.Ea;
using Nimbi.Api.Sources.Ubisoft;
using Nimbi.Api.Sources.Gog;
using Nimbi.Api.Sources.Igdb;
using Nimbi.Api.Sources.Nintendo;
using Nimbi.Api.Sources.PlayStation;
using Nimbi.Api.Sources.Steam;
using Nimbi.Api.Sources.Humble;
using Nimbi.Api.Sources.BattleNet;
using Nimbi.Api.Sources.Xbox;
using Nimbi.Api.Sources.Amazon;

namespace Nimbi.Api;

public sealed record NimbiApiHostOptions(
    string Url,
    string? DataDirectory = null,
    string? CatalogDefaultsPath = null,
    string? StaticFilesPath = null);

public static class NimbiApiHost
{
public static WebApplication Build(string[] args, NimbiApiHostOptions? hostOptions = null)
{
var builder = WebApplication.CreateBuilder(args);

builder.Configuration.AddUserSecrets(typeof(NimbiApiHost).Assembly, optional: true);
if (!string.IsNullOrWhiteSpace(hostOptions?.DataDirectory))
{
    builder.Configuration["Nimbi:DataDirectory"] = hostOptions.DataDirectory;
}
if (!string.IsNullOrWhiteSpace(hostOptions?.CatalogDefaultsPath))
{
    builder.Configuration["Nimbi:CatalogDefaultsPath"] = hostOptions.CatalogDefaultsPath;
}
if (!string.IsNullOrWhiteSpace(hostOptions?.Url))
{
    builder.WebHost.UseUrls(hostOptions.Url);
    builder.Configuration["Steam:ClientOrigin"] = hostOptions.Url;
    builder.Configuration["Steam:Realm"] = hostOptions.Url;
    builder.Configuration["Steam:DesktopClient"] = (hostOptions.StaticFilesPath is not null).ToString();
}

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
    options.SerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase;
});

builder.Services.Configure<SteamOptions>(builder.Configuration.GetSection(SteamOptions.SectionName));
builder.Services.Configure<IgdbOptions>(builder.Configuration.GetSection("Igdb"));
builder.Services.Configure<SteamGridDbOptions>(builder.Configuration.GetSection("SteamGridDb"));
builder.Services.AddHttpClient("Twitch", client =>
{
    client.BaseAddress = new Uri("https://id.twitch.tv/");
    client.Timeout = TimeSpan.FromSeconds(20);
});
builder.Services.AddHttpClient("Igdb", client =>
{
    client.BaseAddress = new Uri("https://api.igdb.com/v4/");
    client.Timeout = TimeSpan.FromSeconds(20);
});
builder.Services.AddSingleton<IgdbClient>();
builder.Services.AddSingleton<IgdbEnricher>();
builder.Services.AddSingleton<LibraryUpdates>();
builder.Services.AddSingleton<IgdbAutoEnrichment>();
builder.Services.AddHostedService(services => services.GetRequiredService<IgdbAutoEnrichment>());
builder.Services.AddSingleton(services => new NintendoLibraryImport(
    services.GetRequiredService<SqliteGameRepository>(),
    services.GetRequiredService<IgdbAutoEnrichment>(),
    services.GetRequiredService<LibraryUpdates>()));
builder.Services.AddHttpClient("SteamGridDB", client =>
{
    client.BaseAddress = new Uri("https://www.steamgriddb.com/api/v2/");
    client.Timeout = TimeSpan.FromSeconds(20);
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddSingleton<SteamGridDbClient>();
builder.Services.AddSingleton<ProviderCredentials>();
builder.Services.AddSingleton<SqliteArtworkStore>();
builder.Services.AddSingleton(services => new BattleNetLibraryImport(
    services.GetRequiredService<SqliteGameRepository>(),
    services.GetRequiredService<SqliteStoreConnections>(),
    services.GetRequiredService<IgdbAutoEnrichment>(),
    services.GetRequiredService<LibraryUpdates>()));
builder.Services.AddSingleton(services => new HumbleLibraryImport(
    services.GetRequiredService<SqliteGameRepository>(),
    services.GetRequiredService<SqliteStoreConnections>(),
    services.GetRequiredService<IgdbAutoEnrichment>(),
    services.GetRequiredService<LibraryUpdates>()));

builder.Services.AddCors(options =>
{
    var origins = new[] { "http://localhost:5173", hostOptions?.Url }
        .Where(value => !string.IsNullOrWhiteSpace(value))
        .Cast<string>()
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToArray();
    options.AddDefaultPolicy(policy =>
        policy.WithOrigins(origins)
            .AllowAnyHeader()
            .AllowAnyMethod());
});

builder.Services.AddSingleton<NimbiDb>();
builder.Services.AddSingleton<NimbiDataPaths>();
builder.Services.AddSingleton<IntegrationDiagnostics>();
builder.Services.AddSingleton<ICatalogStore, SqliteCatalogStore>();
builder.Services.AddSingleton<ILibraryCatalog, LibraryCatalog>();
builder.Services.AddSingleton<SqliteGameRepository>();
builder.Services.AddSingleton<IGameRepository>(services => services.GetRequiredService<SqliteGameRepository>());
builder.Services.AddSingleton<IAchievementStore, SqliteAchievementStore>();
builder.Services.AddSingleton<IGameLibraryService, GameLibraryService>();
builder.Services.AddSingleton<ISteamConnectionStore, SqliteSteamConnectionStore>();
builder.Services.AddSingleton<SteamOpenIdState>();
builder.Services.AddHttpClient<SteamOpenIdClient>(ConfigureSteamClient);
builder.Services.AddHttpClient<SteamCommunityClient>(client =>
{
    ConfigureSteamClient(client);
    client.BaseAddress = new Uri("https://steamcommunity.com");
});
builder.Services.AddHttpClient<SteamWebApiClient>(client =>
{
    ConfigureSteamClient(client);
    client.BaseAddress = new Uri("https://api.steampowered.com");
});
builder.Services.AddHttpClient("SteamStore", client =>
{
    ConfigureSteamClient(client);
    client.BaseAddress = new Uri("https://store.steampowered.com/");
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddSingleton<SteamStoreMetadata>();
builder.Services.AddHttpClient<EpicClient>(client => client.Timeout = TimeSpan.FromSeconds(25))
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddHttpClient<EaClient>(client => client.Timeout = TimeSpan.FromSeconds(25))
    .RemoveAllLoggers()
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
builder.Services.AddHttpClient<UbisoftClient>(client => client.Timeout = TimeSpan.FromSeconds(25))
    .RemoveAllLoggers()
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
builder.Services.AddHttpClient<GogClient>(client => client.Timeout = TimeSpan.FromSeconds(25))
    // GOG's token endpoint requires credentials in the query string.
    .RemoveAllLoggers()
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
builder.Services.AddHttpClient<PlayStationClient>(client => client.Timeout = TimeSpan.FromSeconds(25))
    .RemoveAllLoggers()
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
builder.Services.AddHttpClient<XboxClient>(client => client.Timeout = TimeSpan.FromSeconds(30))
    .RemoveAllLoggers()
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
builder.Services.AddHttpClient<AmazonClient>(client => client.Timeout = TimeSpan.FromSeconds(30))
    .RemoveAllLoggers()
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
builder.Services.AddSingleton<SqliteStoreConnections>();
builder.Services.AddSingleton<StoreConnectionService<EpicClient>>();
builder.Services.AddSingleton<StoreConnectionService<EaClient>>();
builder.Services.AddSingleton<StoreConnectionService<UbisoftClient>>();
builder.Services.AddSingleton<StoreConnectionService<GogClient>>();
builder.Services.AddSingleton<StoreConnectionService<PlayStationClient>>();
builder.Services.AddSingleton<StoreConnectionService<XboxClient>>();
builder.Services.AddSingleton<StoreConnectionService<AmazonClient>>();
builder.Services.AddSingleton<GogActivityQueue>();
builder.Services.AddHostedService<GogActivityWorker>();
builder.Services.AddSingleton<SteamConnector>();
builder.Services.AddSingleton<SteamConnectionService>();
if (hostOptions?.StaticFilesPath is not null)
    builder.Services.AddHostedService<StartupSyncWorker>();

var app = builder.Build();

app.Services.GetRequiredService<NimbiDb>().EnsureInitialized();
app.Services.GetRequiredService<SqliteGameRepository>()
    .ImportLegacyLibrary(app.Services.GetRequiredService<NimbiDataPaths>().DataDirectory);
app.Services.GetRequiredService<IgdbAutoEnrichment>().Request();

app.UseCors();

if (!string.IsNullOrWhiteSpace(hostOptions?.StaticFilesPath)
    && Directory.Exists(hostOptions.StaticFilesPath))
{
    var webFiles = new PhysicalFileProvider(hostOptions.StaticFilesPath);
    app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = webFiles });
    app.UseStaticFiles(new StaticFileOptions { FileProvider = webFiles });
}

if (hostOptions is null && !app.Environment.IsDevelopment())
{
    app.UseHttpsRedirection();
}

app.MapGet("/api/health", () => Results.Ok(new { status = "ok" }));

app.MapLibraryEdits();
app.MapHumbleAccount();
app.MapBattleNetAccount();
app.MapProviderCapabilities(hostOptions?.StaticFilesPath is not null);
app.MapIgdb();
app.MapSteamMetadata();
app.MapStoreAccount<EpicClient>("epic");
app.MapStoreAccount<EaClient>("ea");
app.MapStoreAccount<UbisoftClient>("ubisoft");
app.MapStoreAccount<GogClient>("gog");
app.MapStoreAccount<PlayStationClient>("playstation");
app.MapStoreAccount<XboxClient>("xbox");
app.MapStoreAccount<AmazonClient>("amazon");
app.MapGet("/api/library/revision", (GogActivityQueue queue, LibraryUpdates updates, HttpContext context) =>
{
    context.Response.Headers.CacheControl = "no-store";
    return new { revision = updates.Revision, gogActivitySyncing = queue.IsSyncing, providerSyncs = updates.ProviderSyncs };
});
// Retain the previous status route for clients built before the library revision endpoint.
app.MapGet("/api/sources/gog/activity-revision", (GogActivityQueue queue, LibraryUpdates updates, HttpContext context) =>
{
    context.Response.Headers.CacheControl = "no-store";
    return new { revision = updates.Revision, syncing = queue.IsSyncing };
});
app.MapArtwork();

app.MapGet("/api/games", async (
    string? search,
    string? platforms,
    string? sources,
    string? formats,
    string? statuses,
    string? sort,
    IGameLibraryService library,
    CancellationToken cancellationToken) =>
{
    var parsedSort = Enum.TryParse<LibrarySort>(sort, true, out var sortValue)
        ? sortValue
        : LibrarySort.RecentlyAdded;

    var result = await library.QueryAsync(
        new LibraryQuery(
            search,
            ParseIds(platforms),
            ParseIds(sources),
            ParseIds(formats),
            ParseIds(statuses),
            parsedSort),
        cancellationToken);

    return Results.Ok(result);
});

app.MapGet("/api/games/{id:guid}", async (
    Guid id,
    IGameLibraryService library,
    CancellationToken cancellationToken) =>
{
    var game = await library.GetByIdAsync(id, cancellationToken);
    return game is null ? Results.NotFound() : Results.Ok(game);
});

app.MapGet("/api/catalog", (ILibraryCatalog catalog) => Results.Ok(catalog.Snapshot));

app.MapPost("/api/catalog/metadata/{kind}", async (string kind, CreateCatalogItemRequest body,
    ILibraryCatalog catalog, CancellationToken cancellationToken) => await AddCatalogItemAsync(
        () => catalog.AddMetadataAsync(kind, body, cancellationToken), item => $"/api/catalog/metadata/{kind}/{item.Id}"));

app.MapPost("/api/catalog/platforms", async (
    CreateCatalogItemRequest body,
    ILibraryCatalog catalog,
    CancellationToken cancellationToken) =>
    await AddCatalogItemAsync(
        () => catalog.AddPlatformAsync(body, cancellationToken),
        item => $"/api/catalog/platforms/{item.Id}"));

app.MapPost("/api/catalog/sources", async (
    CreateCatalogItemRequest body,
    ILibraryCatalog catalog,
    CancellationToken cancellationToken) =>
    await AddCatalogItemAsync(
        () => catalog.AddSourceAsync(body, cancellationToken),
        item => $"/api/catalog/sources/{item.Id}"));

app.MapPost("/api/catalog/storefronts", async (
    CreateCatalogItemRequest body,
    ILibraryCatalog catalog,
    CancellationToken cancellationToken) =>
    await AddCatalogItemAsync(
        () => catalog.AddStorefrontAsync(body, cancellationToken),
        item => $"/api/catalog/storefronts/{item.Id}"));

app.MapPost("/api/catalog/statuses", async (
    CreateCompletionStatusRequest body,
    ILibraryCatalog catalog,
    CancellationToken cancellationToken) =>
    await AddCatalogItemAsync(
        () => catalog.AddStatusAsync(body, cancellationToken),
        item => $"/api/catalog/statuses/{item.Id}"));

app.MapGet("/api/sources/steam", async (SteamConnectionService steam, CancellationToken cancellationToken) =>
    Results.Ok(await steam.GetStatusAsync(cancellationToken)));

app.MapGet("/api/sources/steam/connect", (SteamConnectionService steam) =>
    Results.Redirect(steam.CreateConnectUrl()));

app.MapGet("/api/sources/steam/callback", async (
    HttpRequest request,
    SteamConnectionService steam,
    CancellationToken cancellationToken) =>
    Results.Redirect(await steam.CompleteConnectAsync(request.Query, cancellationToken)));

app.MapPost("/api/sources/steam/sync", async (SteamConnectionService steam, CancellationToken cancellationToken) =>
{
    try
    {
        return Results.Ok(await steam.SyncAsync(cancellationToken));
    }
    catch (SteamImportException ex)
    {
        var status = ex.ClientCode == "rate_limited" ? StatusCodes.Status429TooManyRequests : StatusCodes.Status400BadRequest;
        return Results.Json(new { error = ex.Message, code = ex.ClientCode }, statusCode: status);
    }
});

app.MapDelete("/api/sources/steam", async (SteamConnectionService steam, CancellationToken cancellationToken) =>
{
    await steam.DisconnectAsync(cancellationToken);
    return Results.NoContent();
});

if (!string.IsNullOrWhiteSpace(hostOptions?.StaticFilesPath))
{
    app.MapFallback(async context =>
    {
        if (context.Request.Path.StartsWithSegments("/api"))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        var indexPath = Path.Combine(hostOptions.StaticFilesPath, "index.html");
        if (!File.Exists(indexPath))
        {
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            await context.Response.WriteAsync("Nimbi web assets were not found.");
            return;
        }

        context.Response.ContentType = "text/html; charset=utf-8";
        await context.Response.SendFileAsync(indexPath);
    });
}

return app;
}

static void ConfigureSteamClient(HttpClient client)
{
    client.Timeout = TimeSpan.FromSeconds(20);
    client.DefaultRequestHeaders.TryAddWithoutValidation(
        "User-Agent",
        "Nimbi/0.1 (game library; public Steam profile sync)");
}

static async Task<IResult> AddCatalogItemAsync<T>(Func<Task<T>> add, Func<T, string> location)
{
    try
    {
        var item = await add();
        return Results.Created(location(item), item);
    }
    catch (ArgumentException ex)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
}

static IReadOnlyList<string> ParseIds(string? raw)
{
    if (string.IsNullOrWhiteSpace(raw))
    {
        return [];
    }

    return raw
        .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToList();
}
}
