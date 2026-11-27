(() => {
  type JsonObject = Record<string, unknown>;
  type Item = { id: string; title: string };
  type Page = { items: Item[]; rowCount: number; totalPages: number; totalDocs: number };
  type LibraryRequest = { url: URL; headers: Headers; body: FormData; prefix: string };

  const origin = "https://www.humblebundle.com";
  const isLibrary = (url: URL) => url.origin === origin && /^\/home\/library\/?$/.test(url.pathname);
  const handler = window.webkit?.messageHandlers.nimbiHumbleImport;
  if (!handler || !isLibrary(new URL(location.href))) return;

  const post = (message: string) => {
    try { handler.postMessage(message); } catch { /* The native window may have closed. */ }
  };
  const asObject = (value: unknown): JsonObject | undefined =>
    value !== null && typeof value === "object" && !Array.isArray(value) ? value as JsonObject : undefined;
  const clean = (value: unknown) => typeof value === "string" ? value.replace(/\s+/g, " ").trim() : "";
  const mediaFormats = new Set([
    "ebook", "pdf", "epub", "mobi", "prc", "cbz", "audio", "audio-download", "mp3", "flac", "wav",
    "video", "video-download", "image", "comedy",
  ]);
  const fetchPage = window.fetch;
  const deadline = Date.now() + 110_000; // Leave time to report an error before the native background window closes.

  async function within<T>(work: Promise<T>, milliseconds: number, error: string): Promise<T> {
    let timer: ReturnType<typeof setTimeout> | undefined;
    try {
      return await Promise.race([work, new Promise<never>((_, reject) => {
        timer = setTimeout(() => reject(error), Math.max(0, milliseconds));
      })]);
    } finally {
      clearTimeout(timer);
    }
  }

  function identifyRequest(input: RequestInfo | URL, init?: RequestInit): LibraryRequest | undefined {
    const form = init?.body;
    if (init?.method?.toUpperCase() !== "POST" || !(form instanceof FormData)) return;
    const url = new URL(input instanceof Request ? input.url : input.toString(), location.href);
    if (!isLibrary(url)) return;
    const source = new Headers(init.headers);
    if (!source.has("Next-Action")) return;
    const root = form.get("0");
    if (typeof root !== "string") return;
    const args: unknown = JSON.parse(root);
    if (!Array.isArray(args)) return;
    for (const arg of args) {
      const match = typeof arg === "string" && /^\$K([\da-f]+)$/i.exec(arg);
      if (!match) continue;
      const id = parseInt(match[1], 16);
      // The root lists the action arguments; React puts the nested FormData
      // under a numbered prefix. Copy the actual envelope, not just its fields.
      for (const prefix of [`_${id}_`, `${id}_`]) {
        if (!["requestId", "query", "sort", "cursor", "page", "limit", "hideRevealed", "hideExpired", "dateExpires"]
          .every(field => typeof form.get(prefix + field) === "string")) continue;
        const headers = new Headers();
        for (const name of ["Accept", "Next-Action", "Next-Router-State-Tree", "Next-Url", "X-Deployment-Id"]) {
          const value = source.get(name);
          if (value !== null) headers.set(name, value);
        }
        const body = new FormData();
        form.forEach((value, key) => body.append(key, value));
        return { url, headers, body, prefix };
      }
    }
  }

  function observeLibraryRequest() {
    const observation = new Promise<{ template: LibraryRequest; response: Promise<Response> }>(resolve => {
      window.fetch = function (input, init) {
        const request = fetchPage.call(window, input, init);
        try {
          const template = identifyRequest(input, init);
          if (template) {
            window.fetch = fetchPage;
            resolve({ template, response: request.then(response => response.clone()) });
          }
        } catch { /* Leave Humble's original fetch untouched if request recognition fails. */ }
        return request;
      };
    });
    const hook = window.fetch;
    return within(observation, 30_000, "library-request-missing").finally(() => {
      if (window.fetch === hook) window.fetch = fetchPage;
    });
  }

  function parsePage(body: string, expectedPage: number, includeItems: boolean): Page {
    const records = new Map<string, unknown>();
    for (const line of body.split("\n")) {
      const match = /^([\da-f]+):([\s\S]+)$/.exec(line);
      if (!match) continue;
      try { records.set(match[1], JSON.parse(match[2])); }
      catch { /* Module/debug rows aren't JSON action data. */ }
    }
    const resolve = (value: unknown, depth = 0): unknown => {
      if (typeof value !== "string" || !value.startsWith("$") || depth >= 12) return value;
      if (value.startsWith("$$")) return value.slice(1);
      if (value === "$undefined") return undefined;
      const reference = /^\$@?([\da-f]+)((?::[^:]+)*)$/.exec(value);
      if (!reference || !records.has(reference[1])) return value;
      let target = resolve(records.get(reference[1]), depth + 1);
      for (const key of reference[2].split(":").slice(1)) {
        if (target === null || typeof target !== "object" || !Object.hasOwn(target, key)) return undefined;
        target = resolve((target as JsonObject)[key], depth + 1);
      }
      return target;
    };
    const action = asObject(resolve(asObject(records.get("0"))?.a));
    if (action?.success === false) throw "library-rejected";
    const pagination = asObject(resolve(action?.pagination));
    const rows = resolve(action?.results);
    const page = Number(resolve(pagination?.page));
    const totalPages = Number(resolve(pagination?.totalPages));
    const totalDocs = Number(resolve(pagination?.totalDocs));
    if (action?.success !== true || !Array.isArray(rows) || !Number.isSafeInteger(page) ||
        !Number.isSafeInteger(totalPages) || totalPages < 0 || !Number.isSafeInteger(totalDocs) || totalDocs < 0 ||
        (totalDocs > 0 && totalPages < 1)) throw "library-response";
    if (page !== expectedPage || (rows.length === 0 && totalDocs > 0)) throw "library-changed";

    const items: Item[] = [];
    for (const row of includeItems ? rows : []) {
      const item = asObject(resolve(row));
      if (!item) throw "library-response";
      if (resolve(item.itemType) === "entitlement-group") continue;
      // Reject explicit non-games and media-only downloads even if Humble
      // returns them in the games category.
      const types = [resolve(item.productType), resolve(item.type)];
      if (types.includes("book") || types.includes("software")) continue;
      const deliveryMethods = resolve(item.deliveryMethods);
      const methods = Array.isArray(deliveryMethods) ? deliveryMethods.map(method => clean(resolve(method)).toLowerCase()) : [];
      const mediaOnly = methods.some(method => mediaFormats.has(method)) &&
        methods.every(method => mediaFormats.has(method) || method === "download" || method === "zip");
      if (mediaOnly) continue;
      const downloads = resolve(asObject(resolve(item.entitlements))?.downloads);
      if (downloads === undefined || downloads === null) continue;
      if (!Array.isArray(downloads)) throw "library-response";
      if (!downloads.some(entry => {
        const entitlement = asObject(resolve(entry));
        if (!entitlement) throw "library-response";
        return resolve(entitlement.redeemable) !== false && resolve(entitlement.giftStatus) !== "gifted";
      })) continue;
      const id = clean(resolve(item.productEntitlementId)) || clean(resolve(item.id));
      const title = clean(resolve(item.title));
      if (!id || !title || id.length > 256 || title.length > 200) throw "library-response";
      items.push({ id, title });
    }
    return { items, rowCount: rows.length, totalPages, totalDocs };
  }

  async function readPage(response: Promise<Response>, page: number, includeItems = true): Promise<Page> {
    try {
      const result = await response;
      const redirect = result.headers.get("x-action-redirect")?.split(";")[0] || result.url;
      if (result.status === 401 || (redirect && new URL(redirect, origin).origin === "https://auth.humblebundle.com"))
        throw "sign-in-required";
      if (result.type === "opaqueredirect") throw "library-redirect";
      if (!result.ok) throw `library-http-${result.status}`;
      if (!result.headers.get("content-type")?.startsWith("text/x-component")) throw "library-response";
      return parsePage(await result.text(), page, includeItems);
    } catch (error) {
      throw typeof error === "string" ? error : "library-network";
    }
  }

  async function requestPage(template: LibraryRequest, page: number) {
    const { body, prefix } = template;
    const limit = Number(body.get(prefix + "limit"));
    if (!Number.isSafeInteger(limit) || limit < 1 || limit > 100) throw "library-response";
    const next = new FormData();
    body.forEach((value, key) => next.append(key, value));
    for (const [field, value] of Object.entries({
      requestId: String(page), page: String(page), cursor: String(limit * page),
      query: "", hideRevealed: "false", hideExpired: "false", dateExpires: "",
    })) next.set(prefix + field, value);
    next.delete(prefix + "platform[]");
    next.set(prefix + "productType[]", "game");
    const controller = new AbortController();
    try {
      if (Date.now() >= deadline) throw "library-timeout";
      return await within(readPage(fetchPage.call(window, template.url, {
        method: "POST", headers: template.headers, body: next, credentials: "same-origin",
        redirect: "manual", signal: controller.signal,
      }), page), Math.min(20_000, deadline - Date.now()), "library-timeout");
    } finally {
      controller.abort();
    }
  }

  async function collect() {
    const { template, response } = await observeLibraryRequest();
    post("scanning");
    const { body, prefix } = template;
    const productTypes = body.getAll(prefix + "productType[]");
    const matchingFilter = productTypes.length === 1 && productTypes[0] === "game" &&
      body.get(prefix + "page") === "1" && body.get(prefix + "query") === "" &&
      body.get(prefix + "hideRevealed") === "false" && body.get(prefix + "hideExpired") === "false" &&
      body.get(prefix + "dateExpires") === "" && !body.has(prefix + "platform[]");
    const first = await within(readPage(response, Number(body.get(prefix + "page")), matchingFilter), 20_000, "library-timeout");
    const start = matchingFilter ? first : await requestPage(template, 1);

    const items = new Map<string, Item>();
    let rowsRead = 0;
    for (let page = 1; page <= Math.max(1, start.totalPages); page++) {
      const current = page === 1 ? start : await requestPage(template, page);
      if (current.totalPages !== start.totalPages || current.totalDocs !== start.totalDocs) throw "library-changed";
      rowsRead += current.rowCount;
      for (const item of current.items) items.set(item.id, item);
      post(`scanned:${rowsRead} of ${start.totalDocs}`);
    }
    if (rowsRead !== start.totalDocs) throw "library-changed";
    post(items.size === 0 ? "empty" : JSON.stringify({ items: [...items.values()] }));
  }

  void collect().catch(reason => post(typeof reason === "string" ? reason : "library-network"));
})();
