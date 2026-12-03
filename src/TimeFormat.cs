using System;

namespace LofiFireplaceTray;

/// <summary>Форматирование времени трека и расчёт границ перемотки (без зависимостей от WinForms).</summary>
internal static class TimeFormat
{
    internal static string Format(double seconds)
    {
        if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < 0)
            return "0:00";

        long total = (long)Math.Floor(seconds);
        long hours = total / 3600;
        long minutes = (total % 3600) / 60;
        long secs = total % 60;

        return hours > 0
            ? $"{hours}:{minutes:00}:{secs:00}"
            : $"{minutes}:{secs:00}";
    }

    internal static double ClampSeek(double targetSeconds, double durationSeconds)
    {
        if (double.IsNaN(targetSeconds) || double.IsInfinity(targetSeconds) || targetSeconds < 0)
            return 0;
        if (durationSeconds > 1.0)
        {
            double max = Math.Max(0, durationSeconds - 0.5);
            if (targetSeconds > max)
                return max;
        }
        return targetSeconds;
    }
}
