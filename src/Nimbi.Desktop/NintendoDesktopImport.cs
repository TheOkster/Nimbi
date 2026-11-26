using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Nimbi.Api.Sources.Nintendo;
using Photino.NET;

namespace Nimbi.Desktop;

internal sealed class NintendoDesktopImport(NintendoLibraryImport library)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly Lazy<string> PortalScript = new(() =>
    {
        using var stream = typeof(NintendoDesktopImport).Assembly.GetManifestResourceStream("NintendoPortalImport.js")
            ?? throw new InvalidOperationException("Nintendo portal script is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    });
    private readonly NativeResult _callback = Complete;
    private static TaskCompletionSource<string?>? _pending;

    public static void UpdateWindow(string message)
    {
        switch (message)
        {
            case "nintendo-import:show": ControlWindow(WindowAction.Show); break;
            case "nintendo-import:reload": ControlWindow(WindowAction.Reload); break;
            case "nintendo-import:cancel": ControlWindow(WindowAction.Cancel); break;
        }
    }

    public async Task RunAsync(PhotinoWindow window, CancellationToken ct)
    {
        var pending = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (Interlocked.CompareExchange(ref _pending, pending, null) is not null) return;

        Result result;
        try
        {
            Open(NintendoLibraryImport.PortalUrl, PortalScript.Value, _callback);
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
                ForgetSession(_callback);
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

    private static void Complete(IntPtr data) =>
        Volatile.Read(ref _pending)?.TrySetResult(Marshal.PtrToStringUTF8(data));

    private sealed record Result(NintendoImportResult? Import = null, string? Error = null, bool Cancelled = false,
        string Type = "nintendo-sign-in");

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void NativeResult(IntPtr data);

    private enum WindowAction { Show, Reload, Cancel }

    [DllImport("libNimbiEpicSignIn.dylib", EntryPoint = "NimbiOpenNintendoSignIn", CallingConvention = CallingConvention.Cdecl)]
    private static extern void Open([MarshalAs(UnmanagedType.LPUTF8Str)] string address,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string script, NativeResult callback);

    [DllImport("libNimbiEpicSignIn.dylib", EntryPoint = "NimbiControlNintendoSignIn", CallingConvention = CallingConvention.Cdecl)]
    private static extern void ControlWindow(WindowAction action);

    [DllImport("libNimbiEpicSignIn.dylib", EntryPoint = "NimbiForgetNintendoSession", CallingConvention = CallingConvention.Cdecl)]
    private static extern void ForgetSession(NativeResult callback);
}
