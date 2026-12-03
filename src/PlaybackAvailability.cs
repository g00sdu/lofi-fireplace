using System.Linq;

namespace LofiFireplaceTray;

/// <summary>Проверка наличия локальных треков для выбранного режима (штатная подсказка, не ошибка).</summary>
internal static class PlaybackAvailability
{
    internal static string? Hint(
        AppSettings settings,
        int nextQueueIndex,
        bool hasPlaylistOverride
    ) =>
        settings.PlaybackMode switch
        {
            "queue" or "queue_random" when settings.Queue.Count == 0 =>
                "очередь пуста — добавьте ссылку",
            "queue"
                when !settings.RepeatQueue
                    && (nextQueueIndex < 0 || nextQueueIndex >= settings.Queue.Count) =>
                "очередь закончилась",
            "favorites_random" or "favorites_sequential" when settings.FavoriteTracks.Count == 0 =>
                "в избранном нет треков",
            "playlist_random"
            or "playlist_sequential"
                when !hasPlaylistOverride
                    && settings.CustomPlaylists.Count == 0
                    && !settings.LocalPlaylists.Any(p => p.Tracks.Count > 0) =>
                "плейлисты не добавлены",
            _ => null,
        };
}
