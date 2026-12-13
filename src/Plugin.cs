using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using PDFXEdit;

namespace PipeSplit
{
    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    public sealed partial class Plugin : IPXV_Plugin, IUIX_CmdHandler
    {
        internal IPXV_Inst Instance;
        IUIX_Cmd command;
        Timer timer;
        internal static readonly string Bin = Path.GetDirectoryName(typeof(Plugin).Assembly.Location);
        internal static readonly string Data = FindData();
        static string FindData()
        {
            var dir = Environment.GetEnvironmentVariable("PIPESPLIT_DATA_DIR");
            if (!string.IsNullOrEmpty(dir))
                return Path.GetFullPath(dir);
            var root = new DirectoryInfo(Bin);
            for (int i = 0; root != null && i < 5; i++, root = root.Parent)
                if (File.Exists(Path.Combine(root.FullName, "PDFXChangeEditorPlusPortable.exe")))
                    return Path.Combine(root.FullName, "Data", "PipeSplit");
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                "PipeSplit");
        }
        internal static void Log(string line)
        {
            try
            {
                var dir = Path.Combine(Data, "logs");
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "plugin.log"),
                                   DateTime.Now.ToString("s") + " " + line + Environment.NewLine);
            }
            catch
            {
            }
        }
        public static int Create(uint api, IntPtr reserved, IntPtr result)
        {
            if (result == IntPtr.Zero)
                return unchecked((int)0x80004003);
            Marshal.WriteIntPtr(result, Marshal.GetComInterfaceForObject(new Plugin(), typeof(IPXV_Plugin)));
            return 0;
        }
        public void Setup(PXV_Inst instance) { Instance = instance; }
        public Guid _GUID
        {
            get {
                return new Guid("665efb82-37e7-4f14-a620-e5af02e43dfa");
            }
        }
        public string Name
        {
            get {
                return "管线分割";
            }
        }
        public string Description
        {
            get {
                return "打断管线、删除中段和按形状分割批注";
            }
        }
        public string Publisher
        {
            get {
                return "weixi11";
            }
        }
        public string CopyrightInfo
        {
            get {
                return "weixi11";
            }
        }
        public string LegalInfo
        {
            get {
                return "";
            }
        }
        public string PresetsCollectionsNames
        {
            get {
                return "";
            }
        }
        public uint Features
        {
            get {
                return 0;
            }
        }
        public uint VendorID
        {
            get {
                return 0;
            }
        }
        public uint version
        {
            get {
                return (1U << 16) | 1U;
            }
        }
        public void ImportAdditionalData(IAFS_Name a, IAFS_Name b) {}
        public void ExportAdditionalData(IAFS_Name a, IAFS_Name b) {}
        public void ResetSettings(uint flags) {}
        public void ShowPrefsDlg(ulong parent) { ShowUpdates(); }
        public void RegisterExts()
        {
            var manager = ((IUIX_Inst)Instance.GetExtension("UIX")).get_CmdManager();
            command = manager.CreateNewCmd("cmd.pipeSplit.panel", Name, this, null, Name + " · Shift + 单击检查更新", 0);
            RegisterCapture();
        }
        public void FinalizeRegistering() {}
        public void Init()
        {
            timer = new Timer { Interval = 300 };
            timer.Tick += Tick;
            timer.Start();
            Log("Version " + UpdateService.VersionText + " Init OK");
        }
        internal IPXV_Document Current
        {
            get {
                var main = Instance.ActiveMainView;
                return main == null || main.ActiveDocView == null ? null : main.ActiveDocView.Doc;
            }
        }
        void Tick(object sender, EventArgs e)
        {
            try
            {
                for (uint i = 0; i < Instance.MainFrmCount; i++)
                {
                    var bar = Instance.get_MainFrm(i).View.CmdPaneTop.QABar;
                    if (bar != null && bar.FindFirstItemByCmdID(command.ID) == null)
                        bar.InsertItem(command, -1, 0, 0, 0);
                }
                OnTick();
#if HOSTTEST
                HostTest();
#endif
            }
            catch (Exception ex)
            {
                Log("Tick " + ex);
            }
        }
        public void Unload()
        {
            if (timer != null)
                timer.Dispose();
            Shutdown();
            if (updates != null) updates.Dispose();
            try
            {
                for (uint i = 0; i < Instance.MainFrmCount; i++)
                    Instance.get_MainFrm(i).View.CmdPaneTop.QABar.DeleteItemsByCmd(command, false, false);
            }
            catch
            {
            }
            Log("Unload");
        }
        public void OnNotify(int code, IUIX_Cmd cmd, IUIX_CmdItem item, IUIX_Obj owner, ulong parameter)
        {
            if (code == (int)UIX_CmdNotifyCodes.UIX_CmdNotify_Exec)
                try
                {
                    if ((Control.ModifierKeys & Keys.Shift) != 0) ShowUpdates(); else ShowPanel();
                }
                catch (Exception ex)
                {
                    Log(ex.GetType().Name);
                    MessageBox.Show("无法打开管线分割，请检查配置文件和目录权限。\n" + Data, "管线分割");
                }
        }
        public void OnCreateNewCtl(IUIX_Cmd cmd, IUIX_CmdBar bar, out IUIX_Obj control) { control = null; }
        public void OnGetCtlSizes(IUIX_CmdItem item, ref tagSIZE size, ref tagSIZE minimum, ref tagSIZE maximum) {}
        public void OnGetItemState(IUIX_Cmd cmd, IUIX_CmdItem item, IUIX_Obj owner, out int state) { state = 0; }
        public void OnGetItemSubMenu(IUIX_CmdItem item, out IUIX_CmdMenu menu) { menu = null; }
        public void OnDrawItemIcon(IUIX_RenderContext context, IUIX_CmdItem item, ref tagRECT iconRect,
                                   ref tagRECT clipRect)
        {
        }
        partial void ShowPanel();
        partial void RegisterCapture();
        partial void OnTick();
        partial void Shutdown();
    }
}
