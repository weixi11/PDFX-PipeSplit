using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using PDFXEdit;

namespace PipeSplit
{
    // Insert/delete notifications can run automatic styling commands in other plugins.
    // Within the macro this item runs just after the host has reinserted each set.
    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    public sealed class PreserveStyle : IOperationHistoryItem
    {
        readonly IPXV_Document doc;
        sealed class Snapshot
        {
            internal readonly IPXC_Annotation Mark;
            internal readonly IPXC_AnnotData Data;
            internal Snapshot(IPXC_Annotation a)
            {
                Mark = a;
                Data = a.Data;
            }
        }
        readonly List<Snapshot> sources, parts;
        internal PreserveStyle(IPXV_Document d, List<IPXC_Annotation> originals, List<IPXC_Annotation> added)
        {
            doc = d;
            sources = originals.ConvertAll(a => new Snapshot(a));
            parts = added.ConvertAll(a => new Snapshot(a));
        }
        public string Title
        {
            get {
                return Annotations.Title;
            }
        }
        public string UndoTitle
        {
            get {
                return Title;
            }
        }
        public string RedoTitle
        {
            get {
                return Title;
            }
        }
        public ulong UsedMemSize
        {
            get {
                return (ulong)(sources.Count + parts.Count) * 2048;
            }
        }
        public void OnNewUILang() {}
        public void MergeWith(IOperationHistoryItem other)
        {
            throw new COMException("Separate edits", unchecked((int)0x80004001));
        }
        public void Redo(int flags) { Restore(parts); }
        internal bool RestoreOriginals;
        public void Undo(int flags)
        {
            if (RestoreOriginals)
                Restore(sources);
        }
        void Restore(List<Snapshot> entries)
        {
            foreach (var entry in entries)
            {
                var a = entry.Mark;
                if (a.IndexOnPage < 0)
                    continue;
                a.Data = entry.Data;
                doc.FireAnnotChangedEvent(a);
                doc.InvalidateAnnot(a, 0, null);
            }
        }
    }
}
