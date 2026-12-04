using System;

namespace LofiFireplaceTray;

/// <summary>
/// Решение о синхронизации паузы приложения с фактическим состоянием mpv.
/// mpv на Windows ведёт SystemMediaTransportControls, поэтому кнопки наушников
/// и медиа-клавиши ставят паузу в самом mpv, минуя приложение: без подхвата
/// кнопка остаётся «Пауза», а сторож зависаний перезапускает «зависший» трек.
/// </summary>
internal static class PauseSync
{
    /// <summary>Сколько ждём применения собственной команды приложения, прежде чем доверять состоянию mpv.</summary>
    public const double CommandGraceSeconds = 3;

    /// <summary>
    /// Новое значение паузы приложения или null, если состояние трогать не нужно:
    /// mpv не ответил, состояния уже совпадают или команда приложения ещё не применена.
    /// </summary>
    public static bool? NextPauseState(
        bool? mpvPaused,
        bool appPaused,
        DateTime lastCommandUtc,
        DateTime nowUtc
    )
    {
        if (!mpvPaused.HasValue || mpvPaused.Value == appPaused)
            return null;
        if ((nowUtc - lastCommandUtc).TotalSeconds < CommandGraceSeconds)
            return null;
        return mpvPaused.Value;
    }
}
