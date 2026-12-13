using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace PipeSplit
{
internal static class UpdateWorker
{
    static bool Same(string a, string b) { return String.Equals(a, b, StringComparison.OrdinalIgnoreCase); }
    static void CheckClosed(string exe)
    {
        foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)))
            using (process)
            {
                if (!process.HasExited && Same(process.MainModule.FileName, exe))
                    throw new IOException("编辑器仍在运行，已取消更新。");
            }
    }
    static string RestartPath(string exe)
    {
        string dir = Path.GetDirectoryName(exe);
        var root = new DirectoryInfo(dir);
        for (int i = 0; i < 3 && root != null; i++)
            root = root.Parent;
        if (root == null)
            return exe;
        string launcher = Path.Combine(root.FullName, "PDFXChangeEditorPlusPortable.exe");
        if (!File.Exists(launcher) || !Same(dir, Path.Combine(root.FullName, @"App\PDF-XChange\PDF Editor")))
            return exe;
        foreach (var wrapper in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(launcher)))
            using (wrapper) if (!wrapper.HasExited && Same(wrapper.MainModule.FileName, launcher) &&
                                !wrapper.WaitForExit(
                                    30000)) throw new IOException("便携版启动器仍在运行，已取消更新。");
        return launcher;
    }
    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length != 4)
            return 1;
        string stage = AppDomain.CurrentDomain.BaseDirectory;
        string archive = Path.Combine(stage, "update.zip");
        try
        {
            string exe = Path.GetFullPath(args[0]);
            if (!File.Exists(exe) ||
                !(Same(Path.GetFileName(exe), "PXCEditor.exe") || Same(Path.GetFileName(exe), "PDFXEdit.exe")))
                throw new IOException("编辑器路径无效。");
            bool acquired;
            using (var guard = new Mutex(false, @"Local\PDFXPluginUpgrade", out acquired)) using (
                var gate = EventWaitHandle.OpenExisting(args[3]))
            {
                if (!acquired)
                    return 3;
                using (var ready = EventWaitHandle.OpenExisting(args[3] + "-ready")) ready.Set();
                if (!gate.WaitOne(15000))
                    return 2;
                Process parent = null;
                try
                {
                    parent = Process.GetProcessById(int.Parse(args[1]));
                }
                catch (ArgumentException)
                {
                }
                if (parent != null)
                    using (parent) if (!parent.WaitForExit(60000)) throw new IOException(
                        "编辑器在 60 秒内未退出，已取消更新。");
                string launch = RestartPath(exe);
                CheckClosed(exe);
                var files = UpdatePackage.Open(File.ReadAllBytes(archive), args[2]);
                string bin = Path.Combine(Path.GetDirectoryName(exe), "Plugins.x64");
                UpdatePackage.Replace(bin, files, delegate { CheckClosed(exe); });
                try
                {
                    Process.Start(
                        new ProcessStartInfo(launch) { WorkingDirectory = Path.GetDirectoryName(launch) });
                }
                catch
                {
                    throw new IOException("更新已完成，请手动启动编辑器。");
                }
            }
            return 0;
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, UpdatePackage.Id + " 更新", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return 1;
        }
        finally
        {
            try
            {
                File.Delete(archive);
            }
            catch
            {
            }
        }
    }
}
}
