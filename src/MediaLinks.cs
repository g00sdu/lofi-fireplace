using System;
using System.Collections.Generic;
using System.Linq;

namespace LofiFireplaceTray;

internal static class MediaLinks
{
    internal static bool Valid(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var u)
        && (u.Scheme == "https" || u.Scheme == "http")
        && u.UserInfo.Length == 0
        && (
            u.Host == "youtube.com"
            || u.Host.EndsWith(".youtube.com", StringComparison.OrdinalIgnoreCase)
            || u.Host == "youtu.be"
        );

    internal static List<FavoriteTrack> Clean(List<FavoriteTrack>? tracks) =>
        (tracks ?? new List<FavoriteTrack>())
            .Where(t => t != null && Valid(t.Url))
            .Select(t => new FavoriteTrack
            {
                Url = t.Url.Trim(),
                Title = string.IsNullOrWhiteSpace(t.Title) ? "YouTube audio" : t.Title.Trim(),
            })
            .ToList();
}
