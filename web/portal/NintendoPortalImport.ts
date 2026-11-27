(() => {
  type PortalPayload = { query: string; variables?: Record<string, unknown> };
  type ListQuery = { endpoint: URL; payload: PortalPayload; offsetName?: string; selection: number };
  type Card = {
    id?: string; applicationId?: string; applicationName?: string; apparentPlatform?: string; publisher?: string;
    ownerNaId?: string; userNaId?: string; containsReleased?: boolean;
    hasReleasedApplication?: boolean; hasApplication?: boolean;
    hasReleasedAddOnContents?: boolean; hasAddOnContents?: boolean;
    hasReleasedUpgrade?: boolean; hasUpgrade?: boolean;
    hasReleasedNxApplication?: boolean; hasNxApplication?: boolean;
    hasReleasedOunceApplication?: boolean; hasOunceApplication?: boolean;
  };
  type Page = { nimbiCards?: (Card | null)[]; views?: (Card | null)[];
    nimbiPageInfo?: { total?: number }; offsetInfo?: { total?: number } };
  type PortalResponse = { errors?: unknown[]; data?: { account?: { vgc?: Record<string, Page | null> } } };
  type Source = { query: ListQuery; headers?: HeadersInit; credentials?: RequestCredentials;
    original: Promise<PortalResponse | null> | null };

  if (location.origin !== "https://accounts.nintendo.com" || !/^\/portal\/vgcs\/?$/.test(location.pathname)) return;

  const handler = window.webkit?.messageHandlers.nimbiNintendoImport;
  if (!handler) return;
  const post = (message: number | string) => handler.postMessage(message);
  const portalFetch = window.fetch.bind(window);
  const pageReady = document.readyState === "complete" ? Promise.resolve() :
    new Promise(resolve => window.addEventListener("load", resolve, { once: true }));
  let importing = false;
  let latestSource: Source;

  function shopEndpoint(url: string | URL, method: string | undefined) {
    if (method?.toUpperCase() !== "POST") return null;
    try {
      const configured = JSON.parse(document.getElementById("data")?.getAttribute("data-json") ?? "");
      const endpoint = new URL(url, location.href);
      if (endpoint.href !== new URL(configured.shopGraphQLApiUrl).href ||
          endpoint.protocol !== "https:" || endpoint.username || endpoint.password || endpoint.port ||
          !/\.nintendo\.(com|net)$/.test(endpoint.hostname)) return null;
      return endpoint;
    } catch {
      return null;
    }
  }

  function listQuery(endpoint: URL | null, body: unknown): ListQuery | null {
    if (!endpoint || typeof body !== "string") return null;
    try {
      const payload = JSON.parse(body) as PortalPayload;
      // Only replay the portal's read-only list operation.
      if (typeof payload.query !== "string" || !/^\s*query\s+\w+/.test(payload.query)) return null;
      const field = /\bvgcViews(?:V\d+)?\s*\(([^)]*)\)(\s*\{)/.exec(payload.query);
      if (!field) return null;
      const args = field[1];
      const offsetName = args.match(/\boffset\s*:\s*\$(\w+)/)?.[1];
      const hiddenName = args.match(/\bisHidden\s*:\s*\$(\w+)/)?.[1];
      const offset = offsetName ? payload.variables?.[offsetName] : args.match(/\boffset\s*:\s*(\d+)/)?.[1];
      if ((offset != null && Number(offset) !== 0) || (hiddenName && payload.variables?.[hiddenName] === true) ||
          /\bisHidden\s*:\s*true\b/.test(args)) return null;
      const selection = field.index + field[0].length;
      return { endpoint, payload, offsetName, selection };
    } catch {
      return null;
    }
  }

  function readPage(response: PortalResponse | null, offset: number, expectedTotal: number | null) {
    if (response?.errors?.length) throw "rejected";
    const section = response?.data?.account?.vgc;
    const page = Object.values(section ?? {}).find(value => Array.isArray(value?.nimbiCards)) ??
      Object.values(section ?? {}).find(value => Array.isArray(value?.views) || value?.offsetInfo);
    const views = page?.nimbiCards ?? page?.views;
    const total = (page?.nimbiPageInfo ?? page?.offsetInfo)?.total;
    if (!Array.isArray(views) || typeof total !== "number" || !Number.isSafeInteger(total) || total < 0 || total > 100000)
      throw "layout";
    if (expectedTotal !== null && total !== expectedTotal) throw "changing";
    if (total < offset || views.length > total - offset || (views.length === 0 && total > offset)) throw "pagination";
    return { views, total };
  }

  function normalize(card: Card | null) {
    if (card === null || typeof card !== "object") return null;
    const hasOwnership = typeof card.ownerNaId === "string" && card.ownerNaId.length > 0 &&
      typeof card.userNaId === "string" && card.userNaId.length > 0;
    // Keep account identifiers and the signed request inside Nintendo's WebView.
    return {
      applicationId: card.applicationId,
      applicationName: card.applicationName,
      apparentPlatform: card.apparentPlatform,
      publisher: card.publisher,
      owned: hasOwnership ? card.ownerNaId === card.userNaId : null,
      containsReleased: card.containsReleased,
      hasReleasedApplication: card.hasReleasedApplication ?? card.hasApplication,
      hasReleasedAddOnContents: card.hasReleasedAddOnContents ?? card.hasAddOnContents,
      hasReleasedUpgrade: card.hasReleasedUpgrade ?? card.hasUpgrade,
      hasReleasedNxApplication: card.hasReleasedNxApplication ?? card.hasNxApplication,
      hasReleasedOunceApplication: card.hasReleasedOunceApplication ?? card.hasOunceApplication,
    };
  }

  async function requestPage(source: Source, offset: number, expanded: boolean): Promise<PortalResponse> {
    const { query, headers, credentials } = source;
    const body = { ...query.payload, variables: { ...query.payload.variables } };
    if (query.offsetName) body.variables[query.offsetName] = offset;
    else if (offset > 0) throw "pagination";

    if (expanded) {
      // The page can omit fields needed to verify a complete import.
      const fields = `
        nimbiPageInfo: offsetInfo { total }
        nimbiCards: views {
          id applicationId applicationName apparentPlatform publisher ownerNaId userNaId containsReleased
          hasReleasedApplication hasReleasedAddOnContents hasReleasedUpgrade
          hasReleasedNxApplication hasReleasedOunceApplication
        }
      `;
      body.query = body.query.slice(0, query.selection) + fields + body.query.slice(query.selection);
    }

    const response = await portalFetch(query.endpoint, {
      method: "POST", body: JSON.stringify(body), headers, credentials, redirect: "error",
    });
    if (!response.ok) throw "rejected";
    return await response.json();
  }

  async function collectPages(source: Source, expanded: boolean, original: PortalResponse | null) {
    const first = readPage(original ?? await requestPage(source, 0, expanded), 0, null);
    const total = first.total;
    if (!expanded && first.views.length && !first.views.some(card =>
      typeof card?.ownerNaId === "string" && typeof card?.userNaId === "string" &&
      typeof (card.hasReleasedApplication ?? card.hasApplication) === "boolean")) throw "layout";

    const cards: ReturnType<typeof normalize>[] = [];
    const ids = new Set<string>();
    const append = (page: ReturnType<typeof readPage>) => {
      for (const card of page.views) {
        if (typeof card?.id === "string" && card.id) {
          if (ids.has(card.id)) throw "pagination";
          ids.add(card.id);
        }
        cards.push(normalize(card));
      }
      post(cards.length);
    };
    append(first);
    for (let offset = cards.length; offset < total; offset = cards.length)
      append(readPage(await requestPage(source, offset, expanded), offset, total));
    return cards;
  }

  async function importPages(query: ListQuery, headers: HeadersInit | undefined, credentials: RequestCredentials | undefined,
    status: number, firstResponse: () => PortalResponse | Promise<PortalResponse>) {
    // Read the browser's response promptly, but let Nintendo finish loading before validating or retrying it.
    let original: Promise<PortalResponse | null>;
    try {
      original = Promise.resolve(firstResponse()).catch(() => null);
    } catch {
      original = Promise.resolve(null);
    }
    latestSource = { query, headers, credentials, original: status >= 200 && status < 300 ? original : null };
    if (importing) return;
    importing = true;
    post("background");
    await pageReady;
    const delays = [5000, 15000, 30000, 60000];
    let failure: unknown;
    let attempt = 0;
    while (true) {
      const source = latestSource;
      const first = await source.original;
      source.original = null;
      try {
        const expanded = !first && (failure === "layout" || (attempt >= 2 && attempt % 2 === 0));
        const cards = await collectPages(source, expanded, first);
        post(JSON.stringify({ cards }));
        return;
      } catch (reason) {
        failure = reason;
        post("retrying");
        const delay = delays[Math.min(attempt++, delays.length - 1)];
        await new Promise(resolve => setTimeout(resolve, delay));
      }
    }
  }

  window.fetch = function(input, options) {
    // A Request can carry its own body, headers, method and credentials.
    const request = input instanceof Request ? input : undefined;
    const endpoint = shopEndpoint(request ? request.url : input as string | URL, options?.method ?? request?.method);
    let copy: Request | undefined;
    const knownQuery = listQuery(endpoint, options?.body);
    try {
      if (endpoint && input instanceof Request && options?.body === undefined) copy = input.clone();
    } catch { /* Let fetch handle the original request. */ }
    const result = portalFetch(input, options);
    if (!knownQuery && !copy) return result;
    try {
      const query = copy ? copy.text().then(body => listQuery(endpoint, body)) : Promise.resolve(knownQuery);
      const response = result.then(original => original.clone());
      Promise.all([query, response]).then(([list, duplicate]) => {
        if (list) return importPages(list, options?.headers ?? request?.headers,
          options?.credentials ?? request?.credentials, duplicate.status, () => duplicate.json());
        return duplicate.body?.cancel();
      }).catch(() => {});
    } catch { /* Leave the portal's request alone. */ }
    return result;
  };

  const state = new WeakMap<XMLHttpRequest, { method: string; url: string | URL; headers: Headers }>();
  const { open, setRequestHeader, send: xhrSend } = XMLHttpRequest.prototype;
  XMLHttpRequest.prototype.open = function(method: string, url: string | URL, ...args: unknown[]) {
    Reflect.apply(open, this, [method, url, ...args]);
    state.set(this, { method, url, headers: new Headers() });
  };
  XMLHttpRequest.prototype.setRequestHeader = function(name, value) {
    setRequestHeader.call(this, name, value);
    state.get(this)?.headers.append(name, value);
  };
  XMLHttpRequest.prototype.send = function(body) {
    const request = state.get(this);
    const query = request && listQuery(shopEndpoint(request.url, request.method), body);
    if (request && query) {
      this.addEventListener("load", () => {
        void importPages(query, request.headers, this.withCredentials ? "include" : "same-origin", this.status,
          () => this.responseType === "json" ? this.response : JSON.parse(this.responseText));
      }, { once: true });
    }
    return xhrSend.call(this, body);
  };
})();
