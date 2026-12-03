using System;
using System.Text.RegularExpressions;

namespace LofiFireplaceTray;

internal static class PlaybackLog
{
    private static readonly Regex SignedMedia = new Regex(
        @"https?://(?:[a-z0-9.-]+\.)?googlevideo\.com/[^\s]+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    );

    internal static string SafeLine(string line) =>
        line.IndexOf("googlevideo.com/", StringComparison.OrdinalIgnoreCase) < 0
            ? line
            : SignedMedia.Replace(line, "https://googlevideo.com/[параметры скрыты]");
}
