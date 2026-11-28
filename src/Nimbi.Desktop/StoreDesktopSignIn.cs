using System.Net.Http.Json;
using System.Text.Json;
using Nimbi.Api.Sources.Epic;
using Nimbi.Api.Sources.Gog;
using Nimbi.Api.Sources.PlayStation;
using Nimbi.Api.Sources.Ubisoft;
using Nimbi.Api.Sources.Xbox;
using Nimbi.Api.Sources.Amazon;
using Nimbi.Desktop.Mac;
using Photino.NET;

namespace Nimbi.Desktop;

internal sealed class StoreDesktopSignIn(string localUrl, StoreDesktopSignIn.Provider provider = StoreDesktopSignIn.Provider.Epic)
{
    internal enum Provider { Epic, Gog, PlayStation, Ubisoft, Xbox, Amazon }

    private static readonly HttpClient Http = new(new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false })
        { Timeout = TimeSpan.FromMinutes(5) };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static TaskCompletionSource<string?>? _pending;

    public async Task RunAsync(PhotinoWindow window)
    {
        var amazon = provider == Provider.Amazon ? AmazonSignIn.Create() : null;
        var (id, name, address) = provider switch
        {
            Provider.Gog => ("gog", "GOG", GogSignIn.Url),
            Provider.PlayStation => ("playstation", "PlayStation Network", PlayStationSignIn.AuthorizationUrl(Guid.NewGuid().ToString("N"))),
            Provider.Ubisoft => ("ubisoft", "Ubisoft Connect", UbisoftSignIn.Url),
            Provider.Xbox => ("xbox", "Xbox", XboxSignIn.Url + "&state=" + Guid.NewGuid().ToString("N")),
            Provider.Amazon => ("amazon", "Amazon Games", amazon!.Url),
            _ => ("epic", "Epic", EpicSignIn.Url)
        };
        var pending = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (Interlocked.CompareExchange(ref _pending, pending, null) is not null)
        {
            window.SendWebMessage(JsonSerializer.Serialize(
                new SignInResult(Error: "Another sign-in is already in progress.", Type: $"{id}-sign-in"), Json));
            return;
        }

        SignInResult result;
        try
        {
            var nativeProvider = provider switch
            {
                Provider.Gog => MacSignInWindow.Provider.Gog,
                Provider.PlayStation => MacSignInWindow.Provider.PlayStation,
                Provider.Ubisoft => MacSignInWindow.Provider.Ubisoft,
                Provider.Xbox => MacSignInWindow.Provider.Xbox,
                Provider.Amazon => MacSignInWindow.Provider.Amazon,
                _ => MacSignInWindow.Provider.Epic
            };
            MacSignInWindow.Open(nativeProvider, address, code => pending.TrySetResult(code));
            var code = await pending.Task;
            if (code is null)
            {
                result = new(Cancelled: true);
            }
            else if (code.Length == 0)
            {
                result = new(Error: $"{name} did not return an authorization code. Try the alternate sign-in in Settings.");
            }
            else
            {
                if (amazon is not null)
                    code = JsonSerializer.Serialize(new { Code = code, amazon.Verifier, amazon.Serial, amazon.ClientId });
                using var response = await Http.PostAsJsonAsync(
                    $"{localUrl}/api/sources/{id}/connect", new { code });
                result = response.IsSuccessStatusCode
                    ? new(Import: await response.Content.ReadFromJsonAsync<ImportResult>())
                    : new(Error: (await response.Content.ReadFromJsonAsync<ErrorResponse>())?.Error
                        ?? $"Nimbi could not connect your {name} account.");
            }
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            result = new(Error: "The sign-in window could not open. Try signing in with a code.");
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException or JsonException or NotSupportedException)
        {
            result = new(Error: $"Nimbi could not finish connecting to {name}. Try again.");
        }
        finally
        {
            Interlocked.CompareExchange(ref _pending, null, pending);
        }

        window.SendWebMessage(JsonSerializer.Serialize(result with { Type = $"{id}-sign-in" }, Json));
    }

    private sealed record SignInResult(ImportResult? Import = null, string? Error = null,
        bool Cancelled = false, string Type = "epic-sign-in");
    private sealed record ImportResult(int Added, int Updated);
    private sealed record ErrorResponse(string Error);
}
