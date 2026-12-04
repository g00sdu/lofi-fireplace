using System.Collections.Generic;

namespace LofiFireplaceTray;

public sealed class FavoriteTrack
{
    public string Title { get; set; } = "";
    public string Url { get; set; } = "";
}

/// <summary>Локальный плейлист с именем, созданный из избранных треков.</summary>
public sealed class LocalPlaylist
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public List<FavoriteTrack> Tracks { get; set; } = new List<FavoriteTrack>();
}

/// <summary>Пресет темы поиска: имя и список поисковых запросов через запятую.</summary>
public sealed class SearchTheme
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Queries { get; set; } = "";
}

/// <summary>Всё состояние приложения в одном сериализуемом объекте settings.json.</summary>
public sealed class AppSettings
{
    public int Volume { get; set; } = 25;
    public bool EnableNotifications { get; set; }
    public bool FavoriteViewPlaylists { get; set; }
    public bool QueuePaneOpen { get; set; }
    public bool FavoritesPaneOpen { get; set; }
    public bool EnableLogging { get; set; } = true;
    public bool ClearLogOnExit { get; set; }
    public bool RepeatQueue { get; set; }
    public bool RepeatFavorites { get; set; }
    public bool LoopVideo { get; set; }
    public string AudioQuality { get; set; } = "best"; // best | low
    public string PlaybackMode { get; set; } = "search_random";

    // Активные запросы — синхронизируются с выбранной темой для обратной совместимости.
    public string SearchQueries { get; set; } = AppDefaults.DefaultQueries;
    public List<SearchTheme> SearchThemes { get; set; } = new List<SearchTheme>();
    public string ActiveSearchThemeId { get; set; } = AppDefaults.DefaultThemeId;

    public List<string> CustomPlaylists { get; set; } = new List<string>();
    public List<FavoriteTrack> FavoriteTracks { get; set; } = new List<FavoriteTrack>();
    public List<string> FavoritePlaylists { get; set; } = new List<string>();
    public List<LocalPlaylist> LocalPlaylists { get; set; } = new List<LocalPlaylist>();

    /// <summary>Ручная очередь воспроизведения (режимы «queue» и «queue_random»).</summary>
    public List<FavoriteTrack> Queue { get; set; } = new List<FavoriteTrack>();
}

internal static class AppDefaults
{
    public static readonly string Version = typeof(AppDefaults)
        .Assembly.GetName()
        .Version!.ToString(3);

    public const string DefaultThemeId = "default";
    public const string DefaultThemeName = "Камин и Lo-Fi";
    public const string DefaultQueries =
        "fireplace lofi music, lofi fireplace music, cozy fireplace lofi, fireplace jazz lofi, "
        + "rain fireplace lofi beats, камин lo-fi музыка, lofi hip hop fireplace";

    public const string ToolsSizeHint = "~57 МБ";
}

internal sealed record VideoResult(string Title, string Url);

/// <summary>
/// Снимок состояния mpv: позиция, длительность (null для прямого эфира или пока поток загружается)
/// и фактическая пауза (null — если запрос pause не ответил).
/// </summary>
internal readonly record struct PlaybackProgress(double Position, double? Duration, bool? Paused);
