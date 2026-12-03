using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace LofiFireplaceTray;

/// <summary>Безопасные файловые операции профиля: проверка симлинков, хеширование и атомарная замена.</summary>
internal static class ProfileFiles
{
    internal static bool Same(string a, string b) =>
        string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

    internal static bool Inside(string path, string root) =>
        Path.GetFullPath(path)
            .StartsWith(
                Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar)
                    + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase
            );

    internal static string Hash(string path)
    {
        using var f = File.OpenRead(path);
        using var sha = SHA256.Create();
        return BitConverter.ToString(sha.ComputeHash(f)).Replace("-", "").ToLowerInvariant();
    }

    internal static void Regular(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Операция отменена: ссылка или точка подключения: " + path);
    }

    internal static void MoveOverwrite(string source, string dest)
    {
#if NET48
        if (File.Exists(dest))
            File.Replace(source, dest, null);
        else
            File.Move(source, dest);
#else
        File.Move(source, dest, overwrite: true);
#endif
    }

    /// <summary>Атомарная запись UTF-8 файла через временный файл рядом с целевым.</summary>
    internal static void WriteTextAtomic(string path, string content)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(tmp, content, new UTF8Encoding(false));
            MoveOverwrite(tmp, path);
        }
        finally
        {
            if (File.Exists(tmp))
                try
                {
                    File.Delete(tmp);
                }
                catch { }
        }
    }

    internal static void Remove(string path)
    {
        if (!Directory.Exists(path))
            return;
        Regular(path);
        foreach (var child in Directory.GetDirectories(path))
            Remove(child);
        foreach (var f in Directory.GetFiles(path))
        {
            Regular(f);
            File.Delete(f);
        }
        Directory.Delete(path);
    }

    // Обе папки находятся на одном томе; старое дерево сохраняется до успешной активации.
    internal static string? Swap(string live, string staged)
    {
        Regular(staged);
        string? old = null;
        if (Directory.Exists(live))
        {
            Regular(live);
            old = live + ".old-" + Guid.NewGuid().ToString("N");
            Directory.Move(live, old);
        }
        try
        {
            Directory.Move(staged, live);
        }
        catch
        {
            if (old != null)
                Directory.Move(old, live);
            throw;
        }
        return old;
    }
}
