using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using PDFXEdit;
using P = PDFXEdit.PXC_Point;

namespace PipeSplit
{
    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    public sealed class CutTool : IPXV_Tool, IPXV_PagesViewDrawCallback
    {
        readonly Plugin owner;
        internal Mode Kind;
        IPXV_PagesView view;
        uint page;
        readonly List<P> points = new List<P>();
        IUIX_Pen pen;
        bool pressed, registered, captured, hover;
        P cursor;
        internal CutTool(Plugin plugin)
        {
            owner = plugin;
            ID = owner.Instance.Str2ID("PipeSplit.CutTool", true);
        }
        public int ID { get; private set; }
        public string Name
        {
            get {
                return "管线分割";
            }
        }
        public string Description
        {
            get {
                return Name;
            }
        }
        public uint Features
        {
            get {
                return 0;
            }
        }
        public bool get_IsEnabled(IPXV_PagesView v) { return v != null && v.Doc != null; }
        public bool get_IsExclusive(IPXV_Document d) { return true; }
        public bool CanActivateForDocument(IPXV_Document d) { return d != null; }
        public bool get_IsGuidelinesAllowed(IPXV_PagesView v, ref tagPOINT p) { return false; }
        public void OnActivated(IPXV_Document d, uint flags) {}
        public void OnDeactivated(IPXV_Document d, uint flags) { owner.Deactivated(d); }
        public void OnFinalize() { Clear(); }
        internal void Start(IPXV_PagesView v, uint index)
        {
            view = v;
            page = index;
            var ui = (IUIX_Inst)owner.Instance.GetExtension("UIX");
            pen = ui.CreateNewPen();
            pen.Brush.Color0 = 0xFF106CFF;
            pen.Brush.Opacity = 0.95;
            pen.Width = Math.Max(2, v.Obj.Px96toPx(2));
            v.RegisterDrawCallback(PXV_PagesViewDrawStage.PXV_PagesViewDraw_Foreground, this, 0);
            registered = true;
            v.Obj.SetInputFocus(false);
            v.Cursor = (int)UIX_StdCursor.UIX_StdCursor_Cross;
        }
        void Release()
        {
            pressed = false;
            if (!captured)
                return;
            captured = false;
            if (view != null && view.Obj.HasMouseCapture)
                view.Obj.ReleaseMouse();
        }
        internal void Clear()
        {
            var v = view;
            try
            {
                Release();
            }
            catch (Exception ex)
            {
                Plugin.Log("Release " + ex.GetType().Name);
            }
            view = null;
            points.Clear();
            hover = false;
            if (!registered || v == null)
                return;
            registered = false;
            try
            {
                v.UnregisterDrawCallback(PXV_PagesViewDrawStage.PXV_PagesViewDraw_Foreground, this);
                v.Redraw();
            }
            catch (Exception ex)
            {
                Plugin.Log("Redraw " + ex.GetType().Name);
            }
        }
        public void OnProcessViewEvent(IPXV_PagesView v, IUIX_Event e)
        {
            if (view == null)
                return;
            try
            {
                int code = (int)e.Code;
                if (code == 0x204 || ((code == 0x100 || code == 0x104) && (e.Param1 & 65535) == 27))
                {
                    e.Handled = true;
                    owner.Choose(5);
                    return;
                }
                if (code == 0x100 && (e.Param1 & 65535) == 13 && Kind == Mode.Polygon)
                {
                    e.Handled = true;
                    ClosePolygon();
                    return;
                }
                if ((code == 0x215 || code == (int)UIX_EventCodes.e_MouseCaptureLost ||
                     code == (int)UIX_EventCodes.e_ScrollChanged) &&
                    pressed)
                {
                    owner.Choose(5);
                    return;
                }
                if (code < 0x200 || code > 0x203)
                    return;
                e.Handled = true;
                if (!owner.Matches(v.Doc) || !Object.ReferenceEquals(v, view))
                {
                    owner.Choose(5);
                    return;
                }
                v.Cursor = (int)UIX_StdCursor.UIX_StdCursor_Cross;
                Pointer(code, e.get_Pos());
            }
            catch (Exception ex)
            {
                owner.Error(ex);
            }
        }
        private void Pointer(int code, tagPOINT device)
        {
            var r = view.Layout.GetPageRect(page);
            if (device.x < r.left || device.x >= r.right || device.y < r.top || device.y >= r.bottom)
            {
                if (code == 0x202 && pressed)
                    owner.Choose(5);
                return;
            }
            cursor = view.Layout.DevicePointToPagePoint(page, ref device, true);
            hover = true;
            if (code == 0x200)
            {
                if (pressed || Kind == Mode.Polygon && points.Count > 0)
                    view.Redraw();
                return;
            }
            if (Kind == Mode.Polygon)
            {
                if (code == 0x203)
                {
                    ClosePolygon();
                    return;
                }
                if (code == 0x201 &&
                    (points.Count == 0 || Geometry.Distance(cursor, points[points.Count - 1]) > 1e-5))
                {
                    if (points.Count >= 4096)
                        throw new IOException("多边形顶点过多。");
                    points.Add(cursor);
                    view.Redraw();
                }
                return;
            }
            if (code == 0x201 && !pressed)
            {
                points.Add(cursor);
                pressed = true;

                view.Obj.CaptureMouse();
                captured = true;
            }
            else if (code == 0x202 && pressed)
            {
                Release();
                if (view == null)
                    return;
                var start = points[points.Count - 1];
                var screen = view.Layout.PagePointToDevicePoint(page, ref start, true);
                if (Math.Abs(screen.x - device.x) + Math.Abs(screen.y - device.y) < 3)
                {
                    points.RemoveAt(points.Count - 1);
                    view.Redraw();
                    return;
                }
                points.Add(cursor);
                if (Kind == Mode.Gap && points.Count == 2)
                {
                    owner.Say("已记录第一刀，请拖出第二条切线。\nEsc 或右键取消");
                    view.Redraw();
                    return;
                }
                var path = Kind == Mode.Rectangle || Kind == Mode.Ellipse
                               ? Geometry.Box(start, cursor, Kind == Mode.Ellipse)
                               : new List<P>(points);
                owner.Finish(view, path);
            }
        }
        void ClosePolygon()
        {
            if (points.Count < 3)
            {
                owner.Say("至少需要三个顶点。双击或回车完成。");
                return;
            }
            var path = new List<P>(points);
            path.Add(path[0]);
            owner.Finish(view, path);
        }
        public void OnDrawPagesView(IPXV_PagesView v, PXV_PagesViewDrawStage stage, IUIX_RenderContext ctx,
                                    IPXV_PagesLayoutRegions regions)
        {
            if (view == null || points.Count == 0 || stage != PXV_PagesViewDrawStage.PXV_PagesViewDraw_Foreground)
                return;
            try
            {
                var clip = v.Layout.GetPageRect(page);
                var path = new List<tagPOINT>();
                foreach (var p in points)
                {
                    P copy = p;
                    path.Add(v.Layout.PagePointToDevicePoint(page, ref copy, true));
                }
                if (pressed || Kind == Mode.Polygon && hover)
                    path.Add(v.Layout.PagePointToDevicePoint(page, ref cursor, true));
                if (Kind == Mode.Polygon && path.Count > 2)
                    path.Add(path[0]);
                if (Kind == Mode.Rectangle && path.Count == 2)
                {
                    var a = path[0];
                    var b = path[1];
                    path = new List<tagPOINT> { a, new tagPOINT { x = a.x, y = b.y }, b,
                                                new tagPOINT { x = b.x, y = a.y }, a };
                }
                if (Kind == Mode.Ellipse && path.Count == 2)
                {
                    var a = path[0];
                    var b = path[1];
                    path.Clear();
                    for (int i = 0; i <= 96; i++)
                    {
                        double angle = i * Math.PI / 48;
                        path.Add(
                            new tagPOINT { x = (int)Math.Round((a.x + b.x + (a.x - b.x) * Math.Cos(angle)) / 2),
                                           y = (int)Math.Round((a.y + b.y + (a.y - b.y) * Math.Sin(angle)) / 2) });
                    }
                }
                for (int i = 1; i < path.Count; i++)
                {
                    if (Kind == Mode.Gap && i == 2)
                        continue;
                    var x = path[i - 1];
                    var y = path[i];
                    ctx.DrawLine(ref x, ref y, pen, ref clip, 1);
                }
            }
            catch (Exception ex)
            {
                Plugin.Log("Preview " + ex.GetType().Name);
            }
        }
    }
}
