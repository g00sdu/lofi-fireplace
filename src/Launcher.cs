using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace LofiFireplaceTray;

// The downloaded exe is a reusable recovery/launch file; the active copy is replaceable.
internal static class Launcher
{
    internal const string Instance = "LofiFireplaceTray.SingleInstance";
    internal static string ActivateName => Instance + ".Show." + AppDefaults.Version;

    internal static bool ActivateExisting()
    {
        try
        {
            using var ev = EventWaitHandle.OpenExisting(ActivateName);
            return ev.Set();
        }
        catch (WaitHandleCannotBeOpenedException)
        {
            return false;
        }
    }

    internal static readonly string Root = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "LofiFireplace"
    );
    internal static string Self => Application.ExecutablePath;
    internal static string Source = "";

    internal static string Stage(Guid id) => Root + ".stage-" + id.ToString("N");

    private static string PlayerName => typeof(Launcher).Assembly.GetName().Name + ".exe";

    private static string Player(string root) => Path.Combine(root, "app", PlayerName);

    internal static void CopyShell(string from, string root)
    {
        Directory.CreateDirectory(root);
        ProfileFiles.Regular(root);
        string dest = Player(root);
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        ProfileFiles.Regular(Path.GetDirectoryName(dest)!);
        Copy(from, dest);
#if NET48
        WriteRuntimeConfig(dest);
#endif
    }
#if NET48
    // The desktop launcher uses only framework APIs. The child starts in a
    // fresh CLR with the generated binding policy present BEFORE it is loaded.
    private static void WriteRuntimeConfig(string player)
    {
        using var source =
            typeof(Launcher).Assembly.GetManifestResourceStream(
                "LofiFireplace.Light.Runtime.config"
            ) ?? throw new IOException("В сборке отсутствует конфигурация .NET.");
        using var buf = new MemoryStream();
        source.CopyTo(buf);
        var bytes = buf.ToArray();
        string dest = player + ".config";
        if (File.Exists(dest))
        {
            ProfileFiles.Regular(dest);
            if (
                new FileInfo(dest).Length == bytes.Length
                && System.Linq.Enumerable.SequenceEqual(bytes, File.ReadAllBytes(dest))
            )
                return;
        }
        string tmp = dest + "." + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllBytes(tmp, bytes);
            if (File.Exists(dest))
                File.Replace(tmp, dest, null);
            else
                File.Move(tmp, dest);
        }
        finally
        {
            File.Delete(tmp);
        }
    }
#endif

    private static void Copy(string from, string dest)
    {
        ProfileFiles.Regular(from);
        if (File.Exists(dest))
        {
            ProfileFiles.Regular(dest);
            if (ProfileFiles.Hash(from) == ProfileFiles.Hash(dest))
                return;
        }
        string tmp = dest + "." + Guid.NewGuid().ToString("N");
        try
        {
            File.Copy(from, tmp);
            if (File.Exists(dest))
                File.Replace(tmp, dest, null);
            else
                File.Move(tmp, dest);
        }
        finally
        {
            File.Delete(tmp);
        }
    }

    internal static void Start(string file, string args) =>
        (
            Process.Start(
                new ProcessStartInfo(file, args)
                {
                    UseShellExecute = false,
                    WorkingDirectory = Path.GetDirectoryName(file)!,
                }
            ) ?? throw new IOException("Не удалось запустить " + file)
        ).Dispose();

    internal static bool Bootstrap(string[] args)
    {
        if (ProfileFiles.Same(Self, Player(Root)))
        {
            if (
                args.Length == 2
                && args[0] == "--player"
                && File.Exists(args[1])
                && !ProfileFiles.Inside(args[1], Root)
            )
                Source = args[1];
            return false;
        }
        if (ProfileFiles.Inside(Self, Root))
            throw new IOException("Распакуйте комплект запуска вне папки данных: " + Root);
        using var launchLock = new Mutex(false, Instance + ".Setup");
        try
        {
            if (!launchLock.WaitOne(5000))
                throw new IOException("Уже выполняется установка.");
        }
        catch (AbandonedMutexException) { }
        try
        {
            bool reset = args.Length == 3 && args[0] == "--activate";
            bool remove = args.Length == 2 && args[0] == "--remove";
            Guid id = Guid.Empty;
            if (reset || remove)
            {
                if (reset && !Guid.TryParseExact(args[2], "N", out id))
                    throw new IOException("Некорректная подготовленная установка.");
                try
                {
                    using var parent = Process.GetProcessById(int.Parse(args[1]));
                    if (!parent.WaitForExit(20000))
                        throw new IOException("Плеер не завершился. Данные не изменены.");
                }
                catch (ArgumentException) { }
            }
            using var gate = new Mutex(false, Instance);
            try
            {
                if (!gate.WaitOne(0))
                {
                    if (!reset && !remove && ActivateExisting())
                        return true;
                    throw new IOException("Закройте уже запущенный плеер через значок в трее.");
                }
            }
            catch (AbandonedMutexException) { }
            string? backup = null;
            try
            {
                if (remove)
                {
                    if (
                        MessageBox.Show(
                            "Удалить папку данных и установленный плеер?\n" + Root,
                            "Удаление",
                            MessageBoxButtons.YesNo,
                            MessageBoxIcon.Warning,
                            MessageBoxDefaultButton.Button2
                        ) == DialogResult.Yes
                    )
                        ProfileFiles.Remove(Root);
                    return true;
                }
                if (reset)
                {
                    string stage = Stage(id);
                    ProfileFiles.Regular(stage);
                    if (
                        !File.Exists(Path.Combine(stage, "tools", "qjs.exe"))
                        || !File.Exists(Path.Combine(stage, "tools", "yt-dlp.exe"))
                        || !File.Exists(Path.Combine(stage, "tools", "mpv", "mpv.exe"))
                    )
                        throw new IOException("Новая установка неполна; сохранена прежняя.");
                    // A downloaded shell must be the exact release the user already trusts.
                    if (!File.Exists(Player(stage)))
                        CopyShell(Self, stage);
                    if (ProfileFiles.Hash(Player(stage)) != ProfileFiles.Hash(Self))
                        throw new IOException("EXE переустановки не совпадает с дистрибутивом.");
#if NET48
                    WriteRuntimeConfig(Player(stage));
#endif
                    backup = ProfileFiles.Swap(Root, stage);
                }
                else
                    CopyShell(Self, Root);
            }
            finally
            {
                gate.ReleaseMutex();
            }
            try
            {
                Start(Player(Root), "--player " + MpvEngine.QuoteArg(Self));
            }
            catch
            {
                if (backup != null)
                {
                    Directory.Move(Root, Stage(id));
                    Directory.Move(backup, Root);
                }
                throw;
            }
            if (backup != null)
                try
                {
                    ProfileFiles.Remove(backup);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(
                        "Плеер переустановлен. Не удалось удалить остаток старой папки:\n"
                            + backup
                            + "\n"
                            + ex.Message
                    );
                }
            return true;
        }
        finally
        {
            launchLock.ReleaseMutex();
        }
    }
}
