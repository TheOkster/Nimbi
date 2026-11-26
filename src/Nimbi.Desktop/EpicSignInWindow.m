#import <Cocoa/Cocoa.h>
#import <WebKit/WebKit.h>

typedef void (*SignInResult)(const char *code);

@interface NimbiEpicSignIn : NSObject <WKNavigationDelegate, WKUIDelegate, NSWindowDelegate, WKScriptMessageHandler>
@property(nonatomic, strong) NSWindow *window;
@property(nonatomic, strong) WKWebView *webView;
@property(nonatomic) SignInResult result;
@property(nonatomic) BOOL gog;
@property(nonatomic, copy) NSString *playStationState;
@property(nonatomic) BOOL nintendo;
@property(nonatomic) BOOL nintendoBackgrounded;
@property(nonatomic) BOOL diagnostics;
@end

static NimbiEpicSignIn *active;
static BOOL clearingNintendoSession;

static WKWebsiteDataStore *NintendoSessionStore(void)
{
    static WKWebsiteDataStore *store;
    static dispatch_once_t once;
    dispatch_once(&once, ^{
        if (@available(macOS 14.0, *)) {
            NSUUID *profile = [[NSUUID alloc] initWithUUIDString:@"89ACD42A-27E4-4006-9EC9-097BC7DA9F8B"];
            store = [WKWebsiteDataStore dataStoreForIdentifier:profile];
        } else {
            store = [WKWebsiteDataStore defaultDataStore];
        }
    });
    return store;
}

static BOOL IsNintendoPortal(NSURL *url)
{
    return [url.scheme isEqualToString:@"https"] && [url.host isEqualToString:@"accounts.nintendo.com"] &&
        !url.user && !url.password && (!url.port || url.port.integerValue == 443) &&
        ([url.path isEqualToString:@"/portal/vgcs"] || [url.path isEqualToString:@"/portal/vgcs/"]);
}

static BOOL IsEpicResult(NSURL *url)
{
    return [url.scheme isEqualToString:@"https"] &&
        [url.host isEqualToString:@"www.epicgames.com"] &&
        url.user == nil && url.password == nil &&
        (url.port == nil || url.port.integerValue == 443) &&
        [url.path isEqualToString:@"/id/api/redirect"];
}

static NSString *SingleQueryValue(NSURL *url, NSString *name)
{
    NSString *value = nil;
    for (NSURLQueryItem *item in [NSURLComponents componentsWithURL:url resolvingAgainstBaseURL:NO].queryItems) {
        if (![item.name isEqualToString:name]) continue;
        if (value || !item.value) return nil;
        value = item.value;
    }
    return value;
}

@implementation NimbiEpicSignIn

- (void)userContentController:(WKUserContentController *)controller didReceiveScriptMessage:(WKScriptMessage *)message
{
    if (self.nintendo && [message.name isEqualToString:@"nimbiNintendoImport"]) {
        if (!message.frameInfo.mainFrame || !IsNintendoPortal(message.frameInfo.request.URL) ||
            !IsNintendoPortal(self.webView.URL)) return;
        if ([message.body isKindOfClass:NSNumber.class]) {
            NSInteger count = [message.body integerValue];
            if (count >= 0 && count <= 100000)
                self.window.title = [NSString stringWithFormat:@"Importing Nintendo library (%ld cards read)", (long)count];
        } else if ([message.body isKindOfClass:NSString.class] && [message.body length] <= 32 * 1024 * 1024) {
            NSString *reply = message.body;
            if ([reply isEqualToString:@"background"]) {
                self.window.title = @"Waiting for Nintendo’s card list";
                if (!self.nintendoBackgrounded) {
                    self.nintendoBackgrounded = YES;
                    [self.window orderOut:nil];
                }
            } else if ([reply isEqualToString:@"retrying"]) {
                self.window.title = @"Waiting for Nintendo to return a complete card list";
            } else {
                [self finish:reply];
            }
        }
        return;
    }
    if (!self.diagnostics || ![message.name isEqualToString:@"nimbiGogDiagnostic"] ||
        ![message.body isKindOfClass:NSNumber.class]) return;
    NSArray<NSString *> *events = @[
        @"trace ready", @"submit control pressed", @"disabled submit control pressed",
        @"submit control clicked", @"form validation blocked submission", @"form submit event",
        @"fetch called", @"fetch resolved", @"fetch rejected", @"XHR send called",
        @"XHR completed with HTTP response", @"XHR ended without HTTP response",
        @"page reported a script error", @"page reported an unhandled rejection"
    ];
    NSInteger event = [message.body integerValue];
    if (event >= 0 && event < (NSInteger)events.count)
        NSLog(@"Nimbi GOG diagnostic: %@ frame: %@", message.frameInfo.mainFrame ? @"main" : @"child", events[event]);
}

- (void)webView:(WKWebView *)webView didFailNavigation:(WKNavigation *)navigation withError:(NSError *)error
{
    if (self.nintendo && [error.domain isEqualToString:NSURLErrorDomain] && error.code != NSURLErrorCancelled) {
        self.window.title = @"Nintendo’s page couldn’t load. Reload from Nimbi Settings.";
        [self.window makeKeyAndOrderFront:nil];
        return;
    }
    if (self.diagnostics && error.code != NSURLErrorCancelled)
        NSLog(@"Nimbi GOG diagnostic: navigation failed, domain %@ code %ld", error.domain, (long)error.code);
}

- (void)webView:(WKWebView *)webView didFailProvisionalNavigation:(WKNavigation *)navigation withError:(NSError *)error
{
    [self webView:webView didFailNavigation:navigation withError:error];
}

- (void)finish:(NSString *)code
{
    SignInResult callback = self.result;
    if (!callback) return;
    self.result = NULL;
    self.webView.navigationDelegate = nil;
    self.webView.UIDelegate = nil;
    [self.webView.configuration.userContentController removeScriptMessageHandlerForName:@"nimbiGogDiagnostic"];
    [self.webView.configuration.userContentController removeScriptMessageHandlerForName:@"nimbiNintendoImport"];
    [self.webView stopLoading];
    self.window.delegate = nil;
    [self.window close];
    active = nil;
    callback(code.UTF8String);
}

- (void)windowWillClose:(NSNotification *)notification
{
    // The window is already closing, so complete the request without closing it again.
    SignInResult callback = self.result;
    self.result = NULL;
    self.webView.navigationDelegate = nil;
    self.webView.UIDelegate = nil;
    [self.webView.configuration.userContentController removeScriptMessageHandlerForName:@"nimbiGogDiagnostic"];
    [self.webView.configuration.userContentController removeScriptMessageHandlerForName:@"nimbiNintendoImport"];
    [self.webView stopLoading];
    active = nil;
    if (callback) callback(NULL);
}

- (void)webView:(WKWebView *)webView didCommitNavigation:(WKNavigation *)navigation
{
    NSURL *url = webView.URL;
    if (self.nintendo && [url.scheme isEqualToString:@"https"] && !IsNintendoPortal(url)) {
        self.window.title = @"Sign in to Nintendo";
        self.nintendoBackgrounded = NO;
        [self.window makeKeyAndOrderFront:nil];
    }
}

- (void)webView:(WKWebView *)webView didFinishNavigation:(WKNavigation *)navigation
{
    NSURL *url = webView.URL;
    if (self.nintendo) {
        if (IsNintendoPortal(url)) self.window.title = @"Waiting for Nintendo’s card list";
        return;
    }
    if (!IsEpicResult(url)) return;

    [webView evaluateJavaScript:@"document.body?.textContent" inFrame:nil
        inContentWorld:WKContentWorld.defaultClientWorld
        completionHandler:^(id text, NSError *error) {
        if (![webView.URL isEqual:url]) return;
        NSData *json = !error && [text isKindOfClass:NSString.class] ? [text dataUsingEncoding:NSUTF8StringEncoding] : nil;
        id response = json && json.length <= 65536 ? [NSJSONSerialization JSONObjectWithData:json options:0 error:NULL] : nil;
        id code = [response isKindOfClass:NSDictionary.class] ? response[@"authorizationCode"] : nil;
        [self finish:([code isKindOfClass:NSString.class] && [code length] >= 8 && [code length] <= 256) ? code : @""];
    }];
}

- (WKWebView *)webView:(WKWebView *)webView createWebViewWithConfiguration:(WKWebViewConfiguration *)configuration
    forNavigationAction:(WKNavigationAction *)action windowFeatures:(WKWindowFeatures *)features
{
    if (action.targetFrame == nil && [action.request.URL.scheme isEqualToString:@"https"])
        [webView loadRequest:action.request];
    return nil;
}

- (void)webView:(WKWebView *)webView decidePolicyForNavigationAction:(WKNavigationAction *)action
    decisionHandler:(void (^)(WKNavigationActionPolicy))decide
{
    NSURL *url = action.request.URL;
    if (self.diagnostics && ([action.request.HTTPMethod isEqualToString:@"POST"] ||
        action.navigationType == WKNavigationTypeFormSubmitted))
        NSLog(@"Nimbi GOG diagnostic: WebKit saw a form or POST navigation");
    if (self.playStationState && (action.targetFrame.mainFrame || (!action.targetFrame && action.sourceFrame.mainFrame)) &&
        [url.scheme isEqualToString:@"com.scee.psxandroid.scecompcall"]) {
        decide(WKNavigationActionPolicyCancel);
        BOOL valid = [url.host isEqualToString:@"redirect"] && !url.user && !url.password && !url.port &&
            (url.path.length == 0 || [url.path isEqualToString:@"/"]) &&
            [SingleQueryValue(url, @"state") isEqualToString:self.playStationState] &&
            SingleQueryValue(url, @"code").length > 0;
        [self finish:valid ? url.absoluteString : @""];
        return;
    }
    if (self.gog && action.targetFrame.mainFrame && [url.scheme isEqualToString:@"https"] &&
        [url.host isEqualToString:@"embed.gog.com"] && !url.user && !url.password &&
        (!url.port || url.port.integerValue == 443) && [url.path isEqualToString:@"/on_login_success"]) {
        decide(WKNavigationActionPolicyCancel);
        [self finish:url.absoluteString];
        return;
    }
    BOOL secure = [action.request.URL.scheme isEqualToString:@"https"];
    BOOL blankFrame = [action.request.URL.absoluteString isEqualToString:@"about:blank"];
    if (self.diagnostics && !secure && !blankFrame)
        NSLog(@"Nimbi GOG diagnostic: blocked %@ navigation", [url.scheme isEqualToString:@"about"] ? @"about:" : @"non-HTTPS");
    decide(secure || blankFrame ? WKNavigationActionPolicyAllow : WKNavigationActionPolicyCancel);
}

@end

static void OpenSignIn(NSString *url, BOOL gog, NSString *nintendoScript, NSString *playStationState, SignInResult callback)
{
    dispatch_async(dispatch_get_main_queue(), ^{
        if (active) {
            [active.window makeKeyAndOrderFront:nil];
            callback(NULL);
            return;
        }
        if (nintendoScript && clearingNintendoSession) {
            callback(NULL);
            return;
        }
        NimbiEpicSignIn *signIn = [NimbiEpicSignIn new];
        signIn.gog = gog;
        signIn.playStationState = playStationState;
        signIn.nintendo = nintendoScript != nil;
        signIn.diagnostics = signIn.gog &&
            [NSProcessInfo.processInfo.environment[@"NIMBI_GOG_TRACE"] isEqualToString:@"1"];
        signIn.result = callback;
        NSRect frame = NSMakeRect(0, 0, signIn.nintendo ? 760 : 580, 700);
        signIn.window = [[NSWindow alloc] initWithContentRect:frame
            styleMask:NSWindowStyleMaskTitled | NSWindowStyleMaskClosable | NSWindowStyleMaskResizable
            backing:NSBackingStoreBuffered defer:NO];
        signIn.window.releasedWhenClosed = NO;
        signIn.window.title = signIn.nintendo ? @"Sign in to Nintendo" :
            signIn.playStationState ? @"Sign in to PlayStation Network" : signIn.gog ? @"Sign in to GOG" : @"Sign in to Epic Games";
        signIn.window.delegate = signIn;
        WKWebViewConfiguration *configuration = [WKWebViewConfiguration new];
        configuration.websiteDataStore = signIn.nintendo ? NintendoSessionStore() : [WKWebsiteDataStore nonPersistentDataStore];
        if (signIn.nintendo) {
            if (@available(macOS 14.0, *))
                configuration.preferences.inactiveSchedulingPolicy = WKInactiveSchedulingPolicyNone;
            [configuration.userContentController addScriptMessageHandler:signIn name:@"nimbiNintendoImport"];
            WKUserScript *observeCards = [[WKUserScript alloc] initWithSource:nintendoScript
                injectionTime:WKUserScriptInjectionTimeAtDocumentStart forMainFrameOnly:YES];
            [configuration.userContentController addUserScript:observeCards];
        }
        if (signIn.diagnostics) {
            [configuration.userContentController addScriptMessageHandler:signIn name:@"nimbiGogDiagnostic"];
            NSString *trace = @"(() => {"
                "const post = n => { try { window.webkit.messageHandlers.nimbiGogDiagnostic.postMessage(n); } catch {} };"
                "const control = e => e.target instanceof Element && e.target.closest('button,input[type=submit],[role=button]');"
                "addEventListener('pointerdown', e => { const c = control(e); if (c) post(c.matches(':disabled,[aria-disabled=true]') ? 2 : 1); }, true);"
                "addEventListener('click', e => { if (control(e)) post(3); }, true);"
                "addEventListener('invalid', () => post(4), true);"
                "addEventListener('submit', () => post(5), true);"
                "addEventListener('error', () => post(12));"
                "addEventListener('unhandledrejection', () => post(13));"
                "const fetch = window.fetch, then = Promise.prototype.then;"
                "window.fetch = function(...args) {"
                "  post(6);"
                "  return Reflect.apply(then, Reflect.apply(fetch, this, args), [r => { post(7); return r; }, e => { post(8); throw e; }]);"
                "};"
                "const send = XMLHttpRequest.prototype.send;"
                "XMLHttpRequest.prototype.send = function(...args) {"
                "  post(9);"
                "  const done = () => post(this.status ? 10 : 11);"
                "  this.addEventListener('loadend', done, { once: true });"
                "  try { return Reflect.apply(send, this, args); }"
                "  catch (e) { this.removeEventListener('loadend', done); post(11); throw e; }"
                "};"
                "post(0);"
                "})();";
            WKUserScript *diagnostics = [[WKUserScript alloc] initWithSource:trace
                injectionTime:WKUserScriptInjectionTimeAtDocumentStart forMainFrameOnly:NO];
            [configuration.userContentController addUserScript:diagnostics];
        }
        signIn.webView = [[WKWebView alloc] initWithFrame:frame configuration:configuration];
        if (signIn.diagnostics) {
            if (@available(macOS 13.3, *)) {
                signIn.webView.inspectable = YES;
            } else {
                NSLog(@"Nimbi GOG diagnostic: Web Inspector requires macOS 13.3 or later");
            }
        }
        signIn.webView.navigationDelegate = signIn;
        signIn.webView.UIDelegate = signIn;
        signIn.window.contentView = signIn.webView;
        active = signIn;
        [signIn.window center];
        if (!signIn.nintendo) [signIn.window makeKeyAndOrderFront:nil];
        [signIn.webView loadRequest:[NSURLRequest requestWithURL:[NSURL URLWithString:url]]];
    });
}

__attribute__((visibility("default")))
void NimbiOpenEpicSignIn(const char *address, int provider, SignInResult callback)
{
    NSString *url = [NSString stringWithUTF8String:address];
    NSString *state = provider == 2 ? SingleQueryValue([NSURL URLWithString:url], @"state") : nil;
    if (provider == 2 && state.length == 0) {
        callback("");
        return;
    }
    OpenSignIn(url, provider == 1, nil, state, callback);
}

__attribute__((visibility("default")))
void NimbiOpenNintendoSignIn(const char *address, const char *script, SignInResult callback)
{
    OpenSignIn([NSString stringWithUTF8String:address], NO, [NSString stringWithUTF8String:script], nil, callback);
}

__attribute__((visibility("default")))
void NimbiControlNintendoSignIn(int action)
{
    dispatch_async(dispatch_get_main_queue(), ^{
        NimbiEpicSignIn *signIn = active;
        if (!signIn.nintendo) return;
        switch (action) {
            case 0:
                [signIn.window makeKeyAndOrderFront:nil];
                break;
            case 1:
                [signIn.webView reload];
                break;
            case 2:
                [signIn.window close];
                break;
        }
    });
}

__attribute__((visibility("default")))
void NimbiForgetNintendoSession(SignInResult callback)
{
    dispatch_async(dispatch_get_main_queue(), ^{
        if (active.nintendo || clearingNintendoSession) {
            callback(NULL);
            return;
        }
        clearingNintendoSession = YES;
        WKWebsiteDataStore *store = NintendoSessionStore();
        NSSet<NSString *> *types = [WKWebsiteDataStore allWebsiteDataTypes];
        void (^finished)(void) = ^{
            clearingNintendoSession = NO;
            callback("cleared");
        };
        if (@available(macOS 14.0, *)) {
            [store removeDataOfTypes:types modifiedSince:[NSDate distantPast] completionHandler:finished];
            return;
        }
        [store fetchDataRecordsOfTypes:types completionHandler:^(NSArray<WKWebsiteDataRecord *> *records) {
            NSMutableArray<WKWebsiteDataRecord *> *nintendoRecords = [NSMutableArray new];
            for (WKWebsiteDataRecord *record in records) {
                NSString *domain = record.displayName.lowercaseString;
                if ([domain isEqualToString:@"nintendo.com"] || [domain hasSuffix:@".nintendo.com"] ||
                    [domain isEqualToString:@"nintendo.net"] || [domain hasSuffix:@".nintendo.net"])
                    [nintendoRecords addObject:record];
            }
            [store removeDataOfTypes:types forDataRecords:nintendoRecords completionHandler:finished];
        }];
    });
}
