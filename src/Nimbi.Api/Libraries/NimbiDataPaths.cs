namespace Nimbi.Api.Libraries;

public sealed class NimbiDataPaths(IWebHostEnvironment environment, IConfiguration configuration)
{
    public string DataDirectory { get; } = Resolve(
        configuration["Nimbi:DataDirectory"] ?? Environment.GetEnvironmentVariable("NIMBI_DATA_DIR"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Nimbi"));

    public string CatalogDefaultsPath { get; } = Resolve(
        configuration["Nimbi:CatalogDefaultsPath"],
        Path.Combine(environment.ContentRootPath, "Data", "catalogs.defaults.json"));

    private static string Resolve(string? configured, string fallback) =>
        Path.GetFullPath(string.IsNullOrWhiteSpace(configured) ? fallback : configured);
}
