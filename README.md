# Nimbi

A multi-source game library with a C# API and TypeScript React client. It includes grid and list views, manual games, bulk categorization, game details, achievements, notes, ratings, tags, and connection settings.

SQLite is the source of truth for library records and imports. The API migrates an existing `local-library.json` once, in a transaction, and keeps the original file as a backup. The React client reads library summaries and fetches full game details by Nimbi ID.

## Domain

A **Game** is the canonical title in your library and has a stable Nimbi UUID. A **GameCopy** is one owned instance from one source on one platform. External IDs and playtime belong to the copy. Imports match on source and external ID, so syncing a copy preserves the game's Nimbi UUID. Achievement lists are stored separately, keyed by copy.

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

## macOS desktop app (Photino.NET)

Nimbi can also run as a native macOS application using Photino.NET and WKWebView. The desktop host starts the same ASP.NET API in-process, chooses an available private loopback port, and closes the API with the window. The browser workflow above remains available.

Run the desktop app directly during development:

```bash
dotnet run --project src/Nimbi.Desktop
```

Build a self-contained `Nimbi.app` for the current Mac architecture:

```bash
./scripts/build-macos.sh
open artifacts/Nimbi.app
```

Desktop data is stored in `~/Library/Application Support/Nimbi`. When first launched from a repository checkout, the desktop host uses SQLite's backup API to copy an existing development library if the desktop database does not exist. Set `NIMBI_DATA_DIR` to use a different data directory. Building the app only creates the bundle.

To run the API on a different port, point Vite at it with `NIMBI_API_URL`, for example:

```bash
NIMBI_API_URL=http://localhost:5081 npm run dev
```

Settings reads provider capabilities from the API. Steam supports sign-in and library sync when configured. The remaining providers are listed as unavailable until a connector is installed.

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
POST /api/games                 { "title": "A game", "platformId": "pc", "storefrontId": "unknown-storefront", "format": "Digital" }
PUT  /api/games/{guid}/details  { "copyId": "...", "statusId": "playing", "category": "Favorites", "tags": [], "platformId": "pc", "storefrontId": "steam", "format": "Digital" }
PUT  /api/games/{guid}/personal { "notes": "My notes", "rating": 4 }
PUT  /api/games/category        { "gameIds": ["..."], "category": "Favorites" }
GET  /api/catalog
GET  /api/providers
POST /api/catalog/platforms    { "label": "Steam Deck", "shortLabel": "Deck" }
POST /api/catalog/sources      { "label": "Itch.io" }
POST /api/catalog/storefronts  { "label": "Humble Store" }
POST /api/catalog/statuses     { "label": "Wishlist" }
GET  /api/sources/steam
GET  /api/sources/steam/connect
POST /api/sources/steam/sync
DELETE /api/sources/steam
```

New catalog rows show up in library facets immediately. Built-in ids stay stable; custom ids are slugs of the label.
