using System.Text.Json.Serialization;
using Nimbi.Api.Libraries;
using Nimbi.Api.Models;
using Nimbi.Api.Sources.Steam;

var builder = WebApplication.CreateBuilder(args);

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
    options.SerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase;
});

builder.Services.Configure<SteamOptions>(builder.Configuration.GetSection(SteamOptions.SectionName));

builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
        policy.WithOrigins("http://localhost:5173")
            .AllowAnyHeader()
            .AllowAnyMethod());
});

builder.Services.AddSingleton<ICatalogStore, FileCatalogStore>();
builder.Services.AddSingleton<ILibraryCatalog, LibraryCatalog>();
builder.Services.AddSingleton<SeedGameRepository>();
builder.Services.AddSingleton<ILibraryOverlayStore, FileLibraryOverlayStore>();
builder.Services.AddSingleton<OverlayGameRepository>();
builder.Services.AddSingleton<IGameRepository>(services => services.GetRequiredService<OverlayGameRepository>());
builder.Services.AddSingleton<IGameLibraryService, GameLibraryService>();
builder.Services.AddSingleton<ISteamConnectionStore, FileSteamConnectionStore>();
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
builder.Services.AddSingleton<SteamConnector>();
builder.Services.AddSingleton<SteamConnectionService>();

var app = builder.Build();

app.UseCors();

if (!app.Environment.IsDevelopment())
{
    app.UseHttpsRedirection();
}

app.MapGet("/api/health", () => Results.Ok(new { status = "ok" }));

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

app.Run();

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
