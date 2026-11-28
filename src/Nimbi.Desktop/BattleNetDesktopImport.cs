using System.Text.Json;
using Nimbi.Api.Libraries;
using Nimbi.Api.Sources;
using Nimbi.Api.Sources.BattleNet;
using Nimbi.Desktop.Mac;
using Photino.NET;

namespace Nimbi.Desktop;

internal sealed class BattleNetDesktopImport(BattleNetLibraryImport library, IntegrationDiagnostics diagnostics)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly Lazy<string> LibraryScript = new(() => MacSignInWindow.ReadScript("BattleNetLibraryImport.js"));
    private static TaskCompletionSource<string?>? _pending;
    private static TaskCompletionSource<string?>? _launchPending;

    public async Task RunAtLaunchAsync(CancellationToken ct)
    {
        var attempt = diagnostics.Start("battlenet", "launch");
        if (!library.Status().Connected) { attempt.Record("skipped", "not-connected"); return; }
        var pending = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (Interlocked.CompareExchange(ref _launchPending, pending, null) is not null) { attempt.Record("skipped", "already-running"); return; }
        library.ReportLaunchSync("syncing");
        try
        {
            string? reply;
            for (var retry = 0; ; retry++)
            {
                var current = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
                MacSignInWindow.SyncBattleNet(BattleNetSignIn.LibraryUrl, LibraryScript.Value, attempt, value => current.TrySetResult(value));
                reply = await current.Task.WaitAsync(ct);
                if (!library.Status().Connected) { reply = "superseded"; break; }
                if (reply != "superseded" || retry >= 11) break;
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
            }
            ct.ThrowIfCancellationRequested();
            RecordBrowserResult(attempt, reply);
            switch (reply)
            {
                case "no-session":
                case "sign-in-required":
                case "library-http-401":
                    library.ReportLaunchSync("needs-attention", "Sign in again using Connect Battle.net.");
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
        catch (BattleNetImportException)
        {
            attempt.Record("failed", "invalid-import-payload");
            library.ReportLaunchSync("failed", "Battle.net returned an unreadable library.");
        }
        catch (Exception error)
        {
            attempt.Record("failed", error.GetType().Name);
            library.ReportLaunchSync("failed", "Battle.net’s background import failed. Your existing library was kept.");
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
            window.SendWebMessage(JsonSerializer.Serialize(new SignInResult(Error: "A Battle.net operation is already running."), Json));
            return;
        }
        var attempt = diagnostics.Start("battlenet", "manual");

        SignInResult result;
        try
        {
            MacSignInWindow.OpenBattleNet(BattleNetSignIn.LibraryUrl, LibraryScript.Value, attempt, value => pending.TrySetResult(value));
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
        catch (BattleNetImportException error)
        {
            attempt.Record("failed", "invalid-import-payload");
            result = new(Error: error.Message);
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            attempt.Record("failed", error.GetType().Name);
            result = new(Error: "The Battle.net sign-in window could not open.");
        }
        catch (Exception error)
        {
            attempt.Record("failed", error.GetType().Name);
            result = new(Error: "Nimbi could not finish the Battle.net library import. Your existing library was kept.");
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
        var result = await library.ImportAsync(payload, ct, attempt);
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
            attempt.Record("requests-completed");
            return;
        }
        switch (reply)
        {
            case null: attempt.Record("cancelled", "window-closed"); return;
            case "no-session": attempt.Record("failed", "sign-in-required"); return;
            case "superseded": attempt.Record("skipped", reply); return;
            case "empty": attempt.Record("completed", "no-games", total: 0); return;
            case "sign-in-required" or "unavailable" or "timed-out" or "library-timeout" or "library-script-failed" or "library-request-missing" or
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
            "no-session" or "sign-in-required" or "library-http-401" => "Battle.net requires you to sign in again.",
            "unavailable" => "The Battle.net website could not be loaded.",
            "timed-out" or "library-timeout" => "Battle.net took too long to return the library.",
            "library-request-missing" => "Battle.net’s library page did not send a request Nimbi could recognize.",
            "library-response" => "Nimbi could not read Battle.net’s library response format.",
            "library-script-failed" => "Nimbi could not start reading the Battle.net library.",
            "library-rejected" => "Battle.net did not return the requested library page.",
            "library-network" => "The connection was interrupted while reading the Battle.net library.",
            "library-redirect" => "Battle.net redirected the library request. Try opening the Battle.net connection again.",
            "library-changed" => "Battle.net returned an incomplete or changing library. Try syncing again.",
            "empty" => "Nimbi read your Battle.net library but found no games.",
            _ when HttpStatus(reply) is { } status =>
                $"Battle.net rejected the library request (HTTP {status}).",
            _ => "Nimbi could not finish reading the Battle.net library."
        };
        return $"{detail} Your existing library was kept.";
    }

    public async Task ForgetSessionAsync(PhotinoWindow window, CancellationToken ct)
    {
        var pending = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        string? error = "A Battle.net import is already running.";
        if (Interlocked.CompareExchange(ref _pending, pending, null) is null)
        {
            try
            {
                MacSignInWindow.ForgetBattleNet(value => pending.TrySetResult(value));
                error = await pending.Task.WaitAsync(ct) == "cleared" ? null : "Nimbi could not clear the Battle.net sign-in.";
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
            {
                error = "Nimbi could not clear the Battle.net sign-in.";
            }
            finally
            {
                Interlocked.CompareExchange(ref _pending, null, pending);
            }
        }

        if (!ct.IsCancellationRequested)
            window.SendWebMessage(JsonSerializer.Serialize(new { Type = "battlenet-session-forgotten", Error = error }, Json));
    }

    private sealed record SignInResult(LibraryImportResult? Import = null, string? Error = null,
        bool Cancelled = false, string Type = "battlenet-sign-in");
}
