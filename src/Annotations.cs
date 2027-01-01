using System;
using System.IO;
using System.Xml;
using System.Linq;
using System.Globalization;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using PDFXEdit;
using P = PDFXEdit.PXC_Point;

namespace PipeSplit
{
    internal static class Annotations
    {
        internal const string Title = "管线分割";
        internal static HashSet<uint> Selection(IPXV_Document doc)
        {
            var result = new HashSet<uint>();
            var sel = doc.ActiveSel as IPXV_AnnotSelection;
            if (sel != null)
                for (uint i = 0; i < sel.Items.Count; i++)
                    result.Add(sel.Items[i].PDFObject.ObjectNumber);
            return result;
        }
        static double Number(IPXS_PDFVariant a, uint i)
        {
            double value = a.Arr_GetDouble(i, double.NaN);
            if (!(Math.Abs(value) < 1e8))
                throw new InvalidDataException("无效坐标");
            return value;
        }
        static List<P> ReadPath(IPXS_PDFVariant a, string kind)
        {
            if (kind == "Square" || kind == "Circle")
            {
                var r = a.Dict_Get("Rect");
                var rd = a.Dict_Get("RD");
                if (r == null || r.Count != 4 || rd != null && rd.Count != 4)
                    throw new InvalidDataException("边框不完整");
                var x = Geometry.Point(Number(r, 0) + (rd == null ? 0 : Number(rd, 0)),
                                       Number(r, 1) + (rd == null ? 0 : Number(rd, 1)));
                var y = Geometry.Point(Number(r, 2) - (rd == null ? 0 : Number(rd, 2)),
                                       Number(r, 3) - (rd == null ? 0 : Number(rd, 3)));
                if (x.x >= y.x || x.y >= y.y)
                    throw new InvalidDataException("空轮廓");
                return Geometry.Box(x, y, kind == "Circle");
            }
            var v = a.Dict_Get(kind == "Line" ? "L" : "Vertices");
            if (v == null || v.Count < 4 || v.Count % 2 != 0 || v.Count > 100000 ||
                kind == "Line" && v.Count != 4 || kind == "Polygon" && v.Count < 6)
                throw new InvalidDataException("无效顶点");
            var path = new List<P>();
            for (uint i = 0; i < v.Count; i += 2)
                path.Add(Geometry.Point(Number(v, i), Number(v, i + 1)));
            if (kind == "Polygon" && Geometry.Distance(path.First(), path.Last()) > 1e-5)
                path.Add(path[0]);
            return path;
        }
        static IPXS_PDFVariant ArrayOf(IPXS_Inst px, IPXS_Document doc, IEnumerable<double> values)
        {
            var arr = px.NewVar_Array(0, doc, false);
            foreach (var v in values)
                arr.Arr_InsertDouble(v, uint.MaxValue, 8);
            return arr;
        }
        internal static string Rich(string source, string oldValue, string newValue)
        {
            var doc = new XmlDocument { XmlResolver = null, PreserveWhitespace = true };
            try
            {
                using (var reader = XmlReader.Create(new StringReader(source), new XmlReaderSettings {
                    DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 1048576
                })) doc.Load(reader);
            }
            catch (XmlException)
            {
                throw new InvalidDataException("富文本格式不支持");
            }
            var text = doc.SelectSingleNode("(//text()[normalize-space()!=''])[last()]");
            if (text == null || !text.Value.TrimEnd().EndsWith(oldValue, StringComparison.Ordinal))
                throw new InvalidDataException("富文本测量标签不一致");
            string line = text.Value.TrimEnd();
            text.Value =
                line.Substring(0, line.Length - oldValue.Length) + newValue + text.Value.Substring(line.Length);
            return doc.OuterXml;
        }
        static void Measure(IPXS_PDFVariant dict, double length)
        {
            var m = dict.Dict_Get("Measure");
            if (m == null)
            {
                if (dict.Dict_GetName("IT", "").EndsWith("Dimension", StringComparison.Ordinal))
                    throw new InvalidDataException("缺测量比例");
                return;
            }
            var units = m.Dict_Get("X");
            var dist = m.Dict_Get("D");
            if (m.Dict_GetName("Subtype", "RL") != "RL" || units == null || units.Count != 1 ||
                dist != null && (dist.Count != 1 || dist[0].Dict_GetDouble("C", 1) != 1 ||
                                 dist[0].Dict_GetString("U", "") != units[0].Dict_GetString("U", "")) ||
                m.Dict_Get("Y") != null)
                throw new InvalidDataException("不支持的测量单位");
            var unit = units[0];
            double scale = unit.Dict_GetDouble("C", 0);
            string suffix = unit.Dict_GetString("U", "").Trim();
            int precision = unit.Dict_GetInt("D", dist == null ? 100 : dist[0].Dict_GetInt("D", 100));
            if (scale <= 0 || suffix.Length == 0 || unit.Dict_GetName("F", "D") != "D" || precision < 1 ||
                precision > 100000000 || (dist != null && dist[0].Dict_GetName("F", "D") != "D"))
                throw new InvalidDataException("不支持的测量格式");
            int digits = (int)Math.Round(Math.Log10(precision));
            if (Math.Pow(10, digits) != precision)
                throw new InvalidDataException("分数精度");
            string before = dict.Dict_GetString("Contents", "");
            var match = Regex.Match(before, @"(?<![\d.,/+-])[-+]?\d+(?:[.,]\d+)?\s*" + Regex.Escape(suffix) +
                                                @"(?=\s*\z)");
            if (!match.Success)
                throw new InvalidDataException("无法确认测量标签");
            string value = (length * scale).ToString("F" + digits, CultureInfo.InvariantCulture);
            if (match.Value.Contains(","))
                value = value.Replace('.', ',');
            value += " " + suffix;
            dict.Dict_SetString("Contents", before.Substring(0, match.Index) + value +
                                                before.Substring(match.Index + match.Length));
            string rich = dict.Dict_GetString("RC", "");
            if (rich.Length > 0)
                dict.Dict_SetString("RC", Rich(rich, match.Value, value));
        }
        class Part
        {
            public PXC_Rect Rect;
            public IPXS_PDFVariant Dict;
            public bool Inside;
            public IPXC_Annotation Created;
        }
        static Part Make(IPXS_Inst px, IPXS_PDFVariant raw, string kind, List<P> path, bool closed, bool first,
                         bool last)
        {
            var doc = raw.Document;
            var dict = px.NewVar_Dict(doc, false);
            for (uint i = 0; i < raw.Count; i++)
            {
                string key = raw.Dict_GetKey(i);
                switch (key)
                {
                case "AP":
                case "P":
                case "Popup":
                case "NM":
                case "Rect":
                case "L":
                case "Vertices":
                case "LE":
                case "Subtype":
                    continue;
                case "IC":
                case "RD":
                case "BE":
                case "IT":
                    if (closed)
                        continue;
                    break;
                }
                dict.Dict_Set(key, raw.Dict_Get(key), key != "OC");
            }
            dict.Dict_SetName("Subtype", closed ? "PolyLine" : kind);
            dict.Dict_SetString("NM", "PipeSplit-" + Guid.NewGuid().ToString("N"));
            dict.Dict_Set(kind == "Line" ? "L" : "Vertices",
                          ArrayOf(px, doc, path.SelectMany(p => new[] { p.x, p.y })), false);
            var old = raw.Dict_Get("LE");
            if (!closed && old != null)
            {
                if (old.Count != 2)
                    throw new InvalidDataException("箭头不完整");
                var ends = px.NewVar_Array(0, doc, false);
                ends.Arr_InsertName(first ? old.Arr_GetName(0, "None") : "None", uint.MaxValue);
                ends.Arr_InsertName(last ? old.Arr_GetName(1, "None") : "None", uint.MaxValue);
                dict.Dict_Set("LE", ends, false);
            }
            Measure(dict, Geometry.Length(path));
            var bs = raw.Dict_Get("BS");
            double pad = bs == null ? 1 : Math.Max(1, bs.Dict_GetDouble("W", 1));
            var rect = new PXC_Rect { left = path.Min(p => p.x) - pad, right = path.Max(p => p.x) + pad,
                                      bottom = path.Min(p => p.y) - pad, top = path.Max(p => p.y) + pad };
            dict.Dict_Set("Rect", ArrayOf(px, doc, new[] { rect.left, rect.bottom, rect.right, rect.top }), false);
            return new Part { Dict = dict, Rect = rect };
        }
        internal static void Check(IPXV_Document doc)
        {
            if (doc == null || doc.DelayedClose || doc.ActiveTextEditor != null)
                throw new IOException("请先打开 PDF 并结束文本编辑。");
            var info = doc.CoreDoc.SrcInfo;
            if (info != null && File.Exists(info.ActualFileName) &&
                (File.GetAttributes(info.ActualFileName) & FileAttributes.ReadOnly) != 0)
                throw new IOException("文件只读，未修改。");
            foreach (var op in new[] { PXC_RequestOper.Perm_OperCreate, PXC_RequestOper.Perm_OperDelete,
                                       PXC_RequestOper.Perm_OperModify })
                if (doc.CoreDoc.RequestPermission(PXC_RequestObj.Perm_ObjAnnot, op, IntPtr.Zero) !=
                    PXC_PermStatus.Perm_ReqGranted)
                    throw new IOException("文档不允许编辑批注。");
        }
        internal static string Apply(IPXV_Inst app, IPXV_Document doc, uint pageIndex, HashSet<uint> selected,
                                     Mode mode, List<P> cutter, List<IPXC_Annotation> inside = null)
        {
            Check(doc);
            var px = (IPXS_Inst)app.GetExtension("PXS");
            var page = doc.CoreDoc.Pages[pageIndex];
            var view = doc.ActiveView.PagesView;
            var remove = new List<IPXC_Annotation>();
            var add = new List<Part>();
            int skipped = 0;
            string reason = "";
            long budget = 30000000;
            for (uint i = 0; i < page.GetAnnotsCount(); i++)
            {
                var annot = page.GetAnnot(i);
                var raw = annot.PDFObject;
                if (selected.Count > 0 && !selected.Contains(raw.ObjectNumber))
                    continue;
                string kind = raw.Dict_GetName("Subtype", "");
                bool closed = kind == "Square" || kind == "Circle" || kind == "Polygon";
                if (!closed && kind != "Line" && kind != "PolyLine")
                    continue;
                try
                {
                    var path = ReadPath(raw, kind);
                    budget -= (long)path.Count * cutter.Count;
                    if (budget < 0)
                        throw new IOException("范围过大，请先选择少量批注。");
                    var parts = Geometry.Split(path, closed, mode, cutter);
                    if (parts.Count == 0)
                        continue;
                    if ((annot.Flags & (1 | 2 | 32 | 64 | 128)) != 0 || !view.IsAnnotVisible(annot))
                        throw new InvalidDataException("锁定、只读或隐藏");
                    var replies = page.GetAnnotReplies(annot);
                    if (raw.Dict_Get("IRT") != null || raw.Dict_Get("RT") != null ||
                        replies != null && replies.Count > 0)
                        throw new InvalidDataException("有回复或分组");
                    var effect = raw.Dict_Get("BE");
                    if (closed && (raw.Dict_Get("Measure") != null || raw.Dict_GetDouble("Rotate", 0) % 360 != 0 ||
                                   effect != null && effect.Dict_GetName("S", "") == "C"))
                        throw new InvalidDataException("闭合测量、旋转或云线");
                    if (add.Count + parts.Count > 5000)
                        throw new IOException("分段过多，请分批处理。");
                    var group = new List<Part>();
                    for (int j = 0; j < parts.Count; j++)
                    {
                        var part = Make(px, raw, kind, parts[j], closed, j == 0, j == parts.Count - 1);
                        part.Inside = inside != null && Geometry.InsidePart(parts[j], cutter);
                        group.Add(part);
                    }
                    add.AddRange(group);
                    remove.Add(annot);
                }
                catch (InvalidDataException e)
                {
                    skipped++;
                    reason = e.Message;
                }
            }
            if (remove.Count != 0)
            {
                Commit(app, doc, page, add, remove);
                if (inside != null)
                    inside.AddRange(add.Where(part => part.Inside).Select(part => part.Created));
            }
            string summary = remove.Count == 0
                                 ? "没有可分割的交点。"
                                 : String.Format("已分割 {0} 条，保留 {1} 段。", remove.Count, add.Count);
            return skipped == 0 ? summary : summary + " 跳过 " + skipped + " 条（" + reason + "）。";
        }
        static IOperation Op(IPXV_Inst app, string name)
        {
            return app.CreateOp(app.Str2ID("op.annots." + name, false));
        }
#if HOSTTEST
        internal static bool FailBeforeDelete;
#endif
        static void Commit(IPXV_Inst app, IPXV_Document doc, IPXC_Page page, List<Part> parts,
                           List<IPXC_Annotation> remove)
        {
            var history = doc.OperationHistory;
            if (history.IsMacroStarted || history.LocksCount != 0)
                throw new IOException("请结束正在进行的编辑。");
            var add = Op(app, "addNew");
            var delete = Op(app, "delete");
            foreach (var a in remove)
                delete.Params.Root["Input"].Add(CabDataTypeID.dt_Invalid).v = a;
            var pending = new List<IPXC_Annotation>();
            uint before = page.GetAnnotsCount();
            bool complete = false;
            history.BeginMacro(Title, Title, Title);
            try
            {
                foreach (var part in parts)
                {
                    var a = page.InsertNewAnnotFromDict(part.Dict, ref part.Rect, page.GetAnnotsCount());
                    if (a == null)
                        throw new IOException("无法创建分段。");
                    pending.Add(a);
                    part.Created = a;
                    a.Data = a.Data; // regenerate appearance from the new path
                    add.Params.Root["Input"].Add(CabDataTypeID.dt_Invalid).v = a;
                }
                var preserve = new PreserveStyle(doc, remove, pending);
                add.Do(0);
                pending.Clear();
                history.AddNew(preserve, 0);
                preserve.Redo(0);
#if HOSTTEST
                if (FailBeforeDelete)
                    throw new IOException("test rollback");
#endif
                preserve.RestoreOriginals = true;
                delete.Do(0);
                if (page.GetAnnotsCount() != before + parts.Count - remove.Count ||
                    remove.Any(a => a.IndexOnPage >= 0))
                    throw new IOException("批注写入检查失败。");
                complete = true;
            }
            finally
            {
                try
                {
                    history.EndMacro(!complete);
                }
                finally
                {
                    // Insertion itself is outside history until addNew succeeds.
                    foreach (var a in pending)
                        if (a.IndexOnPage >= 0)
                            page.RemoveAnnots((uint)a.IndexOnPage, 1);
                }
            }
        }
    }
}
