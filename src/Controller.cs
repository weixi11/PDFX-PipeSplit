using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;
using PDFXEdit;

namespace PipeSplit
{
    public sealed partial class Plugin
    {
        Palette panel;
        CutTool tool;
        IPXV_Document active;
        HashSet<uint> selected;
        uint page;
        int previous;
        DateTime expires;
        bool busy;
        sealed class Window : IWin32Window
        {
            public IntPtr Handle { get; set; }
        }
        partial void ShowPanel()
        {
            var handle = (IntPtr)(long)Instance.ActiveMainFrmWndHandle;
            if (panel == null || panel.IsDisposed)
                panel = new Palette(this, handle);
            if (panel.Visible)
                panel.Activate();
            else
                panel.Show(new Window { Handle = handle });
            panel.UndoEnabled(CanUndo());
        }
        partial void RegisterCapture()
        {
            tool = new CutTool(this);
            Instance.RegisterTool(tool);
        }
        partial void Shutdown()
        {
            Cancel();
            if (panel != null)
                panel.Dispose();
        }
        partial void OnTick()
        {
            if (busy)
                return;
            if (active != null && (DateTime.UtcNow >= expires || !Matches(Current)))
            {
                Cancel();
                Say("已取消。请在当前页重新选择工具。");
            }
            if (panel != null && panel.Visible)
                panel.UndoEnabled(CanUndo());
        }
        bool CanUndo()
        {
            var d = Current;
            if (d == null || active != null)
                return false;
            var h = d.OperationHistory;
            return h.CanUndo && h.Current >= 0 && h[(uint)h.Current].Title == Annotations.Title;
        }
        internal void Say(string message)
        {
            if (panel != null && !panel.IsDisposed)
                panel.Status(message, active == null ? -1 : (int)tool.Kind);
        }
        internal bool Matches(IPXV_Document doc)
        {
            return active != null && doc != null && !doc.DelayedClose && doc.ID == active.ID &&
                   doc.ActiveView.PagesView.Layout.CurrentPage == page && doc.ActiveTool != null &&
                   doc.ActiveTool.ID == tool.ID;
        }
        internal void Deactivated(IPXV_Document d)
        {
            if (active == null || active.ID != d.ID)
                return;
            active = null;
            tool.Clear();
            Say("已取消分割。");
        }
        internal void Cancel()
        {
            var d = active;
            active = null;
            if (tool != null)
                tool.Clear();
            try
            {
                if (d != null && !d.DelayedClose && d.ActiveTool != null && d.ActiveTool.ID == tool.ID)
                    d.ActivateTool(previous);
            }
            catch (Exception ex)
            {
                Log("Restore " + ex.GetType().Name);
            }
        }
        internal void Choose(int index)
        {
            if (busy)
                return;
            try
            {
                Cancel();
                if (index == 5)
                {
                    Say("已取消分割。");
                    return;
                }
                var doc = Current;
                Annotations.Check(doc);
                if (index == 6)
                {
                    if (CanUndo())
                    {
                        doc.OperationHistory.Undo(1, 0);
                        Say("已撤销上次分割。");
                    }
                    else
                        Say("当前最近一次操作不是分割。请使用编辑器的撤销记录。");
                    return;
                }
                selected = Annotations.Selection(doc);
                page = doc.ActiveView.PagesView.Layout.CurrentPage;
                previous = doc.ActiveTool == null ? Instance.Str2ID("tool.hand", false) : doc.ActiveTool.ID;
                active = doc;
                expires = DateTime.UtcNow.AddSeconds(90);
                tool.Kind = (Mode)index;
                doc.ActivateTool(tool.ID);
                if (!Matches(doc))
                    throw new IOException("请先结束当前工具。");
                tool.Start(doc.ActiveView.PagesView, page);
                string[] tips = { "拖一条短线穿过管线。", "拖出第一条切线，再画第二条。",
                                  "逐点单击，双击或回车闭合。", "拖出矩形，沿边框分割。",
                                  "拖出圆或椭圆，沿轮廓分割。" };
                Say((selected.Count == 0 ? "当前页" : "已选 " + selected.Count + " 条") + "  ·  " + tips[index] +
                    "\nEsc 或右键取消");
            }
            catch (Exception e)
            {
                Error(e);
            }
        }
        internal void Error(Exception e)
        {
            Log("Action " + e.GetType().Name + " " + e.HResult);
            Cancel();
            Say(e is IOException ? e.Message : "操作未完成，请检查文档权限和批注状态。");
        }
        void SelectParts(IPXV_Document doc, List<IPXC_Annotation> parts)
        {
            int edit = Instance.Str2ID("tool.editAnnots", false);
            if (edit != 0 && Instance.GetTool(edit) != null)
                doc.ActivateTool(edit);
            int id = Instance.Str2ID("selection.annots", false);
            var sel = doc.ActiveSel as IPXV_AnnotSelection ??
                      (IPXV_AnnotSelection)(doc.GetSel(id) ?? doc.CreateStdSel((uint)id));
            sel.Items.Clear();
            foreach (var part in parts)
                sel.Items.Insert(part, sel.Items.Count);
            doc.ActiveSel = sel;
            doc.FireSelChangedEvent(id);
            sel.Show(true, false);
            sel.Redraw();
            var actual = doc.ActiveSel as IPXV_AnnotSelection;
            if (actual == null || actual.Items.Count != parts.Count)
                throw new IOException("选区不完整。");
        }
        internal void Finish(IPXV_PagesView view, List<PXC_Point> path)
        {
            if (busy)
                return;
            busy = true;
            try
            {
                if (!Matches(Current) || !Matches(view.Doc) || DateTime.UtcNow >= expires)
                    throw new IOException("文档或页码已变化，已取消。");
                var doc = active;
                var mode = tool.Kind;
                Cancel();
                if (Current == null || Current.ID != doc.ID || doc.ActiveView.PagesView.Layout.CurrentPage != page)
                    throw new IOException("已切换页面，取消分割。");
                bool shape = mode == Mode.Polygon || mode == Mode.Rectangle || mode == Mode.Ellipse;
                var inside = shape && panel.KeepInside ? new List<IPXC_Annotation>() : null;
                string message = Annotations.Apply(Instance, doc, page, selected, mode, path, inside);
                // Selection is a view change after the undo macro has committed.
                if (inside != null && inside.Count > 0)
                {
                    try
                    {
                        if (Current == null || Current.ID != doc.ID || doc.DelayedClose ||
                            doc.ActiveView.PagesView.Layout.CurrentPage != page)
                            throw new IOException("页面已切换。");
                        SelectParts(doc, inside);
                        message = "已选中框内 " + inside.Count + " 段。" + message;
                    }
                    catch (Exception ex)
                    {
                        Log("Select parts " + ex.GetType().Name + " " + ex.HResult);
                        message = "分割已完成，未能选中全部框内段。" + message;
                    }
                }
                Say(message);
            }
            catch (Exception e)
            {
                Error(e);
            }
            finally
            {
                busy = false;
            }
        }
    }
}
