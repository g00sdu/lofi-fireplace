using System;
using System.IO;
using System.Linq;
using System.Threading;
using SharpCompress.Archives.SevenZip;

namespace LofiFireplaceTray;

internal static class MpvPackage
{
    internal static void Extract(string archivePath, string tools, CancellationToken token)
    {
        string work = Path.Combine(tools, ".unpack");
        Directory.CreateDirectory(work);
        long bytes = 0;
        int count = 0;
        using (var archive = SevenZipArchive.Open(archivePath))
        using (var reader = archive.ExtractAllEntries())
        {
            var buf = new byte[65536];
            while (reader.MoveToNextEntry())
            {
                token.ThrowIfCancellationRequested();
                var e = reader.Entry;
                if (e.IsDirectory)
                    continue;
                var rel = (e.Key ?? "").Replace('\\', '/');
                if (
                    ++count > 4000
                    || rel.Contains(":")
                    || rel.Split('/').Any(x => x == ".." || x == "")
                )
                    throw new IOException("Недопустимый путь в mpv.7z");
                string dest = Path.GetFullPath(Path.Combine(work, rel));
                if (!ProfileFiles.Inside(dest, work))
                    throw new IOException("Некорректный архив mpv.");
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                using var input = reader.OpenEntryStream();
                using var output = new FileStream(dest, FileMode.CreateNew, FileAccess.Write);
                int n;
                while ((n = input.Read(buf, 0, buf.Length)) > 0)
                {
                    token.ThrowIfCancellationRequested();
                    bytes += n;
                    if (bytes > 768L * 1024 * 1024)
                        throw new IOException("Архив слишком велик.");
                    output.Write(buf, 0, n);
                }
            }
        }
        string exe = Directory.GetFiles(work, "mpv.exe", SearchOption.AllDirectories).Single();
        using (var f = File.OpenRead(exe))
            if (f.ReadByte() != 'M' || f.ReadByte() != 'Z')
                throw new IOException("mpv.exe не является Windows EXE.");
        Directory.Move(Path.GetDirectoryName(exe)!, Path.Combine(tools, "mpv"));
        ProfileFiles.Remove(work);
    }
}
