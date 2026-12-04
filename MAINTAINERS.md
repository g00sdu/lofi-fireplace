# Lofi Fireplace — архитектура и путеводитель по исходникам

Windows Forms-приложение без главного окна. Точка входа — `src/Program.cs`, владелец сеанса, настроек, истории и движка — `src/TrayAppContext.cs`. Окно `FlyoutForm` создаётся по требованию при клике по трею; его закрытие оставляет воспроизведение в фоне.

## Поток работы от запуска до звука

1. **Запуск (`Launcher.cs`, `ProfileFiles.cs`).** Копирует рабочую копию в `%LOCALAPPDATA%\LofiFireplace\app` (в LIGHT предварительно извлекает `.exe.config` из встроенного ресурса). Именованный `Mutex` гарантирует один экземпляр; повторный запуск активирует окно работающего плеера.
2. **Компоненты (`Install.cs`, `DownloadSupport.cs`, `MpvPackage.cs`).** На старте проверяется только диск (никакой сети без команды пользователя). При загрузке `yt-dlp`, `QuickJS-NG` и `mpv` скачиваются во временную папку, проверяются по SHA-256 и атомарно подменяют `tools`.
3. **Выбор трека (`Playback.cs`, `YouTubeLookup.cs`, `SearchThemeStore.cs`).** Режимы: `search_random` (по активному пресету темы с кэшем выдачи в рамках сеанса), `playlist_*` (URL-плейлисты YouTube и локальные `LocalPlaylist`), `favorites_*` (`FavoriteRound.cs`), `queue` (последовательная очередь с навигацией Назад/Дальше по списку) и `queue_random` (случайный выбор из очереди без перемешивания списка и без немедленного повтора текущего трека).
4. **Воспроизведение и IPC (`AudioEngine.cs`, `PlaybackWatchdog.cs`, `PauseSync.cs`, `TimeFormat.cs`).** Один процесс `mpv` на трек без видео/OSD/OSC. Управление и чтение `time-pos`/`duration`/`pause` идут по именованному каналу с сопоставлением `request_id`. Когда панель открыта, единый цикл опрашивает прогресс раз в 1 с, в фоне — раз в 5 с, и в играющем треке питает сторож зависаний; на паузе опрос продолжается только ради сверки `pause` с mpv, потому что внешние кнопки (SMTC: наушники, медиа-клавиши) ставят паузу в самом mpv. Данные на паузе сторожу не передаются — пауза не считается зависанием потока.
5. **Интерфейс (`FlyoutForm.cs`, `FlyoutDock.cs`, `UiKit.cs`, `LibraryPane.cs`, `TrackCanvas.cs`, `SearchThemesDialog.cs`, `SettingsDialog.cs`, `Dialogs.cs`).** Тёмная тема и согласованный ручной DPI-масштаб (`UiFonts.Scale` / `UiKit.S`). Боковые панели «Избранное» и «Очередь» отсекаются через `Region` формы без изменения `Bounds`.

## Карта модулей

| Задача | Файлы | Примечание |
|---|---|---|
| Модели и настройки | `Models.cs`, `SettingsStore.cs` | Нормализация, миграция старого `SearchQueries`, `LocalPlaylists` и legacy-списков. |
| Пресеты тем поиска | `SearchThemeStore.cs`, `SearchThemesDialog.cs`, `PreferencesMenu.cs` | Чистая логика в `SearchThemeStore` покрыта тестами. |
| Единый экспорт/импорт | `LibraryData.cs`, `LibraryContext.cs` | Все кнопки Экспорт/Импорт вызывают единый JSON v2 (треки + URL-плейлисты + локальные плейлисты + темы); обратная совместимость с v1. |
| Окно настроек ЛКМ | `SettingsDialog.cs`, `FlyoutForm.cs`, `PreferencesMenu.cs` | Быстрый Экспорт/Импорт + все недублирующиеся настройки из ПКМ-меню. |
| Прогресс-бар и перемотка | `AudioEngine.cs`, `Playback.cs`, `PlaybackWatchdog.cs`, `PauseSync.cs`, `TimeFormat.cs`, `UiKit.cs` | `AccentSlider` обслуживает и прогресс трека, и громкость. |
| Списки и drag-and-drop | `LibraryPane.cs`, `TrackCanvas.cs`, `LibraryData.cs`, `QueueCommands.cs` | `LibraryRow` привязан к объекту трека или локального плейлиста; в очереди допустимы одинаковые URL. |
| Раскладка панели | `FlyoutForm.cs`, `FlyoutDock.cs`, `DockGeometry.cs` | Старый `Region` освобождается при обновлении и закрытии окна. |
| Логи и диагностика | `Diagnostics.cs`, `PlaybackLog.cs` | Подписанные URL `googlevideo.com` маскируются перед записью в лог. |

## Ключевые инварианты

- `_currentQueueTrack` хранит ссылку на активный `FavoriteTrack` очереди, а `_queueSeqIndex` — индекс следующего трека. При перестановке или удалении треков ссылки синхронизируются, поэтому `▶` и шаги «Дальше»/«Назад» в очереди всегда точны.
- `_queueRound` (`FavoriteRound`) с параметром `avoid: _currentQueueTrack` обеспечивает режим `queue_random` без изменения порядка очереди и без двух одинаковых треков подряд.
- `_playGate` сериализует переходы треков; проверка `engine == _engine` отсекает события от уже заменённого процесса `mpv`.
- При перемотке сбрасываются счётчики сторожа (`ResetWatchdogCounters`), чтобы шаг назад не считался зависанием потока.
- Пауза сверяется с mpv на каждом опросе (`PauseSync`): команда приложения применяется асинхронно и защищена паузой в `CommandGraceSeconds`, а внешняя пауза (SMTC, кнопки наушников) подхватывается на ближайшем опросе — кнопка не «залипает», и сторож не перезапускает трек на паузе.
- `IsExternalInit.cs` нужен для `record` в сборке `net48` (LIGHT); различия .NET 4.8 и .NET 8 изолированы через `#if NET48`.
- Чистая логика без WinForms подключается в `tests/Tests.csproj` и проверяется через `dotnet run --project tests/Tests.csproj -c Release`.
