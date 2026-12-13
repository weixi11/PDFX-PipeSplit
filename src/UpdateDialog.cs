using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace PipeSplit
{
public sealed partial class Plugin
{
    UpdateDialog updates;
    internal void ShowUpdates()
    {
        if (updates != null && !updates.IsDisposed)
        {
            updates.Activate();
            return;
        }
        updates = new UpdateDialog(this);
        updates.Show(new UpdateDialog.DialogOwner { Handle = (IntPtr)(long)Instance.ActiveMainFrmWndHandle });
        updates.Query();
    }
    internal void CheckSaved()
    {
        if (Instance.MainFrmCount != 1)
            throw new IOException("请先保留一个编辑器主窗口。");
        for (uint i = 0; i < Instance.DocCount; i++)
        {
            var doc = Instance.get_Doc(i);
            if (doc == null || doc.Modified || doc.ActiveTextEditor != null || doc.DelayedClose)
                throw new IOException("请结束编辑并保存所有 PDF 后再更新。");
        }
    }
}
internal sealed class UpdateDialog : Form
{
    internal sealed class DialogOwner : IWin32Window
    {
        public IntPtr Handle { get; set; }
    }
    readonly Plugin plugin;
    readonly Label status;
    readonly TextBox notes;
    readonly Button check, install;
    ReleaseInfo latest;
    bool running;
    int D(int value) { return (int)Math.Round(value * Font.Height / 17.0); }
    Button ButtonAt(string title, int x, Action action)
    {
        var b = new Button { Text = title, Bounds = new Rectangle(D(x), D(231), D(114), D(33)),
                             FlatStyle = FlatStyle.Flat };
        b.FlatAppearance.BorderColor = Color.FromArgb(176, 197, 207);
        b.Click += delegate
        {
            action();
        };
        Controls.Add(b);
        return b;
    }
    internal UpdateDialog(Plugin owner)
    {
        plugin = owner;
        Text = owner.Name + " · 检查更新";
        Font = new Font("Microsoft YaHei UI", 9);
        AutoScaleMode = AutoScaleMode.None;
        ShowInTaskbar = false;
        MaximizeBox = MinimizeBox = false;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        BackColor = Color.White;
        ForeColor = Color.FromArgb(24, 55, 75);
        ClientSize = new Size(D(390), D(279));
        StartPosition = FormStartPosition.CenterParent;
        Controls.Add(new Label { Text = owner.Name + "     当前版本  v" + UpdateService.VersionText,
                                 Bounds = new Rectangle(D(15), D(13), D(360), D(24)),
                                 Font = new Font(Font, FontStyle.Bold) });
        status = new Label { Bounds = new Rectangle(D(15), D(42), D(360), D(42)),
                             ForeColor = Color.FromArgb(0, 103, 110) };
        Controls.Add(status);
        notes = new TextBox { Bounds = new Rectangle(D(15), D(85), D(360), D(132)),
                              Multiline = true,
                              ReadOnly = true,
                              BackColor = Color.FromArgb(244, 248, 250),
                              ScrollBars = ScrollBars.Vertical,
                              BorderStyle = BorderStyle.FixedSingle };
        Controls.Add(notes);
        check = ButtonAt("检查更新", 15, Query);
        ButtonAt("GitHub 发布页", 138, delegate {
            try
            {
                Process.Start(UpdateService.Page);
            }
            catch
            {
                notes.Text = UpdateService.Page;
            }
        });
        install = ButtonAt("立即更新", 261, Install);
        install.Enabled = false;
    }
    void Run(Func<Action> work)
    {
        if (running)
            return;
        running = true;
        check.Enabled = install.Enabled = false;
        ThreadPool.QueueUserWorkItem(delegate {
            Action done;
            try
            {
                done = work();
            }
            catch (Exception e)
            {
                string message = e is IOException ? e.Message : "读取更新信息失败，请稍后重试。";
                done = delegate
                {
                    latest = null;
                    status.Text = message;
                };
            }
            try
            {
                BeginInvoke((Action)delegate {
                    if (IsDisposed || Disposing)
                        return;
                    running = false;
                    try
                    {
                        done();
                    }
                    catch (Exception e)
                    {
                        status.Text = e.Message;
                    }
                    if (!IsDisposed)
                    {
                        check.Enabled = true;
                        install.Enabled = latest != null && latest.Newer;
                    }
                });
            }
            catch (InvalidOperationException)
            {
            }
        });
    }
    internal void Query()
    {
        if (running)
            return;
        status.Text = "正在检查 GitHub 正式版本…";
        latest = null;
        notes.Clear();
        Run(delegate {
            var item = UpdateService.Check();
            return delegate
            {
                Display(item);
            };
        });
    }
    internal void Display(ReleaseInfo item)
    {
        latest = item;
        status.Text = (item.Newer ? "发现新版本  " : "当前无需更新。最新发布  ") + item.tag_name + "   ·   " +
                      Math.Ceiling(item.Zip.size / 1024.0) + " KB";
        notes.Text = (item.body ?? "暂无版本说明。").Replace("\r\n", "\n").Replace("\n", "\r\n");
        install.Enabled = item.Newer;
    }
    void Install()
    {
        if (running || latest == null || !latest.Newer)
            return;
        try
        {
            plugin.CheckSaved();
        }
        catch (Exception e)
        {
            status.Text = e.Message;
            return;
        }
        if (MessageBox.Show(this,
                            "更新到 " + latest.tag_name +
                                "？校验通过后将请求编辑器正常退出，备份插件并重新启动。请先结束当前工具操作。",
                            Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question,
                            MessageBoxDefaultButton.Button2) != DialogResult.OK)
            return;
        try
        {
            plugin.CheckSaved();
        }
        catch (Exception e)
        {
            status.Text = e.Message;
            return;
        }
        var item = latest;
        status.Text = "正在下载并校验 SHA-256，关闭此窗口可取消…";
        Run(delegate {
            string hash;
            byte[] zip = UpdateService.Download(item, out hash);
            return delegate
            {
                plugin.CheckSaved();
                Hide();
                try
                {
                    UpdateService.Install(zip, hash, plugin);
                    Close();
                }
                catch
                {
                    Show();
                    throw;
                }
            };
        });
    }
#if HOSTTEST
    protected override bool ShowWithoutActivation
    {
        get {
            return true;
        }
    }
    internal bool CanInstall
    {
        get {
            return install.Enabled;
        }
    }
#endif
}
}
