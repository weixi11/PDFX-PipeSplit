using System;
using System.IO;
using System.IO.Compression;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Linq;

namespace PipeSplit
{
// Shared by the UI and the independent installer. Never extract paths supplied by a ZIP.
internal static class UpdatePackage
{
    internal const string Id = "PipeSplit";
    internal const int Limit = 16 * 1024 * 1024;
    internal static readonly string[] Files = { Id + "/Interop/" + Id + ".Interop.dll", Id + ".Core.dll",
                                                Id + ".pvp" };
    internal static string Hash(byte[] contents)
    {
        using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(contents))
            .Replace("-", "")
            .ToLowerInvariant();
    }
    internal static byte[] Read(Stream stream, int limit)
    {
        using (var buffer = new MemoryStream())
        {
            byte[] block = new byte[32768];
            int n;
            while ((n = stream.Read(block, 0, block.Length)) != 0)
            {
                if (buffer.Length + n > limit)
                    throw new IOException("下载或解压内容超过限制。");
                buffer.Write(block, 0, n);
            }
            return buffer.ToArray();
        }
    }
    internal static Dictionary<string, byte[]> Open(byte[] bytes, string digest)
    {
        if (bytes.Length > Limit || !String.Equals(Hash(bytes), digest, StringComparison.OrdinalIgnoreCase))
            throw new IOException("安装包 SHA-256 校验失败。");
        var payload = new Dictionary<string, byte[]>();
        using (var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read))
        {
            if (zip.Entries.Count != Files.Length)
                throw new IOException("更新包文件数异常。");
            int left = Limit;
            foreach (var entry in zip.Entries)
            {
                string name = entry.FullName;
                if (!Files.Contains(name) || payload.ContainsKey(name) || entry.Length > left || entry.Length < 2 ||
                    ((entry.ExternalAttributes >> 16) & 0xf000) == 0xa000)
                    throw new IOException("安装包文件清单不符。");
                using (var input = entry.Open())
                {
                    var data = Read(input, (int)entry.Length);
                    if (data.Length != entry.Length || data[0] != 'M' || data[1] != 'Z')
                        throw new IOException("插件文件格式错误。");
                    payload.Add(name, data);
                    left -= data.Length;
                }
            }
        }
        return payload;
    }
    internal static void Replace(string bin, Dictionary<string, byte[]> files, Action checkClosed)
    {
        checkClosed();
        string key = Guid.NewGuid().ToString("N");
        string backup = Path.Combine(Path.GetDirectoryName(bin), Id + "-backups",
                                     DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + key.Substring(0, 8));
        var changed = new List<string>();
        var old = new Dictionary<string, string>();
        var temps = new List<string>();
        try
        {
            foreach (string name in Files)
            {
                string target = Path.Combine(bin, name);
                if (!File.Exists(target))
                    throw new IOException("现有安装不完整，请手动安装。");
                string save = Path.Combine(backup, name);
                Directory.CreateDirectory(Path.GetDirectoryName(save));
                File.Copy(target, save, false);
                old[name] = Hash(File.ReadAllBytes(target));
                if (Hash(File.ReadAllBytes(save)) != old[name])
                    throw new IOException("备份校验失败。");
                string temp = target + "." + key + ".tmp";
                using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
                {
                    temps.Add(temp);
                    output.Write(files[name], 0, files[name].Length);
                }
            }
            foreach (string name in Files)
            {
                checkClosed();
                string target = Path.Combine(bin, name);
                if (Hash(File.ReadAllBytes(target)) != old[name])
                    throw new IOException("安装文件已变化。");
                File.Replace(target + "." + key + ".tmp", target, null);
                changed.Add(name);
                if (Hash(File.ReadAllBytes(target)) != Hash(files[name]))
                    throw new IOException("安装校验失败。");
            }
        }
        catch (Exception ex)
        {
            bool recovered = true;
            changed.Reverse();
            foreach (var name in changed)
            {
                try
                {
                    string target = Path.Combine(bin, name);
                    File.Copy(Path.Combine(backup, name), target, true);
                    if (Hash(File.ReadAllBytes(target)) != old[name])
                        recovered = false;
                }
                catch
                {
                    recovered = false;
                }
            }
            throw new IOException(
                (recovered ? "更新失败，保留原版本。" : "回滚不完整，请使用备份恢复。\n" + backup) + "\n" +
                    ex.Message,
                ex);
        }
        finally
        {
            foreach (string temp in temps)
                try
                {
                    File.Delete(temp);
                }
                catch
                {
                }
        }
    }
}
}
