using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace LofiFireplaceTray;

/// <summary>Формат резервной копии: избранные треки, URL-плейлисты, локальные плейлисты и кастомные темы.</summary>
internal sealed class FavoriteFile
{
    public string Format { get; set; } = "";
    public int Version { get; set; }
    public List<FavoriteTrack>? Tracks { get; set; }
    public List<string>? Playlists { get; set; }
    public List<LocalPlaylist>? LocalPlaylists { get; set; }
    public List<SearchTheme>? SearchThemes { get; set; }
}

internal readonly record struct ImportResult(
    int AddedTracks,
    int AddedPlaylists,
    int AddedLocalPlaylists,
    int AddedThemes,
    int Skipped
)
{
    public int Added => AddedTracks + AddedPlaylists + AddedLocalPlaylists + AddedThemes;
}

/// <summary>Чистая логика экспорта/импорта, очистки локальных плейлистов и переноса треков между списками.</summary>
internal static class LibraryData
{
    private const string Tag = "LofiFireplace.Favorites";
    private const int CurrentVersion = 2;

    private static readonly JsonSerializerOptions JsonOpts = new JsonSerializerOptions
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Нормализует список локальных плейлистов, очищая некорректные ссылки и дубли ID.</summary>
    public static List<LocalPlaylist> CleanLocalPlaylists(List<LocalPlaylist>? incoming)
    {
        var result = new List<LocalPlaylist>();
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (incoming == null)
            return result;

        foreach (var pl in incoming)
        {
            if (pl == null)
                continue;
            string name = (pl.Name ?? "").Trim();
            var tracks = MediaLinks.Clean(pl.Tracks);
            if (name.Length == 0 || tracks.Count == 0)
                continue;

            string id = string.IsNullOrWhiteSpace(pl.Id) ? NewPlaylistId() : pl.Id.Trim();
            while (!seenIds.Add(id))
                id = NewPlaylistId();

            result.Add(
                new LocalPlaylist
                {
                    Id = id,
                    Name = name,
                    Tracks = tracks,
                }
            );
        }
        return result;
    }

    public static LocalPlaylist CreateLocalPlaylistFromFavorites(AppSettings cfg, string name)
    {
        string cleanName = (name ?? "").Trim();
        if (cleanName.Length == 0)
            throw new ArgumentException("Введите название плейлиста.");
        var tracks = MediaLinks.Clean(cfg.FavoriteTracks);
        if (tracks.Count == 0)
            throw new InvalidOperationException("В избранном нет треков для создания плейлиста.");

        var playlist = new LocalPlaylist
        {
            Id = NewPlaylistId(),
            Name = cleanName,
            Tracks = tracks,
        };
        cfg.LocalPlaylists.Add(playlist);
        return playlist;
    }

    /// <summary>Единый экспорт: избранные треки, URL-плейлисты, локальные плейлисты и кастомные темы.</summary>
    public static string Export(AppSettings cfg) =>
        JsonSerializer.Serialize(
            new FavoriteFile
            {
                Format = Tag,
                Version = CurrentVersion,
                Tracks = cfg.FavoriteTracks,
                Playlists = cfg.FavoritePlaylists,
                LocalPlaylists = CleanLocalPlaylists(cfg.LocalPlaylists),
                SearchThemes = SearchThemeStore.GetCustomThemesForExport(cfg),
            },
            JsonOpts
        );

    /// <summary>
    /// Единый импорт JSON (поддерживает v1 — только избранное, и v2 — избранное, локальные плейлисты и темы).
    /// Существующие записи сохраняются, дубликаты и некорректные ссылки пропускаются.
    /// </summary>
    public static ImportResult Import(string json, AppSettings cfg)
    {
        if (json.Length > 4_000_000)
            throw new InvalidDataException("Максимальный размер файла — 4 МБ.");

        var f = JsonSerializer.Deserialize<FavoriteFile>(json);
        bool validVersion = f != null && (f.Version == 1 || f.Version == CurrentVersion);
        long themeCount = f?.SearchThemes?.Count ?? 0;
        long localPlCount = f?.LocalPlaylists?.Count ?? 0;

        if (
            f?.Format != Tag
            || !validVersion
            || f.Tracks == null
            || f.Playlists == null
            || (long)f.Tracks.Count + f.Playlists.Count + themeCount + localPlCount > 20_000
        )
            throw new InvalidDataException(
                "Нужен файл экспорта Lofi Fireplace (версия 1 или 2, до 20 000 записей)."
            );

        var cleanedTracks = MediaLinks.Clean(f.Tracks);
        var seenTracks = new HashSet<string>(
            cfg.FavoriteTracks.Select(t => t.Url),
            StringComparer.Ordinal
        );
        var newTracks = cleanedTracks.Where(t => seenTracks.Add(t.Url)).ToList();

        var seenPlaylists = new HashSet<string>(cfg.FavoritePlaylists, StringComparer.Ordinal);
        var newPlaylists = f
            .Playlists.Where(s =>
                MediaLinks.Valid(s) && s.IndexOf("list=", StringComparison.OrdinalIgnoreCase) >= 0
            )
            .Select(s => s.Trim())
            .Where(seenPlaylists.Add)
            .ToList();

        cfg.FavoriteTracks.AddRange(newTracks);
        cfg.FavoritePlaylists.AddRange(newPlaylists);

        // Импорт локальных плейлистов (без дубликатов по имени)
        int addedLocalPl = 0;
        int skippedLocalPl = 0;
        if (f.LocalPlaylists != null && f.LocalPlaylists.Count > 0)
        {
            var existingNames = new HashSet<string>(
                cfg.LocalPlaylists.Select(p => p.Name.Trim()),
                StringComparer.OrdinalIgnoreCase
            );
            var existingIds = new HashSet<string>(
                cfg.LocalPlaylists.Select(p => p.Id),
                StringComparer.OrdinalIgnoreCase
            );
            foreach (var rawPl in f.LocalPlaylists)
            {
                if (rawPl == null)
                {
                    skippedLocalPl++;
                    continue;
                }
                string plName = (rawPl.Name ?? "").Trim();
                var plTracks = MediaLinks.Clean(rawPl.Tracks);
                if (plName.Length == 0 || plTracks.Count == 0 || !existingNames.Add(plName))
                {
                    skippedLocalPl++;
                    continue;
                }
                string plId = string.IsNullOrWhiteSpace(rawPl.Id) ? NewPlaylistId() : rawPl.Id.Trim();
                while (!existingIds.Add(plId))
                    plId = NewPlaylistId();
                cfg.LocalPlaylists.Add(
                    new LocalPlaylist
                    {
                        Id = plId,
                        Name = plName,
                        Tracks = plTracks,
                    }
                );
                addedLocalPl++;
            }
        }

        var (addedThemes, skippedThemes) = SearchThemeStore.MergeImported(cfg, f.SearchThemes);

        int skippedTracksAndPlaylists =
            (f.Tracks.Count - newTracks.Count) + (f.Playlists.Count - newPlaylists.Count);

        return new ImportResult(
            newTracks.Count,
            newPlaylists.Count,
            addedLocalPl,
            addedThemes,
            skippedTracksAndPlaylists + skippedLocalPl + skippedThemes
        );
    }

    /// <summary>
    /// Перемещает или копирует трек между очередью и избранным (или меняет порядок внутри списка).
    /// Курсор очереди отслеживается по ссылке на объект, т.к. одинаковые URL в очереди допустимы.
    /// </summary>
    public static bool Transfer(
        AppSettings cfg,
        FavoriteTrack t,
        bool fromFav,
        bool toFav,
        int gap,
        bool copy,
        ref int cursor
    )
    {
        var src = fromFav ? cfg.FavoriteTracks : cfg.Queue;
        var dest = toFav ? cfg.FavoriteTracks : cfg.Queue;
        int index = src.IndexOf(t);
        if (index < 0 || gap < 0 || gap > dest.Count)
            return false;

        bool same = fromFav == toFav;
        if (toFav && (!same || copy) && dest.Any(x => x.Url == t.Url))
            return false;

        var anchor = cursor > 0 && cursor <= cfg.Queue.Count ? cfg.Queue[cursor - 1] : null;
        if (!copy)
        {
            src.RemoveAt(index);
            if (same && index < gap)
                gap--;
            if (!fromFav && index < cursor)
                cursor--;
        }

        dest.Insert(gap, copy ? new FavoriteTrack { Title = t.Title, Url = t.Url } : t);
        if (!toFav && gap < cursor)
            cursor++;
        if (anchor != null && cfg.Queue.IndexOf(anchor) is int i && i >= 0)
            cursor = i + 1;
        return true;
    }

    private static string NewPlaylistId() => "pl-" + Guid.NewGuid().ToString("N").Substring(0, 10);
}
