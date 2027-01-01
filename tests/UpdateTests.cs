using System;
using System.IO;
using System.Linq;
using System.Text;
using System.IO.Compression;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using System.Reflection;

namespace PipeSplit
{
internal static class UpdateTests
{
    static int count;
    static void Assert(bool value, string name)
    {
        if (!value)
            throw new Exception(name);
        count++;
    }
    static void Reject(Action action, string name)
    {
        try
        {
            action();
        }
        catch (IOException)
        {
            count++;
            return;
        }
        throw new Exception(name);
    }
    static string Metadata(string tag, int size, bool preview = false)
    {
        string name = UpdatePackage.Id + "-" + tag + "-x64.zip";
        return new JavaScriptSerializer().Serialize(
            new { tag_name = tag, prerelease = preview, body = "测试",
                  assets =
                      new[] { new { name = name, size = size }, new { name = name + ".sha256", size = 99 } } });
    }
    static byte[] Archive(IEnumerable<string> names)
    {
        using (var data = new MemoryStream())
        {
            using (var z = new ZipArchive(data, ZipArchiveMode.Create, true)) foreach (string name in names) using (
                var s = z.CreateEntry(name).Open())
            {
                byte[] b = Encoding.ASCII.GetBytes("MZ" + name);
                s.Write(b, 0, b.Length);
            }
            return data.ToArray();
        }
    }
    static void RejectFiles(params string[] names)
    {
        byte[] data = Archive(names);
        Reject(delegate { UpdatePackage.Open(data, UpdatePackage.Hash(data)); }, "unsupported archive");
    }
    static void Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "--live")
        {
            var latest = UpdateService.Check();
            Assert(!latest.Newer && latest.tag_name == "v" + UpdateService.VersionText, "published version");
            string url = "https://github.com/" + UpdateService.Repo + "/releases/download/" + latest.tag_name +
                         "/" + latest.Package;
            byte[] archive = UpdateService.Request(url, UpdatePackage.Limit);
            string sha = Encoding.UTF8.GetString(UpdateService.Request(url + ".sha256", 512));
            UpdateService.Verify(latest, sha, archive);
            Console.WriteLine(UpdateService.Repo + " " + latest.tag_name + " latest and archive OK");
            return;
        }
        var names = UpdatePackage.Files;
        byte[] zip = Archive(names);
        string hash = UpdatePackage.Hash(zip);
        var item = UpdateService.Parse(Metadata("v1.0.10", zip.Length));
        Assert(item.Newer, "semantic version");
        Assert(!UpdateService.Parse(Metadata("v1.0.0", 1)).Newer, "older");
        Assert(!UpdateService.Parse(Metadata("v" + UpdateService.VersionText, 1)).Newer, "same");
        Reject(delegate { UpdateService.Parse(Metadata("v1.0.3", 1, true)); }, "preview");
        Reject(delegate { UpdateService.Parse(Metadata("../v1.0.3", 1)); }, "bad tag");
        Reject(delegate { UpdateService.Parse(Metadata("v1.0.2", UpdatePackage.Limit + 1)); }, "too large");
        Reject(delegate { UpdateService.Parse(Metadata("v1.0.2", 1).Replace(".sha256", ".txt")); },
               "missing checksum");
        Assert(UpdateService.Verify(item, hash + "  " + item.Package + "\n", zip) == hash, "checksum");
        Reject(delegate { UpdateService.Verify(item, hash + "  other.zip", zip); }, "wrong package");
        Reject(delegate { UpdatePackage.Open(zip, new string('0', 64)); }, "tamper");
        RejectFiles(names[0], names[1]);
        RejectFiles(names[0], names[1], names[1]);
        RejectFiles(names[0], names[1], "../file.dll");
        RejectFiles(names[0], names[1], names[2], "unexpected");
        var payload = UpdatePackage.Open(zip, hash);
        string root = Path.GetFullPath(Path.Combine("obj", "test-update-" + Guid.NewGuid().ToString("N")));
        string bin = Path.Combine(root, "Plugins.x64");
        Directory.CreateDirectory(bin);
        foreach (var name in names)
        {
            string dest = Path.Combine(bin, name);
            Directory.CreateDirectory(Path.GetDirectoryName(dest));
            File.WriteAllText(dest, "prior");
        }
        File.WriteAllText(Path.Combine(bin, "other.pvp"), "unrelated");
        for (int stop = 1; stop <= 3; stop++)
        {
            int attempt = 0;
            Reject(delegate {
                UpdatePackage.Replace(bin, payload, delegate {
                    if (attempt++ == stop)
                        throw new IOException("simulated locked file");
                });
            }, "rollback");
            Assert(names.All(n => File.ReadAllText(Path.Combine(bin, n)) == "prior"), "restored");
        }
        UpdatePackage.Replace(bin, payload, delegate {});
        Assert(names.All(n => File.ReadAllBytes(Path.Combine(bin, n)).SequenceEqual(payload[n])), "replacement");
        Assert(Directory.GetDirectories(Path.Combine(root, UpdatePackage.Id + "-backups"))
                   .All(dir => names.All(n => File.ReadAllText(Path.Combine(dir, n)) == "prior")),
               "backups");
        Assert(File.ReadAllText(Path.Combine(bin, "other.pvp")) == "unrelated", "isolation");
        Assert(Assembly.GetExecutingAssembly().GetManifestResourceStream("UpdateWorker.exe") != null, "worker");
        Console.WriteLine("Update checks passed: " + count);
    }
}
}
