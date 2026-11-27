using System.Text.Json;
using Microsoft.Data.Sqlite;
using Nimbi.Api.Sources.Nintendo;
using Nimbi.Desktop.Mac;
using Photino.NET;

namespace Nimbi.Desktop;

internal sealed class NintendoDesktopImport(NintendoLibraryImport library)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly Lazy<string> PortalScript = new(() => MacSignInWindow.ReadScript("NintendoPortalImport.js"));
    private static TaskCompletionSource<string?>? _pending;
    private static TaskCompletionSource<string?>? _launchPending;

    public async Task RunAtLaunchAsync(CancellationToken ct)
    {
        var pending = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (Interlocked.CompareExchange(ref _launchPending, pending, null) is not null) return;
        library.ReportLaunchSync("syncing");
        try
        {
            MacSignInWindow.SyncNintendo(NintendoLibraryImport.PortalUrl, PortalScript.Value, value => pending.TrySetResult(value));
            var reply = await pending.Task.WaitAsync(ct);
            ct.ThrowIfCancellationRequested();
            switch (reply)
            {
                case "no-session":
                case "superseded":
                    library.ReportLaunchSync("skipped");
                    break;
                case "sign-in-required":
                    library.ReportLaunchSync("needs-attention", "Sign in again using Import Nintendo library.");
                    break;
                case "timed-out":
                case "unavailable":
                case null:
                    library.ReportLaunchSync("failed", "Nintendo’s full card list could not be loaded. Your library was kept.");
                    break;
                default:
                    var result = library.Import(reply, ct);
                    library.ReportLaunchSync(result.Issues.Count == 0 ? "synced" : "partial",
                        result.Issues.Count == 0 ? null : $"{result.Issues.Count} Nintendo cards could not be imported.");
                    break;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception error)
        {
            Console.Error.WriteLine($"Nintendo launch sync failed ({error.GetType().Name}).");
            library.ReportLaunchSync("failed", "Nintendo’s background import failed. Your existing library was kept.");
        }
        finally
        {
            Interlocked.CompareExchange(ref _launchPending, null, pending);
        }
    }

    public static void UpdateWindow(string message)
    {
        switch (message)
        {
            case "nintendo-import:show": MacSignInWindow.ControlNintendo(MacSignInWindow.WindowAction.Show); break;
            case "nintendo-import:reload": MacSignInWindow.ControlNintendo(MacSignInWindow.WindowAction.Reload); break;
            case "nintendo-import:cancel": MacSignInWindow.ControlNintendo(MacSignInWindow.WindowAction.Cancel); break;
        }
    }

    public async Task RunAsync(PhotinoWindow window, CancellationToken ct)
    {
        var pending = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (Interlocked.CompareExchange(ref _pending, pending, null) is not null) return;

        Result result;
        try
        {
            MacSignInWindow.OpenNintendo(NintendoLibraryImport.PortalUrl, PortalScript.Value, value => pending.TrySetResult(value));
            var cards = await pending.Task.WaitAsync(ct);
            if (cards is null)
                result = new(Cancelled: true);
            else if (cards.Length == 0)
                result = new(Error: "Nimbi could not load the Nintendo Account card list. Check your connection and try signing in again.");
            else
                result = new(Import: library.Import(cards, ct));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return;
        }
        catch (NintendoImportException error)
        {
            result = new(Error: error.Message);
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            result = new(Error: "Nintendo returned unexpected Virtual Game Cards data. Your existing library was kept.");
        }
        catch (SqliteException)
        {
            result = new(Error: "Nimbi could not save the Nintendo import. Try again once your library is available.");
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            result = new(Error: "The Nintendo sign-in window could not open.");
        }
        finally
        {
            Interlocked.CompareExchange(ref _pending, null, pending);
        }

        if (!ct.IsCancellationRequested) window.SendWebMessage(JsonSerializer.Serialize(result, Json));
    }

    public async Task ForgetSessionAsync(PhotinoWindow window, CancellationToken ct)
    {
        var pending = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        string? error = "A Nintendo import is already running.";
        if (Interlocked.CompareExchange(ref _pending, pending, null) is null)
        {
            try
            {
                MacSignInWindow.ForgetNintendo(value => pending.TrySetResult(value));
                error = await pending.Task.WaitAsync(ct) == "cleared" ? null : "Nimbi could not clear the Nintendo sign-in.";
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
            {
                error = "Nimbi could not clear the Nintendo sign-in.";
            }
            finally
            {
                Interlocked.CompareExchange(ref _pending, null, pending);
            }
        }

        if (!ct.IsCancellationRequested)
            window.SendWebMessage(JsonSerializer.Serialize(new { Type = "nintendo-session-forgotten", Error = error }, Json));
    }

    private sealed record Result(NintendoImportResult? Import = null, string? Error = null, bool Cancelled = false,
        string Type = "nintendo-sign-in");
}
