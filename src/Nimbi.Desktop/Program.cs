using System.Diagnostics;
using System.Drawing;
using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.DependencyInjection;
using Nimbi.Api;
using Nimbi.Api.Sources;
using Nimbi.Api.Sources.Epic;
using Nimbi.Api.Sources.Gog;
using Nimbi.Api.Sources.Humble;
using Nimbi.Api.Sources.BattleNet;
using Nimbi.Api.Sources.Nintendo;
using Nimbi.Api.Sources.PlayStation;
using Nimbi.Api.Sources.Xbox;
using Photino.NET;

namespace Nimbi.Desktop;

internal static class Program
{
    [STAThread]
    public static async Task Main(string[] args)
    {
        if (!OperatingSystem.IsMacOS())
        {
            Console.Error.WriteLine("The Nimbi desktop host currently supports macOS only.");
            Environment.ExitCode = 1;
            return;
        }

        var dataDirectory = MacDataDirectory();
        var webRoot = Path.Combine(AppContext.BaseDirectory, "wwwroot");
        var catalogDefaults = Path.Combine(AppContext.BaseDirectory, "Data", "catalogs.defaults.json");
        RequireFile(Path.Combine(webRoot, "index.html"), "Run `npm run build` in web before launching Nimbi.");
        RequireFile(catalogDefaults, "The default catalog file was not included in the desktop build.");
        DesktopLibraryMigration.CopyFromDevelopmentLibrary(dataDirectory);

        var port = FindAvailablePort();
        var url = $"http://127.0.0.1:{port}";
        var api = NimbiApiHost.Build(args, new NimbiApiHostOptions(
            url,
            dataDirectory,
            catalogDefaults,
            webRoot));

        await api.StartAsync();
        try
        {
            var epicSignIn = new StoreDesktopSignIn(url);
            var gogSignIn = new StoreDesktopSignIn(url, StoreDesktopSignIn.Provider.Gog);
            var playStationSignIn = new StoreDesktopSignIn(url, StoreDesktopSignIn.Provider.PlayStation);
            var ubisoftSignIn = new StoreDesktopSignIn(url, StoreDesktopSignIn.Provider.Ubisoft);
            var xboxSignIn = new StoreDesktopSignIn(url, StoreDesktopSignIn.Provider.Xbox);
            var amazonSignIn = new StoreDesktopSignIn(url, StoreDesktopSignIn.Provider.Amazon);
            var nintendoImport = new NintendoDesktopImport(api.Services.GetRequiredService<NintendoLibraryImport>());
            var diagnostics = api.Services.GetRequiredService<IntegrationDiagnostics>();
            var battleNetImport = new BattleNetDesktopImport(api.Services.GetRequiredService<BattleNetLibraryImport>(), diagnostics);
            var humbleImport = new HumbleDesktopImport(api.Services.GetRequiredService<HumbleLibraryImport>(), diagnostics);
            var window = new PhotinoWindow()
                .SetTitle("Nimbi")
                .SetUseOsDefaultSize(false)
                .SetSize(new Size(1440, 960))
                .Center()
                .RegisterWebMessageReceivedHandler(async (sender, message) =>
                {
                    if (message == "sign-in:epic-native" && sender is PhotinoWindow host)
                        await epicSignIn.RunAsync(host);
                    else if (message == "sign-in:gog-native" && sender is PhotinoWindow gogHost)
                        await gogSignIn.RunAsync(gogHost);
                    else if (message == "sign-in:playstation-native" && sender is PhotinoWindow playStationHost)
                        await playStationSignIn.RunAsync(playStationHost);
                    else if (message == "sign-in:ubisoft-native" && sender is PhotinoWindow ubisoftHost)
                        await ubisoftSignIn.RunAsync(ubisoftHost);
                    else if (message == "sign-in:xbox-native" && sender is PhotinoWindow xboxHost)
                        await xboxSignIn.RunAsync(xboxHost);
                    else if (message == "sign-in:amazon-native" && sender is PhotinoWindow amazonHost)
                        await amazonSignIn.RunAsync(amazonHost);
                    else if (message == "sign-in:nintendo-native" && sender is PhotinoWindow nintendoHost)
                        await nintendoImport.RunAsync(nintendoHost, api.Lifetime.ApplicationStopping);
                    else if (message == "sign-in:battlenet-native" && sender is PhotinoWindow battleNetHost)
                        await battleNetImport.RunAsync(battleNetHost, api.Lifetime.ApplicationStopping);
                    else if (message == "battlenet-session:forget" && sender is PhotinoWindow battleNetSessionHost)
                        await battleNetImport.ForgetSessionAsync(battleNetSessionHost, api.Lifetime.ApplicationStopping);
                    else if (message == "sign-in:humble-native" && sender is PhotinoWindow humbleHost)
                        await humbleImport.RunAsync(humbleHost, api.Lifetime.ApplicationStopping);
                    else if (message == "humble-session:forget" && sender is PhotinoWindow humbleSessionHost)
                        await humbleImport.ForgetSessionAsync(humbleSessionHost, api.Lifetime.ApplicationStopping);
                    else if (message == "nintendo-session:forget" && sender is PhotinoWindow sessionHost)
                        await nintendoImport.ForgetSessionAsync(sessionHost, api.Lifetime.ApplicationStopping);
                    else if (message.StartsWith("nintendo-import:", StringComparison.Ordinal))
                        NintendoDesktopImport.UpdateWindow(message);
                    else if (message == "integration-logs:open")
                        OpenIntegrationLogs(diagnostics);
                    else
                        OpenProviderPage(message);
                })
                .Load($"{url}/?desktop=photino");

            _ = nintendoImport.RunAtLaunchAsync(api.Lifetime.ApplicationStopping);
            _ = battleNetImport.RunAtLaunchAsync(api.Lifetime.ApplicationStopping);
            _ = humbleImport.RunAtLaunchAsync(api.Lifetime.ApplicationStopping);
            window.WaitForClose();
        }
        finally
        {
            using var shutdown = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await api.StopAsync(shutdown.Token);
            await api.DisposeAsync();
        }
    }

    private static void OpenIntegrationLogs(IntegrationDiagnostics diagnostics)
    {
        if (!Directory.Exists(diagnostics.DirectoryPath)) return;
        using var finder = Process.Start(new ProcessStartInfo("/usr/bin/open") { ArgumentList = { diagnostics.DirectoryPath } });
    }

    private static void OpenProviderPage(string message)
    {
        var url = message switch
        {
            "artwork-setup:igdb" => "https://dev.twitch.tv/console/apps",
            "artwork-setup:steamgriddb" => "https://www.steamgriddb.com/profile/preferences/api",
            "sign-in:epic" => EpicSignIn.Url,
            "sign-in:gog" => GogSignIn.Url,
            "sign-in:playstation" => PlayStationSignIn.AccountPage,
            "sign-in:xbox" => XboxSignIn.Url,
            "sign-in:playstation-token" => PlayStationSignIn.NpssoPage,
            _ => null
        };
        if (url is null) return;
        using var browser = Process.Start(new ProcessStartInfo("/usr/bin/open") { ArgumentList = { url } });
    }

    private static string MacDataDirectory()
    {
        var configured = Environment.GetEnvironmentVariable("NIMBI_DATA_DIR");
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return Path.GetFullPath(configured);
        }

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Nimbi");
    }

    private static int FindAvailablePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }
        finally
        {
            listener.Stop();
        }
    }

    private static void RequireFile(string path, string message)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException(message, path);
        }
    }
}
