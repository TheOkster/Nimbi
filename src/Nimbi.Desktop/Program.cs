using System.Diagnostics;
using System.Drawing;
using System.Net;
using System.Net.Sockets;
using Nimbi.Api;
using Nimbi.Api.Sources.Epic;
using Nimbi.Api.Sources.Gog;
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
            var window = new PhotinoWindow()
                .SetTitle("Nimbi")
                .SetUseOsDefaultSize(false)
                .SetSize(new Size(1440, 960))
                .Center()
                .RegisterWebMessageReceivedHandler((_, message) => OpenProviderPage(message))
                .Load($"{url}/?desktop=photino");

            window.WaitForClose();
        }
        finally
        {
            using var shutdown = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await api.StopAsync(shutdown.Token);
            await api.DisposeAsync();
        }
    }

    private static void OpenProviderPage(string message)
    {
        var url = message switch
        {
            "artwork-setup:igdb" => "https://dev.twitch.tv/console/apps",
            "artwork-setup:steamgriddb" => "https://www.steamgriddb.com/profile/preferences/api",
            "sign-in:epic" => EpicSignIn.Url,
            "sign-in:gog" => GogSignIn.Url,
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
