using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.IO;

namespace PipeSplit
{
    internal sealed class Palette : Form
    {
        readonly Color ink = Color.FromArgb(27, 49, 75), blue = Color.FromArgb(18, 94, 178);
        readonly Button[] buttons = new Button[7];
        readonly Label hint;
        readonly CheckBox keepInside;
        internal bool KeepInside { get { return keepInside.Checked; } }
        readonly Plugin plugin;
        int D(int value) { return (int)Math.Round(value * Font.Height / 17.0); }
        internal Palette(Plugin owner, IntPtr ownerHandle)
        {
            plugin = owner;
            AutoScaleMode = AutoScaleMode.None;
            Font = new Font("Microsoft YaHei UI", 9);
            Text = "管线分割";
            FormBorderStyle = FormBorderStyle.FixedToolWindow;
            ShowInTaskbar = false;
            BackColor = Color.White;
            ForeColor = ink;
            ClientSize = new Size(D(292), D(315));
            var versionLine = new Label {Text = "v" + UpdateService.VersionText, ForeColor = Color.DimGray,
                Bounds = new Rectangle(D(14),D(286),D(135),D(23)), TextAlign=ContentAlignment.MiddleLeft};
            var link = new LinkLabel {Text = "检查更新", LinkColor = Color.FromArgb(15,100,152),
                Bounds = new Rectangle(D(182),D(286),D(96),D(23)), TextAlign=ContentAlignment.MiddleRight};
            link.LinkClicked += delegate { owner.ShowUpdates(); };
            Controls.Add(versionLine); Controls.Add(link);
            string[] names = { "打断", "删除中段", "多边形", "矩形", "圆形", "取消分割", "撤销分割" };
            for (int i = 0; i < 7; i++)
            {
                int index = i;
                bool icon = i < 5;
                bool three = i >= 2 && i < 5;
                int w = three ? 86 : 133;
                var b = buttons[i] =
                    new Button { FlatStyle = FlatStyle.Flat,
                                 Cursor = Cursors.Hand,
                                 Text = names[i],
                                 Bounds = new Rectangle(D(10 + (three   ? i - 2
                                                                : i < 2 ? i
                                                                        : i - 5) *
                                                                   (w + 6)),
                                                        D(i < 2   ? 10
                                                          : three ? 78
                                                                  : 242),
                                                        D(w), D(icon ? 62 : 34)),
                                 TextAlign = icon ? ContentAlignment.BottomCenter : ContentAlignment.MiddleCenter,
                                 Padding = new Padding(0, 0, 0, icon ? D(4) : 0) };
                b.FlatAppearance.BorderColor = Color.FromArgb(213, 224, 239);
                if (icon)
                    b.Paint += delegate(object sender, PaintEventArgs e)
                    {
                        Draw(e.Graphics, b, index);
                    };
                b.Click += delegate
                {
                    plugin.Choose(index);
                };
                Controls.Add(b);
            }
            var setting = Path.Combine(Plugin.Data, "keep-inside.txt");
            keepInside = new CheckBox { Bounds = new Rectangle(D(12), D(145), D(268), D(28)),
                                        Text = "分割后保持选中框内新管段", Checked = true };
            try
            {
                if (File.Exists(setting))
                    keepInside.Checked = File.ReadAllText(setting).Trim() != "0";
            }
            catch (Exception ex)
            {
                Plugin.Log("Read keep-inside " + ex.GetType().Name);
            }
            keepInside.CheckedChanged += delegate
            {
                try
                {
                    Directory.CreateDirectory(Plugin.Data);
                    File.WriteAllText(setting, KeepInside ? "1" : "0");
                }
                catch (Exception ex)
                {
                    Plugin.Log("Save keep-inside " + ex.GetType().Name);
                }
            };
            Controls.Add(keepInside);
            hint = new Label { Bounds = new Rectangle(D(10), D(178), D(272), D(54)),
                               BackColor = Color.FromArgb(242, 247, 253), Padding = new Padding(D(8), 0, D(7), 0),
                               TextAlign = ContentAlignment.MiddleLeft };
            Controls.Add(hint);
            Status("先选批注可限定范围。未选择时，处理当前页与切线相交的批注。", -1);
            StartPosition = FormStartPosition.Manual;
            var area = Screen.FromHandle(ownerHandle).WorkingArea;
            Location = new Point(area.Right - Width - D(30), area.Top + D(125));
            try
            {
                var pos = File.ReadAllLines(Path.Combine(Plugin.Data, "position.txt"));
                var last = new Point(int.Parse(pos[0]), int.Parse(pos[1]));
                if (Screen.FromPoint(last).WorkingArea.Contains(new Rectangle(last, Size)))
                    Location = last;
            }
            catch (Exception)
            {
            }
            FormClosed += delegate
            {
                plugin.Cancel();
                try
                {
                    Directory.CreateDirectory(Plugin.Data);
                    File.WriteAllLines(Path.Combine(Plugin.Data, "position.txt"),
                                       new[] { Left.ToString(), Top.ToString() });
                }
                catch (Exception)
                {
                }
            };
            KeyPreview = true;
            KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Escape)
                {
                    e.Handled = true;
                    plugin.Choose(5);
                }
            };
        }
        void Draw(Graphics g, Button b, int index)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TranslateTransform(b.Width / 2, D(19));
            g.ScaleTransform(D(20) / 20f, D(20) / 20f);
            using (var pen = new Pen(b.BackColor == blue ? Color.White : blue, 1.8f)) using (
                var cut =
                    new Pen(b.BackColor == blue ? Color.FromArgb(126, 242, 218) : Color.FromArgb(214, 88, 30), 2f))
            {
                if (index < 2)
                {
                    int n = index == 0 ? 0 : 7;
                    g.DrawLine(pen, -24, 0, -n - 2, 0);
                    g.DrawLine(pen, n + 2, 0, 24, 0);
                    g.DrawLine(cut, -n + 4, -10, -n - 4, 10);
                    if (n > 0)
                        g.DrawLine(cut, n + 4, -10, n - 4, 10);
                }
                else
                {
                    if (index == 2)
                        g.DrawPolygon(pen, new[] { new Point(-14, -6), new Point(4, -12), new Point(15, 1),
                                                   new Point(5, 11), new Point(-12, 8) });
                    if (index == 3)
                        g.DrawRectangle(pen, -14, -10, 28, 20);
                    if (index == 4)
                        g.DrawEllipse(pen, -13, -11, 26, 22);
                    g.DrawLine(cut, -21, 4, 21, -4);
                }
            }
        }
        internal void Status(string message, int active)
        {
            hint.Text = message;
            keepInside.Enabled = active < 0;
            for (int i = 0; i < 5; i++)
            {
                buttons[i].BackColor = i == active ? blue : Color.FromArgb(249, 251, 254);
                buttons[i].ForeColor = i == active ? Color.White : ink;
            }
            buttons[5].Enabled = active >= 0;
            buttons[6].FlatAppearance.BorderColor = Color.FromArgb(196, 215, 237);
            buttons[6].ForeColor = blue;
        }
        internal void UndoEnabled(bool can) { buttons[6].Enabled = can; }
#if HOSTTEST
        protected override bool ShowWithoutActivation
        {
            get {
                return true;
            }
        }
        internal void Press(int index) { buttons[index].PerformClick(); }
        internal void SetKeepInside(bool value) { keepInside.Checked = value; }
#endif
    }
}
