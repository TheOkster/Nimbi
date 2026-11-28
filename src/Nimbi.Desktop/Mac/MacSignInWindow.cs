using System.Runtime.InteropServices;
using System.Text.Json;
using Nimbi.Api.Sources;
using static Nimbi.Desktop.Mac.MacRuntime;

namespace Nimbi.Desktop.Mac;

internal sealed class MacSignInWindow
{
    internal enum Provider { Epic, Gog, PlayStation, Nintendo, Ubisoft, Humble, BattleNet, Xbox, Amazon }
    internal enum WindowAction { Show, Reload, Cancel }

    private const string NintendoHandler = "nimbiNintendoImport";
    private const string BattleNetHandler = "nimbiBattleNetImport";
    private const string HumbleHandler = "nimbiHumbleImport";
    private const string GogHandler = "nimbiGogDiagnostic";
    private const string UbisoftHandler = "nimbiUbisoftSignIn";
    private static readonly string[] GogEvents = [
        "trace ready", "submit control pressed", "disabled submit control pressed", "submit control clicked",
        "form validation blocked submission", "form submit event", "fetch called", "fetch resolved",
        "fetch rejected", "XHR send called", "XHR completed with HTTP response", "XHR ended without HTTP response",
        "page reported a script error", "page reported an unhandled rejection"
    ];
    private static readonly Lazy<IntPtr> DelegateClass = new(RegisterDelegate);
    private static readonly Lazy<string> GogScript = new(() => ReadScript("GogSignInDiagnostic.js"));
    private static MacSignInWindow? _active;
    private static bool _clearingNintendo;
    private static int _nintendoSessionRevision;
    private static IntPtr _nintendoStore;
    private static bool _clearingBattleNet;
    private static int _battleNetSessionRevision;
    private static IntPtr _battleNetStore;
    private static bool _clearingHumble;
    private static int _humbleSessionRevision;
    private static IntPtr _humbleStore;

    private readonly Provider _provider;
    private readonly bool _silent;
    private readonly string? _oauthState;
    private readonly string? _messageHandler;
    private readonly IntegrationDiagnostics.Attempt? _diagnostics;
    private Action<string?>? _result;
    private IntPtr _window, _browser, _controller, _delegate;
    private bool _nintendoBackgrounded;
    private string? _battleNetScript;
    private bool _battleNetReading;

    private MacSignInWindow(Provider provider, bool silent, string? oauthState, Action<string?> result,
        IntegrationDiagnostics.Attempt? diagnostics)
    {
        _provider = provider;
        _silent = silent;
        _oauthState = oauthState;
        _result = result;
        _diagnostics = diagnostics;
        _messageHandler = provider == Provider.Ubisoft ? UbisoftHandler : provider == Provider.Nintendo ? NintendoHandler :
            provider == Provider.Humble ? HumbleHandler : provider == Provider.BattleNet ? BattleNetHandler :
            provider == Provider.Gog && Environment.GetEnvironmentVariable("NIMBI_GOG_TRACE") == "1" ? GogHandler : null;
    }

    public static string ReadScript(string resourceName)
    {
        using var stream = typeof(MacSignInWindow).Assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Missing embedded script: {resourceName}");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    public static void Open(Provider provider, string address, Action<string?> result) =>
        OnMain(() => Start(provider, address, null, false, result));

    public static void OpenNintendo(string address, string script, Action<string?> result) =>
        OnMain(() => Start(Provider.Nintendo, address, script, false, result));

    public static void OpenHumble(string address, string script, IntegrationDiagnostics.Attempt diagnostics, Action<string?> result) =>
        OnMain(() => Start(Provider.Humble, address, script, false, result, diagnostics));

    public static void SyncHumble(string address, string script, IntegrationDiagnostics.Attempt diagnostics, Action<string?> result) =>
        OnMain(() =>
        {
            var probing = true;
            diagnostics.Record("session-check-started");
            try
            {
                LoadFrameworks();
                var store = HumbleStore();
                var revision = _humbleSessionRevision;
                After(TimeSpan.FromSeconds(10), () =>
                {
                    if (!probing) return;
                    probing = false;
                    diagnostics.Record("session-check-failed", "timed-out");
                    result("unavailable");
                });
                WithBlock(cookies =>
                {
                    if (!probing) return;
                    probing = false;
                    try
                    {
                        if (_active is not null || _clearingHumble || revision != _humbleSessionRevision)
                        {
                            result("superseded");
                            return;
                        }
                        if (HasHumbleCookies(cookies))
                        {
                            diagnostics.Record("session-found");
                            Start(Provider.Humble, address, script, true, result, diagnostics);
                        }
                        else result("no-session");
                    }
                    catch (Exception error)
                    {
                        diagnostics.Record("session-check-failed", error.GetType().Name);
                        LogCallbackFailure(error);
                        result("unavailable");
                    }
                }, block => Tell(Send(store, "httpCookieStore"), "getAllCookies:", block));
            }
            catch (Exception error)
            {
                probing = false;
                diagnostics.Record("session-check-failed", error.GetType().Name);
                LogCallbackFailure(error);
                result("unavailable");
            }
        });

    public static void OpenBattleNet(string address, string script, IntegrationDiagnostics.Attempt diagnostics, Action<string?> result) =>
        OnMain(() => Start(Provider.BattleNet, address, script, false, result, diagnostics));

    public static void SyncBattleNet(string address, string script, IntegrationDiagnostics.Attempt diagnostics, Action<string?> result) =>
        OnMain(() =>
        {
            var probing = true;
            diagnostics.Record("session-check-started");
            try
            {
                LoadFrameworks();
                var store = BattleNetStore();
                var revision = _battleNetSessionRevision;
                After(TimeSpan.FromSeconds(10), () =>
                {
                    if (!probing) return;
                    probing = false;
                    diagnostics.Record("session-check-failed", "timed-out");
                    result("unavailable");
                });
                WithBlock(cookies =>
                {
                    if (!probing) return;
                    probing = false;
                    try
                    {
                        if (_active is not null || _clearingBattleNet || revision != _battleNetSessionRevision)
                        {
                            result("superseded");
                            return;
                        }
                        if (HasBattleNetCookies(cookies))
                        {
                            diagnostics.Record("session-found");
                            Start(Provider.BattleNet, address, script, true, result, diagnostics);
                        }
                        else result("no-session");
                    }
                    catch (Exception error)
                    {
                        diagnostics.Record("session-check-failed", error.GetType().Name);
                        LogCallbackFailure(error);
                        result("unavailable");
                    }
                }, block => Tell(Send(store, "httpCookieStore"), "getAllCookies:", block));
            }
            catch (Exception error)
            {
                probing = false;
                diagnostics.Record("session-check-failed", error.GetType().Name);
                LogCallbackFailure(error);
                result("unavailable");
            }
        });

    public static void SyncNintendo(string address, string script, Action<string?> result) =>
        OnMain(() =>
        {
            var probing = true;
            try
            {
                LoadFrameworks();
                var store = NintendoStore();
                var revision = _nintendoSessionRevision;
                After(TimeSpan.FromSeconds(10), () =>
                {
                    if (!probing) return;
                    probing = false;
                    result("unavailable");
                });
                WithBlock(cookies =>
                {
                    if (!probing) return;
                    probing = false;
                    try
                    {
                        if (_active is not null || _clearingNintendo || revision != _nintendoSessionRevision)
                        {
                            result("superseded");
                            return;
                        }
                        if (HasNintendoCookies(cookies)) Start(Provider.Nintendo, address, script, true, result);
                        else result("no-session");
                    }
                    catch (Exception error)
                    {
                        LogCallbackFailure(error);
                        result("unavailable");
                    }
                }, block => Tell(Send(store, "httpCookieStore"), "getAllCookies:", block));
            }
            catch (Exception error)
            {
                probing = false;
                LogCallbackFailure(error);
                result("unavailable");
            }
        });

    public static void ControlNintendo(WindowAction action) => OnMain(() =>
    {
        if (_active is not { _provider: Provider.Nintendo, _silent: false } session) return;
        switch (action)
        {
            case WindowAction.Show: session.Show(); break;
            case WindowAction.Reload: Send(session._browser, "reload"); break;
            case WindowAction.Cancel: session.Finish(null); break;
        }
    });

    private static bool HasNintendoCookies(IntPtr cookies)
    {
        var now = Send(Class("NSDate"), "date");
        // Detect a possible session without ever reading cookie values.
        var count = (nuint)Send(cookies, "count");
        for (nuint i = 0; i < count; i++)
        {
            var cookie = Send(cookies, "objectAtIndex:", (nint)i);
            var expiry = Send(cookie, "expiresDate");
            if (NintendoDomain(Text(Send(cookie, "domain")), includeNet: false) &&
                (expiry == 0 || Send(expiry, "compare:", now) > 0)) return true;
        }
        return false;
    }

    private static bool HasHumbleCookies(IntPtr cookies)
    {
        var now = Send(Class("NSDate"), "date");
        var count = (nuint)Send(cookies, "count");
        for (nuint i = 0; i < count; i++)
        {
            var cookie = Send(cookies, "objectAtIndex:", (nint)i);
            var domain = Text(Send(cookie, "domain"));
            var expiry = Send(cookie, "expiresDate");
            if (HumbleHost(domain) &&
                (expiry == 0 || Send(expiry, "compare:", now) > 0)) return true;
        }
        return false;
    }

    private static bool HasBattleNetCookies(IntPtr cookies)
    {
        var now = Send(Class("NSDate"), "date");
        var count = (nuint)Send(cookies, "count");
        for (nuint i = 0; i < count; i++)
        {
            var cookie = Send(cookies, "objectAtIndex:", (nint)i);
            var domain = Text(Send(cookie, "domain"));
            var expiry = Send(cookie, "expiresDate");
            if (BattleNetHost(domain) &&
                (expiry == 0 || Send(expiry, "compare:", now) > 0)) return true;
        }
        return false;
    }

    public static void ForgetNintendo(Action<string?> result) => OnMain(() =>
    {
        _nintendoSessionRevision++;
        if (_active is { _silent: true } background) background.Finish("superseded");
        if (_active is { _provider: Provider.Nintendo } || _clearingNintendo)
        {
            result(null);
            return;
        }
        _clearingNintendo = true;
        void Complete(string? reply)
        {
            _clearingNintendo = false;
            result(reply);
        }
        try
        {
            LoadFrameworks();
            var store = NintendoStore();
            var types = Send(Class("WKWebsiteDataStore"), "allWebsiteDataTypes");
            if (OperatingSystem.IsMacOSVersionAtLeast(14))
            {
                var past = Send(Class("NSDate"), "distantPast");
                WithBlock(() => Complete("cleared"),
                    block => Tell(store, "removeDataOfTypes:modifiedSince:completionHandler:", types, past, block));
                return;
            }
            WithBlock(records =>
            {
                var matches = Send(Class("NSMutableArray"), "array");
                var count = (nuint)Send(records, "count");
                for (nuint i = 0; i < count; i++)
                {
                    var record = Send(records, "objectAtIndex:", (nint)i);
                    if (NintendoDomain(Text(Send(record, "displayName")), includeNet: true)) Tell(matches, "addObject:", record);
                }
                WithBlock(() => Complete("cleared"),
                    block => Tell(store, "removeDataOfTypes:forDataRecords:completionHandler:", types, matches, block));
            }, block => Tell(store, "fetchDataRecordsOfTypes:completionHandler:", types, block));
        }
        catch (Exception error)
        {
            LogCallbackFailure(error);
            Complete(null);
        }
    });

    public static void ForgetHumble(Action<string?> result) => OnMain(() =>
    {
        _humbleSessionRevision++;
        if (_active is { _silent: true, _provider: Provider.Humble } background) background.Finish("superseded");
        if (_active is { _provider: Provider.Humble } || _clearingHumble)
        {
            result(null);
            return;
        }
        _clearingHumble = true;
        void Complete(string? reply)
        {
            _clearingHumble = false;
            result(reply);
        }
        try
        {
            LoadFrameworks();
            var store = HumbleStore();
            var types = Send(Class("WKWebsiteDataStore"), "allWebsiteDataTypes");
            if (OperatingSystem.IsMacOSVersionAtLeast(14))
            {
                var past = Send(Class("NSDate"), "distantPast");
                WithBlock(() => Complete("cleared"),
                    block => Tell(store, "removeDataOfTypes:modifiedSince:completionHandler:", types, past, block));
            }
            else
            {
                WithBlock(records =>
                {
                    var matches = Send(Class("NSMutableArray"), "array");
                    var count = (nuint)Send(records, "count");
                    for (nuint i = 0; i < count; i++)
                    {
                        var record = Send(records, "objectAtIndex:", (nint)i);
                        if (HumbleHost(Text(Send(record, "displayName")))) Tell(matches, "addObject:", record);
                    }
                    WithBlock(() => Complete("cleared"),
                        block => Tell(store, "removeDataOfTypes:forDataRecords:completionHandler:", types, matches, block));
                }, block => Tell(store, "fetchDataRecordsOfTypes:completionHandler:", types, block));
            }
        }
        catch (Exception error)
        {
            LogCallbackFailure(error);
            Complete(null);
        }
    });

    public static void ForgetBattleNet(Action<string?> result) => OnMain(() =>
    {
        _battleNetSessionRevision++;
        if (_active is { _silent: true, _provider: Provider.BattleNet } background) background.Finish("superseded");
        if (_active is { _provider: Provider.BattleNet } || _clearingBattleNet)
        {
            result(null);
            return;
        }
        _clearingBattleNet = true;
        void Complete(string? reply)
        {
            _clearingBattleNet = false;
            result(reply);
        }
        try
        {
            LoadFrameworks();
            var store = BattleNetStore();
            var types = Send(Class("WKWebsiteDataStore"), "allWebsiteDataTypes");
            if (OperatingSystem.IsMacOSVersionAtLeast(14))
            {
                var past = Send(Class("NSDate"), "distantPast");
                WithBlock(() => Complete("cleared"),
                    block => Tell(store, "removeDataOfTypes:modifiedSince:completionHandler:", types, past, block));
            }
            else
            {
                WithBlock(records =>
                {
                    var matches = Send(Class("NSMutableArray"), "array");
                    var count = (nuint)Send(records, "count");
                    for (nuint i = 0; i < count; i++)
                    {
                        var record = Send(records, "objectAtIndex:", (nint)i);
                        if (BattleNetHost(Text(Send(record, "displayName")))) Tell(matches, "addObject:", record);
                    }
                    WithBlock(() => Complete("cleared"),
                        block => Tell(store, "removeDataOfTypes:forDataRecords:completionHandler:", types, matches, block));
                }, block => Tell(store, "fetchDataRecordsOfTypes:completionHandler:", types, block));
            }
        }
        catch (Exception error)
        {
            LogCallbackFailure(error);
            Complete(null);
        }
    });

    private static bool NintendoDomain(string? domain, bool includeNet)
    {
        if (domain is null) return false;
        domain = domain.TrimStart('.');
        return domain.Equals("nintendo.com", StringComparison.OrdinalIgnoreCase) ||
            domain.EndsWith(".nintendo.com", StringComparison.OrdinalIgnoreCase) ||
            (includeNet && (domain.Equals("nintendo.net", StringComparison.OrdinalIgnoreCase) ||
                domain.EndsWith(".nintendo.net", StringComparison.OrdinalIgnoreCase)));
    }

    private static IntPtr NintendoStore()
    {
        if (_nintendoStore != 0) return _nintendoStore;
        if (OperatingSystem.IsMacOSVersionAtLeast(14))
        {
            // Preserve the existing profile across upgrades from the former native bridge.
            var id = Send(Alloc("NSUUID"), "initWithUUIDString:", String("89ACD42A-27E4-4006-9EC9-097BC7DA9F8B"));
            try { _nintendoStore = Send(Class("WKWebsiteDataStore"), "dataStoreForIdentifier:", id); }
            finally { Release(id); }
        }
        else _nintendoStore = Send(Class("WKWebsiteDataStore"), "defaultDataStore");
        return Send(_nintendoStore, "retain");
    }

    private static IntPtr HumbleStore()
    {
        if (_humbleStore != 0) return _humbleStore;
        if (OperatingSystem.IsMacOSVersionAtLeast(14))
        {
            var id = Send(Alloc("NSUUID"), "initWithUUIDString:", String("B5F7E3DF-7EF0-4CE4-B496-01D14F4FC1D6"));
            try { _humbleStore = Send(Class("WKWebsiteDataStore"), "dataStoreForIdentifier:", id); }
            finally { Release(id); }
        }
        else _humbleStore = Send(Class("WKWebsiteDataStore"), "defaultDataStore");
        return Send(_humbleStore, "retain");
    }

    private static IntPtr BattleNetStore()
    {
        if (_battleNetStore != 0) return _battleNetStore;
        if (OperatingSystem.IsMacOSVersionAtLeast(14))
        {
            var id = Send(Alloc("NSUUID"), "initWithUUIDString:", String("6A041297-98A1-432B-9E03-3F25834BBF40"));
            try { _battleNetStore = Send(Class("WKWebsiteDataStore"), "dataStoreForIdentifier:", id); }
            finally { Release(id); }
        }
        else _battleNetStore = Send(Class("WKWebsiteDataStore"), "defaultDataStore");
        return Send(_battleNetStore, "retain");
    }

    private static void Start(Provider provider, string address, string? script, bool silent, Action<string?> result,
        IntegrationDiagnostics.Attempt? diagnostics = null)
    {
        if (_active is { _silent: true } background && !silent) background.Finish("superseded");
        if (_active is not null || (provider == Provider.Nintendo && _clearingNintendo) ||
            (provider == Provider.Humble && _clearingHumble) || (provider == Provider.BattleNet && _clearingBattleNet))
        {
            if (!silent) _active?.Show();
            diagnostics?.Record("browser-skipped", "another-window-active");
            result(silent ? "superseded" : null);
            return;
        }
        if (provider == Provider.Nintendo && !silent) _nintendoSessionRevision++;
        if (provider == Provider.Humble && !silent) _humbleSessionRevision++;
        if (provider == Provider.BattleNet && !silent) _battleNetSessionRevision++;
        var requiresState = provider is Provider.PlayStation or Provider.Xbox;
        var state = requiresState ? SingleQueryValue(new Uri(address), "state") : null;
        if (requiresState && string.IsNullOrEmpty(state))
        {
            result("");
            return;
        }
        var session = new MacSignInWindow(provider, silent, state, result, diagnostics);
        try { session.OpenWindow(address, script); }
        catch (Exception error)
        {
            diagnostics?.Record("browser-open-failed", error.GetType().Name);
            LogCallbackFailure(error);
            session.Finish(silent ? "unavailable" : "");
        }
    }

    private void OpenWindow(string address, string? script)
    {
        LoadFrameworks();
        _delegate = Send(DelegateClass.Value, "new");
        var isNintendo = _provider == Provider.Nintendo;
        var isHumble = _provider == Provider.Humble;
        var isBattleNet = _provider == Provider.BattleNet;
        if (isBattleNet) _battleNetScript = script;
        var frame = new Rect(0, 0, isNintendo ? 760 : 580, 700);
        _window = NewWindow(frame);
        SetFlag(_window, "setReleasedWhenClosed:", false);
        Title(_provider switch
        {
            Provider.Nintendo => "Sign in to Nintendo", Provider.Gog => "Sign in to GOG",
            Provider.PlayStation => "Sign in to PlayStation Network", Provider.Ubisoft => "Sign in to Ubisoft",
            Provider.BattleNet => "Sign in to Battle.net", Provider.Humble => "Sign in to Humble Bundle", Provider.Xbox => "Sign in to Xbox",
            Provider.Amazon => "Sign in to Amazon Games",
            _ => "Sign in to Epic Games"
        });
        Tell(_window, "setDelegate:", _delegate);

        var configuration = New("WKWebViewConfiguration");
        try
        {
            var store = isNintendo ? NintendoStore() : isHumble ? HumbleStore() : isBattleNet ? BattleNetStore() : Send(Class("WKWebsiteDataStore"), "nonPersistentDataStore");
            Tell(configuration, "setWebsiteDataStore:", store);
            if ((isNintendo || isBattleNet) && OperatingSystem.IsMacOSVersionAtLeast(14))
                Tell(Send(configuration, "preferences"), "setInactiveSchedulingPolicy:", 2); // WKInactiveSchedulingPolicyNone
            _controller = Send(Send(configuration, "userContentController"), "retain");
            if (_messageHandler is not null)
            {
                Tell(_controller, "addScriptMessageHandler:name:", _delegate, String(_messageHandler));
                if (!isBattleNet)
                {
                    var userScript = NewUserScript(isNintendo || isHumble ? script! : _provider == Provider.Ubisoft
                        ? ReadScript("UbisoftSignIn.js") : GogScript.Value, isNintendo || isHumble);
                    try { Tell(_controller, "addUserScript:", userScript); }
                    finally { Release(userScript); }
                }
            }
            _browser = NewBrowser(frame, configuration);
        }
        finally { Release(configuration); }
        if (_messageHandler == GogHandler && OperatingSystem.IsMacOSVersionAtLeast(13, 3))
            SetFlag(_browser, "setInspectable:", true);
        Tell(_browser, "setNavigationDelegate:", _delegate);
        Tell(_browser, "setUIDelegate:", _delegate);
        Tell(_window, "setContentView:", _browser);
        _active = this;
        Tell(_window, "center");
        if (!isNintendo && !_silent) Show();
        var url = Send(Class("NSURL"), "URLWithString:", String(address));
        _diagnostics?.Record("browser-loading");
        Send(_browser, "loadRequest:", Send(Class("NSURLRequest"), "requestWithURL:", url));
        if (_silent)
        {
            var pending = new WeakReference<MacSignInWindow>(this);
            After(TimeSpan.FromMinutes(2), () =>
            {
                if (pending.TryGetTarget(out var session) && ReferenceEquals(_active, session)) session.Finish("timed-out");
            });
        }
    }

    private void Title(string title) => Tell(_window, "setTitle:", String(title));
    private void Show() => Tell(_window, "makeKeyAndOrderFront:", 0);

    private void Finish(string? code, bool alreadyClosing = false)
    {
        var result = _result;
        if (result is null) return;
        _result = null;
        if (ReferenceEquals(_active, this)) _active = null;
        Tell(_browser, "setNavigationDelegate:", 0);
        Tell(_browser, "setUIDelegate:", 0);
        if (_messageHandler is not null)
            Tell(_controller, "removeScriptMessageHandlerForName:", String(_messageHandler));
        Tell(_browser, "stopLoading");
        Tell(_window, "setDelegate:", 0);
        if (!alreadyClosing) Tell(_window, "close");
        Tell(_window, "setContentView:", 0);
        // Keep objects alive until any native callback on the current stack has returned.
        var (window, browser, handler, controller) = (_window, _browser, _delegate, _controller);
        OnMain(() => { Release(window); Release(browser); Release(handler); Release(controller); });
        _window = _browser = _delegate = _controller = 0;
        result(code);
    }

    private static bool SecureEndpoint(Uri? url, string host, string path) =>
        url is { Scheme: "https", IsDefaultPort: true, UserInfo.Length: 0 } && url.Host == host && url.AbsolutePath == path;
    private static bool IsNintendoPortal(Uri? url) =>
        SecureEndpoint(url, "accounts.nintendo.com", "/portal/vgcs") || SecureEndpoint(url, "accounts.nintendo.com", "/portal/vgcs/");
    private static bool IsHumbleLibrary(Uri? url) =>
        SecureEndpoint(url, "www.humblebundle.com", "/home/library") || SecureEndpoint(url, "www.humblebundle.com", "/home/library/");
    private static bool IsBattleNetOverview(Uri? url) =>
        SecureEndpoint(url, "account.battle.net", "/") || SecureEndpoint(url, "account.battle.net", "/overview") ||
        SecureEndpoint(url, "account.battle.net", "/overview/");

    private static bool BattleNetHost(string? host)
    {
        if (host is null) return false;
        host = host.TrimStart('.');
        return host.Equals("battle.net", StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith(".battle.net", StringComparison.OrdinalIgnoreCase) ||
            host.Equals("blizzard.com", StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith(".blizzard.com", StringComparison.OrdinalIgnoreCase);
    }

    private static bool HumbleHost(string? host)
    {
        if (host is null) return false;
        host = host.TrimStart('.');
        return host.Equals("humblebundle.com", StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith(".humblebundle.com", StringComparison.OrdinalIgnoreCase);
    }
    private static Uri? ToUri(IntPtr url) => Uri.TryCreate(Text(Send(url, "absoluteString")), UriKind.Absolute, out var uri) ? uri : null;
    private static string? SingleQueryValue(Uri url, string name)
    {
        string? value = null;
        foreach (var item in url.Query.TrimStart('?').Split('&'))
        {
            var pair = item.Split('=', 2);
            if (Uri.UnescapeDataString(pair[0]) != name) continue;
            if (value is not null || pair.Length != 2) return null;
            value = Uri.UnescapeDataString(pair[1]);
        }
        return value;
    }

    private void HandleMessage(IntPtr message)
    {
        var name = Text(Send(message, "name"));
        if (name != _messageHandler || name is null) return;
        var frame = Send(message, "frameInfo");
        var body = Send(message, "body");
        if (name == UbisoftHandler)
        {
            var frameUrl = ToUri(Send(Send(frame, "request"), "URL"));
            var topUrl = ToUri(Send(_browser, "URL"));
            static bool Trusted(Uri? uri) => uri is { Scheme: "https", IsDefaultPort: true, UserInfo.Length: 0 } &&
                (uri.Host == "ubisoft.com" || uri.Host.EndsWith(".ubisoft.com", StringComparison.OrdinalIgnoreCase) ||
                 uri.Host is "connect.ubi.com" or "public-ubiservices.ubi.com");
            if (Trusted(frameUrl) && Trusted(topUrl) && IsKind(body, "NSString") &&
                Send(body, "length") is >= 32 and <= 32768 && Text(body) is { } ticket)
                Finish(ticket);
            return;
        }
        if (name == GogHandler)
        {
            var index = IsKind(body, "NSNumber") ? (int)Send(body, "integerValue") : -1;
            if (index >= 0 && index < GogEvents.Length)
                Console.Error.WriteLine($"Nimbi GOG diagnostic: {GogEvents[index]} ({(Flag(frame, "isMainFrame") ? "main" : "child")}).");
            return;
        }
        if (name == BattleNetHandler)
        {
            var frameUrl = ToUri(Send(Send(frame, "request"), "URL"));
            var topUrl = ToUri(Send(_browser, "URL"));
            if (!_battleNetReading || !IsBattleNetOverview(frameUrl) || !IsBattleNetOverview(topUrl) ||
                !Flag(frame, "isMainFrame") || !IsKind(body, "NSString") ||
                Send(body, "length") > 8 * 1024 * 1024) return;
            var reply = Text(body);
            if (reply is "reading" or "games-read" or "classic-read")
            {
                _diagnostics?.Record(reply == "reading" ? "requests-started" : reply, status: reply == "reading" ? null : 200);
                return;
            }
            if (reply is { Length: > 0 } && (reply.StartsWith('{') || reply.StartsWith("library-"))) Finish(reply);
            return;
        }
        if (name == HumbleHandler)
        {
            var frameUrl = ToUri(Send(Send(frame, "request"), "URL"));
            var topUrl = ToUri(Send(_browser, "URL"));
            if (!IsHumbleLibrary(frameUrl) || !IsHumbleLibrary(topUrl) || !Flag(frame, "isMainFrame") || !IsKind(body, "NSString") ||
                Send(body, "length") > 32 * 1024 * 1024) return;
            var reply = Text(body);
            if (reply is null) return;
            switch (reply)
            {
                case "scanning":
                    _diagnostics?.Record("library-request-observed");
                    Title("Reading Humble library");
                    break;
                case "empty": Finish("empty"); break;
                case "sign-in-required": Finish("sign-in-required"); break;
                case { Length: <= 32 } when reply.StartsWith("library-", StringComparison.Ordinal): Finish(reply); break;
                case { Length: > 8 and <= 40 } when reply.StartsWith("scanned:", StringComparison.Ordinal):
                    var counts = reply[8..].Split(" of ", StringSplitOptions.None);
                    if (counts.Length == 2 && int.TryParse(counts[0], out var read) && int.TryParse(counts[1], out var total) &&
                        read >= 0 && total >= 0)
                    {
                        _diagnostics?.Record("library-page-read", read: read, total: total);
                        Title($"Reading Humble library ({read} of {total})");
                    }
                    break;
                case { Length: > 0 } when reply.StartsWith("{"): Finish(reply); break;
            }
            return;
        }
        if (!Flag(frame, "isMainFrame") || !IsNintendoPortal(ToUri(Send(Send(frame, "request"), "URL"))) ||
            !IsNintendoPortal(ToUri(Send(_browser, "URL")))) return;
        if (IsKind(body, "NSNumber"))
        {
            var count = Send(body, "integerValue");
            if (count >= 0 && count <= 100000) Title($"Importing Nintendo library ({count} cards read)");
        }
        else if (IsKind(body, "NSString") && Send(body, "length") <= 32 * 1024 * 1024)
        {
            switch (Text(body))
            {
                case "background":
                    Title("Waiting for Nintendo’s card list");
                    if (!_nintendoBackgrounded) { _nintendoBackgrounded = true; Tell(_window, "orderOut:", 0); }
                    break;
                case "retrying": Title("Waiting for Nintendo to return a complete card list"); break;
                case { } reply: Finish(reply); break;
            }
        }
    }

    private void NavigationCommitted(IntPtr browser)
    {
        var url = ToUri(Send(browser, "URL"));
        if (_provider == Provider.BattleNet)
        {
            if (IsBattleNetOverview(url)) _diagnostics?.Record("account-overview");
            else if (url?.Host == "account.battle.net") _diagnostics?.Record("account-page", "other-path");
            else
            {
                _diagnostics?.Record("sign-in-page");
                if (_silent && url?.Host is "us.battle.net" or "eu.battle.net" or "kr.battle.net" or "tw.battle.net" or "login.battle.net")
                    Finish("sign-in-required");
            }
            return;
        }
        if (_provider == Provider.Humble)
        {
            if (url?.Host == "auth.humblebundle.com")
            {
                _diagnostics?.Record("sign-in-page");
                if (_silent) Finish("sign-in-required");
                else Title("Sign in to Humble Bundle");
            }
            else if (IsHumbleLibrary(url)) _diagnostics?.Record("library-page");
            else _diagnostics?.Record("browser-navigation", "other-page");
            return;
        }
        if (_provider != Provider.Nintendo || url?.Scheme != "https" || IsNintendoPortal(url)) return;
        if (_silent) { Finish("sign-in-required"); return; }
        Title("Sign in to Nintendo");
        _nintendoBackgrounded = false;
        Show();
    }

    private void NavigationFinished(IntPtr browser)
    {
        var url = ToUri(Send(browser, "URL"));
        if (_provider == Provider.BattleNet)
        {
            if (IsBattleNetOverview(url) && !_battleNetReading && _battleNetScript is { } script)
                StartBattleNetRead(browser, script);
            return;
        }
        if (_provider == Provider.Nintendo)
        {
            if (IsNintendoPortal(url)) Title("Waiting for Nintendo’s card list");
            return;
        }
        if (_provider != Provider.Epic || !SecureEndpoint(url, "www.epicgames.com", "/id/api/redirect")) return;
        WithBlock((body, error) =>
        {
            if (!ReferenceEquals(_active, this) || ToUri(Send(_browser, "URL")) != url) return;
            string? code = null;
            if (error == 0 && IsKind(body, "NSString") && Send(body, "lengthOfBytesUsingEncoding:", 4) <= 65536)
                try
                {
                    using var json = JsonDocument.Parse(Text(body) ?? "");
                    if (json.RootElement.ValueKind == JsonValueKind.Object &&
                        json.RootElement.TryGetProperty("authorizationCode", out var value) && value.ValueKind == JsonValueKind.String)
                        code = value.GetString();
                }
                catch (JsonException) { }
            Finish(code is { Length: >= 8 and <= 256 } ? code : "");
        }, block => Tell(browser, "evaluateJavaScript:inFrame:inContentWorld:completionHandler:",
            String("document.body?.textContent"), 0, Send(Class("WKContentWorld"), "defaultClientWorld"), block));
    }

    private void StartBattleNetRead(IntPtr browser, string script)
    {
        _battleNetReading = true;
        Title("Reading Battle.net library");
        _diagnostics?.Record("library-script-started");
        WithBlock((_, error) =>
        {
            if (ReferenceEquals(_active, this) && error != 0) Finish("library-script-failed");
        }, block => Tell(browser, "evaluateJavaScript:completionHandler:", String(script), block));
        var pending = new WeakReference<MacSignInWindow>(this);
        After(TimeSpan.FromSeconds(45), () =>
        {
            if (pending.TryGetTarget(out var session) && ReferenceEquals(_active, session))
                session.Finish("library-timeout");
        });
    }

    private void NavigationFailed(IntPtr error)
    {
        var code = Send(error, "code");
        if (code == -999) return; // NSURLErrorCancelled
        _diagnostics?.Record("browser-navigation-failed", "webkit", status: (int)code);
        if (_silent || _provider == Provider.Humble || _provider == Provider.BattleNet) { Finish("unavailable"); return; }
        if (_provider == Provider.Xbox) { Finish(""); return; }
        var domain = Text(Send(error, "domain"));
        if (_provider == Provider.Nintendo && domain == "NSURLErrorDomain")
        {
            Title("Nintendo’s page couldn’t load. Reload from Nimbi Settings.");
            Show();
        }
        if (_messageHandler == GogHandler)
            Console.Error.WriteLine($"Nimbi GOG diagnostic: navigation failed, domain {domain}, code {Send(error, "code")}.");
    }

    private void WebProcessTerminated()
    {
        _diagnostics?.Record("browser-process-terminated");
        if (_silent || _provider == Provider.Humble || _provider == Provider.BattleNet) Finish("unavailable");
        else if (_provider == Provider.Xbox) Finish("");
    }

    private (bool Allow, string? Result) NavigationPolicy(IntPtr action)
    {
        var request = Send(action, "request");
        var url = ToUri(Send(request, "URL"));
        if (_messageHandler == GogHandler && (Text(Send(request, "HTTPMethod")) == "POST" || Send(action, "navigationType") == 1))
            Console.Error.WriteLine("Nimbi GOG diagnostic: WebKit saw a form or POST navigation.");
        var target = Send(action, "targetFrame");
        if (_provider == Provider.Amazon &&
            (Flag(target, "isMainFrame") || (target == 0 && Flag(Send(action, "sourceFrame"), "isMainFrame"))) &&
            SecureEndpoint(url, "www.amazon.com", "/") &&
            SingleQueryValue(url!, "openid.oa2.authorization_code") is { Length: > 0 and <= 4096 } amazonCode)
            return (false, amazonCode);
        var mainFrame = Flag(target, "isMainFrame") || (target == 0 && Flag(Send(action, "sourceFrame"), "isMainFrame"));
        if (_provider == Provider.Xbox && mainFrame &&
            SecureEndpoint(url, "login.live.com", "/oauth20_desktop.srf"))
        {
            var valid = SingleQueryValue(url!, "state") == _oauthState &&
                !string.IsNullOrEmpty(SingleQueryValue(url!, "code"));
            return (false, valid ? url!.OriginalString : "");
        }
        if (_provider == Provider.PlayStation && _oauthState is not null && mainFrame &&
            url?.Scheme == "com.scee.psxandroid.scecompcall")
        {
            var valid = url.Host == "redirect" && url.UserInfo.Length == 0 && url.IsDefaultPort &&
                url.AbsolutePath is "" or "/" && SingleQueryValue(url, "state") == _oauthState &&
                !string.IsNullOrEmpty(SingleQueryValue(url, "code"));
            return (false, valid ? url.OriginalString : "");
        }
        if (_provider == Provider.Gog && Flag(target, "isMainFrame") && SecureEndpoint(url, "embed.gog.com", "/on_login_success"))
            return (false, url!.OriginalString);
        return (url?.Scheme == "https" || url?.OriginalString == "about:blank", null);
    }

    private static MacSignInWindow? Current(IntPtr sender) => _active is { } session && session._delegate == sender ? session : null;
    private static void Guard(Action action)
    {
        try { action(); }
        catch (Exception error) { LogCallbackFailure(error); }
    }

    private static IntPtr RegisterDelegate() => CreateDelegateClass("NimbiManagedWebKitSignInDelegate",
        ["WKNavigationDelegate", "WKUIDelegate", "NSWindowDelegate", "WKScriptMessageHandler"],
        ("windowWillClose:", "v@:@", (OneArg)((self, _, _) => Guard(() => Current(self)?.Finish(null, alreadyClosing: true)))),
        ("userContentController:didReceiveScriptMessage:", "v@:@@", (TwoArgs)((self, _, _, message) => Guard(() => Current(self)?.HandleMessage(message)))),
        ("webView:didCommitNavigation:", "v@:@@", (TwoArgs)((self, _, browser, _) => Guard(() => Current(self)?.NavigationCommitted(browser)))),
        ("webView:didFinishNavigation:", "v@:@@", (TwoArgs)((self, _, browser, _) => Guard(() => Current(self)?.NavigationFinished(browser)))),
        ("webView:didFailNavigation:withError:", "v@:@@@", (ThreeArgs)((self, _, _, _, error) => Guard(() => Current(self)?.NavigationFailed(error)))),
        ("webView:didFailProvisionalNavigation:withError:", "v@:@@@", (ThreeArgs)((self, _, _, _, error) => Guard(() => Current(self)?.NavigationFailed(error)))),
        ("webViewWebContentProcessDidTerminate:", "v@:@", (OneArg)((self, _, _) => Guard(() =>
            Current(self)?.WebProcessTerminated()))),
        ("webView:decidePolicyForNavigationAction:decisionHandler:", "v@:@@@?", (ThreeArgs)((self, _, _, action, decision) =>
        {
            var session = Current(self);
            (bool Allow, string? Result) policy = (false, null);
            Guard(() => { if (session is not null) policy = session.NavigationPolicy(action); });
            Guard(() => CompleteNavigation(decision, policy.Allow));
            if (policy.Result is { } result) Guard(() => session?.Finish(result));
        })),
        ("webView:createWebViewWithConfiguration:forNavigationAction:windowFeatures:", "@@:@@@@", (FourArgsResult)((self, _, browser, _, action, _) =>
        {
            Guard(() =>
            {
                if (Current(self) is not { _silent: false } || Send(action, "targetFrame") != 0) return;
                var request = Send(action, "request");
                if (ToUri(Send(request, "URL"))?.Scheme == "https") Send(browser, "loadRequest:", request);
            });
            return 0;
        })));

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void OneArg(IntPtr self, IntPtr cmd, IntPtr a);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void TwoArgs(IntPtr self, IntPtr cmd, IntPtr a, IntPtr b);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void ThreeArgs(IntPtr self, IntPtr cmd, IntPtr a, IntPtr b, IntPtr c);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr FourArgsResult(IntPtr self, IntPtr cmd, IntPtr a, IntPtr b, IntPtr c, IntPtr d);
}
