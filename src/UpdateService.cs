using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Net;
using System.Linq;
using System.Web.Script.Serialization;
using System.Diagnostics;
using System.Threading;

namespace PipeSplit
{
internal sealed class ReleaseInfo
{
    public sealed class Asset
    {
        public string name { get; set; }
        public long size { get; set; }
        public string digest { get; set; }
    }
    public string tag_name { get; set; }
    public string body { get; set; }
    public bool draft { get; set; }
    public bool prerelease { get; set; }
    public Asset[] assets { get; set; }
    internal string Package
    {
        get {
            return UpdatePackage.Id + "-" + tag_name + "-x64.zip";
        }
    }
    internal Asset Zip
    {
        get {
            return assets.Single(a => a.name == Package);
        }
    }
    internal bool Newer
    {
        get {
            return new Version(tag_name.Substring(1)) > new Version(UpdateService.VersionText);
        }
    }
}

internal static class UpdateService
{
    internal const string VersionText = "1.0.1";
    internal const string Repo = "weixi11/PDFX-" + UpdatePackage.Id;
    internal const string Latest = "https://api.github.com/repos/" + Repo + "/releases/latest";
    internal const string Page = "https://github.com/" + Repo + "/releases/latest";
    internal static byte[] Request(string url, int limit)
    {
        var req = (HttpWebRequest)WebRequest.Create(url);
        req.UserAgent = UpdatePackage.Id + "/" + VersionText;
        req.Timeout = 25000;
        req.ReadWriteTimeout = 25000;
        if ((int)ServicePointManager.SecurityProtocol != 0)
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        req.MaximumAutomaticRedirections = 5;
        req.CachePolicy =
            new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
        try
        {
            using (var res = (HttpWebResponse)req.GetResponse()) using (var input = res.GetResponseStream())
            {
                if (res.ResponseUri.Scheme != "https" || res.ContentLength > limit)
                    throw new IOException("更新请求异常。");
                return UpdatePackage.Read(input, limit);
            }
        }
        catch (WebException ex)
        {
            using (var res = ex.Response as HttpWebResponse)
            {
                if (res != null && res.StatusCode == HttpStatusCode.NotFound)
                    throw new IOException(url == Latest ? "尚无正式发布版本。"
                                                        : "该版本缺少下载文件，请稍后再试。");
                throw new IOException("连接 GitHub 失败，请稍后重试或打开发行页。");
            }
        }
    }
    internal static ReleaseInfo Parse(string json)
    {
        var item = new JavaScriptSerializer().Deserialize<ReleaseInfo>(json);
        if (item == null || item.draft || item.prerelease ||
            !Regex.IsMatch(item.tag_name ?? "", @"\Av[0-9]{1,6}\.[0-9]{1,6}\.[0-9]{1,6}\z"))
            throw new IOException("没有可用的稳定版本。");
        if (item.assets == null || item.assets.Count(a => a.name == item.Package) != 1 ||
            item.assets.Count(a => a.name == item.Package + ".sha256") != 1 || item.Zip.size <= 0 ||
            item.Zip.size > UpdatePackage.Limit)
            throw new IOException("发行包或校验文件不完整。");
        return item;
    }
    internal static ReleaseInfo Check() { return Parse(Encoding.UTF8.GetString(Request(Latest, 1024 * 1024))); }
    internal static string Verify(ReleaseInfo item, string sha, byte[] bytes)
    {
        var parts = Regex.Split(sha.Trim(), @"\s+");
        if (parts.Length != 2 || parts[1] != item.Package || !Regex.IsMatch(parts[0], @"\A[0-9a-fA-F]{64}\z") ||
            item.Zip.size != bytes.Length ||
            (!String.IsNullOrEmpty(item.Zip.digest) &&
             !String.Equals(item.Zip.digest, "sha256:" + parts[0], StringComparison.OrdinalIgnoreCase)))
            throw new IOException("下载与发布信息不一致，请重新检查更新。");
        UpdatePackage.Open(bytes, parts[0]);
        return parts[0];
    }
    internal static byte[] Download(ReleaseInfo shown, out string digest)
    {
        var current = Check();
        if (!current.Newer || current.tag_name != shown.tag_name || shown.Zip.size != current.Zip.size ||
            shown.Zip.digest != current.Zip.digest)
            throw new IOException("版本已变化，请重新检查更新。");
        string url =
            "https://github.com/" + Repo + "/releases/download/" + current.tag_name + "/" + current.Package;
        var sha = Encoding.UTF8.GetString(Request(url + ".sha256", 512));
        byte[] bytes = Request(url, (int)current.Zip.size);
        digest = Verify(current, sha, bytes);
        return bytes;
    }

    // Only the worker embedded at build time runs, never executable content from the download.
    internal static void Install(byte[] bytes, string digest, Plugin owner)
    {
        string folder = Path.Combine(Plugin.Data, "updates", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, "installer.exe");
        string archive = Path.Combine(folder, "update.zip");
        string token = @"Local\PDFXUpdate-" + Guid.NewGuid().ToString("N");
        using (var parent = Process.GetCurrentProcess()) using (
            var ready = new EventWaitHandle(
                false, EventResetMode.ManualReset,
                token + "-ready")) using (var gate =
                                                new EventWaitHandle(false, EventResetMode.ManualReset, token))
        {
            string exe = parent.MainModule.FileName;
            if (!String.Equals(Path.Combine(Path.GetDirectoryName(exe), "Plugins.x64"), Plugin.Bin,
                               StringComparison.OrdinalIgnoreCase))
                throw new IOException("安装路径与当前编辑器不匹配。");
            using (var input = typeof(UpdateService).Assembly.GetManifestResourceStream("UpdateWorker.exe")) using (
                var output = new FileStream(file, FileMode.CreateNew, FileAccess.Write)) input.CopyTo(output);
            File.WriteAllBytes(archive, bytes);
            var info = new ProcessStartInfo(file, "\"" + exe + "\" " + parent.Id + " " + digest + " " + token) {
                UseShellExecute = false, WorkingDirectory = folder, CreateNoWindow = true
            };
            using (var child = Process.Start(info))
            {
                if (!ready.WaitOne(5000) || child.HasExited)
                    throw new IOException("安装助手未能启动。");
                owner.CheckSaved();
                parent.Refresh();
                if (parent.MainWindowHandle != (IntPtr)(long)owner.Instance.ActiveMainFrmWndHandle ||
                    !parent.CloseMainWindow())
                    throw new IOException("无法请求编辑器正常退出，已取消更新。");
                gate.Set();
            }
        }
    }
}
}
