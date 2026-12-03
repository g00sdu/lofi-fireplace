using System;
using System.Collections.Generic;
using System.Linq;

namespace LofiFireplaceTray;

/// <summary>
/// Учёт круга воспроизведения списка треков (используется в Избранном и случайной Очереди).
/// В случайном режиме каждый трек играет один раз за круг; при повторе избегает
/// мгновенного повтора только что звучавшего трека на границе кругов.
/// </summary>
internal sealed class FavoriteRound
{
    private int _next;
    private readonly HashSet<FavoriteTrack> _seen = new HashSet<FavoriteTrack>();

    internal void Reset()
    {
        _next = 0;
        _seen.Clear();
    }

    internal void StartAt(List<FavoriteTrack> tracks, FavoriteTrack track)
    {
        Reset();
        _next = tracks.IndexOf(track) + 1;
        _seen.Add(track);
    }

    internal void MarkPlayed(FavoriteTrack track) => _seen.Add(track);

    internal bool HasUnplayed(List<FavoriteTrack> tracks) =>
        tracks.Any(t => !_seen.Contains(t));

    internal FavoriteTrack? Take(
        List<FavoriteTrack> tracks,
        bool shuffle,
        bool repeat,
        Random rng,
        FavoriteTrack? avoid = null
    )
    {
        if (tracks.Count == 0)
        {
            Reset();
            return null;
        }
        if (!shuffle)
        {
            if (_next >= tracks.Count)
            {
                if (!repeat)
                    return null;
                _next = 0;
            }
            return tracks[_next++];
        }

        var left = tracks.Where(t => !_seen.Contains(t)).ToList();
        if (left.Count == 0)
        {
            if (!repeat)
                return null;
            _seen.Clear();
            left = tracks.ToList();
        }

        // Избегаем выбора того же трека подряд, если в доступном пуле есть другие варианты.
        var candidates =
            avoid != null && left.Count > 1
                ? left.Where(t => !ReferenceEquals(t, avoid)).ToList()
                : left;
        if (candidates.Count == 0)
            candidates = left;

        var pick = candidates[rng.Next(candidates.Count)];
        _seen.Add(pick);
        return pick;
    }
}
