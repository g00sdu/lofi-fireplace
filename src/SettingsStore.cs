using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace LofiFireplaceTray;

/// <summary>Чтение, нормализация и атомарная запись settings.json (включая миграцию старых форматов).</summary>
internal sealed partial class TrayAppContext
{
    private static readonly JsonSerializerOptions JsonOpts = new JsonSerializerOptions
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private void LoadSettings()
    {
        _cfg = new AppSettings();
        try
        {
            if (File.Exists(_settingsPath))
            {
                var loaded = JsonSerializer.Deserialize<AppSettings>(
                    File.ReadAllText(_settingsPath, Encoding.UTF8)
                );
                if (loaded != null)
                    _cfg = loaded;
            }

            if (
                _cfg.PlaybackMode
                is not (
                    "search_random"
                    or "playlist_random"
                    or "playlist_sequential"
                    or "favorites_random"
                    or "favorites_sequential"
                    or "queue"
                    or "queue_random"
                )
            )
                _cfg.PlaybackMode = "search_random";

            _cfg.Volume = Clamp(_cfg.Volume, 0, 100);
            _cfg.AudioQuality = _cfg.AudioQuality == "low" ? "low" : "best";
            _cfg.CustomPlaylists = (_cfg.CustomPlaylists ?? new List<string>())
                .Where(IsPlaylistUrl)
                .Select(s => s.Trim())
                .Distinct()
                .ToList();
            _cfg.FavoritePlaylists = (_cfg.FavoritePlaylists ?? new List<string>())
                .Where(IsPlaylistUrl)
                .Select(s => s.Trim())
                .Distinct()
                .ToList();
            _cfg.FavoriteTracks = MediaLinks.Clean(_cfg.FavoriteTracks);
            _cfg.LocalPlaylists = LibraryData.CleanLocalPlaylists(_cfg.LocalPlaylists);
            _cfg.Queue = MediaLinks.Clean(_cfg.Queue);
            SearchThemeStore.Normalize(_cfg);
        }
        catch (Exception ex)
        {
            Log("settings.json повреждён, настройки сброшены: " + ex.Message);
            try
            {
                File.Copy(_settingsPath, _settingsPath + ".broken", overwrite: true);
            }
            catch { }
            _cfg = new AppSettings();
            SearchThemeStore.Normalize(_cfg);
        }
    }

    public void SaveSettings()
    {
        try
        {
            var json = JsonSerializer.Serialize(_cfg, JsonOpts);
            ProfileFiles.WriteTextAtomic(_settingsPath, json);
        }
        catch (Exception ex)
        {
            Log("Не удалось сохранить настройки: " + ex.Message);
        }
    }

    private void MigrateLegacyTextFiles()
    {
        MigrateListFile(
            Path.Combine(_logDir, "playlists.txt"),
            lines => lines.Where(IsPlaylistUrl).ToList(),
            items =>
            {
                foreach (var it in items)
                    if (!_cfg.CustomPlaylists.Contains(it))
                        _cfg.CustomPlaylists.Add(it);
            }
        );

        MigrateListFile(
            Path.Combine(_logDir, "favorite_playlists.txt"),
            lines => lines.Where(IsPlaylistUrl).ToList(),
            items =>
            {
                foreach (var it in items)
                    if (!_cfg.FavoritePlaylists.Contains(it))
                        _cfg.FavoritePlaylists.Add(it);
            }
        );

        MigrateListFile(
            Path.Combine(_logDir, "favorites.txt"),
            lines =>
                lines
                    .Select(l => l.Split(new[] { " || " }, StringSplitOptions.None))
                    .Where(p =>
                        p.Length == 2
                        && !string.IsNullOrWhiteSpace(p[0])
                        && !string.IsNullOrWhiteSpace(p[1])
                    )
                    .Select(p => new FavoriteTrack { Title = p[0].Trim(), Url = p[1].Trim() })
                    .ToList(),
            items =>
            {
                foreach (var it in items)
                    if (!_cfg.FavoriteTracks.Any(t => t.Url == it.Url))
                        _cfg.FavoriteTracks.Add(it);
            }
        );
    }

    private void MigrateListFile<T>(
        string path,
        Func<List<string>, List<T>> parse,
        Action<List<T>> merge
    )
    {
        try
        {
            if (!File.Exists(path))
                return;
            var lines = File.ReadAllLines(path, Encoding.UTF8)
                .Select(l => l.Trim())
                .Where(l => l.Length > 0)
                .ToList();
            var items = parse(lines);
            if (items.Count > 0)
            {
                merge(items);
                SaveSettings();
                Log($"Мигрировано из legacy {Path.GetFileName(path)}: {items.Count} записей.");
            }
            ProfileFiles.MoveOverwrite(path, path + ".bak");
        }
        catch (Exception ex)
        {
            Log("Ошибка миграции " + Path.GetFileName(path) + ": " + ex.Message);
        }
    }
}
