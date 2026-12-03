using System;
using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;

namespace LofiFireplaceTray;

/// <summary>Снимок прогресса для UI и инфраструктура установки; правила скачивания и проверки — в Install.cs.</summary>
internal sealed partial class TrayAppContext
{
    // --- Состояние загрузки компонентов (видно в ЛКМ-панели + в тултипе трея) ---
    public sealed class DownloadSnapshot
    {
        public bool Active;
        public string What = "";
        public long Received;
        public long Total;
        public double Speed;
        public string Stage = "";
    }

    private readonly DownloadSnapshot _download = new DownloadSnapshot();
    private int _lastDownloadUiTicks;
    public DownloadSnapshot DownloadState => _download;
    public event Action? DownloadChanged;

    internal void ReportDownloadProgress(string what, long received, long total, double speed)
    {
        _download.Active = true;
        _download.What = what;
        _download.Received = received;
        _download.Total = total;
        _download.Speed = speed;
        _download.Stage = "";

        // Троттлинг: UI-эвенты не чаще 5 раз в секунду — иначе на быстром канале
        // очередь BeginInvoke засоряется, и панель «подлагивает».
        var now = Environment.TickCount;
        if (unchecked((uint)(now - _lastDownloadUiTicks)) < 200 && (total == 0 || received < total))
            return;
        _lastDownloadUiTicks = now;
        RaiseDownloadChanged();
    }

    internal void ReportDownloadStage(string stage)
    {
        _download.Active = true;
        _download.Stage = stage;
        _download.What = stage;
        _download.Total = 0;
        _lastDownloadUiTicks = 0;
        RaiseDownloadChanged();
    }

    private void EndDownloadProgress()
    {
        if (!_download.Active)
            return;
        _download.Active = false;
        RaiseDownloadChanged();
    }

    private void RaiseDownloadChanged()
    {
        RunOnUi(() =>
        {
            try
            {
                string tip = "Lofi Fireplace — " + _statusText;
                if (_download.Active)
                {
                    tip =
                        _download.Total > 0
                            ? $"Lofi Fireplace — загрузка {Math.Min(100.0, _download.Received * 100.0 / _download.Total):0}%"
                            : "Lofi Fireplace — загрузка…";
                }
                _tray.Text = Trim(tip, 63);
            }
            catch { }
            try
            {
                DownloadChanged?.Invoke();
            }
            catch { }
        });
    }

    // HttpClient теперь ленивый: в обычной сессии сеть вообще не поднимается
    private static HttpClient? _httpClient;
    private static HttpClient Http => _httpClient ??= CreateHttpClient();

    /// <summary>Отдельный поток с минимальным приоритетом — распаковка не мешает системе.</summary>
    private static Task RunLowPriorityAsync(Action work)
    {
        var tcs = new TaskCompletionSource<bool>();
        var thread = new Thread(() =>
        {
            try
            {
                work();
                tcs.TrySetResult(true);
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        })
        {
            IsBackground = true,
            Priority = ThreadPriority.Lowest,
            Name = "tools-unpack",
        };
        thread.Start();
        return tcs.Task;
    }

    private static HttpClient CreateHttpClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        http.DefaultRequestHeaders.UserAgent.Add(
            new ProductInfoHeaderValue("LofiFireplace", AppDefaults.Version)
        );
        return http;
    }
}
