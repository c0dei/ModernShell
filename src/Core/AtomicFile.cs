using System;
using System.IO;
using System.Linq;
using System.Text;

namespace ModernShell.Core;

/// <summary>
/// ファイルを「全部書けたときだけ置き換える」形で書く。一時ファイルに書いてディスクまで流してから名前を差し替えるので、
/// 書き込みの途中で落ちても（電源が切れても）、元のファイルか新しいファイルのどちらかが残る。
/// </summary>
internal static class AtomicFile
{
    private static readonly UTF8Encoding Utf8 = new(false);

    public static void WriteAllText(string path, string text)
    {
        if (Path.GetDirectoryName(path) is { Length: > 0 } dir) Directory.CreateDirectory(dir);
        var tmp = path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            var bytes = Utf8.GetBytes(text);
            fs.Write(bytes, 0, bytes.Length);
            fs.Flush(flushToDisk: true);
        }
        File.Move(tmp, path, overwrite: true);
    }

    private const int KeptCopies = 5;

    /// <summary>
    /// 読めなくなったファイルを、上書きされる前に「名前.broken-日時.拡張子」として残す（新しいものから 5 つまで）。
    /// 残せたら true。呼ぶ側は、false のときは元のファイルを上書きしないこと。
    /// </summary>
    public static bool Preserve(string path)
    {
        try
        {
            var dir = Path.GetDirectoryName(path)!;
            var name = Path.GetFileNameWithoutExtension(path);
            var ext = Path.GetExtension(path);
            File.Copy(path, Path.Combine(dir, $"{name}.broken-{DateTime.Now:yyyyMMdd-HHmmss-fff}{ext}"), overwrite: true);
            foreach (var old in Directory.GetFiles(dir, $"{name}.broken-*{ext}").OrderByDescending(f => f, StringComparer.Ordinal).Skip(KeptCopies))
                File.Delete(old);
            return true;
        }
        catch (Exception ex) { Log.Error("preserve " + Path.GetFileName(path), ex); return false; }
    }
}
