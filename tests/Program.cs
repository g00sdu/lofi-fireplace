using System.Text.Json;
using LofiFireplaceTray;

int n = 0;
void Check(bool v, string msg)
{
    if (!v)
        throw new Exception(msg);
    Console.WriteLine("OK " + ++n + " | " + msg);
}

string root = Directory.CreateTempSubdirectory().FullName;
try
{
    // --- MediaLinks ---
    foreach (
        var u in new[]
        {
            "https://youtu.be/abc",
            "https://music.youtube.com/watch?v=abc",
            "http://www.youtube.com/playlist?list=abc",
        }
    )
        Check(MediaLinks.Valid(u), u);

    foreach (
        var u in new[]
        {
            null,
            "",
            "file:///C:/temp/example",
            "https://youtube.com.example.org",
            "https://youtube.com@elsewhere.org",
            "http___",
        }
    )
        Check(!MediaLinks.Valid(u), "reject " + u);

    Check(MediaLinks.Clean(null).Count == 0, "null list");

    // --- Legacy settings migration ---
    var cfg = JsonSerializer.Deserialize<AppSettings>(
        "{\"Volume\":64,\"Nickname\":\"legacy\",\"Queue\":[null,{\"Url\":\"https://youtu.be/abc\",\"Title\":null}]}"
    )!;
    cfg.Queue = MediaLinks.Clean(cfg.Queue);
    Check(
        cfg.Volume == 64
            && cfg.Queue.Single().Title == "YouTube audio"
            && !JsonSerializer.Serialize(cfg).Contains("Nickname"),
        "legacy settings migration"
    );

    // --- ProfileFiles ---
    string live = Path.Combine(root, "profile"),
        stage = Path.Combine(root, "new");
    Directory.CreateDirectory(live);
    File.WriteAllText(Path.Combine(live, "favorite"), "old");
    try
    {
        ProfileFiles.Swap(live, stage);
        throw new Exception("unexpected swap");
    }
    catch (DirectoryNotFoundException) { }
    catch (FileNotFoundException) { }
    Check(File.Exists(Path.Combine(live, "favorite")), "failed preparation preserves data");

    Directory.CreateDirectory(stage);
    File.WriteAllText(Path.Combine(stage, "fresh"), "new");
    var backup = ProfileFiles.Swap(live, stage)!;
    Check(
        File.Exists(Path.Combine(live, "fresh"))
            && !File.Exists(Path.Combine(live, "favorite"))
            && File.Exists(Path.Combine(backup, "favorite")),
        "clean activation with backup"
    );
    Check(!ProfileFiles.Inside(live + "-other", live), "sibling is not a child");

    string atomicFile = Path.Combine(root, "atomic.json");
    ProfileFiles.WriteTextAtomic(atomicFile, "{\"ok\":1}");
    ProfileFiles.WriteTextAtomic(atomicFile, "{\"ok\":2}");
    Check(File.ReadAllText(atomicFile) == "{\"ok\":2}", "atomic write overwrites cleanly");

    if (!OperatingSystem.IsWindows())
    {
        string link = Path.Combine(root, "link");
        Directory.CreateSymbolicLink(link, live);
        try
        {
            ProfileFiles.Remove(link);
            throw new Exception("followed symlink");
        }
        catch (IOException) { }
        Check(Directory.Exists(live), "refuse linked directory");
        Directory.Delete(link);
    }

    // --- Queue / Favorites transfer ---
    var a = new FavoriteTrack { Title = "A", Url = "https://youtu.be/a" };
    var b = new FavoriteTrack { Title = "Б", Url = "https://youtu.be/b" };
    var c = new FavoriteTrack { Title = "C", Url = "https://youtu.be/c" };
    var lib = new AppSettings
    {
        Queue = new() { a, b, c },
    };
    int cursor = 2;
    Check(
        LibraryData.Transfer(lib, b, false, false, 0, false, ref cursor)
            && lib.Queue[0] == b
            && cursor == 1,
        "queue reorder follows active item"
    );
    Check(
        LibraryData.Transfer(lib, a, false, true, 0, false, ref cursor)
            && lib.FavoriteTracks.Single() == a
            && !lib.Queue.Contains(a),
        "move queue to favorites"
    );
    Check(
        LibraryData.Transfer(lib, a, true, false, 1, true, ref cursor)
            && lib.Queue[1] != a
            && lib.Queue[1].Url == a.Url
            && lib.FavoriteTracks.Contains(a),
        "Ctrl-copy does not share mutable objects"
    );
    Check(
        !LibraryData.Transfer(lib, lib.Queue[1], false, true, 0, false, ref cursor)
            && lib.Queue.Count == 3,
        "duplicate drop preserves source"
    );
    Check(
        !LibraryData.Transfer(lib, b, false, false, 200, false, ref cursor) && lib.Queue[0] == b,
        "invalid destination is inert"
    );
    Check(
        LibraryData.Transfer(lib, a, true, false, 3, false, ref cursor)
            && lib.FavoriteTracks.Count == 0
            && lib.Queue.Last() == a,
        "reverse move adds at end"
    );

    // --- SearchThemeStore presets, migration & persistence ---
    var defaultCfg = new AppSettings();
    SearchThemeStore.Normalize(defaultCfg);
    Check(
        defaultCfg.SearchThemes.Count == 1
            && defaultCfg.ActiveSearchThemeId == AppDefaults.DefaultThemeId
            && SearchThemeStore.GetCustomThemesForExport(defaultCfg).Count == 0,
        "fresh profile has stock default theme and zero custom export themes"
    );

    var legacyQueriesCfg = new AppSettings { SearchQueries = "synthwave 80s, cyberpunk beats" };
    SearchThemeStore.Normalize(legacyQueriesCfg);
    Check(
        legacyQueriesCfg.SearchThemes.Count == 2
            && SearchThemeStore.GetActive(legacyQueriesCfg).Name == "Мои запросы"
            && SearchThemeStore.GetActiveQueries(legacyQueriesCfg).SequenceEqual(
                new[] { "synthwave 80s", "cyberpunk beats" }
            ),
        "legacy custom SearchQueries migrated to active custom preset"
    );

    var jazz = SearchThemeStore.Add(
        defaultCfg,
        "Джаз для работы",
        "smooth jazz coffee,  rainy jazz , smooth jazz coffee",
        activate: true
    );
    Check(
        SearchThemeStore.GetActive(defaultCfg).Id == jazz.Id
            && defaultCfg.SearchQueries == "smooth jazz coffee, rainy jazz"
            && SearchThemeStore.GetCustomThemesForExport(defaultCfg).Count == 1,
        "add and activate search theme deduplicates queries and syncs SearchQueries"
    );

    var persistedThemes = JsonSerializer.Deserialize<AppSettings>(
        JsonSerializer.Serialize(defaultCfg)
    )!;
    SearchThemeStore.Normalize(persistedThemes);
    Check(
        SearchThemeStore.GetActive(persistedThemes).Name == "Джаз для работы"
            && persistedThemes.SearchThemes.Count == 2,
        "selected search theme persists across restart"
    );

    SearchThemeStore.Update(persistedThemes, jazz.Id, "Ночной джаз", "night jazz, piano jazz");
    Check(
        SearchThemeStore.GetActive(persistedThemes).Name == "Ночной джаз"
            && persistedThemes.SearchQueries == "night jazz, piano jazz",
        "updating active search theme updates synced queries"
    );

    Check(
        SearchThemeStore.Delete(persistedThemes, jazz.Id)
            && persistedThemes.SearchThemes.Count == 1
            && persistedThemes.ActiveSearchThemeId == AppDefaults.DefaultThemeId,
        "deleting active theme falls back to remaining theme"
    );
    Check(
        !SearchThemeStore.Delete(persistedThemes, AppDefaults.DefaultThemeId)
            && persistedThemes.SearchThemes.Count == 1,
        "cannot delete the last remaining search theme"
    );

    // --- Unified Export & Import (favorites + custom search themes + v1 compatibility) ---
    lib.FavoriteTracks.Add(b);
    lib.FavoritePlaylists.Add("https://www.youtube.com/playlist?list=xyz");
    SearchThemeStore.Add(lib, "Синтвейв", "synthwave mix, retrowave", activate: true);
    SearchThemeStore.Add(lib, "Аниме OST", "ghibli piano, anime lofi", activate: false);

    string backupJson = LibraryData.Export(lib);
    var restored = new AppSettings();
    var imported = LibraryData.Import(backupJson, restored);
    Check(
        imported.AddedTracks == 1
            && imported.AddedPlaylists == 1
            && imported.AddedThemes == 2
            && imported.Skipped == 0
            && restored.FavoriteTracks[0].Title == "Б"
            && restored.FavoritePlaylists.Single() == lib.FavoritePlaylists[0]
            && restored.SearchThemes.Any(t => t.Name == "Синтвейв")
            && restored.SearchThemes.Any(t => t.Name == "Аниме OST"),
        "v2 backup round-trips favorites, playlists, Unicode and custom search themes"
    );

    var repeatImport = LibraryData.Import(backupJson, restored);
    Check(
        repeatImport.Added == 0 && repeatImport.Skipped == 4,
        "repeat v2 import is idempotent"
    );

    try
    {
        LibraryData.Import("{", restored);
        throw new Exception("malformed file accepted");
    }
    catch (JsonException) { }
    Check(restored.FavoriteTracks.Count == 1, "bad JSON leaves library intact");

    try
    {
        LibraryData.Import(backupJson.Replace("LofiFireplace.Favorites", "Other"), restored);
        throw new Exception();
    }
    catch (InvalidDataException) { }
    Check(restored.FavoritePlaylists.Count == 1, "reject unrelated JSON");

    // Legacy v1 import compatibility
    var legacyV1 = JsonSerializer.Serialize(
        new FavoriteFile
        {
            Format = "LofiFireplace.Favorites",
            Version = 1,
            Tracks = new()
            {
                new FavoriteTrack { Title = "X", Url = "file:///bad" },
                a,
            },
            Playlists = new() { "not a playlist" },
        }
    );
    var v1Result = LibraryData.Import(legacyV1, restored);
    Check(
        v1Result.AddedTracks == 1
            && v1Result.Skipped == 2
            && restored.FavoriteTracks.Count == 2
            && restored.SearchThemes.Count == 3,
        "legacy v1 import merges valid tracks and preserves custom themes"
    );

    // --- TimeFormat & Seek Clamping ---
    Check(TimeFormat.Format(0) == "0:00", "format 0s");
    Check(TimeFormat.Format(65) == "1:05", "format 65s");
    Check(TimeFormat.Format(3661) == "1:01:01", "format >1h");
    Check(TimeFormat.Format(-12) == "0:00" && TimeFormat.Format(double.NaN) == "0:00", "format invalid");
    Check(TimeFormat.ClampSeek(-5, 120) == 0, "clamp seek below zero");
    Check(TimeFormat.ClampSeek(200, 120) == 119.5, "clamp seek near end");
    Check(TimeFormat.ClampSeek(45, 0) == 45, "clamp seek with unknown duration");

    // --- PauseSync: подхват паузы от внешних источников (SMTC, кнопки наушников) ---
    var syncNow = new DateTime(2026, 12, 4, 12, 0, 0, DateTimeKind.Utc);
    Check(
        PauseSync.NextPauseState(null, false, DateTime.MinValue, syncNow) == null,
        "unknown mpv pause leaves app state untouched"
    );
    Check(
        PauseSync.NextPauseState(true, true, DateTime.MinValue, syncNow) == null,
        "agreed pause needs no change"
    );
    Check(
        PauseSync.NextPauseState(false, false, DateTime.MinValue, syncNow) == null,
        "agreed play needs no change"
    );
    Check(
        PauseSync.NextPauseState(true, false, DateTime.MinValue, syncNow) == true,
        "external pause from headphones is adopted"
    );
    Check(
        PauseSync.NextPauseState(false, true, DateTime.MinValue, syncNow) == false,
        "external resume from headphones is adopted"
    );
    Check(
        PauseSync.NextPauseState(true, false, syncNow.AddSeconds(-1), syncNow) == null,
        "own pause command still applying is not treated as external"
    );
    Check(
        PauseSync.NextPauseState(false, true, syncNow.AddSeconds(-1), syncNow) == null,
        "own resume command still applying is not treated as external"
    );
    Check(
        PauseSync.NextPauseState(false, true, syncNow.AddSeconds(-5), syncNow) == false,
        "state after own pause command yields to mpv once grace expired"
    );

    // --- Profile defaults & DockGeometry ---
    var fresh = JsonSerializer.Deserialize<AppSettings>("{}")!;
    Check(!fresh.EnableNotifications && !fresh.LoopVideo, "quiet profile defaults");
    var existing = JsonSerializer.Deserialize<AppSettings>(
        "{\"EnableNotifications\":true,\"LoopVideo\":true}"
    )!;
    Check(existing.EnableNotifications && existing.LoopVideo, "honor explicitly saved preferences");

    foreach (bool fav in new[] { false, true })
    foreach (bool queue in new[] { false, true })
    {
        var stored = new AppSettings { FavoritesPaneOpen = fav, QueuePaneOpen = queue };
        var read = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(stored))!;
        Check(
            read.FavoritesPaneOpen == fav && read.QueuePaneOpen == queue,
            "saved wings " + fav + "/" + queue
        );
        var geo = DockGeometry.Plan(500, fav ? 278 : 0, queue ? 270 : 0, 640, 9);
        Check(
            geo.Player.Right == geo.Width
                && geo.Favorites.IsEmpty == !fav
                && geo.Queue.IsEmpty == !queue
                && (!queue || geo.Queue.Right + 9 == geo.Player.Left)
                && (!fav || geo.Favorites.Right + 9 == (queue ? geo.Queue.Left : geo.Player.Left)),
            "only real boundaries have gutters " + fav + "/" + queue
        );
    }

    var area = new System.Drawing.Rectangle(-1440, 90, 1440, 810);
    var anchor = new System.Drawing.Point(-40, 850);
    foreach (int width in new[] { 520, 800, 1080 })
    {
        var frame = DockGeometry.Window(area, anchor, width, 620);
        Check(
            frame.Right == anchor.X && frame.Bottom == anchor.Y && area.Contains(frame),
            "right-anchored expansion on secondary screen " + width
        );
    }
    Check(DockGeometry.Window(area, anchor, 1800, 1200) == area, "oversized strip stays on screen");

    // --- PlaybackLog & PlaybackAvailability & FavoriteRound ---
    Check(
        PlaybackLog.SafeLine(
            "Failed to open https://rr1.example.googlevideo.com/videoplayback?ip=192.0.2.1&sig=SECRET"
        ) == "Failed to open https://googlevideo.com/[параметры скрыты]",
        "hide CDN URL parameters in mpv errors"
    );
    Check(
        PlaybackLog.SafeLine("[curl] error: Timeout was reached")
            == "[curl] error: Timeout was reached",
        "keep transport error diagnostic"
    );

    var source = new AppSettings { PlaybackMode = "queue" };
    Check(
        PlaybackAvailability.Hint(source, 0, false) == "очередь пуста — добавьте ссылку",
        "empty queue hint"
    );
    source.Queue.Add(a);
    Check(PlaybackAvailability.Hint(source, 0, false) == null, "first and only track is available");
    Check(
        PlaybackAvailability.Hint(source, 1, false) == "очередь закончилась",
        "end of one-track queue"
    );
    source.FavoritePlaylists.Add("https://www.youtube.com/playlist?list=sample");
    foreach (var mode in new[] { "favorites_random", "favorites_sequential" })
    {
        source.PlaybackMode = mode;
        Check(
            PlaybackAvailability.Hint(source, 1, false) == "в избранном нет треков",
            mode + ": playlists are not favorite tracks"
        );
    }
    source.FavoriteTracks.Add(a);
    Check(PlaybackAvailability.Hint(source, 1, false) == null, "favorite track is available");
    source.PlaybackMode = "playlist_random";
    Check(
        PlaybackAvailability.Hint(source, 1, false) != null
            && PlaybackAvailability.Hint(source, 1, true) == null,
        "empty playlists vs explicitly selected playlist"
    );
    source.PlaybackMode = "search_random";
    Check(PlaybackAvailability.Hint(source, 1, false) == null, "search independent of local lists");

    var settings = new AppSettings { PlaybackMode = "queue", RepeatQueue = true };
    Check(
        PlaybackAvailability.Hint(settings, 0, false) != null,
        "empty repeating queue stays idle"
    );
    settings.Queue.Add(a);
    Check(PlaybackAvailability.Hint(settings, 1, false) == null, "last queue item can wrap");

    var round = new FavoriteRound();
    var rng = new Random(4);
    var songs = new List<FavoriteTrack> { a, b };
    Check(
        round.Take(songs, false, false, rng) == a
            && round.Take(songs, false, false, rng) == b
            && round.Take(songs, false, false, rng) == null,
        "sequential favorites stop after one pass"
    );
    Check(round.Take(songs, false, true, rng) == a, "enable repeat at sequential end");
    round.Reset();
    var first = round.Take(songs, true, false, rng);
    Check(
        first != round.Take(songs, true, false, rng) && round.Take(songs, true, false, rng) == null,
        "random favorites play each once"
    );
    Check(round.Take(songs, true, true, rng) != null, "random repeat starts new round");

    var readRepeat = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(settings))!;
    Check(
        readRepeat.RepeatQueue && !readRepeat.RepeatFavorites && !readRepeat.LoopVideo,
        "independent repeat settings persisted"
    );

    // --- v4.3.1: queue_random, avoid-repeat across rounds, LocalPlaylists, unified v2 backup ---
    var qRandSettings = new AppSettings { PlaybackMode = "queue_random" };
    Check(
        PlaybackAvailability.Hint(qRandSettings, 0, false) == "очередь пуста — добавьте ссылку",
        "empty queue_random hint"
    );
    qRandSettings.Queue.Add(a);
    Check(
        PlaybackAvailability.Hint(qRandSettings, 0, false) == null,
        "non-empty queue_random is available"
    );

    var avoidRound = new FavoriteRound();
    var trackC = new FavoriteTrack { Title = "Three", Url = "https://www.youtube.com/watch?v=c" };
    var trio = new List<FavoriteTrack> { a, b, trackC };
    var prevPick = a;
    avoidRound.MarkPlayed(a);
    bool neverRepeatedConsecutively = true;
    for (int step = 0; step < 30; step++)
    {
        var pick = avoidRound.Take(trio, true, true, rng, avoid: prevPick);
        if (pick == null || ReferenceEquals(pick, prevPick))
        {
            neverRepeatedConsecutively = false;
            break;
        }
        prevPick = pick;
    }
    Check(neverRepeatedConsecutively, "queue_random avoid-parameter never repeats consecutively");

    var singleRound = new FavoriteRound();
    var solo = new List<FavoriteTrack> { a };
    Check(
        ReferenceEquals(singleRound.Take(solo, true, true, rng, avoid: a), a),
        "queue_random with 1 track still returns that track"
    );

    var lpCfg = new AppSettings();
    lpCfg.FavoriteTracks.Add(
        new FavoriteTrack { Title = "One", Url = "https://www.youtube.com/watch?v=1" }
    );
    lpCfg.FavoriteTracks.Add(
        new FavoriteTrack { Title = "Two", Url = "https://www.youtube.com/watch?v=2" }
    );
    var createdPl = LibraryData.CreateLocalPlaylistFromFavorites(lpCfg, "  Вечерний камин  ");
    Check(
        createdPl.Name == "Вечерний камин" && createdPl.Tracks.Count == 2,
        "CreateLocalPlaylistFromFavorites snapshots all favorite tracks"
    );
    // Editing favorites later must not mutate the saved playlist snapshot
    lpCfg.FavoriteTracks[0].Title = "Mutated";
    lpCfg.FavoriteTracks.RemoveAt(1);
    Check(
        createdPl.Tracks.Count == 2 && createdPl.Tracks[0].Title == "One",
        "LocalPlaylist tracks are independent snapshots"
    );

    var plAvailCfg = new AppSettings { PlaybackMode = "playlist_random" };
    Check(
        PlaybackAvailability.Hint(plAvailCfg, 0, false) != null,
        "playlist_random unavailable with no URL or local playlists"
    );
    plAvailCfg.LocalPlaylists.Add(createdPl);
    Check(
        PlaybackAvailability.Hint(plAvailCfg, 0, false) == null,
        "playlist_random available when LocalPlaylists has tracks"
    );

    // Unified v2 Export / Import round-trip including LocalPlaylists & custom SearchThemes
    var exportCfg = new AppSettings();
    exportCfg.FavoriteTracks.Add(
        new FavoriteTrack { Title = "Track A", Url = "https://www.youtube.com/watch?v=a" }
    );
    exportCfg.FavoritePlaylists.Add("https://www.youtube.com/playlist?list=PL123");
    exportCfg.LocalPlaylists.Add(createdPl);
    SearchThemeStore.Add(exportCfg, "Rain Night", "rain jazz 1 hour, cozy rain", activate: false);
    string v2Json = LibraryData.Export(exportCfg);
    Check(v2Json.Contains("\"Version\": 2"), "unified export writes v2 schema");

    var restoreCfg = new AppSettings();
    var imp1 = LibraryData.Import(v2Json, restoreCfg);
    Check(
        imp1.AddedTracks == 1
            && imp1.AddedPlaylists == 1
            && imp1.AddedLocalPlaylists == 1
            && imp1.AddedThemes == 1
            && restoreCfg.LocalPlaylists.Count == 1
            && restoreCfg.LocalPlaylists[0].Tracks.Count == 2,
        "unified v2 import restores tracks, URL playlists, local playlists, and custom themes"
    );
    var imp2 = LibraryData.Import(v2Json, restoreCfg);
    Check(
        imp2.Added == 0 && imp2.Skipped == 4,
        "repeated unified import skips all 4 duplicate items cleanly"
    );

    if (args.Length > 0)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var tools = Path.Combine(root, "tools");
        MpvPackage.Extract(args[0], tools, CancellationToken.None);
        Check(
            File.Exists(Path.Combine(tools, "mpv", "mpv.exe")),
            "real 7z extracted in " + sw.Elapsed
        );
        if (args.Length > 1)
            Directory.Move(tools, args[1]);
    }

    Console.WriteLine(n + " passed");
}
finally
{
    ProfileFiles.Remove(root);
}
