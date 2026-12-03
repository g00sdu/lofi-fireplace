using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace LofiFireplaceTray;

/// <summary>Команды плейлистов и избранного в ПКМ-меню трея.</summary>
internal sealed partial class TrayAppContext
{
    private ToolStripMenuItem BuildPlaylistMenu()
    {
        var menu = new ToolStripMenuItem("📋 Плейлисты");

        var addItem = new ToolStripMenuItem("🔗 Добавить плейлист (YouTube/YT Music)…");
        addItem.Click += (_, _) => AddCustomPlaylist();

        var manageItem = new ToolStripMenuItem("🗂 Мои плейлисты / запуск");
        manageItem.DropDownOpening += (_, _) => PopulateMyPlaylistsSubmenu(manageItem);

        var resetItem = new ToolStripMenuItem("↩️ Начать плейлист сначала");
        resetItem.Click += (_, _) => ResetPlaylistToBeginning();

        var clearItem = new ToolStripMenuItem("❌ Удалить все плейлисты");
        clearItem.Click += (_, _) => ClearCustomPlaylists();

        menu.DropDownItems.Add(addItem);
        menu.DropDownItems.Add(manageItem);
        menu.DropDownItems.Add(resetItem);
        menu.DropDownItems.Add(new ToolStripSeparator());
        foreach (
            var (text, mode) in new[]
            {
                ("📻 Режим: поиск YouTube (случайно)", "search_random"),
                ("📻 Режим: плейлисты (случайно)", "playlist_random"),
                ("📻 Режим: плейлисты (по порядку)", "playlist_sequential"),
            }
        )
        {
            var item = new ToolStripMenuItem(text) { Tag = mode };
            item.Click += (_, _) => SetPlaybackMode(mode);
            _modeMenuItems.Add(item);
            menu.DropDownItems.Add(item);
        }
        menu.DropDownItems.Add(new ToolStripSeparator());
        menu.DropDownItems.Add(clearItem);
        menu.DropDownOpening += (_, _) => RefreshModeCheckmarks();
        return menu;
    }

    private void RefreshModeCheckmarks()
    {
        foreach (var item in _modeMenuItems)
            item.Checked = item.Tag is string m && m == _cfg.PlaybackMode;
    }

    private void PopulateMyPlaylistsSubmenu(ToolStripMenuItem parent)
    {
        parent.DropDownItems.Clear();
        if (_cfg.CustomPlaylists.Count == 0 && _cfg.LocalPlaylists.Count == 0)
        {
            parent.DropDownItems.Add(
                new ToolStripMenuItem("Нет сохранённых плейлистов") { Enabled = false }
            );
            return;
        }

        foreach (var local in _cfg.LocalPlaylists.ToList())
        {
            var pl = local;
            var play = new ToolStripMenuItem($"▶ ♫ {Trim(pl.Name, 32)} ({pl.Tracks.Count})");
            play.Click += async (_, _) => await PlayLocalPlaylistAsync(pl);
            var del = new ToolStripMenuItem($"🗑 Удалить «{Trim(pl.Name, 28)}»");
            del.Click += (_, _) => DeleteLocalPlaylist(pl);
            parent.DropDownItems.Add(play);
            parent.DropDownItems.Add(del);
            parent.DropDownItems.Add(new ToolStripSeparator());
        }

        foreach (var url in _cfg.CustomPlaylists.ToList())
        {
            var id = GetPlaylistId(url);
            var play = new ToolStripMenuItem("▶ " + Trim(id, 35));
            play.Click += async (_, _) => await PlaySpecificPlaylistAsync(url);
            var del = new ToolStripMenuItem("🗑 Удалить «" + Trim(id, 30) + "»");
            del.Click += (_, _) => RemoveCustomPlaylist(url);
            parent.DropDownItems.Add(play);
            parent.DropDownItems.Add(del);
            parent.DropDownItems.Add(new ToolStripSeparator());
        }
        if (
            parent.DropDownItems.Count > 0
            && parent.DropDownItems[parent.DropDownItems.Count - 1] is ToolStripSeparator
        )
            parent.DropDownItems.RemoveAt(parent.DropDownItems.Count - 1);
    }

    public bool AddCustomPlaylist()
    {
        var url = "";
        if (
            InputBox.Show(
                "Добавить плейлист",
                "Вставьте ссылку на плейлист YouTube или YouTube Music (должна содержать list=...):",
                ref url,
                _menuForm
            ) != DialogResult.OK
        )
            return false;

        if (!IsPlaylistUrl(url))
        {
            MessageBox.Show(
                _menuForm,
                "Некорректная ссылка! Нужна ссылка на плейлист, содержащая «list=».",
                "Lofi Fireplace",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning
            );
            return false;
        }

        url = url.Trim();
        if (_cfg.CustomPlaylists.Contains(url))
        {
            MessageBox.Show(
                _menuForm,
                "Этот плейлист уже добавлен.",
                "Lofi Fireplace",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information
            );
            return false;
        }

        _cfg.CustomPlaylists.Add(url);
        _playlistCache.Clear();
        SaveSettings();
        Log("Добавлен плейлист: " + url);
        NotifyStateChanged();
        return true;
    }

    public void RemoveCustomPlaylist(string url)
    {
        if (!_cfg.CustomPlaylists.Remove(url))
            return;
        _playlistCache.Clear();
        SaveSettings();
        NotifyStateChanged();
    }

    public async Task PlaySpecificPlaylistAsync(string url)
    {
        _activeLocalPlaylistOverride = null;
        _activePlaylistOverride = url;
        _playlistCache.Clear();
        _playlistSeqIndex = 0;
        _cfg.PlaybackMode = "playlist_sequential";
        SaveSettings();
        await PlayRandomAsync();
    }

    public void ResetPlaylistToBeginning()
    {
        _playlistSeqIndex = 0;
        _favoriteRound.Reset();
        _queueRound.Reset();
        _history.Clear();
        _historyIndex = -1;
        Log("Индексы воспроизведения сброшены.");
        _ = PlayRandomAsync();
    }

    public void ClearCustomPlaylists()
    {
        if (
            MessageBox.Show(
                _menuForm,
                "Удалить все сохранённые плейлисты?",
                "Плейлисты",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question
            ) != DialogResult.Yes
        )
            return;
        _cfg.CustomPlaylists.Clear();
        _playlistCache.Clear();
        SaveSettings();
        NotifyStateChanged();
    }

    private static string GetPlaylistId(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return "Playlist";
        int i = url.IndexOf("list=", StringComparison.Ordinal);
        if (i < 0)
            return url;
        var id = url.Substring(i + 5);
        int amp = id.IndexOf('&');
        return amp >= 0 ? id.Substring(0, amp) : id;
    }

    private static bool IsPlaylistUrl(string? url) =>
        MediaLinks.Valid(url) && url!.IndexOf("list=", StringComparison.OrdinalIgnoreCase) >= 0;

    // -----------------------------------------------------------------
    //  Избранное
    // -----------------------------------------------------------------
    private ToolStripMenuItem BuildFavoritesMenu()
    {
        var menu = new ToolStripMenuItem("⭐️ Избранное");

        _favoriteToggleTrayItem = new ToolStripMenuItem("⭐️ Текущий трек: в избранное / убрать");
        _favoriteToggleTrayItem.Click += (_, _) => ToggleCurrentFavorite(null);

        var addPlaylist = new ToolStripMenuItem("🔗 Добавить плейлист в избранное…");
        addPlaylist.Click += (_, _) => AddPlaylistToFavorites();

        var favTracks = new ToolStripMenuItem("🎵 Быстрый запуск треков");
        favTracks.DropDownOpening += (_, _) => PopulateFavoriteTracksSubmenu(favTracks);

        var favPlaylists = new ToolStripMenuItem("📂 Быстрый запуск плейлистов");
        favPlaylists.DropDownOpening += (_, _) => PopulateFavoritePlaylistsSubmenu(favPlaylists);

        var favRand = new ToolStripMenuItem("🎵 Режим: избранное (случайно)")
        {
            Tag = "favorites_random",
        };
        favRand.Click += (_, _) => SetPlaybackMode("favorites_random");
        var favSeq = new ToolStripMenuItem("🔁 Режим: избранное (по порядку)")
        {
            Tag = "favorites_sequential",
        };
        favSeq.Click += (_, _) => SetPlaybackMode("favorites_sequential");
        _modeMenuItems.Add(favRand);
        _modeMenuItems.Add(favSeq);

        menu.DropDownItems.Add(_favoriteToggleTrayItem);
        menu.DropDownItems.Add(addPlaylist);
        menu.DropDownItems.Add(new ToolStripSeparator());
        menu.DropDownItems.Add(favTracks);
        menu.DropDownItems.Add(favPlaylists);
        menu.DropDownItems.Add(new ToolStripSeparator());
        menu.DropDownItems.Add(favRand);
        menu.DropDownItems.Add(favSeq);
        menu.DropDownItems.Add(new ToolStripSeparator());
        menu.DropDownItems.Add("❌ Очистить избранные треки", null, (_, _) => ClearFavoriteTracks());
        menu.DropDownItems.Add(
            "❌ Очистить избранные плейлисты",
            null,
            (_, _) => ClearFavoritePlaylists()
        );

        menu.DropDownOpening += (_, _) =>
        {
            _favoriteToggleTrayItem.Enabled = !string.IsNullOrWhiteSpace(_currentUrl);
            RefreshModeCheckmarks();
        };
        return menu;
    }

    public enum FavoriteToggleResult
    {
        Added,
        Removed,
        NothingPlaying,
    }

    public FavoriteToggleResult ToggleCurrentFavorite(Button? feedbackButton)
    {
        if (string.IsNullOrWhiteSpace(_currentUrl))
        {
            if (feedbackButton != null)
                UiKit.Flash(feedbackButton, "— ничего не играет", UiColors.ButtonHover);
            return FavoriteToggleResult.NothingPlaying;
        }

        var existing = _cfg.FavoriteTracks.FirstOrDefault(f => f.Url == _currentUrl);
        FavoriteToggleResult result;
        if (existing != null)
        {
            _cfg.FavoriteTracks.Remove(existing);
            Log("Удалён из избранного: " + existing.Title);
            result = FavoriteToggleResult.Removed;
        }
        else
        {
            _cfg.FavoriteTracks.Add(
                new FavoriteTrack { Title = _nowPlayingTitle, Url = _currentUrl! }
            );
            Log("В избранное добавлен трек: " + _nowPlayingTitle);
            result = FavoriteToggleResult.Added;
        }

        LibrarySaved();
        if (feedbackButton != null)
            UiKit.Flash(
                feedbackButton,
                result == FavoriteToggleResult.Added ? "✓ Добавлено" : "✗ Удалено",
                result == FavoriteToggleResult.Added ? UiColors.Ok : UiColors.Bad
            );
        return result;
    }

    public void AddPlaylistToFavorites()
    {
        var url = "";
        if (
            InputBox.Show(
                "Плейлист в избранное",
                "Вставьте ссылку на плейлист (должна содержать list=...):",
                ref url,
                _menuForm
            ) != DialogResult.OK
        )
            return;
        if (!IsPlaylistUrl(url))
        {
            MessageBox.Show(
                _menuForm,
                "Некорректная ссылка на плейлист.",
                "Lofi Fireplace",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning
            );
            return;
        }
        url = url.Trim();
        if (_cfg.FavoritePlaylists.Contains(url))
            return;
        _cfg.FavoritePlaylists.Add(url);
        LibrarySaved();
    }

    public void PopulateFavoriteTracksSubmenu(ToolStripMenuItem parent)
    {
        parent.DropDownItems.Clear();
        if (_cfg.FavoriteTracks.Count == 0)
        {
            parent.DropDownItems.Add(
                new ToolStripMenuItem("Нет избранных треков") { Enabled = false }
            );
            return;
        }
        foreach (var track in _cfg.FavoriteTracks.AsEnumerable().Reverse().Take(20).ToList())
        {
            var item = new ToolStripMenuItem("▶ " + Trim(track.Title, 40));
            var t = track;
            item.Click += async (_, _) => await PlayFavoriteAsync(t);
            parent.DropDownItems.Add(item);
        }
    }

    public void PopulateFavoritePlaylistsSubmenu(ToolStripMenuItem parent)
    {
        parent.DropDownItems.Clear();
        if (_cfg.FavoritePlaylists.Count == 0 && _cfg.LocalPlaylists.Count == 0)
        {
            parent.DropDownItems.Add(
                new ToolStripMenuItem("Нет избранных плейлистов") { Enabled = false }
            );
            return;
        }
        foreach (var local in _cfg.LocalPlaylists.ToList())
        {
            var pl = local;
            var item = new ToolStripMenuItem($"▶ ♫ {Trim(pl.Name, 32)} ({pl.Tracks.Count})");
            item.Click += async (_, _) => await PlayLocalPlaylistAsync(pl);
            parent.DropDownItems.Add(item);
        }
        foreach (var url in _cfg.FavoritePlaylists.ToList())
        {
            var item = new ToolStripMenuItem("▶ Плейлист " + Trim(GetPlaylistId(url), 30));
            var u = url;
            item.Click += async (_, _) => await PlaySpecificPlaylistAsync(u);
            parent.DropDownItems.Add(item);
        }
    }

    public void ClearFavoriteTracks()
    {
        if (
            MessageBox.Show(
                _menuForm,
                "Очистить список избранных треков?",
                "Избранное",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question
            ) != DialogResult.Yes
        )
            return;
        _cfg.FavoriteTracks.Clear();
        LibrarySaved();
    }

    public void ClearFavoritePlaylists()
    {
        if (
            MessageBox.Show(
                _menuForm,
                "Очистить список избранных плейлистов?",
                "Избранное",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question
            ) != DialogResult.Yes
        )
            return;
        _cfg.FavoritePlaylists.Clear();
        _cfg.LocalPlaylists.Clear();
        _activeLocalPlaylistOverride = null;
        LibrarySaved();
    }
}
