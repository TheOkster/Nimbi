(() => {
  if (location.origin !== "https://account.battle.net" ||
      !["/", "/overview", "/overview/"].includes(location.pathname) || window !== window.top) return;
  const handler = window.webkit?.messageHandlers.nimbiBattleNetImport;
  if (!handler) return;

  async function read(path: string, list: string, stage: string, signal: AbortSignal): Promise<unknown[]> {
    const response = await fetch(path, { credentials: "same-origin", redirect: "error", signal });
    if (!response.ok) throw new Error(`library-http-${response.status}`);
    const value: unknown = await response.json().catch(() => { throw new Error("library-response"); });
    const items = value && typeof value === "object" && (value as Record<string, unknown>)[list];
    if (!Array.isArray(items)) throw new Error("library-response");
    if (!signal.aborted) handler!.postMessage(stage);
    return items;
  }

  async function collect() {
    const request = new AbortController();
    const timeout = setTimeout(() => request.abort(), 30000);
    handler!.postMessage("reading");
    try {
      const [games, classic] = await Promise.all([
        read("/api/games-and-subs", "gameAccounts", "games-read", request.signal),
        read("/api/classic-games", "classicGames", "classic-read", request.signal),
      ]);
      const items = new Map<string, { id: string; title: string }>();
      for (const game of games as { titleId: number; localizedGameName: string }[]) {
        if (!game || typeof game !== "object" || !Number.isSafeInteger(game.titleId) || game.titleId <= 0 ||
            typeof game.localizedGameName !== "string" || !game.localizedGameName.trim()) throw new Error("library-response");
        const id = `title:${game.titleId}`;
        items.set(id, { id, title: game.localizedGameName.trim() });
      }
      for (const game of classic as { localizedGameName: string }[]) {
        if (!game || typeof game !== "object" || typeof game.localizedGameName !== "string" ||
            !game.localizedGameName.trim()) throw new Error("library-response");
        const title = game.localizedGameName.trim();
        const id = `classic:${title.toLocaleLowerCase("en-US")}`;
        items.set(id, { id, title });
      }
      handler!.postMessage(JSON.stringify({ items: Array.from(items.values()) }));
    } catch (error) {
      const message = error instanceof Error ? error.message : "";
      handler!.postMessage(request.signal.aborted ? "library-timeout" : /^library-http-[45]\d\d$/.test(message) ? message :
        message === "library-response" ? message : "library-network");
    } finally {
      clearTimeout(timeout);
      request.abort();
    }
  }
  void collect();
})();
