(() => {
  const host = location.hostname.toLowerCase();
  if (location.protocol !== "https:" || !(host === "ubisoft.com" || host.endsWith(".ubisoft.com") ||
    host === "connect.ubi.com" || host === "public-ubiservices.ubi.com")) return;
  const handler = window.webkit?.messageHandlers.nimbiUbisoftSignIn;
  if (!handler) return;
  // Ubisoft Connect stores the renewable ticket separately from its login data.
  // Check only its known key and keep the value inside this trusted WebView.
  let sent = false;
  const savedTicket = () => {
    if (location.hostname !== "connect.ubisoft.com") return;
    try {
      const remember = JSON.parse(localStorage.getItem("PRODrememberMe") ?? "null") as
        { rememberMeTicket?: unknown; expirationDate?: unknown } | null;
      const login = JSON.parse(localStorage.getItem("PRODloginData") ?? "null") as
        { ticket?: unknown; sessionId?: unknown; userId?: unknown; nameOnPlatform?: unknown; expirationDate?: unknown } | null;
      if (sent || !login || typeof login.ticket !== "string" || typeof login.sessionId !== "string" ||
          typeof login.userId !== "string" || (typeof login.expirationDate === "number" && login.expirationDate <= Date.now())) return;
      const refresh = remember && typeof remember.expirationDate === "number" && remember.expirationDate > Date.now()
        ? remember.rememberMeTicket : null;
      sent = true;
      handler.postMessage(JSON.stringify({ ticket: login.ticket, sessionId: login.sessionId, userId: login.userId,
        nameOnPlatform: login.nameOnPlatform, rememberMeTicket: refresh }));
    } catch { /* Missing or inaccessible session data is not an authentication success. */ }
  };
  savedTicket();
  if (location.hostname === "connect.ubisoft.com") {
    setInterval(savedTicket, 500);
    const setItem = Storage.prototype.setItem;
    Storage.prototype.setItem = function(key, value) {
      setItem.call(this, key, value);
      if (this === localStorage && (key === "PRODloginData" || key === "PRODrememberMe"))
        setTimeout(savedTicket, 250);
    };
  }
  const endpoint = (url: string) => {
    try {
      const parsed = new URL(url, location.href);
      return parsed.protocol === "https:" && parsed.hostname === "public-ubiservices.ubi.com" &&
        !parsed.username && !parsed.password && !parsed.port && parsed.pathname === "/v3/profiles/sessions";
    } catch { return false; }
  };
  const accept = (value: unknown) => {
    if (!value || typeof value !== "object") return;
    // Let Ubisoft finish persisting both login and remember-me records before completing.
    if (location.hostname === "connect.ubisoft.com") setTimeout(savedTicket, 500);
  };
  const fetchOriginal = window.fetch.bind(window);
  window.fetch = function(input, init) {
    const request = input instanceof Request ? input : undefined;
    const matches = endpoint(request?.url ?? String(input)) && (init?.method ?? request?.method ?? "GET").toUpperCase() === "POST";
    const response = fetchOriginal(input, init);
    if (matches) void response.then(r => { if (r.ok) void r.clone().json().then(accept).catch(() => {}); }).catch(() => {});
    return response;
  };
  const requests = new WeakMap<XMLHttpRequest, boolean>();
  const { open, send } = XMLHttpRequest.prototype;
  XMLHttpRequest.prototype.open = function(method: string, url: string | URL, ...args: unknown[]) {
    requests.set(this, method.toUpperCase() === "POST" && endpoint(String(url)));
    Reflect.apply(open, this, [method, url, ...args]);
  };
  XMLHttpRequest.prototype.send = function(...args) {
    if (requests.get(this)) this.addEventListener("load", () => {
      if (this.status < 200 || this.status >= 300) return;
      try { accept(this.responseType === "json" ? this.response : JSON.parse(this.responseText)); } catch { /* Not a session response. */ }
    }, { once: true });
    return Reflect.apply(send, this, args);
  };
})();
