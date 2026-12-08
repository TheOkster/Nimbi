# Nimbi

I'm not going to lie and say this wasn't largely vibe-coded. 
This is an app meant to help assist with managing your game library. 
I created this mostly for _me_ and my needs but please feel free to use as well!

It's built with a C# API and TypeScript React client with support for Steam, Epic Games, Battle.NET, Nintendo eShop, PlayStation, Xbox, Amazon Games, Humble Bundle, Ubisoft Connect, EA Games, and Manual game adding.

The program does work end-to-end but I need to fix the UI in a few places, add test cases, and fill up some missing gaps in functionality. 

Most of the code is under LICENSE.md but this does not pertain to the image assets. I will later upload replacement assets that can be under it.

Note the rest of this README is largely AI generated.


SQLite is the source of truth for library records and imports. The API migrates an existing `local-library.json` once, in a transaction, and keeps the original file as a backup. The React client reads library summaries and fetches full game details by Nimbi ID.

## Domain

A **Game** is the canonical title in your library and has a stable Nimbi UUID. A **GameCopy** is one owned instance from one source on one platform. External IDs and playtime belong to the copy. Imports match on source and external ID, so syncing a copy preserves the game's Nimbi UUID. Achievement lists are stored separately, keyed by copy.

**Platform** (Switch, PC, PS5, …), **Source** (Steam, Nintendo, …), **Storefront** (eShop, GOG, …), and **Completion status** are catalogs, not enums. Built-in values are seeded from `src/Nimbi.Api/Data/catalogs.defaults.json` into SQLite; custom entries are appended via the catalog API. `ISourceConnector` is the import seam: connectors return source-owned data only, never user state or achievement lists.

## Stack

- **API:** ASP.NET Core 8 (`src/Nimbi.Api`)
- **Web:** Vite + React + TypeScript (`web`)
- **Data:** SQLite (`Data/nimbi.db`) for games, copies, catalogs, achievements, and Steam connection state.

## Tests

Run the tests with Node 20 or later and the .NET SDK specified in `global.json`:

```bash
node --test tests/*.test.mjs
```

GitHub Actions runs these tests on pushes and pull requests.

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

The macOS sign-in windows are implemented in C# and call the system's AppKit and WebKit frameworks directly. The page scripts are compiled from TypeScript with the frontend build. Nimbi doesn't compile or ship its own native sign-in library, and doesn't require the .NET macOS workload.

Run the desktop app directly during development:

```bash
dotnet run --project src/Nimbi.Desktop
```

Build a self-contained `Nimbi.app` for the current Mac architecture:

```bash
./scripts/build-macos.sh
open artifacts/Nimbi.app
```

GitHub Actions builds the macOS app for pushes to `main`, pull requests, and manual runs. Download the zipped app from the workflow run's **Artifacts** section. Pushing a version tag such as `v0.2.0` also creates a GitHub Release with the app attached.

To use an existing signing identity locally, pass its name or fingerprint as `NIMBI_SIGNING_IDENTITY`. Run `security find-identity -v -p codesigning` to list identities available on your Mac. For GitHub Actions, export the identity with its private key from Keychain Access as a password-protected `.p12`. Add its base64-encoded contents, export password, and identity name as the repository secrets `MAC_SIGNING_CERT`, `MAC_SIGNING_PASSWORD`, and `MAC_SIGNING_IDENTITY`. The workflow imports that same identity for builds. Without those secrets, it uses ad hoc signing. Independent files are signed in parallel using four workers by default; set `NIMBI_SIGNING_JOBS` to a value from 1 to 32 to change the concurrency. The build prints signing and signature verification times.

Desktop data is stored in `~/Library/Application Support/Nimbi`. When first launched from a repository checkout, the desktop host uses SQLite's backup API to copy an existing development library if the desktop database does not exist. Set `NIMBI_DATA_DIR` to use a different data directory. Building the app only creates the bundle.

To run the API on a different port, point Vite at it with `NIMBI_API_URL`, for example:

```bash
NIMBI_API_URL=http://localhost:5081 npm run dev
```

Settings reads provider capabilities from the API. Steam supports sign-in and library sync when configured. SteamGridDB and IGDB provide artwork. Steam and IGDB can fill in game metadata.

## Humble Bundle account sync

On macOS, **Settings → Humble Bundle → Sign in to Humble Bundle** opens a persistent local WebKit session. Nimbi uses Humble’s games filter and imports only games with a direct DRM-free download entitlement. Books, software, and key-only releases are ignored. Nimbi never stores a Humble password or redemption key. The same session is reused for launch sync and can be cleared with **Disconnect**.

For troubleshooting, select **Open integration logs** in the Humble settings. The current log is `~/Library/Application Support/Nimbi/logs/integrations.jsonl` (under `NIMBI_DATA_DIR/logs` if configured). Nimbi keeps the current file and one rotated file, approximately 512 KiB each. Logs stay on your device and include attempt IDs, stages, elapsed time, failure codes, and counts—not credentials, full URLs, payloads, or game titles.

## Artwork and IGDB metadata

1. Open **Settings → Accounts and integrations**. For SteamGridDB, create an [API key](https://www.steamgriddb.com/profile/preferences/api) and paste it into the SteamGridDB card. For IGDB, create a confidential app in the [Twitch Developer Console](https://dev.twitch.tv/console/apps) and enter its client ID and secret in the IGDB card.
2. In **Artwork preferences**, choose which provider to open first for covers and backgrounds. You can switch providers while browsing a game's artwork.
3. Open a game and select **Edit artwork**. Choose a cover or background from either provider, or upload a JPEG, PNG, or WebP up to 10 MB. Each choice survives library syncs. **Reset to default** restores the library image for that slot.

Nimbi calls both providers from its local C# API. On macOS, each library stores its IGDB and SteamGridDB keys together in one **Nimbi Credentials** item in the login Keychain. Older artwork credentials move to that item when you use them and may prompt for permission during the move. On other platforms, credentials entered in Settings last until the API exits. Uploaded images are stored with the library in SQLite. Provider artwork loads from the provider's image CDN.

Once IGDB is configured, Nimbi automatically looks up games without a Steam copy on startup and after they are added or imported. It fills in missing descriptions, release dates, and default images. Use **Settings → IGDB → Download metadata** to check any game in the library immediately, including Steam titles. Nimbi checks Steam IDs when available and uses title and platform to match other games. It skips ambiguous matches.

Backend configuration remains available for development via `Igdb__ClientId`, `Igdb__ClientSecret`, and `SteamGridDb__ApiKey` or the equivalent .NET user secrets. Credentials entered in Settings take precedence.

## Epic Games

In **Settings → Epic Games**, select **Sign in to Epic Games**. On macOS, Nimbi opens Epic's sign-in window and imports games, artwork, and available playtime after sign-in. **Sign in with a code** opens the browser-based fallback. Use **Sync library** to refresh the owned library. For an Epic game, open **Achievements → Sync Epic achievements** to retrieve available definitions and progress.

The Epic connector uses the launcher's sign-in and library services. Nimbi saves the reusable session in macOS Keychain. On other platforms, the session lasts until the local backend exits. Disconnecting removes the local session and preserves imported games.

## GOG

In **Settings → GOG**, open GOG's sign-in page. After signing in, copy the completion URL from the browser's address bar and paste it into Nimbi. **Connect and sync** imports owned games and available artwork. On a GOG game, **Achievements → Sync GOG activity** retrieves available achievements and playtime for that copy.

Nimbi stores the reusable GOG session in macOS Keychain and leaves imported games in your library if you disconnect. On other platforms, the session lasts until the local backend exits.

## PlayStation Network

In **Settings → PlayStation Network**, select **Sign in to PlayStation Network**. Nimbi imports PS4 and PS5 digital library entitlements and played games, with playtime when Sony provides it. Use **Sync library** to refresh both lists. Open a PlayStation game and select **Achievements → Sync PlayStation trophies** to load its trophy list and earned progress.

On macOS, Nimbi saves the refresh token in Keychain. **Sign in with NPSSO** lets you use the value from Sony’s signed-in browser page if the sign-in window is unavailable. Disconnecting clears the local session and keeps imported games.

## Xbox

In **Settings → Xbox**, sign in with the Microsoft account used for Xbox. Nimbi imports games in your Xbox play history and syncs playtime. When Xbox reports multiple console generations, Nimbi shows the ones with release records in the matched IGDB entry. Without release data, it shows the oldest reported console. PC stays listed whenever Xbox reports it. Manual platform edits take precedence. Select **Sync library** to refresh Xbox device tags. Games with no confirmed Microsoft Store purchase remain Unspecified for format. Xbox and IGDB metadata logs are available through **Open integration logs** in Xbox settings at `~/Library/Application Support/Nimbi/logs/integrations.jsonl` (under `NIMBI_DATA_DIR/logs` if configured).

IGDB metadata enrichment also saves available store links for matched games, including previously enriched games when automatic enrichment runs. Store-link lookup stages, counts, and failures are recorded in the same integration log.

## Amazon Games

In **Settings → Amazon Games**, sign in to Amazon in the desktop window. Nimbi reads the account's Amazon Games App entitlements and imports PC games. Use **Sync library** to refresh the list. Nimbi stores the reusable session in macOS Keychain. Disconnect removes the stored session while keeping imported games. Amazon integration logs are available through **Open integration logs** in Amazon settings at `~/Library/Application Support/Nimbi/logs/integrations.jsonl` (under `NIMBI_DATA_DIR/logs` if configured).

## Steam

Use **Settings → Steam → Download metadata** for games that have a Steam copy. For other games, open the game and paste a Steam store link or App ID under **Metadata Sources**, then select **Download Steam metadata**. This uses the public Steam Store catalog without account credentials or an API key. Steam fills in missing descriptions, release dates, credits, genres, and screenshots, and keeps existing artwork choices.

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

## Battle.net

In **Settings → Battle.net**, sign in to import games reported by your Battle.net account. Nimbi refreshes the account library on launch while the saved macOS WebKit session remains valid. Select **Sync library** to refresh, or reconnect if the session expires. Disconnect clears the session and keeps imported games. Battle.net integration logs are available through **Open integration logs** at `~/Library/Application Support/Nimbi/logs/integrations.jsonl` (under `NIMBI_DATA_DIR/logs` if configured).
