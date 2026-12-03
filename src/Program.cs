using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace LofiFireplaceTray;

internal static class Program
{
    private static Mutex? _singleInstanceMutex;

    [STAThread]
    private static void Main(string[] args)
    {
#if NET48
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        // На некоторых старых Windows TLS 1.2 не включён по умолчанию
        try
        {
            System.Net.ServicePointManager.SecurityProtocol |=
                (System.Net.SecurityProtocolType)3072 /*Tls12*/
                | (System.Net.SecurityProtocolType)
                    12288 /*Tls13*/
            ;
        }
        catch { }
#else
        ApplicationConfiguration.Initialize();
#endif

        try
        {
            if (Launcher.Bootstrap(args))
                return;
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Lofi Fireplace");
            return;
        }
        RunPlayer();
    }

    [System.Runtime.CompilerServices.MethodImpl(
        System.Runtime.CompilerServices.MethodImplOptions.NoInlining
    )]
    private static void RunPlayer()
    {
        _singleInstanceMutex = new Mutex(false, Launcher.Instance);
        bool acquired;
        try
        {
            acquired = _singleInstanceMutex.WaitOne(0);
        }
        catch (AbandonedMutexException)
        {
            acquired = true;
        }
        if (!acquired)
        {
            if (Launcher.ActivateExisting())
                return;
            MessageBox.Show(
                "Lofi Fireplace уже запущен — ищите значок камина в системном трее (рядом с часами).",
                "Lofi Fireplace",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information
            );
            return;
        }

        Application.ThreadException += (_, e) => LogFatal("UI thread exception", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            LogFatal("Unhandled exception", e.ExceptionObject as Exception);

        Application.Run(new TrayAppContext());
        _singleInstanceMutex.ReleaseMutex();
        _singleInstanceMutex.Dispose();
    }

    private static void LogFatal(string where, Exception? ex)
    {
        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "LofiFireplace",
                "logs"
            );
            Directory.CreateDirectory(dir);
            File.AppendAllText(
                Path.Combine(dir, "lofi-fireplace.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] FATAL in {where}: {ex}{Environment.NewLine}",
                Encoding.UTF8
            );
        }
        catch { }
    }
}
