using System;
using System.IO;
using System.Collections.Generic;
using PDFXEdit;
using P = PDFXEdit.PXC_Point;
namespace PipeSplit
{
    public sealed partial class Plugin
    {
        bool tested;
        int ticks;
        void HostTest()
        {
            var expected = Environment.GetEnvironmentVariable("PIPESPLIT_FIXTURE");
            if (tested || ++ticks < 5 || Current == null || String.IsNullOrEmpty(expected) ||
                !String.Equals(Current.CoreDoc.SrcInfo.ActualFileName, expected,
                               StringComparison.OrdinalIgnoreCase) ||
                Current.CoreDoc.Pages[0].GetAnnot(0).Name != "pipe-0")
                return;
            tested = true;
            var d = Current;
            try
            {
                Run(d);
                Log("END OK");
            }
            catch (Exception ex)
            {
                Log("FAILED " + ex);
            }
            finally
            {
                d.Modified = false;
            }
        }
        void Assert(bool ok, string text)
        {
            if (!ok)
                throw new Exception(text);
            Log("PASS " + text);
        }
        void Run(IPXV_Document d)
        {
            bool wasModified = d.Modified;
            try
            {
                d.Modified = true;
                bool blocked = false;
                try { CheckSaved(); } catch (System.IO.IOException) { blocked = true; }
                Assert(blocked, "update refuses unsaved PDF");
            }
            finally { d.Modified = wasModified; }
            CheckSaved();
            using (var popup = new UpdateDialog(this))
            {
                popup.Show();
                string current = "v" + UpdateService.VersionText;
                popup.Display(new ReleaseInfo {tag_name=current,body="已安装当前版本",assets=new[] {
                    new ReleaseInfo.Asset {name=UpdatePackage.Id+"-"+current+"-x64.zip",size=53660}}});
                Assert(!popup.CanInstall, "no downgrade");
                popup.Display(new ReleaseInfo {tag_name="v1.0.3",body="测试版本说明",assets=new[] {
                    new ReleaseInfo.Asset {name=UpdatePackage.Id+"-v1.0.3-x64.zip",size=53660}}});
                Assert(popup.CanInstall,"new release enables update");
                using(var bmp=new System.Drawing.Bitmap(popup.Width,popup.Height))
                {
                    popup.DrawToBitmap(bmp,new System.Drawing.Rectangle(0,0,bmp.Width,bmp.Height));
                    bmp.Save(System.IO.Path.Combine(Data,"update.png"),System.Drawing.Imaging.ImageFormat.Png);
                }
                popup.Close();
            }
            var p = d.CoreDoc.Pages[0];
            var h = d.OperationHistory;
            Assert(Instance.get_MainFrm(0).View.CmdPaneTop.QABar.FindFirstItemByCmdID(command.ID) != null,
                   "toolbar");
            var cut = new List<P> { Geometry.Point(300, 50), Geometry.Point(300, 270) };
            var all = new HashSet<uint>();
            Log(Annotations.Apply(Instance, d, 0, all, Mode.Cut, cut));

            Assert(p.GetAnnotsCount() == 8 && h.CanUndo, "batch and lock");
            var file = Path.Combine(Data, "saved.pdf");
            d.CoreDoc.WriteToFile(file, null, 0);
            var core = (IPXC_Inst)Instance.GetExtension("PXC");
            var reopened = core.OpenDocumentFromFile(file, null, null, 0, 0);
            try
            {
                Assert(reopened.Pages[0].GetAnnotsCount() == 8, "saved and reopened");
            }
            finally
            {
                reopened.Close();
            }
            h.Undo(1, 0);
            Assert(p.GetAnnotsCount() == 6 && p.GetAnnot(0).Name == "pipe-0", "undo");
            Assert(p.GetAnnot(0).PDFObject.Dict_Get("BS").Dict_GetDouble("W", 0) == 2, "undo width");
            h.Redo(1, 0);
            Assert(p.GetAnnotsCount() == 8, "redo");
            Assert(p.GetAnnot(7).PDFObject.Dict_Get("BS").Dict_GetDouble("W", 0) == 2, "redo width");
            h.Undo(1, 0);
            Annotations.FailBeforeDelete = true;
            var failedParts = new List<IPXC_Annotation>();
            try
            {
                Annotations.Apply(Instance, d, 0, all, Mode.Rectangle,
                                  Geometry.Box(Geometry.Point(160, 70), Geometry.Point(420, 240), false), failedParts);
                throw new Exception("rollback not hit");
            }
            catch (IOException ex)
            {
                Assert(ex.Message == "test rollback" && p.GetAnnotsCount() == 6 && failedParts.Count == 0,
                       "rollback exposes no new selection");
            }
            finally
            {
                Annotations.FailBeforeDelete = false;
            }
            Log(Annotations.Apply(Instance, d, 0, all, Mode.Cut,
                                  new List<P> { Geometry.Point(40, 350), Geometry.Point(570, 350) }));
            Assert(p.GetAnnotsCount() == 9, "closed shapes");
            d.CoreDoc.WriteToFile(Path.Combine(Data, "closed.pdf"), null, 0);
            h.Undo(1, 0);
            Assert(p.GetAnnotsCount() == 6, "closed undo");

            ShowPanel();
            Assert(panel.KeepInside, "keep inside defaults on");
            using (var bitmap = new System.Drawing.Bitmap(panel.Width, panel.Height))
            {
                panel.DrawToBitmap(bitmap, new System.Drawing.Rectangle(0, 0, panel.Width, panel.Height));
                bitmap.Save(Path.Combine(Data, "panel.png"), System.Drawing.Imaging.ImageFormat.Png);
            }
            var selId = Instance.Str2ID("selection.annots", false);
            var sel = (IPXV_AnnotSelection)(d.GetSel(selId) ?? d.CreateStdSel((uint)selId));
            sel.Items.Clear();
            sel.Items.Insert(p.GetAnnot(0), 0);
            d.ActiveSel = sel;
            var v = d.ActiveView.PagesView;
            v.SetZoom(PXV_ZoomMode.PXV_ZoomMode_FitPage, 100, false);
            Action<int, double, double> pointer = (code, x, y) =>
            {
                var pt = Geometry.Point(x, y);
                var win = v.Layout.PagePointToDevicePoint(0, ref pt, true);
                var evt = new UIX_RawEvent { nCode = code, pt = win, nParam1 = code == 514 ? 0UL : 1UL,
                                             nParam2 = (uint)((win.y << 16) | (win.x & 65535)) };
                v.Obj.SendRawEvent(ref evt);
            };
            for (int i = 0; i < 5; i++)
            {
                sel.Items.Clear();
                sel.Items.Insert(p.GetAnnot(0), 0);
                d.ActiveSel = sel;
                panel.Press(i);
                Assert(Matches(d) && selected.Count == 1, "start " + i);
                if (i <= 1)
                {
                    pointer(513, 200, 70);
                    pointer(512, 200, 240);
                    pointer(514, 200, 240);
                    if (i == 1)
                    {
                        Assert(p.GetAnnotsCount() == 6 && Matches(d), "first stroke");
                        pointer(513, 320, 70);
                        pointer(514, 320, 240);
                    }
                }
                else if (i == 2)
                {
                    pointer(513, 175, 70);
                    pointer(513, 400, 70);
                    pointer(513, 400, 245);
                    pointer(513, 175, 245);
                    pointer(515, 175, 245);
                    pointer(514, 175, 245);
                }
                else
                {
                    pointer(513, 160, 70);
                    pointer(512, 420, 240);
                    pointer(514, 420, 240);
                }
                Assert(active == null && p.GetAnnotsCount() == (i < 2 ? 7 : 8) && CanUndo(), "selected cut " + i + " count=" + p.GetAnnotsCount() + " active=" + (active!=null) + " undo=" + CanUndo());
                if (i >= 2)
                {
                    var result = d.ActiveSel as IPXV_AnnotSelection;
                    Assert(result != null && result.Items.Count == 1 && result.Items.Find(p.GetAnnot(6)) >= 0 &&
                           d.ActiveTool.ID == Instance.Str2ID("tool.editAnnots", false), "native middle only " + i);
                }
                OnTick();
                panel.Press(6);
                Assert(p.GetAnnotsCount() == 6 && !CanUndo(), "undo button " + i);
            }
            sel.Items.Clear();
            d.ActiveSel = sel;
            panel.Press(3);
            pointer(513, 420, 240);
            pointer(514, 160, 70);
            var batch = d.ActiveSel as IPXV_AnnotSelection;
            Assert(p.GetAnnotsCount() == 10 && batch != null && batch.Items.Count == 2 &&
                   batch.Items.Find(p.GetAnnot(5)) >= 0 && batch.Items.Find(p.GetAnnot(8)) >= 0,
                   "reverse box selects line and measurement interiors only");
            OnTick();
            panel.Press(6);
            Assert(p.GetAnnotsCount() == 6 && !CanUndo(), "one undo for selected batch");
            sel.Items.Clear();
            d.ActiveSel = sel;
            panel.Press(2);
            pointer(513, 180, 70);
            pointer(513, 580, 70);
            pointer(513, 580, 245);
            pointer(513, 130, 245);
            var enter = new UIX_RawEvent { nCode = 0x100, nParam1 = 13 };
            v.Obj.SendRawEvent(ref enter);
            var ends = d.ActiveSel as IPXV_AnnotSelection;
            Assert(p.GetAnnotsCount() == 8 && ends != null && ends.Items.Count == 2 &&
                   ends.Items.Find(p.GetAnnot(5)) >= 0 && ends.Items.Find(p.GetAnnot(7)) >= 0,
                   "enter polygon selects only two new ends");
            h.Undo(1, 0);
            panel.SetKeepInside(false);
            panel.Close();
            ShowPanel();
            Assert(!panel.KeepInside, "keep inside off survives reopen");
            d.ActivateTool(Instance.Str2ID("tool.hand", false));
            sel.Items.Clear();
            d.ActiveSel = sel;
            panel.Press(3);
            pointer(513, 160, 70);
            pointer(514, 420, 240);
            Assert(p.GetAnnotsCount() == 10 && Annotations.Selection(d).Count == 0 &&
                   d.ActiveTool.ID == Instance.Str2ID("tool.hand", false), "off restores prior tool");
            h.Undo(1, 0);
            panel.Press(1);
            pointer(513, 200, 70);
            pointer(514, 200, 240);
            panel.Press(5);
            Assert(p.GetAnnotsCount() == 6 && active == null, "cancel gap");
            panel.Press(2);
            expires = DateTime.UtcNow.AddSeconds(-1);
            OnTick();
            Assert(active == null, "timeout");
            panel.Press(0);
            pointer(513, 300, 70);
            pointer(516, 300, 120);
            Assert(p.GetAnnotsCount() == 6 && active == null, "right click cancel");
            panel.Press(0);
            var escape = new UIX_RawEvent { nCode = 0x100, nParam1 = 27 };
            v.Obj.SendRawEvent(ref escape);
            Assert(p.GetAnnotsCount() == 6 && active == null, "escape");
            Annotations.Apply(Instance, d, 0, all, Mode.Cut, cut);
            Annotations.Apply(Instance, d, 0, all, Mode.Cut,
                              new List<P> { Geometry.Point(120, 80), Geometry.Point(120, 215) });
            Assert(p.GetAnnotsCount() == 10, "repeat");
            OnTick();
            panel.Press(6);
            OnTick();
            panel.Press(6);
            Assert(p.GetAnnotsCount() == 6, "consecutive undo");
            panel.Close();
        }
    }
}
