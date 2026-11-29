namespace Nimbi.Api.Models;

public static class CopyFormat
{
    public const string Digital = "Digital";
    public const string Physical = "Physical";
}

public enum LibrarySort
{
    RecentlyAdded,
    Title,
    Playtime,
    LastPlayed
}

public sealed record CatalogItem(
    string Id,
    string Label,
    string ShortLabel,
    string? IconUrl,
    int SortOrder,
    bool BuiltIn);

public sealed record PlatformCatalogItem(
    string Id,
    string Label,
    string ShortLabel,
    string? IconUrl,
    bool BuiltIn);

public sealed record CompletionStatus(
    string Id,
    string Label,
    string Accent,
    int SortOrder,
    bool BuiltIn)
{
    public const string DefaultAccent = "#A7AFBA";
}
