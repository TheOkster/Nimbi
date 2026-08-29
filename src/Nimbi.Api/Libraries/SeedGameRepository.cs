using Nimbi.Api.Models;

namespace Nimbi.Api.Libraries;

public sealed class SeedGameRepository
{
    public IReadOnlyList<Game> Games { get; } = Build();

    private static IReadOnlyList<Game> Build()
    {
        var zaCover = new Artwork(
            "/assets/covers/pokemon-legends-za.jpg",
            "/assets/heroes/pokemon-legends-za.jpg");

        return
        [
            Title("pokemon-legends-za", "Pokémon Legends Z-A",
                ["Game Freak"], ["Nintendo"], ["RPG", "Action"],
                new DateOnly(2025, 10, 16),
                User("playing", "Great atmosphere and exploration. Focus next on the main story, then return for the remaining side missions and Pokédex entries.", 4, ["Story", "Exploration", "Priority"]),
                zaCover,
                Copy("pokemon-legends-za:nintendo", "nintendo", "nintendo-switch-2", "nintendo-eshop", CopyFormat.Digital, 1271,
                    new DateTimeOffset(2026, 8, 18, 19, 12, 0, TimeSpan.Zero), DateTimeOffset.UtcNow, "70010000000000", 38,
                    [
                        Ach("first-steps", "First Steps", "Begin your adventure in Lumiose City.", true, 100, DateTimeOffset.UtcNow),
                        Ach("city-explorer", "City Explorer", "Discover districts across Lumiose.", false, 12, null),
                        Ach("master-trainer", "Master Trainer", "Complete the main story campaign.", false, 4, null)
                    ],
                    [
                        Session("pokemon-legends-za:nintendo", DateTimeOffset.UtcNow.AddHours(-3), 94, "Story missions in the central district."),
                        Session("pokemon-legends-za:nintendo", DateTimeOffset.UtcNow.AddDays(-1), 71, "Caught several new Pokémon around Prism Tower."),
                        Session("pokemon-legends-za:nintendo", DateTimeOffset.UtcNow.AddDays(-3), 48, "First look at the city at night.")
                    ])),
            Title("zelda-tears-of-the-kingdom", "The Legend of Zelda: Tears of the Kingdom",
                ["Nintendo EPD"], ["Nintendo"], ["Action-Adventure", "Exploration"],
                new DateOnly(2023, 5, 12),
                User("completed", "Finished the main quest and most shrines. Still tempting to wander the sky islands.", 5, ["Exploration", "Favorite"]),
                Artwork.None,
                Copy("zelda-tears-of-the-kingdom:nintendo", "nintendo", "nintendo-switch", "nintendo-retail", CopyFormat.Physical, 6120,
                    new DateTimeOffset(2023, 5, 12, 16, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 3, 2, 21, 40, 0, TimeSpan.Zero), "0100F2C801355000", 100,
                    [
                        Ach("to-the-kingdom", "To the Kingdom of Hyrule", "Begin the adventure.", true, 100, new DateTimeOffset(2023, 5, 12, 18, 0, 0, TimeSpan.Zero)),
                        Ach("sage-of-wind", "The Sage of Wind", "Awaken Tulin.", true, 100, new DateTimeOffset(2023, 6, 1, 20, 0, 0, TimeSpan.Zero)),
                        Ach("master-sword", "A Master Sword Reborn", "Reclaim the Master Sword.", true, 100, new DateTimeOffset(2023, 7, 8, 22, 0, 0, TimeSpan.Zero))
                    ],
                    [
                        Session("zelda-tears-of-the-kingdom:nintendo", new DateTimeOffset(2026, 3, 2, 20, 0, 0, TimeSpan.Zero), 80, "Cleanup run for leftover shrines.")
                    ])),
            Title("super-mario-odyssey", "Super Mario Odyssey",
                ["Nintendo EPD"], ["Nintendo"], ["Platformer"],
                new DateOnly(2017, 10, 27),
                User("completed", "A comfort replay every holiday season.", 5, ["Comfort", "Platforming"]),
                Artwork.None,
                Copy("super-mario-odyssey:nintendo", "nintendo", "nintendo-switch", "nintendo-retail", CopyFormat.Physical, 1860,
                    new DateTimeOffset(2018, 1, 4, 12, 0, 0, TimeSpan.Zero), new DateTimeOffset(2025, 12, 24, 15, 10, 0, TimeSpan.Zero), "0100000000010000", 92,
                    [
                        Ach("classic-kingdom", "Classic Kingdom", "Clear the first kingdom.", true, 100, null),
                        Ach("moon-collector", "Moon Collector", "Collect 500 Power Moons.", true, 100, null),
                        Ach("new-odyssey", "A New Odyssey", "Find every Power Moon.", false, 74, null)
                    ])),
            Title("metroid-prime-remastered", "Metroid Prime Remastered",
                ["Retro Studios"], ["Nintendo"], ["Action", "Adventure"],
                new DateOnly(2023, 2, 9),
                User("backlog", "Need a focused weekend for this one.", 4, ["Backlog", "Atmosphere"]),
                Artwork.None,
                Copy("metroid-prime-remastered:nintendo", "nintendo", "nintendo-switch", "nintendo-eshop", CopyFormat.Physical, 95,
                    new DateTimeOffset(2024, 11, 3, 9, 30, 0, TimeSpan.Zero), new DateTimeOffset(2024, 11, 10, 22, 0, 0, TimeSpan.Zero), "010012101468C000", 6,
                    [
                        Ach("tallon-iv", "Welcome to Tallon IV", "Land on Tallon IV.", true, 100, new DateTimeOffset(2024, 11, 3, 10, 0, 0, TimeSpan.Zero)),
                        Ach("chozo-lore", "Chozo Lore", "Collect 10 Chozo artifacts.", false, 0, null)
                    ])),
            Title("hades-ii", "Hades II",
                ["Supergiant Games"], ["Supergiant Games"], ["Roguelike", "Action"],
                new DateOnly(2024, 5, 6),
                User("playing", "Melinoë runs are clicking. Next goal is clearing the summit more consistently.", 5, ["Priority", "Nightly"]),
                Artwork.None,
                Copy("hades-ii:steam", "steam", "pc", "steam", CopyFormat.Digital, 2140,
                    new DateTimeOffset(2024, 5, 6, 17, 0, 0, TimeSpan.Zero), DateTimeOffset.UtcNow.AddDays(-1), "1145350", 44,
                    [
                        Ach("witch", "Witch of the Crossroads", "Meet Hecate.", true, 100, null),
                        Ach("chronos", "Death to Chronos", "Defeat Chronos.", false, 35, null)
                    ],
                    [
                        Session("hades-ii:steam", DateTimeOffset.UtcNow.AddDays(-1), 62, "Two runs, one close call at the summit.")
                    ])),
            Title("baldurs-gate-3", "Baldur's Gate 3",
                ["Larian Studios"], ["Larian Studios"], ["RPG"],
                new DateOnly(2023, 8, 3),
                User("playing", "Act 3. Need to finish companion quests before the point of no return.", 5, ["Story", "Co-op"]),
                Artwork.None,
                Copy("baldurs-gate-3:steam", "steam", "pc", "steam", CopyFormat.Digital, 5340,
                    new DateTimeOffset(2023, 8, 4, 20, 0, 0, TimeSpan.Zero), DateTimeOffset.UtcNow.AddDays(-4), "1086940", 61,
                    [
                        Ach("avernus", "Descent from Avernus", "Leave the Nautiloid.", true, 100, null),
                        Ach("honour", "Absolute Power Corrupts", "Finish the game in one honour run.", false, 0, null)
                    ])),
            Title("hollow-knight-silksong", "Hollow Knight: Silksong",
                ["Team Cherry"], ["Team Cherry"], ["Metroidvania", "Action"],
                new DateOnly(2025, 9, 4),
                User("backlog", "Parked after the first few areas. Coming back after Z-A.", 4, ["Backlog"]),
                Artwork.None,
                Copy("hollow-knight-silksong:steam", "steam", "pc", "steam", CopyFormat.Digital, 40,
                    new DateTimeOffset(2025, 9, 4, 8, 0, 0, TimeSpan.Zero), new DateTimeOffset(2025, 9, 6, 23, 0, 0, TimeSpan.Zero), "1030300", 4,
                    [
                        Ach("hornet", "Hornet", "Begin the pilgrimage.", true, 100, null),
                        Ach("silk-and-soul", "Silk and Soul", "Discover Pharloom's first citadel.", false, 8, null)
                    ])),
            Title("elden-ring", "Elden Ring",
                ["FromSoftware"], ["Bandai Namco"], ["Action RPG"],
                new DateOnly(2022, 2, 25),
                User("playing", "NG+ wandering. Shadow of the Erdtree bosses still on the list.", 5, ["Exploration"]),
                Artwork.None,
                Copy("elden-ring:playstation", "playstation", "playstation-5", "playstation-store", CopyFormat.Digital, 4285,
                    new DateTimeOffset(2022, 2, 25, 14, 0, 0, TimeSpan.Zero), DateTimeOffset.UtcNow.AddDays(-6), "PPSA04610", 73,
                    [
                        Ach("elden-lord", "Elden Lord", "Become Elden Lord.", true, 100, null),
                        Ach("armaments", "Legendary Armaments", "Collect all legendary armaments.", false, 60, null)
                    ])),
            Title("astro-bot", "Astro Bot",
                ["Team Asobi"], ["Sony Interactive Entertainment"], ["Platformer"],
                new DateOnly(2024, 9, 6),
                User("completed", "Delightful. Two leftover bots for a rainy afternoon.", 5, ["Favorite", "Platforming"]),
                Artwork.None,
                Copy("astro-bot:playstation", "playstation", "playstation-5", "playstation-store", CopyFormat.Digital, 980,
                    new DateTimeOffset(2024, 9, 6, 18, 0, 0, TimeSpan.Zero), new DateTimeOffset(2025, 1, 12, 16, 20, 0, TimeSpan.Zero), "PPSA12386", 96,
                    [
                        Ach("hero", "Hero of the Galaxy", "Rescue the lost Bots.", true, 100, null)
                    ])),
            Title("halo-infinite", "Halo Infinite",
                ["343 Industries"], ["Xbox Game Studios"], ["Shooter"],
                new DateOnly(2021, 12, 8),
                User("backlog", "Campaign is fun; never finished the open-world collectibles.", 3, ["Backlog"]),
                Artwork.None,
                Copy("halo-infinite:xbox", "xbox", "xbox-series", "microsoft-store", CopyFormat.Digital, 310,
                    new DateTimeOffset(2022, 4, 11, 11, 0, 0, TimeSpan.Zero), new DateTimeOffset(2023, 8, 19, 20, 0, 0, TimeSpan.Zero), "9NP1P1WFS0C4", 18,
                    [
                        Ach("clocking-in", "Clocking In", "Complete the first mission.", true, 100, null),
                        Ach("zeta-halo", "Zeta Halo", "Finish the campaign on any difficulty.", false, 22, null)
                    ])),
            Title("cyberpunk-2077", "Cyberpunk 2077",
                ["CD PROJEKT RED"], ["CD PROJEKT"], ["RPG"],
                new DateOnly(2020, 12, 10),
                User("playing", "Phantom Liberty path. Night City still eats evenings.", 4, ["Story", "Atmosphere"]),
                Artwork.None,
                Copy("cyberpunk-2077:gog", "gog", "pc", "gog", CopyFormat.Digital, 2890,
                    new DateTimeOffset(2021, 2, 2, 13, 0, 0, TimeSpan.Zero), DateTimeOffset.UtcNow.AddDays(-2), "1423049311", 52,
                    [
                        Ach("the-fool", "The Fool", "Become a mercenary.", true, 100, null),
                        Ach("the-sun", "The Sun", "Reach a sunny ending.", false, 40, null)
                    ])),
            Title("alan-wake-2", "Alan Wake 2",
                ["Remedy Entertainment"], ["Epic Games Publishing"], ["Survival Horror"],
                new DateOnly(2023, 10, 27),
                User("backlog", "Intense. Saving it for a dark-room playthrough.", 4, ["Atmosphere"]),
                Artwork.None,
                Copy("alan-wake-2:epic", "epic", "pc", "epic-games-store", CopyFormat.Digital, 125,
                    new DateTimeOffset(2024, 1, 9, 19, 0, 0, TimeSpan.Zero), new DateTimeOffset(2024, 2, 1, 23, 40, 0, TimeSpan.Zero), "alan-wake-2", 11,
                    [
                        Ach("escape", "Escape", "Survive the opening.", true, 100, null)
                    ]))
        ];
    }

    private static Game Title(
        string slug,
        string title,
        IReadOnlyList<string> developers,
        IReadOnlyList<string> publishers,
        IReadOnlyList<string> genres,
        DateOnly? releaseDate,
        UserLibraryState user,
        Artwork artwork,
        params GameCopy[] copies) => new()
    {
        Id = NimbiId.From("game:" + slug),
        Title = title,
        Developers = developers,
        Publishers = publishers,
        Genres = genres,
        ReleaseDate = releaseDate,
        User = user,
        Artwork = artwork,
        Copies = copies
    };

    private static UserLibraryState User(string statusId, string? notes, int? rating, IReadOnlyList<string> tags)
        => new(statusId, notes, rating, tags);

    private static GameCopy Copy(
        string key,
        string sourceId,
        string platformId,
        string storefrontId,
        CopyFormat? format,
        int playtimeMinutes,
        DateTimeOffset addedAt,
        DateTimeOffset? lastPlayed,
        string? externalId,
        int? completionPercent,
        IReadOnlyList<Achievement>? achievements = null,
        IReadOnlyList<PlaySession>? playSessions = null)
    {
        var copyId = NimbiId.From("copy:" + key);
        var items = achievements ?? [];
        return new GameCopy
        {
            Id = copyId,
            SourceId = sourceId,
            ExternalId = externalId,
            PlatformId = platformId,
            StorefrontId = storefrontId,
            Format = format,
            PlaytimeMinutes = playtimeMinutes,
            LastPlayed = lastPlayed,
            AddedAt = addedAt,
            CompletionPercent = completionPercent,
            AchievementsUnlocked = items.Count(item => item.Unlocked),
            AchievementsTotal = items.Count == 0 ? null : items.Count,
            Achievements = items,
            PlaySessions = playSessions ?? []
        };
    }

    private static Achievement Ach(string id, string name, string description, bool unlocked, int percent, DateTimeOffset? unlockedAt)
        => new(id, name, description, unlocked, percent, unlockedAt);

    private static PlaySession Session(string copyKey, DateTimeOffset startedAt, int minutes, string note)
        => new(startedAt, TimeSpan.FromMinutes(minutes), note, NimbiId.From("copy:" + copyKey));
}
