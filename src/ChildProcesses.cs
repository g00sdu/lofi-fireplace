using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace LofiFireplaceTray;

/// <summary>Различия API .NET Framework и .NET 8 для остановки дочерних процессов.</summary>
internal sealed partial class TrayAppContext
{
    internal static void KillProcTree(Process p)
    {
#if NET48
        try
        {
            var tk = Process.Start(
                new ProcessStartInfo
                {
                    FileName = "taskkill.exe",
                    Arguments = "/PID " + p.Id + " /T /F",
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    WindowStyle = ProcessWindowStyle.Hidden,
                }
            );
            tk?.WaitForExit(3000);
            tk?.Dispose();
        }
        catch
        {
            try
            {
                p.Kill();
            }
            catch { }
        }
#else
        try
        {
            p.Kill(entireProcessTree: true);
        }
        catch { }
#endif
    }

    private static async Task<bool> WaitForExitAsync(Process p, int timeoutMs)
    {
#if NET48
        var tcs = new TaskCompletionSource<bool>();
        p.EnableRaisingEvents = true;
        p.Exited += (_, _) => tcs.TrySetResult(true);
        if (p.HasExited)
            return true;
        var done = await Task.WhenAny(tcs.Task, Task.Delay(timeoutMs));
        return done == tcs.Task;
#else
        using var cts = new CancellationTokenSource(timeoutMs);
        try
        {
            await p.WaitForExitAsync(cts.Token);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
#endif
    }
}
