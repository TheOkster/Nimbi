# Nimbi

A multi-source game library: C# API and TypeScript React client. The UI matches the refined Figma library, glass cards, and details frames. The domain is built so Steam, Epic, GOG, Nintendo, and later sources can attach copies without changing the core model.

## Domain

A **Game** is the canonical title in your library (metadata, artwork, user status/notes). A **GameCopy** is one owned instance from one source on one platform, with that source’s playtime and external id. Achievement lists are stored separately, keyed by copy.

**Platform** (Switch, PC, PS5, …), **Source** (Steam, Nintendo, …), **Storefront** (eShop, GOG, …), and **Completion status** are catalogs, not enums. Built-in values are seeded from `src/Nimbi.Api/Data/catalogs.defaults.json` into SQLite; custom entries are appended via the catalog API. `ISourceConnector` is the import seam: connectors return source-owned data only, never user state or achievement lists.

## Stack

- **API:** ASP.NET Core 8 (`src/Nimbi.Api`)
- **Web:** Vite + React + TypeScript (`web`)
- **Data:** SQLite (`Data/nimbi.db`) for games, copies, catalogs, achievements, and Steam connection state.

## Run locally

You need Node 20+ and the .NET 8 SDK. If the SDK is user-local:

```bash
export PATH="$HOME/.dotnet:$PATH"
```

Terminal 1 — API:

```bash
dotnet run --project src/Nimbi.Api
```

The API listens on [http://localhost:5080](http://localhost:5080).

Terminal 2 — web client:

```bash
cd web
npm install
npm run dev
```

Open [http://localhost:5173](http://localhost:5173). Vite proxies `/api` to the backend.

## Steam

Nimbi never asks for a Steam password. Connect uses Steam OpenID; the callback is verified with Steam before a SteamID is stored. Game lists come from the public Steam Web API, so **Game details** on the Steam profile must be Public. Get a Steam Web API key at [steamcommunity.com/dev/apikey](https://steamcommunity.com/dev/apikey) (domain can be `localhost` while developing).

The Web API key is an **operator** secret for this server, not a user credential. Do not put it in the repo or the frontend.

On your laptop:

```bash
cd src/Nimbi.Api
dotnet user-secrets set "Steam:WebApiKey" "YOUR_KEY"
```

That stores the key in `~/.microsoft/usersecrets/` on this machine only. On a real server, set the environment variable `Steam__WebApiKey` instead. Restart the API after changing it.

## API

```
GET  /api/games?search=&platforms=pc,nintendo-switch-2&sources=steam&formats=Digital&statuses=playing&sort=Playtime
GET  /api/games/{guid}
GET  /api/catalog
POST /api/catalog/platforms    { "label": "Steam Deck", "shortLabel": "Deck" }
POST /api/catalog/sources      { "label": "Itch.io" }
POST /api/catalog/storefronts  { "label": "Humble Store" }
POST /api/catalog/statuses     { "label": "Wishlist", "accent": "#C9A0FF" }
GET  /api/sources/steam
GET  /api/sources/steam/connect
POST /api/sources/steam/sync
DELETE /api/sources/steam
```

New catalog rows show up in library facets immediately. Built-in ids stay stable; custom ids are slugs of the label.
