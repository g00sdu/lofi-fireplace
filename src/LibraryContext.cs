using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace LofiFireplaceTray;

/// <summary>Операции с библиотекой (избранное, локальные плейлисты, очередь, темы) и единый экспорт/импорт.</summary>
internal sealed partial class TrayAppContext
{
    internal bool ListRepeat(bool favorites) => favorites ? _cfg.RepeatFavorites : _cfg.RepeatQueue;

    internal void SetListRepeat(bool favorites, bool enabled)
    {
        if (favorites)
            _cfg.RepeatFavorites = enabled;
        else
            _cfg.RepeatQueue = enabled;
        SaveSettings();
    }

    internal Task PlayFavoriteAsync(FavoriteTrack track)
    {
        if (
            !_toolsReady
            || _shuttingDown
            || _playGate.CurrentCount == 0
            || !_cfg.FavoriteTracks.Contains(track)
        )
            return Task.CompletedTask;
        if (_cfg.PlaybackMode != "favorites_random" && _cfg.PlaybackMode != "favorites_sequential")
            SetPlaybackMode("favorites_sequential");
        _favoriteRound.StartAt(_cfg.FavoriteTracks, track);
        return PlayExplicitPickAsync(new VideoResult(track.Title, track.Url));
    }

    internal bool QueuePaneOpen => _cfg.QueuePaneOpen;
    internal bool FavoritesPaneOpen => _cfg.FavoritesPaneOpen;

    internal bool FavoriteViewPlaylists
    {
        get => _cfg.FavoriteViewPlaylists;
        set
        {
            if (value != _cfg.FavoriteViewPlaylists)
            {
                _cfg.FavoriteViewPlaylists = value;
                SaveSettings();
            }
        }
    }

    internal void SavePanes(bool queue, bool favorites)
    {
        if (queue == _cfg.QueuePaneOpen && favorites == _cfg.FavoritesPaneOpen)
            return;
        _cfg.QueuePaneOpen = queue;
        _cfg.FavoritesPaneOpen = favorites;
        SaveSettings();
    }

    internal event Action? LibraryChanged;

    internal void LibrarySaved()
    {
        SaveSettings();
        RunOnUi(() => LibraryChanged?.Invoke());
        NotifyStateChanged();
    }

    internal bool Transfer(FavoriteTrack item, bool fromFav, bool toFav, int gap, bool copy)
    {
        if (!LibraryData.Transfer(_cfg, item, fromFav, toFav, gap, copy, ref _queueSeqIndex))
            return false;
        LibrarySaved();
        return true;
    }

    // -----------------------------------------------------------------
    //  Локальные плейлисты, созданные из избранных треков
    // -----------------------------------------------------------------
    internal LocalPlaylist CreateLocalPlaylistFromFavorites(string name)
    {
        var pl = LibraryData.CreateLocalPlaylistFromFavorites(_cfg, name);
        Log($"Создан локальный плейлист «{pl.Name}» ({pl.Tracks.Count} треков).");
        LibrarySaved();
        return pl;
    }

    internal void RenameLocalPlaylist(LocalPlaylist playlist, string newName)
    {
        string trimmed = (newName ?? "").Trim();
        if (trimmed.Length == 0 || !_cfg.LocalPlaylists.Contains(playlist))
            return;
        playlist.Name = trimmed;
        LibrarySaved();
    }

    internal void DeleteLocalPlaylist(LocalPlaylist playlist)
    {
        if (!_cfg.LocalPlaylists.Remove(playlist))
            return;
        if (ReferenceEquals(_activeLocalPlaylistOverride, playlist))
        {
            _activeLocalPlaylistOverride = null;
            _playlistCache.Clear();
        }
        LibrarySaved();
    }

    internal async Task PlayLocalPlaylistAsync(LocalPlaylist playlist)
    {
        if (playlist.Tracks.Count == 0)
            return;
        _activeLocalPlaylistOverride = playlist;
        _activePlaylistOverride = null;
        _playlistCache = playlist.Tracks.Select(t => new VideoResult(t.Title, t.Url)).ToList();
        _playlistSeqIndex = 0;
        if (_cfg.PlaybackMode != "playlist_random" && _cfg.PlaybackMode != "playlist_sequential")
            _cfg.PlaybackMode = "playlist_sequential";
        SaveSettings();
        RefreshModeCheckmarks();
        NotifyStateChanged();
        await PlayRandomAsync();
    }

    internal void AppendLocalPlaylistToQueue(LocalPlaylist playlist)
    {
        if (playlist.Tracks.Count == 0)
            return;
        foreach (var t in playlist.Tracks)
            _cfg.Queue.Add(new FavoriteTrack { Title = t.Title, Url = t.Url });
        LibrarySaved();
    }

    // -----------------------------------------------------------------
    //  Пресеты тем поиска
    // -----------------------------------------------------------------
    internal bool SelectSearchTheme(string themeId)
    {
        if (!SearchThemeStore.Select(_cfg, themeId))
            return false;
        InvalidateSearchPool();
        SaveSettings();
        Log("Выбрана тема поиска: " + ActiveSearchTheme.Name);
        NotifyStateChanged();
        return true;
    }

    internal SearchTheme AddSearchTheme(string name, string queries, bool activate)
    {
        var theme = SearchThemeStore.Add(_cfg, name, queries, activate);
        if (activate)
            InvalidateSearchPool();
        SaveSettings();
        Log("Создана тема поиска: " + theme.Name);
        NotifyStateChanged();
        return theme;
    }

    internal bool UpdateSearchTheme(string themeId, string name, string queries)
    {
        if (!SearchThemeStore.Update(_cfg, themeId, name, queries))
            return false;
        if (string.Equals(_cfg.ActiveSearchThemeId, themeId, StringComparison.OrdinalIgnoreCase))
            InvalidateSearchPool();
        SaveSettings();
        NotifyStateChanged();
        return true;
    }

    internal bool DeleteSearchTheme(string themeId)
    {
        if (!SearchThemeStore.Delete(_cfg, themeId))
            return false;
        InvalidateSearchPool();
        SaveSettings();
        NotifyStateChanged();
        return true;
    }

    internal void OpenSearchThemesDialog(IWin32Window? owner = null)
    {
        using var dlg = new SearchThemesDialog(this);
        var host = owner ?? _menuForm;
        if (host != null)
            dlg.ShowDialog(host);
        else
            dlg.ShowDialog();
    }

    internal void OpenSettingsDialog(IWin32Window? owner = null)
    {
        using var dlg = new SettingsDialog(this);
        var host = owner ?? _menuForm;
        if (host != null)
            dlg.ShowDialog(host);
        else
            dlg.ShowDialog();
    }

    // -----------------------------------------------------------------
    //  Единый экспорт/импорт (избранное + локальные плейлисты + кастомные темы)
    // -----------------------------------------------------------------
    internal string ExportBackupJson() => LibraryData.Export(_cfg);

    internal string ImportBackupFile(string file)
    {
        if (new FileInfo(file).Length > 4_000_000)
            throw new IOException("Файл больше 4 МБ.");
        var r = LibraryData.Import(File.ReadAllText(file, Encoding.UTF8), _cfg);
        LibrarySaved();

        var details = new System.Collections.Generic.List<string>();
        if (r.AddedTracks > 0)
            details.Add("треков: " + r.AddedTracks);
        if (r.AddedPlaylists + r.AddedLocalPlaylists > 0)
            details.Add("плейлистов: " + (r.AddedPlaylists + r.AddedLocalPlaylists));
        if (r.AddedThemes > 0)
            details.Add("тем: " + r.AddedThemes);

        string suffix = details.Count > 0 ? $" ({string.Join(", ", details)})" : "";
        return $"Добавлено: {r.Added}{suffix} · Пропущено: {r.Skipped}";
    }

    internal bool ExportBackupWithDialog(IWin32Window? owner = null)
    {
        using var d = new SaveFileDialog
        {
            Title = "Экспорт избранного и тем поиска",
            Filter = "Резервная копия JSON|*.json",
            FileName = "LofiFireplace-backup.json",
            DefaultExt = "json",
            AddExtension = true,
        };
        var host = owner ?? _menuForm;
        if ((host != null ? d.ShowDialog(host) : d.ShowDialog()) != DialogResult.OK)
            return false;

        ProfileFiles.WriteTextAtomic(d.FileName, ExportBackupJson());
        return true;
    }

    internal string? ImportBackupWithDialog(IWin32Window? owner = null)
    {
        using var d = new OpenFileDialog
        {
            Title = "Импорт избранного и тем поиска",
            Filter = "Резервная копия JSON|*.json",
        };
        var host = owner ?? _menuForm;
        if ((host != null ? d.ShowDialog(host) : d.ShowDialog()) != DialogResult.OK)
            return null;

        return ImportBackupFile(d.FileName);
    }

    internal async Task AddLibraryUrl(string url, bool fav)
    {
        if (!MediaLinks.Valid(url))
            throw new IOException("Нужна ссылка YouTube или YouTube Music.");
        if (fav && IsPlaylistUrl(url))
        {
            if (!_cfg.FavoritePlaylists.Contains(url))
                _cfg.FavoritePlaylists.Add(url);
        }
        else
        {
            var list =
                _toolsReady ? await LoadPlaylistTracksAsync(url)
                : !IsPlaylistUrl(url)
                    ? new System.Collections.Generic.List<VideoResult> { new VideoResult(url, url) }
                : throw new IOException("Для раскрытия плейлиста нужны компоненты.");
            if (list.Count == 0)
                throw new IOException("По ссылке нет доступных треков.");
            foreach (var v in list)
            {
                if (fav && _cfg.FavoriteTracks.Any(t => t.Url == v.Url))
                    continue;
                (fav ? _cfg.FavoriteTracks : _cfg.Queue).Add(
                    new FavoriteTrack { Title = v.Title, Url = v.Url }
                );
            }
        }
        LibrarySaved();
    }

    internal async Task RestartCurrentAsync()
    {
        if (
            _shuttingDown
            || !_toolsReady
            || _currentUrl == null
            || !IsPlaying
            || !_playGate.Wait(0)
        )
            return;
        try
        {
            await PlayTrackAsync(
                new VideoResult(_nowPlayingTitle, _currentUrl),
                queueTrack: _currentQueueTrack
            );
        }
        finally
        {
            _playGate.Release();
        }
    }
}
