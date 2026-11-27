using System.Text.Json;
using Nimbi.Api.Libraries;
using Nimbi.Api.Sources;
using Nimbi.Api.Sources.Humble;
using Nimbi.Desktop.Mac;
using Photino.NET;

namespace Nimbi.Desktop;

internal sealed class HumbleDesktopImport(HumbleLibraryImport library, IntegrationDiagnostics diagnostics)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly Lazy<string> LibraryScript = new(() => MacSignInWindow.ReadScript("HumbleLibraryImport.js"));
    private static TaskCompletionSource<string?>? _pending;
    private static TaskCompletionSource<string?>? _launchPending;

    public async Task RunAtLaunchAsync(CancellationToken ct)
    {
        var pending = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (Interlocked.CompareExchange(ref _launchPending, pending, null) is not null) return;
        var attempt = diagnostics.Start("humble", "launch");
        library.ReportLaunchSync("syncing");
        try
        {
            MacSignInWindow.SyncHumble(HumbleSignIn.LibraryUrl, LibraryScript.Value, attempt, value => pending.TrySetResult(value));
            var reply = await pending.Task.WaitAsync(ct);
            ct.ThrowIfCancellationRequested();
            RecordBrowserResult(attempt, reply);
            switch (reply)
            {
                case "no-session":
                case "sign-in-required":
                    library.ReportLaunchSync(reply == "no-session" ? "skipped" : "needs-attention",
                        reply == "no-session" ? "Not connected" : "Sign in again using Connect Humble Bundle.");
                    break;
                case "superseded":
                    library.ReportLaunchSync("skipped");
                    break;
                case { } payload when payload.StartsWith('{'):
                    await ImportAsync(payload, attempt, ct);
                    library.ReportLaunchSync("synced");
                    break;
                default:
                    library.ReportLaunchSync("failed", DescribeFailure(reply));
                    break;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { attempt.Record("cancelled", "app-shutdown"); }
        catch (Exception error)
        {
            attempt.Record("failed", error.GetType().Name);
            library.ReportLaunchSync("failed", "Humble’s background import failed. Your existing library was kept.");
        }
        finally
        {
            Interlocked.CompareExchange(ref _launchPending, null, pending);
        }
    }

    public async Task RunAsync(PhotinoWindow window, CancellationToken ct)
    {
        var pending = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (Interlocked.CompareExchange(ref _pending, pending, null) is not null)
        {
            window.SendWebMessage(JsonSerializer.Serialize(new SignInResult(Error: "A Humble operation is already running."), Json));
            return;
        }
        var attempt = diagnostics.Start("humble", "manual");

        SignInResult result;
        try
        {
            MacSignInWindow.OpenHumble(HumbleSignIn.LibraryUrl, LibraryScript.Value, attempt, value => pending.TrySetResult(value));
            var reply = await pending.Task.WaitAsync(ct);
            RecordBrowserResult(attempt, reply);
            if (reply is null)
                result = new(Cancelled: true);
            else if (reply.StartsWith('{'))
                result = new(Import: await ImportAsync(reply, attempt, ct));
            else
                result = new(Error: DescribeFailure(reply));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            attempt.Record("cancelled", "app-shutdown");
            return;
        }
        catch (HumbleImportException error)
        {
            attempt.Record("failed", "invalid-import-payload");
            result = new(Error: error.Message);
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            attempt.Record("failed", error.GetType().Name);
            result = new(Error: "The Humble sign-in window could not open.");
        }
        catch (Exception error)
        {
            attempt.Record("failed", error.GetType().Name);
            result = new(Error: "Nimbi could not finish the Humble library import. Your existing library was kept.");
        }
        finally
        {
            Interlocked.CompareExchange(ref _pending, null, pending);
        }

        if (!ct.IsCancellationRequested)
            window.SendWebMessage(JsonSerializer.Serialize(result, Json));
    }

    private async Task<LibraryImportResult> ImportAsync(string payload, IntegrationDiagnostics.Attempt attempt, CancellationToken ct)
    {
        attempt.Record("import-started");
        var result = await library.ImportAsync(payload, ct);
        attempt.Record("completed", total: result.Imported, added: result.Added, updated: result.Updated);
        return result;
    }

    private static int? HttpStatus(string? reply) =>
        reply is { Length: 16 } && reply.StartsWith("library-http-", StringComparison.Ordinal) &&
        int.TryParse(reply.AsSpan(13), out var status) && status is >= 400 and <= 599 ? status : null;

    private static void RecordBrowserResult(IntegrationDiagnostics.Attempt attempt, string? reply)
    {
        if (reply?.StartsWith('{') == true)
        {
            attempt.Record("library-read");
            return;
        }
        switch (reply)
        {
            case null: attempt.Record("cancelled", "window-closed"); return;
            case "no-session" or "superseded": attempt.Record("skipped", reply); return;
            case "empty": attempt.Record("completed", "no-drm-free-releases", total: 0); return;
            case "sign-in-required" or "unavailable" or "timed-out" or "library-timeout" or "library-request-missing" or
                "library-response" or "library-rejected" or "library-network" or "library-redirect" or "library-changed":
                attempt.Record("failed", reply);
                return;
        }
        if (HttpStatus(reply) is { } status) attempt.Record("failed", "http-rejection", status: status);
        else attempt.Record("failed", "unknown-browser-result");
    }

    private static string DescribeFailure(string? reply)
    {
        var detail = reply switch
        {
            "no-session" or "sign-in-required" => "Humble requires you to sign in again.",
            "unavailable" => "The Humble website could not be loaded.",
            "timed-out" or "library-timeout" => "Humble took too long to return the library.",
            "library-request-missing" => "Humble’s library page did not send a request Nimbi could recognize.",
            "library-response" => "Nimbi could not read Humble’s library response format.",
            "library-rejected" => "Humble did not return the requested library page.",
            "library-network" => "The connection was interrupted while reading the Humble library.",
            "library-redirect" => "Humble redirected the library request. Try opening the Humble connection again.",
            "library-changed" => "Humble returned an incomplete or changing library. Try syncing again.",
            "empty" => "Nimbi read your Humble library but found no DRM-free releases.",
            _ when HttpStatus(reply) is { } status =>
                $"Humble rejected the library request (HTTP {status}).",
            _ => "Nimbi could not finish reading the Humble library."
        };
        return $"{detail} Your existing library was kept.";
    }

    public async Task ForgetSessionAsync(PhotinoWindow window, CancellationToken ct)
    {
        var pending = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        string? error = "A Humble import is already running.";
        if (Interlocked.CompareExchange(ref _pending, pending, null) is null)
        {
            try
            {
                MacSignInWindow.ForgetHumble(value => pending.TrySetResult(value));
                error = await pending.Task.WaitAsync(ct) == "cleared" ? null : "Nimbi could not clear the Humble sign-in.";
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
            {
                error = "Nimbi could not clear the Humble sign-in.";
            }
            finally
            {
                Interlocked.CompareExchange(ref _pending, null, pending);
            }
        }

        if (!ct.IsCancellationRequested)
            window.SendWebMessage(JsonSerializer.Serialize(new { Type = "humble-session-forgotten", Error = error }, Json));
    }

    private sealed record SignInResult(LibraryImportResult? Import = null, string? Error = null,
        bool Cancelled = false, string Type = "humble-sign-in");
}
