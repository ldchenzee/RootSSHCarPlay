using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Management;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RootSSHCarPlay
{
    public class NetAdapterInfo
    {
        public string Name = "";
        public string Description = "";
        public string IP = "";
        public string Mac = "";
        public int Pref = 10;

        public override string ToString()
        {
            string n = Name ?? "";
            if (n.Length > 24) n = n.Substring(0, 24) + "...";
            return string.Format("{0} | {1} | {2}", n, IP, Mac);
        }

        public static string NormalizeMac(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string s = raw.Replace("-", ":").ToLowerInvariant();
            if (s.Length == 12) s = s.Substring(0, 2) + ":" + s.Substring(2, 2) + ":" + s.Substring(4, 2) + ":" + s.Substring(6, 2) + ":" + s.Substring(8, 2) + ":" + s.Substring(10, 2);
            return s;
        }

        static bool LooksVirtualAdapter(string name, string desc)
        {
            string s = ((name ?? "") + " " + (desc ?? "")).ToLowerInvariant();
            string[] keys = new string[] {
                "virtual", "vmware", "hyper-v", "vethernet", "virtualbox", "vbox", "host-only",
                "tap-windows", "tap adapter", "openvpn", "wireguard", "tailscale", "zerotier",
                "clash", "mihomo", "sing-box", "wintun", "npcap", "loopback", "pseudo",
                "bluetooth", "anyconnect", "sangfor", "easyconnect", "tunnel", "vpn",
                "虚拟", "蓝牙", "深信服"
            };
            foreach (string k in keys) if (s.IndexOf(k, StringComparison.Ordinal) >= 0) return true;
            return false;
        }

        public static List<NetAdapterInfo> GetActiveAdapters()
        {
            List<NetAdapterInfo> all = new List<NetAdapterInfo>();
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback || ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    string mac = FormatMac(ni.GetPhysicalAddress().GetAddressBytes());
                    if (string.IsNullOrEmpty(mac)) continue;
                    IPInterfaceProperties props = ni.GetIPProperties();
                    List<string> gateways = new List<string>();
                    try
                    {
                        foreach (GatewayIPAddressInformation g in props.GatewayAddresses)
                        {
                            if (g.Address != null && g.Address.AddressFamily == AddressFamily.InterNetwork) gateways.Add(g.Address.ToString());
                        }
                    }
                    catch { }
                    foreach (UnicastIPAddressInformation ua in props.UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        string ip = ua.Address.ToString();
                        if (ip.StartsWith("127.") || ip.StartsWith("169.254.")) continue;
                        NetAdapterInfo info = new NetAdapterInfo();
                        info.Name = ni.Name;
                        info.Description = ni.Description;
                        info.IP = ip;
                        info.Mac = mac;
                        int pref = 10;
                        bool hasGw = gateways.Count > 0;
                        if (ip.StartsWith("192.168.0.") || gateways.Contains("192.168.0.1")) pref = 0;
                        else if (ip.StartsWith("192.168.137.")) pref = 1;
                        else if (hasGw && ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211) pref = 2;
                        else if (hasGw && ni.NetworkInterfaceType == NetworkInterfaceType.Ethernet) pref = 3;
                        else if (ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211) pref = 4;
                        else if (ni.NetworkInterfaceType == NetworkInterfaceType.Ethernet) pref = 5;
                        info.Pref = pref;
                        all.Add(info);
                    }
                }
            }
            catch { }
            List<NetAdapterInfo> usable = all.Where(x => !LooksVirtualAdapter(x.Name, x.Description)).ToList();
            if (usable.Count == 0) usable = all;
            return usable.OrderBy(x => x.Pref).ThenBy(x => x.Name).ToList();
        }

        static string FormatMac(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0) return "";
            return string.Join(":", bytes.Select(b => b.ToString("x2")).ToArray());
        }
    }

    public class DiskInfo
    {
        public int Index;
        public string Model = "";
        public ulong Size;
        public bool SizeExact;
        public uint BytesPerSector = 512;
        public string Interface = "";

        public double SizeGB { get { return Size / 1073741824.0; } }
        public long TotalSectors { get { return BytesPerSector == 0 ? 0 : (long)(Size / BytesPerSector); } }

        // Win32_DiskDrive 的 Size 可能按 CHS 柱面取整，必须用 IOCTL 取物理盘精确字节数
        public static ulong ResolveSize(ulong wmiSize, long exactLength)
        {
            return exactLength > 0 ? (ulong)exactLength : wmiSize;
        }

        public void RefreshExactSize()
        {
            long exact = RawDisk.GetDiskLength(Index);
            SizeExact = exact > 0;
            Size = ResolveSize(Size, exact);
        }

        public override string ToString()
        {
            string m = Model ?? "";
            if (m.Length > 34) m = m.Substring(0, 34) + "...";
            return string.Format("PhysicalDrive{0} | {1} | {2:F1} GB | {3} B/扇区", Index, m, SizeGB, BytesPerSector);
        }

        public static int GetSystemDiskIndex()
        {
            try
            {
                string sysDrive = Path.GetPathRoot(Environment.SystemDirectory).TrimEnd('\\');
                string q1 = string.Format("ASSOCIATORS OF {{Win32_LogicalDisk.DeviceID=\"{0}\"}} WHERE AssocClass=Win32_LogicalDiskToPartition", sysDrive);
                foreach (ManagementObject part in new ManagementObjectSearcher(q1).Get())
                {
                    string partId = Convert.ToString(part["DeviceID"]);
                    string q2 = string.Format("ASSOCIATORS OF {{Win32_DiskPartition.DeviceID=\"{0}\"}} WHERE AssocClass=Win32_DiskDriveToDiskPartition", partId.Replace("\\", "\\\\"));
                    foreach (ManagementObject drv in new ManagementObjectSearcher(q2).Get())
                        return Convert.ToInt32(drv["Index"]);
                }
            }
            catch { }
            return -1;
        }

        public static List<DiskInfo> GetUsbDisks(out bool skippedSystem)
        {
            skippedSystem = false;
            List<DiskInfo> list = new List<DiskInfo>();
            int sysIdx = GetSystemDiskIndex();
            using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(
                "SELECT Index,Model,Size,BytesPerSector,InterfaceType FROM Win32_DiskDrive"))
            {
                foreach (ManagementObject d in searcher.Get())
                {
                    string iface = Convert.ToString(d["InterfaceType"]);
                    if (!string.Equals(iface, "USB", StringComparison.OrdinalIgnoreCase)) continue;
                    DiskInfo di = new DiskInfo();
                    di.Index = Convert.ToInt32(d["Index"]);
                    di.Model = Convert.ToString(d["Model"]);
                    if (di.Model == null) di.Model = "";
                    object sz = d["Size"];
                    if (sz == null) continue;
                    di.Size = Convert.ToUInt64(sz);
                    object bps = d["BytesPerSector"];
                    di.BytesPerSector = bps == null ? 512u : Convert.ToUInt32(bps);
                    di.Interface = iface;
                    if (di.Index == sysIdx || (sysIdx < 0 && di.Index == 0))
                    {
                        skippedSystem = true;
                        continue;
                    }
                    di.RefreshExactSize();
                    list.Add(di);
                }
            }
            return list.OrderBy(x => x.Index).ToList();
        }
    }

    public static class RawDisk
    {
        const uint GENERIC_READ = 0x80000000;
        const uint GENERIC_WRITE = 0x40000000;
        const uint FILE_SHARE_READ = 0x00000001;
        const uint FILE_SHARE_WRITE = 0x00000002;
        const uint OPEN_EXISTING = 3;
        const uint FILE_FLAG_WRITE_THROUGH = 0x80000000;

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern IntPtr CreateFileW(string lpFileName, uint dwDesiredAccess, uint dwShareMode,
            IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool ReadFile(IntPtr hFile, byte[] lpBuffer, uint nNumberOfBytesToRead,
            out uint lpNumberOfBytesRead, IntPtr lpOverlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool WriteFile(IntPtr hFile, byte[] lpBuffer, uint nNumberOfBytesToWrite,
            out uint lpNumberOfBytesWritten, IntPtr lpOverlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool SetFilePointerEx(IntPtr hFile, long liDistanceToMove,
            out long lpNewFilePointer, uint dwMoveMethod);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool FlushFileBuffers(IntPtr hFile);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool CloseHandle(IntPtr hObject);

        [StructLayout(LayoutKind.Sequential)]
        struct GetLengthInformation { public long Length; }

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool DeviceIoControl(IntPtr hDevice, uint dwIoControlCode,
            IntPtr lpInBuffer, uint nInBufferSize, out GetLengthInformation lpOutBuffer,
            uint nOutBufferSize, out uint lpBytesReturned, IntPtr lpOverlapped);

        const uint IOCTL_DISK_GET_LENGTH_INFO = 0x0007405C;

        static readonly IntPtr INVALID_HANDLE_VALUE = new IntPtr(-1);

        static IntPtr OpenDisk(int diskIndex)
        {
            string path = @"\\.\PhysicalDrive" + diskIndex;
            IntPtr h = CreateFileW(path, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE,
                IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_WRITE_THROUGH, IntPtr.Zero);
            if (h == INVALID_HANDLE_VALUE)
                throw new IOException("无法打开 PhysicalDrive" + diskIndex + "，Win32 错误 " + Marshal.GetLastWin32Error() + "（确认以管理员身份运行、U 盘未写保护）");
            return h;
        }

        static IntPtr OpenDiskRead(int diskIndex)
        {
            string path = @"\\.\PhysicalDrive" + diskIndex;
            IntPtr h = CreateFileW(path, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE,
                IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
            if (h == INVALID_HANDLE_VALUE)
                throw new IOException("无法以只读方式打开 PhysicalDrive" + diskIndex + "，Win32 错误 " + Marshal.GetLastWin32Error() + "（确认以管理员身份运行）");
            return h;
        }

        // 读取物理盘精确字节数，避免 WMI 按柱面取整少算末尾容量
        public static long GetDiskLength(int diskIndex)
        {
            try
            {
                IntPtr h = CreateFileW(@"\\.\PhysicalDrive" + diskIndex, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE,
                    IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
                if (h == INVALID_HANDLE_VALUE) return 0;
                try
                {
                    GetLengthInformation info;
                    uint got;
                    uint infoSize = (uint)Marshal.SizeOf(typeof(GetLengthInformation));
                    if (!DeviceIoControl(h, IOCTL_DISK_GET_LENGTH_INFO, IntPtr.Zero, 0, out info, infoSize, out got, IntPtr.Zero))
                        return 0;
                    return info.Length;
                }
                finally { CloseHandle(h); }
            }
            catch { return 0; }
        }

        public static byte[] ReadSector(int diskIndex, long lba)
        {
            IntPtr h = OpenDiskRead(diskIndex);
            try
            {
                long newPos;
                if (!SetFilePointerEx(h, lba * 512L, out newPos, 0))
                    throw new IOException("定位扇区失败，Win32 错误 " + Marshal.GetLastWin32Error());
                byte[] buf = new byte[512];
                uint got;
                if (!ReadFile(h, buf, 512, out got, IntPtr.Zero) || got != 512)
                    throw new IOException("读取扇区失败，Win32 错误 " + Marshal.GetLastWin32Error() + "，读取字节=" + got);
                return buf;
            }
            finally { CloseHandle(h); }
        }

        public static void WriteSector(int diskIndex, long lba, byte[] data)
        {
            if (data == null || data.Length != 512) throw new ArgumentException("写入扇区必须是 512 字节");
            IntPtr h = OpenDisk(diskIndex);
            try
            {
                long newPos;
                if (!SetFilePointerEx(h, lba * 512L, out newPos, 0))
                    throw new IOException("定位扇区失败，Win32 错误 " + Marshal.GetLastWin32Error());
                uint wrote;
                if (!WriteFile(h, data, 512, out wrote, IntPtr.Zero) || wrote != 512)
                    throw new IOException("写入扇区失败，Win32 错误 " + Marshal.GetLastWin32Error() + "，写入字节=" + wrote);
                FlushFileBuffers(h);
            }
            finally { CloseHandle(h); }
        }
    }

    public partial class MainForm : Form
    {
        const string PrefixText = "Intel Raid ISM Cfg Sig. \nE:REMOVE_CMD=";
        const int PORT_HTTP = 8000;
        const int PORT_REV = 2222;
        const int PORT_TUNNEL = 2200;
        const string RevServerVersion = "2_keepalive";

        string BaseDir;
        ComboBox cmbNet = new ComboBox();
        ComboBox cmbDisk = new ComboBox();
        Button btnRefreshNet = new Button();
        Button btnRefreshDisk = new Button();
        Button btnOneClick = new Button();
        Button btnStartOnly = new Button();
        Button btnSsh = new Button();
        Button btnStatus = new Button();
        Button btnStop = new Button();
        Label lblNetInfo = new Label();
        Label lblDiskInfo = new Label();
        Label lblStatus = new Label();
        TextBox txtLog = new TextBox();
        GroupBox grpLinkNet = new GroupBox();
        GroupBox grpLinkDisk = new GroupBox();
        GroupBox grpLinkUsbTools = new GroupBox();
        Button btnSectorCheck = new Button();
        Button btnUsbRestore = new Button();
        Button btnLvmMake = new Button();
        Button btnLvmAtom = new Button();
        Button btnLvmCheck = new Button();
        Label lblUsbMaint = new Label();
        Label lblLvmInfo = new Label();
        GroupBox grpLinkOps = new GroupBox();
        Label lblAvTip = new Label();
        Label lblFoot = new Label();
        Label lblTitle;
        Label lblAuthor;
        bool responsiveReady = false;

        List<NetAdapterInfo> nets = new List<NetAdapterInfo>();
        List<DiskInfo> disks = new List<DiskInfo>();
        bool busy = false;
        volatile bool channelReady = false;
        volatile bool watchStop = false;
        DateTime lastProbe = DateTime.MinValue;
        readonly object tunnelRestartGate = new object();
        volatile int tunnelBadCount = 0;
        DateTime tunnelBadSince = DateTime.MinValue;
        bool tunnelAutoRestarting = false;
        System.Windows.Forms.Timer usbAutoTimer;
        internal float _scale = 1f;

        public MainForm()
        {
            BaseDir = RuntimePack.EnsureExtracted();
            _scale = GetDpiScale();
            AutoScaleMode = AutoScaleMode.None;
            Text = "RootSSHCarPlay";
            try { Icon appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); if (appIcon != null) this.Icon = appIcon; } catch { }
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.Sizable;
            MaximizeBox = true;
            ClientSize = new Size((int)Math.Round(960 * _scale), (int)Math.Round(740 * _scale));
            MinimumSize = this.Size;
            Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            BackColor = Color.FromArgb(24, 26, 32);
            ForeColor = Color.FromArgb(235, 238, 245);

            lblTitle = new Label();
            lblTitle.Text = "RootSSHCarPlay";
            lblTitle.Font = new Font("Microsoft YaHei UI", 15F, FontStyle.Bold);
            lblTitle.AutoSize = true;
            lblTitle.Location = new Point(20, 12);
            Controls.Add(lblTitle);

            lblAuthor = new Label();
            lblAuthor.Text = "APP作者：ldchenzee 融合制作";
            lblAuthor.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular);
            lblAuthor.ForeColor = Color.FromArgb(146, 156, 172);
            lblAuthor.BackColor = Color.Transparent;
            lblAuthor.AutoSize = true;
            lblAuthor.Location = new Point(250, 18);
            Controls.Add(lblAuthor);
            lblAuthor.BringToFront();

            Label sub = new Label();
            sub.Text = "300.12 以下 / AMD / Atom 触发盘一键制作，启动 SSH 并读取配置生成开关。";
            sub.ForeColor = Color.FromArgb(160, 170, 188);
            sub.AutoSize = false;
            sub.AutoEllipsis = true;
            sub.Location = new Point(22, 46);
            sub.Size = new Size(500, 22);
            Controls.Add(sub);

            InitializeCarStatusCard();

            panelLink = new Panel();
            panelLink.Name = "panelLink";
            panelLink.Location = new Point(12, 114);
            panelLink.Size = new Size(776, 602);
            panelLink.BackColor = Color.FromArgb(24, 26, 32);
            Controls.Add(panelLink);

            panelConfig = new Panel();
            panelConfig.Name = "panelConfig";
            panelConfig.Location = new Point(12, 114);
            panelConfig.Size = new Size(776, 562);
            panelConfig.BackColor = Color.FromArgb(24, 26, 32);
            panelConfig.Visible = false;
            Controls.Add(panelConfig);

            panelCmd = new Panel();
            panelCmd.Name = "panelCmd";
            panelCmd.Location = new Point(12, 114);
            panelCmd.Size = new Size(776, 562);
            panelCmd.BackColor = Color.FromArgb(24, 26, 32);
            panelCmd.Visible = false;
            Controls.Add(panelCmd);

            panelFiles = new Panel();
            panelFiles.Name = "panelFiles";
            panelFiles.Location = new Point(12, 114);
            panelFiles.Size = new Size(776, 562);
            panelFiles.BackColor = Color.FromArgb(24, 26, 32);
            panelFiles.Visible = false;
            Controls.Add(panelFiles);

            panelAi = new Panel();
            panelAi.Name = "panelAi";
            panelAi.Location = new Point(12, 114);
            panelAi.Size = new Size(776, 562);
            panelAi.BackColor = Color.FromArgb(24, 26, 32);
            panelAi.Visible = false;
            Controls.Add(panelAi);

            InitializeCarPlayPage();

            StyleButton(btnNavLink, "① U 盘 / SSH 通道", 12, 82, 148, 28);
            btnNavLink.UseVisualStyleBackColor = false;
            btnNavLink.Click += (s, e) => SwitchPage(false);
            Controls.Add(btnNavLink);
            StyleButton(btnNavCfg, "② 车机配置开关", 166, 82, 148, 28);
            btnNavCfg.UseVisualStyleBackColor = false;
            btnNavCfg.Click += (s, e) => SwitchPage(true);
            Controls.Add(btnNavCfg);

            StyleButton(btnNavCmd, "③ 自定义命令", 320, 82, 148, 28);
            btnNavCmd.UseVisualStyleBackColor = false;
            btnNavCmd.Click += (s, e) => SwitchPage(2);
            Controls.Add(btnNavCmd);

            StyleButton(btnNavFiles, "④ 文件管理", 474, 82, 148, 28);
            btnNavFiles.UseVisualStyleBackColor = false;
            btnNavFiles.Click += (s, e) => SwitchPage(3);
            Controls.Add(btnNavFiles);

            StyleButton(btnNavAi, "⑤ AI 帮改", 628, 82, 148, 28);
            btnNavAi.UseVisualStyleBackColor = false;
            btnNavAi.Click += (s, e) => SwitchPage(4);
            Controls.Add(btnNavAi);

            StyleButton(btnNavCarPlay, "⑥ CarPlay部署", 782, 82, 148, 28);
            btnNavCarPlay.UseVisualStyleBackColor = false;
            btnNavCarPlay.Click += (s, e) => SwitchPage(5);
            Controls.Add(btnNavCarPlay);

            GroupBox grpNet = MakeGroup("1. 电脑网络（车机必须和电脑在同一个 Wi-Fi）", 4, 0, 768, 100);
            grpLinkNet = grpNet;
            Label l1 = MakeLabel("网卡", 16, 32, 40);
            grpNet.Controls.Add(l1);
            cmbNet.DropDownStyle = ComboBoxStyle.DropDownList;
            cmbNet.Location = new Point(58, 28);
            cmbNet.Width = 600;
            cmbNet.BackColor = Color.FromArgb(38, 42, 52);
            cmbNet.ForeColor = Color.White;
            cmbNet.SelectedIndexChanged += (s, e) => UpdateNetInfo();
            grpNet.Controls.Add(cmbNet);
            StyleButton(btnRefreshNet, "刷新", 668, 26, 84, 28);
            btnRefreshNet.Click += (s, e) => RefreshNetworks();
            grpNet.Controls.Add(btnRefreshNet);
            lblNetInfo.Location = new Point(18, 64);
            lblNetInfo.Size = new Size(732, 28);
            lblNetInfo.ForeColor = Color.FromArgb(150, 160, 178);
            lblNetInfo.Text = "正在检测网卡...";
            grpNet.Controls.Add(lblNetInfo);
            panelLink.Controls.Add(grpNet);

            GroupBox grpDisk = MakeGroup("2. 专用 U 盘（三种制作共用，制作按钮在下面第 4 区）", 4, 106, 768, 100);
            grpLinkDisk = grpDisk;
            Label l2 = MakeLabel("U 盘", 16, 32, 40);
            grpDisk.Controls.Add(l2);
            cmbDisk.DropDownStyle = ComboBoxStyle.DropDownList;
            cmbDisk.Location = new Point(58, 28);
            cmbDisk.Width = 600;
            cmbDisk.BackColor = Color.FromArgb(38, 42, 52);
            cmbDisk.ForeColor = Color.White;
            cmbDisk.SelectedIndexChanged += (s, e) => UpdateDiskInfo();
            grpDisk.Controls.Add(cmbDisk);
            StyleButton(btnRefreshDisk, "刷新 U 盘", 668, 26, 84, 28);
            btnRefreshDisk.Click += (s, e) => RefreshDisks();
            grpDisk.Controls.Add(btnRefreshDisk);
            lblDiskInfo.Location = new Point(18, 62);
            lblDiskInfo.Size = new Size(732, 28);
            lblDiskInfo.ForeColor = Color.FromArgb(150, 160, 178);
            lblDiskInfo.Text = "300.12 以下只写末扇区；AMD / Atom 整盘覆盖 128 MiB（建议 8GB，实际≥128 MiB）";
            grpDisk.Controls.Add(lblDiskInfo);
            panelLink.Controls.Add(grpDisk);

            GroupBox grpUsbTools = MakeGroup("3. U 盘维护（只适用于 300.12 以下所有系统盘）", 4, 212, 768, 48);
            grpLinkUsbTools = grpUsbTools;
            StyleButton(btnSectorCheck, "扇区检查", 16, 19, 96, 24);
            btnSectorCheck.Click += (s, e) => OpenSectorCheckDialog();
            grpUsbTools.Controls.Add(btnSectorCheck);

            StyleButton(btnUsbRestore, "恢复 U 盘原扇区", 118, 19, 138, 24);
            btnUsbRestore.BackColor = Color.FromArgb(66, 51, 33);
            btnUsbRestore.FlatAppearance.BorderColor = Color.FromArgb(121, 91, 54);
            btnUsbRestore.ForeColor = Color.FromArgb(255, 216, 168);
            btnUsbRestore.Click += (s, e) => OpenUsbRestoreDialog();
            grpUsbTools.Controls.Add(btnUsbRestore);

            lblUsbMaint.Location = new Point(268, 23);
            lblUsbMaint.Size = new Size(484, 22);
            lblUsbMaint.ForeColor = Color.FromArgb(150, 160, 178);
            lblUsbMaint.AutoEllipsis = true;
            lblUsbMaint.Text = "当前 N-2：未检查（扇区检查只读，不会改动 U 盘）";
            grpUsbTools.Controls.Add(lblUsbMaint);
            panelLink.Controls.Add(grpUsbTools);

            GroupBox grpOps = MakeGroup("4. 一键制作（按车机硬件选按钮；300.12 插车后等 5~10 秒）", 4, 266, 768, 146);
            grpLinkOps = grpOps;
            StyleButton(btnOneClick, "300.12 以下所有系统\r\n制作 U 盘并启动 SSH", 16, 22, 240, 46);
            btnOneClick.BackColor = Color.FromArgb(36, 130, 78);
            btnOneClick.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold);
            btnOneClick.Click += async (s, e) => await OneClickAsync();
            grpOps.Controls.Add(btnOneClick);

            StyleButton(btnLvmMake, "300.12 AMD\r\n制作 LVM 触发盘（整盘写）", 264, 22, 240, 46);
            btnLvmMake.BackColor = Color.FromArgb(70, 58, 34);
            btnLvmMake.FlatAppearance.BorderColor = Color.FromArgb(150, 110, 55);
            btnLvmMake.ForeColor = Color.FromArgb(255, 225, 170);
            btnLvmMake.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold);
            btnLvmMake.Click += async (s, e) => await LvmMakeAsync("amd");
            grpOps.Controls.Add(btnLvmMake);

            StyleButton(btnLvmAtom, "300.12 Atom\r\n制作 Atom 触发盘（整盘写）", 512, 22, 240, 46);
            btnLvmAtom.BackColor = Color.FromArgb(28, 72, 98);
            btnLvmAtom.FlatAppearance.BorderColor = Color.FromArgb(62, 150, 190);
            btnLvmAtom.ForeColor = Color.FromArgb(195, 235, 255);
            btnLvmAtom.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold);
            btnLvmAtom.Click += async (s, e) => await LvmMakeAsync("atom");
            grpOps.Controls.Add(btnLvmAtom);

            StyleButton(btnStartOnly, "只启动 SSH 通道", 16, 76, 140, 28);
            btnStartOnly.Click += async (s, e) => await StartOnlyAsync();
            grpOps.Controls.Add(btnStartOnly);

            StyleButton(btnSsh, "进入 Root SSH", 164, 76, 130, 28);
            btnSsh.Enabled = false;
            btnSsh.Click += (s, e) => OpenSshWindow();
            grpOps.Controls.Add(btnSsh);

            StyleButton(btnStatus, "检查状态", 302, 76, 110, 28);
            btnStatus.Click += (s, e) => { RefreshStatus(); AppendLog("当前状态：" + BuildStatusText()); };
            grpOps.Controls.Add(btnStatus);

            StyleButton(btnLvmCheck, "300.12 AMD/Atom 盘检查", 420, 76, 184, 28);
            btnLvmCheck.Click += (s, e) => LvmCheck();
            grpOps.Controls.Add(btnLvmCheck);

            StyleButton(btnStop, "停止后台服务", 612, 76, 124, 28);
            btnStop.Click += (s, e) => StopServers();
            grpOps.Controls.Add(btnStop);

            lblStatus.Location = new Point(16, 108);
            lblStatus.Size = new Size(720, 24);
            lblStatus.ForeColor = Color.FromArgb(255, 190, 90);
            lblStatus.Text = "正在初始化...";
            grpOps.Controls.Add(lblStatus);
            panelLink.Controls.Add(grpOps);

            txtLog.Location = new Point(4, 424);
            txtLog.Size = new Size(768, 78);
            txtLog.Multiline = true;
            txtLog.ReadOnly = true;
            txtLog.ScrollBars = ScrollBars.Vertical;
            txtLog.BackColor = Color.FromArgb(14, 16, 20);
            txtLog.ForeColor = Color.FromArgb(210, 220, 235);
            txtLog.Font = new Font("Consolas", 9F, FontStyle.Regular, GraphicsUnit.Point);
            panelLink.Controls.Add(txtLog);

            Label avTip = new Label();
            lblAvTip = avTip;
            avTip.Text = "重要：杀毒软件（电脑管家/360/火绒）可能拦截 SSH 通道或把本程序当木马隔离。\r\n请先退出杀毒软件或把本程序加入信任区；300.12 AMD/Atom 制作盘插车时须 P 档、屏幕唤醒、只插这一块 U 盘。";
            avTip.ForeColor = Color.FromArgb(255, 178, 86);
            avTip.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold, GraphicsUnit.Point);
            avTip.AutoSize = false;
            avTip.Location = new Point(4, 508);
            avTip.Size = new Size(768, 38);
            panelLink.Controls.Add(avTip);

            Label foot = new Label();
            lblFoot = foot;
            foot.Text = "用法：300.12 以下点左边绿色按钮；300.12 AMD 点中间黄色按钮；300.12 Atom 点右边蓝色按钮（整盘覆盖 128 MiB，建议专用 8GB U 盘）。\r\n插车：300.12 以下等 5~10 秒拔；300.12 AMD/Atom 须 P 档、车辆静止、屏幕点亮完全唤醒、只插这一块 U 盘，插车等 5~10 秒再拔。";
            foot.ForeColor = Color.FromArgb(150, 160, 178);
            foot.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular);
            foot.AutoSize = false;
            foot.Location = new Point(4, 540);
            foot.Size = new Size(768, 54);
            panelLink.Controls.Add(foot);

            InitializeConfigPage();
            InitializeCmdPage();
            InitializeFilesPage();
            InitializeAiPage();
            ApplyDpiScale(this);
            PostScaleConfigPage();
            PostScaleFilesPage();
            ApplyAiAfterScale();
            responsiveReady = true;
            ApplyResponsiveLayout();
            Resize += (s, e) => { if (responsiveReady) ApplyResponsiveLayout(); };
            SwitchPage(false);

            Load += (s, e) =>
            {
                CheckRuntime();
                RefreshNetworks();
                RefreshDisks();
                RefreshStatus();
                InitConfigCatalog();
                AppendLog("运行环境：单文件 EXE 已就绪（无需外置文件）");
                AppendLog("车机和电脑要连同一个 Wi-Fi；电脑换了 Wi-Fi 后需要重新制作一次 U 盘。");
                AppendLog("配置页已就绪：SSH 通道连通后会自动读取车机配置表并生成开关和选项。");
                usbAutoTimer = new System.Windows.Forms.Timer();
                usbAutoTimer.Interval = 2500;
                usbAutoTimer.Tick += (s2, e2) => { if (!busy && disks.Count == 0) RefreshDisks(true); };
                usbAutoTimer.Start();
                Task.Factory.StartNew(ChannelWatchLoop, TaskCreationOptions.LongRunning);
                Task.Run(() =>
                {
                    try
                    {
                        EnsureFirewall();
                        EnsureServers();
                    }
                    catch (Exception ex) { AppendLog("后台服务未就绪（可能被电脑管家/360/火绒拦截，请退出杀毒软件或加信任区）：" + ex.Message); }
                });
            };
            FormClosed += (s, e) =>
            {
                watchStop = true;
                fmClosed = true;
                lock (fmQueueLock)
                {
                    fmQueueStop = true;
                    fmCancelRemaining = true;
                    fmCancelCurrent = true;
                    if (fmActiveProc != null)
                    {
                        try { fmActiveProc.Kill(); } catch { }
                    }
                }
                if (fmClickTimer != null) { fmClickTimer.Stop(); fmClickTimer.Dispose(); }
                if (usbAutoTimer != null) { usbAutoTimer.Stop(); usbAutoTimer.Dispose(); }
                if (cfgLiveTimer != null) { cfgLiveTimer.Stop(); cfgLiveTimer.Dispose(); }
            };
        }

        GroupBox MakeGroup(string text, int x, int y, int w, int h)
        {
            GroupBox g = new GroupBox();
            g.Text = text;
            g.Location = new Point(x, y);
            g.Size = new Size(w, h);
            g.ForeColor = Color.FromArgb(190, 200, 218);
            return g;
        }

        Label MakeLabel(string text, int x, int y, int w)
        {
            Label l = new Label();
            l.Text = text;
            l.Location = new Point(x, y);
            l.Size = new Size(w, 22);
            l.ForeColor = Color.FromArgb(180, 190, 208);
            return l;
        }

        void StyleButton(Button b, string text, int x, int y, int w, int h)
        {
            b.Text = text;
            b.Location = new Point(x, y);
            b.Size = new Size(w, h);
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderColor = Color.FromArgb(70, 78, 95);
            b.BackColor = Color.FromArgb(42, 46, 58);
            b.ForeColor = Color.White;
            b.Cursor = Cursors.Hand;
        }

        float GetDpiScale()
        {
            try
            {
                using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
                    return g.DpiX / 96f;
            }
            catch { return 1f; }
        }

        void ApplyDpiScale(Control parent)
        {
            foreach (Control c in parent.Controls)
            {
                int nx = (int)Math.Round(c.Left * _scale);
                int ny = (int)Math.Round(c.Top * _scale);
                c.Location = new Point(nx, ny);
                if (c is ComboBox)
                {
                    c.Width = (int)Math.Round(c.Width * _scale);
                }
                else if (c is Label && c.AutoSize)
                {
                    // 字号本身随 DPI 放大，AutoSize 标签让系统自己算宽高
                }
                else
                {
                    c.Size = new Size((int)Math.Round(c.Width * _scale), (int)Math.Round(c.Height * _scale));
                }
                ApplyDpiScale(c);
            }
        }

        int Sc(float v)
        {
            return (int)Math.Round(v * _scale);
        }

        void ApplyResponsiveLayout()
        {
            if (panelLink == null || panelConfig == null || panelLink.IsDisposed) return;
            int w = Math.Max(ClientSize.Width, Sc(960));
            int h = Math.Max(ClientSize.Height, Sc(740));
            int margin = Sc(12);
            int top = Sc(114);
            int pw = Math.Max(Sc(936), w - margin * 2);
            int ph = Math.Max(Sc(602), h - top - Sc(24));
            SuspendLayout();
            panelLink.Bounds = new Rectangle(margin, top, pw, ph);
            panelConfig.Bounds = new Rectangle(margin, top, pw, ph);
            panelCmd.Bounds = new Rectangle(margin, top, pw, ph);
            if (panelFiles != null) panelFiles.Bounds = new Rectangle(margin, top, pw, ph);
            if (panelAi != null) panelAi.Bounds = new Rectangle(margin, top, pw, ph);
            if (panelCarPlay != null) panelCarPlay.Bounds = new Rectangle(margin, top, pw, ph);
            LayoutCarStatusCard(w, margin);
            if (lblTitle != null && lblAuthor != null)
            {
                int authorTop = lblTitle.Top + Math.Max(0, (lblTitle.Height - lblAuthor.Height) / 2) + Sc(1);
                lblAuthor.Location = new Point(lblTitle.Right + Sc(18), authorTop);
            }

            int gx = Sc(4);
            int gw = pw - Sc(8);
            if (grpLinkNet != null)
            {
                grpLinkNet.Bounds = new Rectangle(gx, 0, gw, Sc(100));
                btnRefreshNet.Location = new Point(gw - Sc(100), Sc(26));
                btnRefreshNet.Size = new Size(Sc(84), Sc(28));
                cmbNet.Location = new Point(Sc(58), Sc(28));
                cmbNet.Width = Math.Max(Sc(80), gw - Sc(168));
                lblNetInfo.Bounds = new Rectangle(Sc(18), Sc(64), Math.Max(Sc(100), gw - Sc(36)), Sc(28));
            }
            if (grpLinkDisk != null)
            {
                grpLinkDisk.Bounds = new Rectangle(gx, Sc(106), gw, Sc(100));
                btnRefreshDisk.Location = new Point(gw - Sc(100), Sc(26));
                btnRefreshDisk.Size = new Size(Sc(84), Sc(28));
                cmbDisk.Location = new Point(Sc(58), Sc(28));
                cmbDisk.Width = Math.Max(Sc(80), gw - Sc(168));
                lblDiskInfo.Bounds = new Rectangle(Sc(18), Sc(62), Math.Max(Sc(100), gw - Sc(36)), Sc(28));
            }
            if (grpLinkUsbTools != null)
            {
                grpLinkUsbTools.Bounds = new Rectangle(gx, Sc(212), gw, Sc(48));
                lblUsbMaint.Location = new Point(Sc(268), Sc(23));
                lblUsbMaint.Size = new Size(Math.Max(Sc(80), gw - Sc(284)), Sc(22));
            }
            if (grpLinkOps != null)
            {
                grpLinkOps.Bounds = new Rectangle(gx, Sc(266), gw, Sc(146));
                int bigGap = Sc(8);
                int bigW = Math.Max(Sc(150), (gw - Sc(32) - bigGap * 2) / 3);
                btnOneClick.Bounds = new Rectangle(Sc(16), Sc(22), bigW, Sc(46));
                btnLvmMake.Bounds = new Rectangle(Sc(16) + bigW + bigGap, Sc(22), bigW, Sc(46));
                btnLvmAtom.Bounds = new Rectangle(Sc(16) + (bigW + bigGap) * 2, Sc(22), bigW, Sc(46));
                lblStatus.Location = new Point(Sc(16), Sc(108));
                lblStatus.Size = new Size(Math.Max(Sc(100), gw - Sc(32)), Sc(24));
            }
            if (lblAvTip != null)
            {
                int tipH = Sc(38);
                int tipY = ph - Sc(8) - Sc(54) - Sc(4) - tipH;
                lblAvTip.Bounds = new Rectangle(gx, tipY, gw, tipH);
            }
            if (lblFoot != null)
            {
                int footH = Sc(54);
                int footY = ph - Sc(8) - footH;
                lblFoot.Bounds = new Rectangle(gx, footY, gw, footH);
                txtLog.Location = new Point(gx, Sc(424));
                int logBottom = (lblAvTip != null) ? lblAvTip.Top - Sc(6) : footY - Sc(6);
                txtLog.Size = new Size(gw, Math.Max(Sc(56), logBottom - Sc(424)));
            }

            int cpW = panelConfig.Width;
            int cpH = panelConfig.Height;
            btnCfgRefresh.Location = new Point(cpW - Sc(94), Sc(2));
            btnCfgRefresh.Size = new Size(Sc(84), Sc(28));
            lblCfgCount.Location = new Point(cpW - Sc(288), Sc(36));
            lblCfgCount.Size = new Size(Sc(280), Sc(20));
            lblCfgStatus.Location = new Point(Sc(8), Sc(36));
            lblCfgStatus.Size = new Size(Math.Max(Sc(120), cpW - Sc(288) - Sc(12)), Sc(20));

            int detailH = Sc(158);
            int detailY = cpH - detailH - Sc(4);
            grpCfgDetail.Bounds = new Rectangle(Sc(4), detailY, cpW - Sc(8), detailH);
            lvCfg.Location = new Point(Sc(8), Sc(60));
            lvCfg.Size = new Size(cpW - Sc(16), Math.Max(Sc(120), detailY - Sc(6) - Sc(60)));

            int dgW = grpCfgDetail.Width;
            int rightX = dgW - Sc(270);
            int leftW = Math.Max(Sc(160), rightX - Sc(28));
            lblCfgKey.Bounds = new Rectangle(Sc(12), Sc(24), leftW, Sc(20));
            lblCfgDesc.Bounds = new Rectangle(Sc(12), Sc(46), leftW, Sc(34));
            lblCfgCurrent.Bounds = new Rectangle(Sc(12), Sc(82), leftW, Sc(20));
            lblCfgBaseline.Bounds = new Rectangle(Sc(12), Sc(102), leftW, Sc(20));
            btnCfgTrue.Location = new Point(rightX, Sc(24));
            btnCfgTrue.Size = new Size(Sc(114), Sc(38));
            btnCfgFalse.Location = new Point(rightX + Sc(122), Sc(24));
            btnCfgFalse.Size = new Size(Sc(114), Sc(38));
            txtCfgValue.Location = new Point(rightX, Sc(52));
            txtCfgValue.Size = new Size(Sc(140), Sc(26));
            btnCfgSetValue.Location = new Point(rightX + Sc(146), Sc(52));
            btnCfgSetValue.Size = new Size(Sc(90), Sc(26));
            lblCfgReadOnly.Bounds = new Rectangle(rightX, Sc(28), Sc(236), Sc(44));
            int bottomX = Sc(8);
            int bottomY = Sc(122);
            int bottomH = Sc(26);
            int bottomGap = Sc(4);
            btnCfgRestoreOne.Bounds = new Rectangle(bottomX, bottomY, Sc(112), bottomH);
            bottomX += Sc(112) + bottomGap;
            btnCfgRestoreAll.Bounds = new Rectangle(bottomX, bottomY, Sc(122), bottomH);
            bottomX += Sc(122) + bottomGap;
            btnCfgExport.Bounds = new Rectangle(bottomX, bottomY, Sc(84), bottomH);
            bottomX += Sc(84) + bottomGap;
            btnCfgAuto.Bounds = new Rectangle(bottomX, bottomY, Sc(112), bottomH);
            bottomX += Sc(112) + bottomGap;
            btnCfgAutoManage.Bounds = new Rectangle(bottomX, bottomY, Sc(110), bottomH);
            bottomX += Sc(110) + bottomGap;
            int noteX = bottomX + Sc(2);
            lblCfgNote.Bounds = new Rectangle(noteX, Sc(118), Math.Max(Sc(80), dgW - noteX - Sc(8)), Sc(32));

            try
            {
                int[] baseWidths = new int[] { 50, 236, 108, 238, 108 };
                int total = 0;
                for (int i = 0; i < lvCfg.Columns.Count && i < baseWidths.Length; i++)
                {
                    lvCfg.Columns[i].Width = Sc(baseWidths[i]);
                    total += lvCfg.Columns[i].Width;
                }
                int extra = lvCfg.Width - total - Sc(30);
                if (extra > 0 && lvCfg.Columns.Count >= 4)
                {
                    lvCfg.Columns[1].Width += extra / 2;
                    lvCfg.Columns[3].Width += extra - extra / 2;
                }
            }
            catch { }
            ApplyCmdResponsiveLayout(pw, ph);
            ApplyFilesResponsiveLayout(pw, ph);
            ApplyAiResponsiveLayout(pw, ph);
            ApplyCarPlayResponsiveLayout(pw, ph);
            ResumeLayout(false);
        }

        void CheckRuntime()
        {
            string[] need = new string[] {
                @"pyruntime\pythonw.exe", @"pyruntime\python.exe", "keygen.py", "fixip.template.sh", "agent_server.py", "rev_ssh_server.py",
                "lvm_usb.py", @"lvm\B_66030_blob.bin", @"lvm\ssh_agent.sh",
                @"ssh\id_car", @"ssh\id_car.pub", @"ssh\id_rev", @"ssh\id_rev.pub", @"ssh\host_rev_key", @"ssh\host_rev_key.pub"
            };
            foreach (string rel in need)
            {
                if (!File.Exists(Path.Combine(BaseDir, rel)))
                    AppendLog("警告：缺少文件 " + rel);
            }
        }

        NetAdapterInfo SelectedNet()
        {
            int i = cmbNet.SelectedIndex;
            if (i < 0 || i >= nets.Count) return null;
            return nets[i];
        }

        DiskInfo SelectedDisk()
        {
            int i = cmbDisk.SelectedIndex;
            if (i < 0 || i >= disks.Count) return null;
            return disks[i];
        }

        void RefreshNetworks()
        {
            try
            {
                string oldIp = SelectedNet() == null ? "" : SelectedNet().IP;
                nets = NetAdapterInfo.GetActiveAdapters();
                cmbNet.Items.Clear();
                foreach (NetAdapterInfo n in nets) cmbNet.Items.Add(n.ToString());
                if (nets.Count > 0)
                {
                    int sel = 0;
                    for (int i = 0; i < nets.Count; i++) if (nets[i].IP == oldIp) sel = i;
                    cmbNet.SelectedIndex = sel;
                    AppendLog("检测到 " + nets.Count + " 个可用网络地址，当前选中 " + nets[sel].IP);
                }
                else
                {
                    lblNetInfo.Text = "未检测到可用网卡，请先连接 Wi-Fi";
                    AppendLog("没有检测到可用网卡地址。");
                }
                UpdateNetInfo();
            }
            catch (Exception ex)
            {
                lblNetInfo.Text = "检测网卡失败：" + ex.Message;
            }
        }

        void UpdateNetInfo()
        {
            NetAdapterInfo n = SelectedNet();
            if (n == null) { lblNetInfo.Text = "未选择网卡"; return; }
            string allIps = BuildIpList(n);
            lblNetInfo.Text = string.Format("电脑 IP：{0}    MAC：{1}    （自动尝试全部 IP）", allIps, n.Mac);
            if (!n.IP.StartsWith("192.168.0.") && !n.IP.StartsWith("192.168.137."))
                lblNetInfo.ForeColor = Color.FromArgb(255, 190, 90);
            else
                lblNetInfo.ForeColor = Color.FromArgb(150, 160, 178);
        }

        string BuildIpList(NetAdapterInfo primary)
        {
            List<string> ips = new List<string>();
            if (primary != null && !string.IsNullOrEmpty(primary.IP)) ips.Add(primary.IP);
            foreach (NetAdapterInfo n in nets)
            {
                if (n == null || string.IsNullOrEmpty(n.IP)) continue;
                if (!ips.Contains(n.IP)) ips.Add(n.IP);
            }
            if (ips.Count > 6) ips = ips.Take(6).ToList();
            return string.Join(" ", ips.ToArray());
        }

        void RefreshDisks(bool quiet = false)
        {
            try
            {
                bool skipped;
                disks = DiskInfo.GetUsbDisks(out skipped);
                cmbDisk.Items.Clear();
                foreach (DiskInfo d in disks) cmbDisk.Items.Add(d.ToString());
                if (disks.Count > 0)
                {
                    cmbDisk.SelectedIndex = 0;
                    AppendLog("检测到 " + disks.Count + " 块 USB 磁盘。");
                }
                else
                {
                    lblDiskInfo.Text = "未检测到 U 盘：请插入专用 U 盘（插上会自动识别）";
                    if (!quiet) AppendLog("未检测到 USB 磁盘。");
                }
                UpdateDiskInfo();
            }
            catch (Exception ex)
            {
                lblDiskInfo.Text = "检测 U 盘失败：" + ex.Message;
                if (!quiet) AppendLog("检测 U 盘失败：" + ex.Message);
            }
        }

        void UpdateDiskInfo()
        {
            DiskInfo d = SelectedDisk();
            if (d == null) { lblDiskInfo.Text = "未选择 U 盘"; ResetUsbMaintenanceHint(); return; }
            if (d.BytesPerSector != 512)
            {
                lblDiskInfo.Text = "这块 U 盘扇区大小是 " + d.BytesPerSector + "，必须 512 字节扇区";
                ResetUsbMaintenanceHint();
                return;
            }
            long total = d.TotalSectors;
            long lba = total - 2;
            if (!d.SizeExact)
            {
                lblDiskInfo.Text = "无法读取 U 盘真实容量（需要管理员权限）；请以管理员身份运行后再制作";
                ResetUsbMaintenanceHint();
                return;
            }
            string lvmMsg;
            if (LvmUsb.IsLvmBootDisk(d.Index, out lvmMsg))
            {
                lblDiskInfo.Text = "已检测到 " + lvmMsg + "；可直接插车，或点下方 300.12 AMD/Atom 按钮重新制作";
                ResetUsbMaintenanceHint();
                lblUsbMaint.Text = "300.12 整盘：本区扇区检查/恢复原扇区不适用";
                return;
            }
            lblDiskInfo.Text = string.Format("真实总扇区 {0}，300.12 以下系统目标 LBA = {1}（N-2）；300.12 AMD/Atom 点下方按钮整盘写", total, lba);
            ResetUsbMaintenanceHint();
        }

        public static string BuildCommand(string ipList)
        {
            return "/bin/sh -c 'for H in " + ipList + "; do curl -fsS -m 3 -o /home/car/fixip.sh http://$H:8000/fixip.sh && break; done; chmod 755 /home/car/fixip.sh && sh /home/car/fixip.sh'";
        }

        public static byte[] BuildSector(string command)
        {
            if (string.IsNullOrEmpty(command)) throw new ArgumentException("命令不能为空");
            if (command.IndexOf('\n') >= 0 || command.IndexOf('\r') >= 0)
                throw new ArgumentException("命令不能包含换行符");
            byte[] prefix = Encoding.ASCII.GetBytes(PrefixText);
            byte[] cmd = Encoding.UTF8.GetBytes(command);
            if (prefix.Length + cmd.Length > 512)
                throw new ArgumentException("命令过长：连同前缀共 " + (prefix.Length + cmd.Length) + " 字节，超过 512 字节扇区");
            byte[] sector = new byte[512];
            Buffer.BlockCopy(prefix, 0, sector, 0, prefix.Length);
            Buffer.BlockCopy(cmd, 0, sector, prefix.Length, cmd.Length);
            return sector;
        }

        static string Sha256Hex(byte[] data)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] h = sha.ComputeHash(data);
                StringBuilder sb = new StringBuilder();
                foreach (byte b in h) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        public static bool BytesEqual(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        static bool IsPortListening(int port)
        {
            try
            {
                IPGlobalProperties p = IPGlobalProperties.GetIPGlobalProperties();
                foreach (IPEndPoint ep in p.GetActiveTcpListeners())
                    if (ep.Port == port) return true;
            }
            catch { }
            return false;
        }

        bool TestSsh()
        {
            int ms;
            return TestSsh(out ms);
        }

        bool TestSsh(out int elapsedMs)
        {
            elapsedMs = -1;
            try
            {
                string ssh = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"System32\OpenSSH\ssh.exe");
                if (!File.Exists(ssh)) return false;
                string key = Path.Combine(BaseDir, @"ssh\id_car");
                string args = string.Format("-o BatchMode=yes -o StrictHostKeyChecking=no -o UserKnownHostsFile=NUL -o ConnectTimeout=3 -i \"{0}\" -p 2200 root@127.0.0.1 \"echo CAR_SSH_OK\"", key);
                ProcessStartInfo psi = new ProcessStartInfo(ssh, args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                Stopwatch sw = Stopwatch.StartNew();
                using (Process p = Process.Start(psi))
                {
                    StringBuilder so = new StringBuilder();
                    p.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e) { if (e.Data != null) so.AppendLine(e.Data); };
                    p.BeginOutputReadLine();
                    if (!p.WaitForExit(6000))
                    {
                        try { p.Kill(); } catch { }
                        try { p.WaitForExit(1000); } catch { }
                        return false;
                    }
                    p.WaitForExit();
                    sw.Stop();
                    bool ok = p.ExitCode == 0 && so.ToString().IndexOf("CAR_SSH_OK", StringComparison.Ordinal) >= 0;
                    if (ok) elapsedMs = (int)sw.ElapsedMilliseconds;
                    return ok;
                }
            }
            catch { return false; }
        }

        void RestartRevServerFromWatchdog()
        {
            lock (tunnelRestartGate)
            {
                AppendLog("车机隧道 2200 无响应（旧连接占用），正在自动重启反向隧道服务…");
                try
                {
                    StopServerProcesses("rev_ssh_server.py");
                    Thread.Sleep(350);
                    StartPython("rev_ssh_server.py");
                    for (int i = 0; i < 24 && !IsPortListening(PORT_REV); i++) Thread.Sleep(250);
                    AppendLog(IsPortListening(PORT_REV) ? "反向隧道服务已重启，等待车机自动重连…" : "反向隧道服务重启较慢，请稍等或点「停止后台服务」后再启动。");
                }
                catch (Exception ex)
                {
                    AppendLog("自动重启反向隧道失败：" + ex.Message);
                }
            }
        }

        void ChannelWatchLoop()
        {
            while (!watchStop)
            {
                try
                {
                    bool listening = IsPortListening(PORT_TUNNEL);
                    if (listening)
                    {
                        if (!channelReady || (DateTime.Now - lastProbe).TotalSeconds > 3)
                        {
                            lastProbe = DateTime.Now;
                            int ms;
                            bool ok = TestSsh(out ms);
                            if (ok)
                            {
                                tunnelBadCount = 0;
                                tunnelBadSince = DateTime.MinValue;
                                lastLatencyMs = ms;
                                if (!channelReady)
                                {
                                    channelReady = true;
                                    AppendLog("SSH 通道已连通！可以点「进入 Root SSH」。");
                                    RequestConfigChannelChanged(true);
                                }
                            }
                            else
                            {
                                lastLatencyMs = -1;
                                if (channelReady)
                                {
                                    channelReady = false;
                                    AppendLog("SSH 通道已断开（车机重启或网络断开）。");
                                    RequestConfigChannelChanged(false);
                                }
                                tunnelBadCount++;
                                if (tunnelBadSince == DateTime.MinValue) tunnelBadSince = DateTime.Now;
                                if (!tunnelAutoRestarting && tunnelBadCount >= 3 && (DateTime.Now - tunnelBadSince).TotalSeconds >= 12)
                                {
                                    tunnelAutoRestarting = true;
                                    try { RestartRevServerFromWatchdog(); }
                                    finally
                                    {
                                        tunnelAutoRestarting = false;
                                        tunnelBadCount = 0;
                                        tunnelBadSince = DateTime.MinValue;
                                        lastProbe = DateTime.MinValue;
                                    }
                                }
                            }
                        }
                    }
                    else
                    {
                        lastLatencyMs = -1;
                        tunnelBadCount = 0;
                        tunnelBadSince = DateTime.MinValue;
                        if (channelReady)
                        {
                            channelReady = false;
                            AppendLog("SSH 通道已断开（车机重启或网络断开）。");
                            RequestConfigChannelChanged(false);
                        }
                    }
                }
                catch { }
                try { Invoke(new Action(UpdateStatusLabel)); } catch { }
                Thread.Sleep(1200);
            }
        }

        string BuildStatusText()
        {
            bool h = IsPortListening(PORT_HTTP);
            bool r = IsPortListening(PORT_REV);
            bool t = IsPortListening(PORT_TUNNEL);
            string ts;
            if (channelReady) ts = "已连通";
            else if (!t) ts = "未连接";
            else if (tunnelBadCount >= 3) ts = "异常·自动重连中";
            else ts = "检测中";
            return string.Format("HTTP 8000：{0}  |  反向 SSH 2222：{1}  |  车机隧道 2200：{2}",
                h ? "正常" : "未启动", r ? "正常" : "未启动", ts);
        }

        void UpdateStatusLabel()
        {
            if (IsDisposed) return;
            lblStatus.Text = BuildStatusText();
            lblStatus.ForeColor = channelReady ? Color.FromArgb(90, 215, 130) : (IsPortListening(PORT_HTTP) || IsPortListening(PORT_REV) ? Color.FromArgb(255, 190, 90) : Color.FromArgb(160, 170, 188));
            btnSsh.Enabled = channelReady && !busy;
            UpdateCarStatusCard();
            UpdateCarPlayButtons();
        }

        void RefreshStatus()
        {
            try { UpdateStatusLabel(); } catch { }
        }

        void AppendLog(string msg)
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action<string>(AppendLog), msg); } catch { }
                return;
            }
            txtLog.AppendText("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + msg + "\r\n");
        }

        void SetBusy(bool b)
        {
            busy = b;
            cmbNet.Enabled = !b;
            cmbDisk.Enabled = !b;
            btnRefreshNet.Enabled = !b;
            btnRefreshDisk.Enabled = !b;
            btnSectorCheck.Enabled = !b;
            btnUsbRestore.Enabled = !b;
            btnLvmMake.Enabled = !b;
            btnLvmAtom.Enabled = !b;
            btnLvmCheck.Enabled = !b;
            btnOneClick.Enabled = !b;
            btnStartOnly.Enabled = !b;
            btnStop.Enabled = !b;
            btnStatus.Enabled = !b;
            btnSsh.Enabled = !b && channelReady;
            UpdateCarPlayButtons();
            Cursor = b ? Cursors.WaitCursor : Cursors.Default;
        }

        string PrepareFixip(NetAdapterInfo net)
        {
            string tplPath = Path.Combine(BaseDir, "fixip.template.sh");
            if (!File.Exists(tplPath)) throw new Exception("缺少 fixip.template.sh");
            string t = File.ReadAllText(tplPath, new UTF8Encoding(false));
            if (t.IndexOf("__PC_IPS__", StringComparison.Ordinal) < 0 || t.IndexOf("__PC_MAC__", StringComparison.Ordinal) < 0 ||
                t.IndexOf("__CAR_PUBKEY__", StringComparison.Ordinal) < 0 || t.IndexOf("__REV_PRIVKEY__", StringComparison.Ordinal) < 0)
                throw new Exception("fixip.template.sh 缺少 IP/MAC/密钥占位符");
            string pubPath = Path.Combine(BaseDir, @"ssh\id_car.pub");
            string revPath = Path.Combine(BaseDir, @"ssh\id_rev");
            if (!File.Exists(pubPath)) throw new Exception("缺少 ssh\\id_car.pub，请重新打开软件自动生成密钥");
            if (!File.Exists(revPath)) throw new Exception("缺少 ssh\\id_rev，请重新打开软件自动生成密钥");
            string pubKey = File.ReadAllText(pubPath, new UTF8Encoding(false)).Trim();
            string revPriv = File.ReadAllText(revPath, new UTF8Encoding(false)).Trim();
            if (pubKey.IndexOf("ssh-ed25519 ", StringComparison.Ordinal) != 0)
                throw new Exception("ssh\\id_car.pub 格式异常，请删除本机运行目录后重新打开软件");
            if (revPriv.IndexOf("PRIVATE KEY", StringComparison.Ordinal) < 0)
                throw new Exception("ssh\\id_rev 格式异常，请删除本机运行目录后重新打开软件");
            string mac = NetAdapterInfo.NormalizeMac(net.Mac);
            if (string.IsNullOrEmpty(mac)) throw new Exception("当前网卡没有 MAC 地址");
            string ipList = BuildIpList(net);
            t = t.Replace("__PC_IPS__", ipList).Replace("__PC_MAC__", mac).Replace("__CAR_PUBKEY__", pubKey).Replace("__REV_PRIVKEY__", revPriv);
            File.WriteAllText(Path.Combine(BaseDir, "fixip.sh"), t, new UTF8Encoding(false));
            string cmd = BuildCommand(ipList);
            BuildSector(cmd);
            File.WriteAllText(Path.Combine(BaseDir, "cmd_fixip.txt"), cmd, new UTF8Encoding(false));
            return cmd;
        }

        static int RunHidden(string exe, string args, int timeoutMs)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(exe, args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                using (Process p = Process.Start(psi))
                {
                    p.StandardOutput.ReadToEnd();
                    p.StandardError.ReadToEnd();
                    if (!p.WaitForExit(timeoutMs))
                    {
                        try { p.Kill(); } catch { }
                        return -1;
                    }
                    return p.ExitCode;
                }
            }
            catch { return -1; }
        }

        void EnsureFirewall()
        {
            string py = Path.Combine(BaseDir, @"pyruntime\pythonw.exe");
            foreach (int port in new int[] { PORT_HTTP, PORT_REV })
            {
                string name = "RootSSH TCP " + port;
                // 先删旧规则再重建：防止旧规则被停用、策略不对或只对某个网络配置生效
                RunHidden("netsh.exe", "advfirewall firewall delete rule name=\"" + name + "\"", 5000);
                string add = string.Format("advfirewall firewall add rule name=\"{0}\" dir=in action=allow protocol=TCP localport={1} profile=any enable=yes", name, port);
                int rc = RunHidden("netsh.exe", add, 8000);
                if (rc == 0) AppendLog("已放行 Windows 防火墙 TCP " + port + "（专用/公用网络）");
                else AppendLog("警告：Windows 防火墙放行 TCP " + port + " 失败（退出码 " + rc + "）；如车机隧道不通，请检查防火墙/杀毒软件");
            }
            if (File.Exists(py))
            {
                string pname = "RootSSH PythonW";
                RunHidden("netsh.exe", "advfirewall firewall delete rule name=\"" + pname + "\"", 5000);
                string padd = "advfirewall firewall add rule name=\"" + pname + "\" dir=in action=allow program=\"" + py + "\" profile=any enable=yes";
                int prc = RunHidden("netsh.exe", padd, 8000);
                if (prc != 0) AppendLog("提示：Windows 防火墙程序放行未成功（退出码 " + prc + "），TCP 端口规则仍会生效。");
            }
        }

        List<int> FindServerPids(string scriptName)
        {
            List<int> pids = new List<int>();
            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher(
                    "SELECT ProcessId,CommandLine FROM Win32_Process WHERE Name='pythonw.exe' OR Name='python.exe'"))
                {
                    foreach (ManagementObject o in s.Get())
                    {
                        string cmd = Convert.ToString(o["CommandLine"]);
                        if (string.IsNullOrEmpty(cmd)) continue;
                        if (cmd.IndexOf(scriptName, StringComparison.OrdinalIgnoreCase) < 0) continue;
                        try { pids.Add(Convert.ToInt32(o["ProcessId"])); } catch { }
                    }
                }
            }
            catch { }
            return pids;
        }

        void StopServerProcesses(string scriptName)
        {
            foreach (int pid in FindServerPids(scriptName))
            {
                try { Process.GetProcessById(pid).Kill(); } catch { }
            }
        }

        void StopServers()
        {
            if (busy) return;
            try
            {
                StopServerProcesses("agent_server.py");
                StopServerProcesses("rev_ssh_server.py");
                Thread.Sleep(500);
                AppendLog("后台 HTTP / SSH 服务已停止。");
                RefreshStatus();
            }
            catch (Exception ex) { AppendLog("停止服务失败：" + ex.Message); }
        }

        void StartPython(string script)
        {
            string exe = Path.Combine(BaseDir, @"pyruntime\pythonw.exe");
            string args = "\"" + Path.Combine(BaseDir, script) + "\"";
            ProcessStartInfo psi = new ProcessStartInfo(exe, args);
            psi.WorkingDirectory = BaseDir;
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            Process.Start(psi);
        }

        bool HasOwnServerProcess(string scriptName)
        {
            try
            {
                string baseFull = Path.GetFullPath(BaseDir).TrimEnd('\\') + "\\";
                using (ManagementObjectSearcher s = new ManagementObjectSearcher(
                    "SELECT ProcessId,CommandLine FROM Win32_Process WHERE Name='pythonw.exe' OR Name='python.exe'"))
                {
                    foreach (ManagementObject o in s.Get())
                    {
                        string cmd = Convert.ToString(o["CommandLine"]);
                        if (string.IsNullOrEmpty(cmd)) continue;
                        if (cmd.IndexOf(scriptName, StringComparison.OrdinalIgnoreCase) >= 0 &&
                            cmd.IndexOf(baseFull, StringComparison.OrdinalIgnoreCase) >= 0) return true;
                    }
                }
            }
            catch { }
            return false;
        }

        bool ProbeLocalFixip(out string detail)
        {
            detail = "";
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:8000/health");
                req.Proxy = null;
                req.Timeout = 1500;
                req.ReadWriteTimeout = 1500;
                req.KeepAlive = false;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (Stream s = resp.GetResponseStream())
                using (StreamReader sr = new StreamReader(s, Encoding.UTF8))
                {
                    string body = sr.ReadToEnd();
                    if (resp.StatusCode != HttpStatusCode.OK || body.IndexOf("RootSSHAgentOK", StringComparison.Ordinal) < 0)
                    {
                        detail = "端口 8000 返回的不是本程序的 HTTP 服务";
                        return false;
                    }
                }
                string fixPath = Path.Combine(BaseDir, "fixip.sh");
                if (!File.Exists(fixPath)) return true;
                HttpWebRequest req2 = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:8000/fixip.sh");
                req2.Proxy = null;
                req2.Timeout = 1500;
                req2.ReadWriteTimeout = 1500;
                req2.KeepAlive = false;
                using (HttpWebResponse resp2 = (HttpWebResponse)req2.GetResponse())
                using (Stream s2 = resp2.GetResponseStream())
                using (StreamReader sr2 = new StreamReader(s2, Encoding.UTF8))
                {
                    string body2 = sr2.ReadToEnd();
                    bool ours = resp2.StatusCode == HttpStatusCode.OK &&
                        body2.IndexOf("revwatch.sh", StringComparison.Ordinal) >= 0 &&
                        body2.IndexOf("__PC_IPS__", StringComparison.Ordinal) < 0;
                    if (!ours) detail = "端口 8000 返回的 fixip.sh 内容不正确";
                    return ours;
                }
            }
            catch (Exception ex)
            {
                detail = ex.GetType().Name + ": " + ex.Message;
                return false;
            }
        }

        bool StopForeignServerProcesses()
        {
            bool killed = false;
            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher(
                    "SELECT ProcessId,CommandLine FROM Win32_Process WHERE Name='pythonw.exe' OR Name='python.exe'"))
                {
                    foreach (ManagementObject o in s.Get())
                    {
                        string cmd = Convert.ToString(o["CommandLine"]);
                        if (string.IsNullOrEmpty(cmd)) continue;
                        if (cmd.IndexOf("agent_server.py", StringComparison.OrdinalIgnoreCase) < 0 &&
                            cmd.IndexOf("rev_ssh_server.py", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        if (cmd.IndexOf(BaseDir, StringComparison.OrdinalIgnoreCase) >= 0) continue;
                        try { Process.GetProcessById(Convert.ToInt32(o["ProcessId"])).Kill(); killed = true; } catch { }
                    }
                }
            }
            catch { }
            return killed;
        }

        static string RevServerMarkerPath()
        {
            return Path.Combine(Path.GetDirectoryName(RuntimePack.RuntimeDir), "rev_server_version.txt");
        }

        static bool IsRevServerVersionCurrent()
        {
            try
            {
                string p = RevServerMarkerPath();
                return File.Exists(p) && File.ReadAllText(p, Encoding.UTF8).Trim() == RevServerVersion;
            }
            catch { return false; }
        }

        static void MarkRevServerVersion()
        {
            try { File.WriteAllText(RevServerMarkerPath(), RevServerVersion, new UTF8Encoding(false)); } catch { }
        }

        void EnsureServers()
        {
            if (StopForeignServerProcesses()) Thread.Sleep(700);
            else Thread.Sleep(120);
            string probeDetail = "";
            bool h = IsPortListening(PORT_HTTP);
            bool r = IsPortListening(PORT_REV);
            bool httpGood = h && ProbeLocalFixip(out probeDetail);
            if (!httpGood)
            {
                StopServerProcesses("agent_server.py");
                Thread.Sleep(250);
                StartPython("agent_server.py");
            }
            if (!r || !IsRevServerVersionCurrent() || !HasOwnServerProcess("rev_ssh_server.py"))
            {
                lock (tunnelRestartGate)
                {
                    StopServerProcesses("rev_ssh_server.py");
                    Thread.Sleep(250);
                    StartPython("rev_ssh_server.py");
                }
                MarkRevServerVersion();
            }
            httpGood = false;
            for (int i = 0; i < 32; i++)
            {
                if (ProbeLocalFixip(out probeDetail)) { httpGood = true; break; }
                Thread.Sleep(250);
            }
            if (!httpGood)
            {
                if (IsPortListening(PORT_HTTP))
                    throw new Exception("本机 8000 端口被其他程序占用，或 HTTP 服务返回异常（" + probeDetail + "）。请关闭占用 8000 的程序后重试，并检查杀毒/防火墙是否拦截 pythonw.exe。");
                throw new Exception("HTTP 8000 没启动，请查看 agent_srv.log（常见原因：杀毒软件拦截内置 pythonw.exe）。");
            }
            bool revGood = false;
            for (int i = 0; i < 32; i++)
            {
                if (IsPortListening(PORT_REV) && HasOwnServerProcess("rev_ssh_server.py")) { revGood = true; break; }
                Thread.Sleep(250);
            }
            if (!revGood)
            {
                if (IsPortListening(PORT_REV))
                    throw new Exception("本机 2222 端口被其他程序占用（反向 SSH 服务没起来）。请关闭占用 2222 的程序后重试。");
                throw new Exception("反向 SSH 2222 没启动，请查看 rev_ssh.log（常见原因：杀毒软件拦截内置 pythonw.exe）。");
            }
            AppendLog("后台服务自检通过：HTTP 8000 可读取 fixip.sh / 反向 SSH 2222 正常监听");
            AppendLog("安全提醒：若 SSH 被拦截或 EXE 被报木马，请退出电脑管家/360/火绒，或把本程序和文件夹加入信任区。");
        }

        static bool CheckTargetConflict(int diskIndex, long targetLba, out string reason)
        {
            reason = "";
            byte[] mbr = RawDisk.ReadSector(diskIndex, 0);
            if (mbr[510] != 0x55 || mbr[511] != 0xAA)
            {
                reason = "U 盘没有 MBR 分区表";
                return true;
            }
            bool found = false;
            for (int i = 0; i < 4; i++)
            {
                int off = 446 + i * 16;
                byte type = mbr[off + 4];
                if (type == 0) continue;
                uint start = BitConverter.ToUInt32(mbr, off + 8);
                uint count = BitConverter.ToUInt32(mbr, off + 12);
                long end = (long)start + (long)count - 1;
                found = true;
                if (targetLba >= start && targetLba <= end)
                {
                    reason = "目标扇区落在已有分区内（分区结束 LBA=" + end + "），末尾没有预留空区";
                    return true;
                }
            }
            if (!found)
            {
                reason = "MBR 中没有分区项";
                return true;
            }
            return false;
        }

        static void ValidateMbr(byte[] mbr, long targetLba)
        {
            if (mbr == null || mbr.Length < 512) throw new Exception("MBR 读取失败");
            if (mbr[510] != 0x55 || mbr[511] != 0xAA) throw new Exception("磁盘 0 扇区没有 MBR 签名 55 AA");
            bool found = false;
            for (int i = 0; i < 4; i++)
            {
                int off = 446 + i * 16;
                byte type = mbr[off + 4];
                if (type == 0) continue;
                uint start = BitConverter.ToUInt32(mbr, off + 8);
                uint count = BitConverter.ToUInt32(mbr, off + 12);
                long end = (long)start + (long)count - 1;
                found = true;
                if (targetLba >= start && targetLba <= end)
                    throw new Exception("目标扇区 N-2 落在分区内（分区结束 LBA=" + end + "）");
            }
            if (!found) throw new Exception("MBR 中没有分区项");
        }

        string RunDiskpart(int diskIndex, ulong sizeBytes)
        {
            long totalMB = (long)(sizeBytes / (1024UL * 1024UL));
            long partMB = Math.Min(totalMB - 64, 32000);
            if (partMB < 300) throw new Exception("U 盘容量太小（" + totalMB + " MB）");
            string script = "select disk " + diskIndex + "\r\n" +
                "attributes disk clear readonly\r\n" +
                "clean\r\n" +
                "convert mbr\r\n" +
                "create partition primary size=" + partMB + "\r\n" +
                "select partition 1\r\n" +
                "format fs=fat32 quick label=CARCMD\r\n" +
                "assign\r\n" +
                "exit\r\n";
            string tmp = Path.Combine(Path.GetTempPath(), "trs_dp_" + Guid.NewGuid().ToString("N") + ".txt");
            File.WriteAllText(tmp, script, Encoding.ASCII);
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("diskpart.exe", "/s \"" + tmp + "\"");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                using (Process p = Process.Start(psi))
                {
                    string o = p.StandardOutput.ReadToEnd();
                    string e = p.StandardError.ReadToEnd();
                    if (!p.WaitForExit(120000))
                    {
                        try { p.Kill(); } catch { }
                        throw new Exception("diskpart 超时");
                    }
                    if (p.ExitCode != 0) throw new Exception("diskpart 失败（退出码 " + p.ExitCode + "）");
                    return o;
                }
            }
            finally
            {
                try { File.Delete(tmp); } catch { }
            }
        }

        void WriteUsbPayload(DiskInfo disk, byte[] payload, string cmd, bool rebuild)
        {
            if (rebuild)
            {
                AppendLog("正在清空并重新制作 U 盘（留出末尾未分配空间）...");
                RunDiskpart(disk.Index, disk.Size);
                Thread.Sleep(1800);
            }
            // diskpart 后重新向物理盘取精确容量，确保 N-2 是真正的倒数第二个扇区
            disk.RefreshExactSize();
            if (!disk.SizeExact) throw new Exception("无法读取 U 盘真实容量，已停止写入，避免写错扇区");
            long total = disk.TotalSectors;
            if (total < 2) throw new Exception("U 盘扇区数异常");
            long targetLba = total - 2;
            AppendLog(string.Format("U 盘精确容量 {0} 字节，总扇区 {1}，目标 LBA={2}", disk.Size, total, targetLba));
            byte[] mbr = null;
            for (int attempt = 0; attempt < 8; attempt++)
            {
                try
                {
                    mbr = RawDisk.ReadSector(disk.Index, 0);
                    if (mbr != null && mbr[510] == 0x55 && mbr[511] == 0xAA) break;
                }
                catch { }
                Thread.Sleep(400);
            }
            ValidateMbr(mbr, targetLba);
            byte[] orig = RawDisk.ReadSector(disk.Index, targetLba);
            string backupDir = Path.Combine(BaseDir, "backups");
            Directory.CreateDirectory(backupDir);
            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            string bpath = Path.Combine(backupDir, string.Format("Disk{0}_LBA{1}_{2}.bin", disk.Index, targetLba, stamp));
            File.WriteAllBytes(bpath, orig);
            File.WriteAllText(bpath + ".txt",
                "disk=PhysicalDrive" + disk.Index + "\r\nmodel=" + disk.Model + "\r\nlba=" + targetLba +
                "\r\norig_sha256=" + Sha256Hex(orig) + "\r\nnew_sha256=" + Sha256Hex(payload) +
                "\r\ncommand=" + cmd + "\r\n", new UTF8Encoding(false));
            AppendLog("原扇区已备份：" + bpath);
            bool ok = false;
            for (int attempt = 1; attempt <= 2 && !ok; attempt++)
            {
                RawDisk.WriteSector(disk.Index, targetLba, payload);
                byte[] back = RawDisk.ReadSector(disk.Index, targetLba);
                if (BytesEqual(back, payload)) { ok = true; break; }
                AppendLog("第 " + attempt + " 次写入后回读不一致，重试...");
                Thread.Sleep(400);
            }
            if (!ok)
            {
                try { RawDisk.WriteSector(disk.Index, targetLba, orig); } catch { }
                throw new Exception("写入后回读不一致，已尝试恢复原扇区。备份：" + bpath);
            }
            AppendLog(string.Format("U 盘扇区写入成功并回读一致：LBA={0}，载荷 {1} 字节", targetLba, Encoding.UTF8.GetBytes(cmd).Length + Encoding.ASCII.GetBytes(PrefixText).Length));
        }

        string RunLvmPythonBuild(string ipList, string outPath, string mode)
        {
            string rt = BaseDir.TrimEnd('\\');
            string script = Path.Combine(rt, "lvm_usb.py");
            if (!File.Exists(script)) throw new Exception("缺少 lvm_usb.py，请重新下载新版 EXE");
            bool isAtom = string.Equals(mode, "atom", StringComparison.OrdinalIgnoreCase);
            string args = "-X utf8 \"" + script + "\" --build --mode " + (isAtom ? "atom" : "amd")
                + (isAtom ? " --tunnel-port " + PORT_TUNNEL : "")
                + " --ips \"" + ipList + "\" --port " + PORT_REV
                + " --runtime \"" + rt + "\" --out \"" + outPath + "\"";
            ProcessStartInfo psi = new ProcessStartInfo(Path.Combine(rt, @"pyruntime\python.exe"), args);
            psi.WorkingDirectory = rt;
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.StandardErrorEncoding = Encoding.UTF8;
            using (Process p = Process.Start(psi))
            {
                if (!p.WaitForExit(60000))
                {
                    try { p.Kill(); } catch { }
                    throw new Exception("300.12 镜像生成超时");
                }
                string o = p.StandardOutput.ReadToEnd();
                string e = p.StandardError.ReadToEnd();
                if (p.ExitCode != 0)
                    throw new Exception("300.12 镜像生成失败：" + (e.Length > 0 ? e.Trim() : o.Trim()));
                return o;
            }
        }

        void LvmCheck()
        {
            if (busy) return;
            DiskInfo disk = SelectedDisk();
            if (disk == null) { MessageBox.Show("请先插入 U 盘，然后点「刷新 U 盘」。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            LvmOpResult r = LvmUsb.Inspect(disk.Index);
            AppendLog("300.12 AMD/Atom 盘检查：" + r.Msg);
            MessageBox.Show(r.Msg, r.Ok ? "300.12 AMD/Atom 盘检查" : "检查失败", MessageBoxButtons.OK,
                r.Ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        }

        async Task LvmMakeAsync(string mode)
        {
            if (busy) return;
            NetAdapterInfo net = SelectedNet();
            if (net == null) { MessageBox.Show("请先选择电脑网卡。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            DiskInfo disk = SelectedDisk();
            if (disk == null) { MessageBox.Show("请先插入专用 U 盘，然后点「刷新 U 盘」。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            if (disk.BytesPerSector != 512) { MessageBox.Show("这块 U 盘扇区大小不是 512 字节，300.12 镜像需要 512 字节扇区的 U 盘。", "不支持", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            if (!disk.SizeExact || disk.Size < (ulong)LvmUsb.ImageSize)
            {
                MessageBox.Show("无法读取 U 盘真实容量，或 U 盘实际容量小于 128 MiB（134,217,728 字节）。\r\n300.12 镜像必须整盘写入 512 字节扇区、实际容量足够的专用 U 盘；建议用 8GB 普通 U 盘（实测 8,053,063,680 字节）。\r\n请换一块 U 盘并以管理员身份运行。", "容量不足", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            string ipList = BuildIpList(net);
            bool isAtom = string.Equals(mode, "atom", StringComparison.OrdinalIgnoreCase);
            string modeName = isAtom ? "300.12 Atom" : "300.12 AMD";
            string hwDesc = isAtom
                ? "车机系统 2026.26.300.12（Intel Atom MCU2 / goldmont；使用 Atom 专用基础镜像）"
                : "车机系统 2026.26.300.12（AMD / INFOZ x86_64；其他版本以实车结果为准）";
            string imgPath = Path.Combine(BaseDir, isAtom ? "lvm_atom_usb.img" : "lvm_B_66030_usb.img");
            string confirm = "即将把 " + modeName + " 整盘镜像写入这块 U 盘，U 盘原有文件会全部清空！\n\n"
                + "磁盘：" + disk.ToString() + "\n"
                + "电脑 IP：" + ipList + "\n"
                + "镜像大小：128 MiB（" + (isAtom ? "Atom 专用 loader+LVM 元数据" : "B_66030 LBA0 加载器") + " + LBA 131072 SSH root 代理）\n\n"
                + "插车要求：\n"
                + "· " + hwDesc + "\n"
                + "· P 档、车辆静止、车机屏幕点亮并完全唤醒\n"
                + "· 只保留这一块 U 盘：拔掉行车记录仪 U 盘，最好摘掉 USB Hub，直插车机 USB 口\n"
                + "· 插入后等待 5~10 秒再拔掉\n\n"
                + "写盘后会逐字节回读校验 128 MiB。制作后 Windows 可能提示“需要格式化”，不要点格式化，直接插到 " + modeName + " 车机使用。\n\n确认继续？";
            if (MessageBox.Show(confirm, "确认制作 " + modeName + " 触发盘", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;
            SetBusy(true);
            try
            {
                PrepareFixip(net);
                AppendLog("已准备 " + modeName + " 触发盘：电脑 IP " + ipList + "，反向端口 " + PORT_REV + "，密钥使用本机自动生成的 SSH 密钥");
                EnsureFirewall();
                await Task.Run(() => EnsureServers());
                string json = await Task.Run(() => RunLvmPythonBuild(ipList, imgPath, mode));
                if (json.IndexOf("\"ok\":true", StringComparison.Ordinal) < 0 && json.IndexOf("\"ok\": true", StringComparison.Ordinal) < 0)
                    throw new Exception("镜像生成返回异常：" + json.Trim());
                byte[] image = File.ReadAllBytes(imgPath);
                if (image.Length != (int)LvmUsb.ImageSize)
                    throw new Exception("生成的镜像大小异常：" + image.Length + " 字节");
                AppendLog(modeName + " 触发盘已生成：128 MiB，LBA 131072 SSH 代理已注入本机密钥；插车须 P 档/屏幕唤醒/只插此 U 盘，等 5~10 秒再拔");
                LvmOpResult wr = await Task.Run(() => LvmUsb.Write(disk.Index, image));
                if (!wr.Ok) throw new Exception(wr.Msg);
                AppendLog(wr.Msg);
                try { File.Delete(imgPath); } catch { }
                lblLvmInfo.Text = "已写入 " + modeName + " 盘；P 档+屏幕唤醒+只插此 U 盘，插车等 5~10 秒再拔";
                UpdateDiskInfo();
                RefreshStatus();
                MessageBox.Show(modeName + " 触发盘制作完成，128 MiB 整盘回读校验通过！\n\n现在把 U 盘插到 " + modeName + " 车机 USB 口：\n· P 档、车辆静止、车机屏幕点亮并完全唤醒\n· 先拔掉行车记录仪 U 盘，最好摘掉 USB Hub，只插这一块 U 盘，直插车机 USB 口\n· 插入后等待 5~10 秒再拔掉（工具检测到 SSH 已连通即可提前操作）\n\n工具会自动等待并检测 SSH 通道。\n注意：Windows 若提示“需要格式化”，不要点格式化，直接插车。",
                    "成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                AppendLog(modeName + " 制作失败：" + ex.Message);
                MessageBox.Show("制作失败：\n" + ex.Message, "失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                SetBusy(false);
                RefreshStatus();
            }
        }

        async Task OneClickAsync()
        {
            if (busy) return;
            NetAdapterInfo net = SelectedNet();
            if (net == null) { MessageBox.Show("请先选择电脑网卡。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            DiskInfo disk = SelectedDisk();
            if (disk == null) { MessageBox.Show("请先插入专用 U 盘，然后点「刷新 U 盘」。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            if (disk.BytesPerSector != 512) { MessageBox.Show("这块 U 盘扇区大小不是 512 字节，换一块 U 盘。", "不支持", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            if (!disk.SizeExact) { MessageBox.Show("无法读取 U 盘真实容量（可能没有管理员权限或 U 盘被占用）。\r\n为防止写错扇区，已停止制作，请以管理员身份重新运行本工具。", "无法读取真实容量", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            if (string.IsNullOrEmpty(net.Mac)) { MessageBox.Show("当前网卡没有 MAC 地址，换一个网卡。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            string cmd;
            byte[] payload;
            long total = disk.TotalSectors;
            long targetLba = total - 2;
            bool needRebuild = false;
            try
            {
                cmd = BuildCommand(BuildIpList(net));
                payload = BuildSector(cmd);
                string reason;
                try { needRebuild = CheckTargetConflict(disk.Index, targetLba, out reason); }
                catch (Exception ex) { MessageBox.Show("读取 U 盘分区表失败：\n" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error); return; }
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "载荷无效", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            string confirm;
            if (needRebuild)
            {
                confirm = "这块 U 盘末尾没有预留空区，需要清空整块 U 盘重新制作，里面的文件会全部丢失！\n\n" +
                    "磁盘：" + disk.ToString() + "\n" +
                    "电脑 IP：" + net.IP + "\n\n确认清空并重新制作？";
            }
            else
            {
                confirm = "即将往这块 U 盘末尾扇区写入 root 触发命令（不会清空里面的文件）：\n\n" +
                    "磁盘：" + disk.ToString() + "\n" +
                    "目标扇区：LBA " + targetLba + "\n" +
                    "电脑 IP：" + net.IP + "\n\n确认继续？";
            }
            if (MessageBox.Show(confirm, "确认一键制作", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;
            SetBusy(true);
            try
            {
                PrepareFixip(net);
                AppendLog("已生成 fixip.sh 与触发命令（电脑 IP " + net.IP + "，MAC " + net.Mac + "）");
                EnsureFirewall();
                EnsureServers();
                await Task.Run(() => WriteUsbPayload(disk, payload, cmd, needRebuild));
                AppendLog("U 盘 root 触发盘制作完成。");
                RefreshStatus();
                MessageBox.Show("U 盘制作完成并校验通过！\n\n现在把 U 盘插到车机 USB 口，等 5~10 秒后拔掉。\n工具会自动等待并检测 SSH 通道。",
                    "成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                AppendLog("一键制作失败：" + ex.Message);
                MessageBox.Show("制作失败：\n" + ex.Message, "失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                SetBusy(false);
                RefreshStatus();
            }
        }

        async Task StartOnlyAsync()
        {
            if (busy) return;
            NetAdapterInfo net = SelectedNet();
            if (net == null) { MessageBox.Show("请先选择电脑网卡。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            if (string.IsNullOrEmpty(net.Mac)) { MessageBox.Show("当前网卡没有 MAC 地址。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            SetBusy(true);
            try
            {
                PrepareFixip(net);
                AppendLog("已更新 fixip.sh（电脑 IP " + net.IP + "）");
                EnsureFirewall();
                await Task.Run(() => EnsureServers());
                RefreshStatus();
                MessageBox.Show("SSH 通道服务已启动。\n\n如果 U 盘已经做好且电脑 IP 没变：把 U 盘插到车机 USB 口，等 5~10 秒后拔掉即可。\n如果电脑换了 Wi-Fi / IP 变了，请改用对应系统的制作按钮重新制作。",
                    "已启动", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                AppendLog("启动 SSH 通道失败：" + ex.Message);
                MessageBox.Show("启动失败：\n" + ex.Message, "失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                SetBusy(false);
                RefreshStatus();
            }
        }

        void OpenSshWindow()
        {
            try
            {
                string ssh = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"System32\OpenSSH\ssh.exe");
                if (!File.Exists(ssh))
                {
                    MessageBox.Show("系统缺少 OpenSSH 客户端（需要 Windows 10/11 自带的 ssh.exe）。", "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
                string key = Path.Combine(BaseDir, @"ssh\id_car");
                string args = string.Format("/k \"\"{0}\" -o StrictHostKeyChecking=no -o UserKnownHostsFile=NUL -i \"{1}\" -p 2200 root@127.0.0.1\"", ssh, key);
                ProcessStartInfo psi = new ProcessStartInfo("cmd.exe", args);
                psi.UseShellExecute = true;
                Process.Start(psi);
            }
            catch (Exception ex)
            {
                MessageBox.Show("打开 SSH 失败：\n" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }

    static class Program
    {
        [DllImport("user32.dll")]
        static extern bool SetProcessDPIAware();

        static bool IsAdministrator()
        {
            try
            {
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                    return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }

        [STAThread]
        static void Main(string[] args)
        {
            string integrityError;
            if (!IntegrityGuard.Verify(out integrityError))
            {
                bool testMode = args != null && args.Length > 0 && args[0].StartsWith("--", StringComparison.Ordinal);
                if (testMode)
                {
                    try { File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "rootssh_integrity.txt"), "INTEGRITY_FAIL " + integrityError, Encoding.UTF8); } catch { }
                }
                else
                {
                    MessageBox.Show("程序文件被改动或损坏，无法启动：\n" + integrityError + "\n请重新获取原版 EXE。", "程序校验失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                Environment.ExitCode = 9;
                return;
            }

            if (args != null && args.Length >= 4 && args[0] == "--startuptest")
            {
                string startOut = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "rootssh_startuptest.txt");
                string startPng = args[3] + ".png";
                string info = "NOT_RUN";
                bool startOk = false;
                try
                {
                    try { SetProcessDPIAware(); } catch { }
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    using (StartupCheckForm f = new StartupCheckForm(args[1], args[2]))
                    {
                        f.ResultReady += delegate
                        {
                            startOk = f.TestOk;
                            try
                            {
                                f.Refresh();
                                Application.DoEvents();
                                Rectangle rc = f.Bounds;
                                using (Bitmap bmp = new Bitmap(rc.Width, rc.Height))
                                {
                                    using (Graphics g = Graphics.FromImage(bmp))
                                        g.CopyFromScreen(rc.Location, Point.Empty, rc.Size);
                                    bmp.Save(startPng, ImageFormat.Png);
                                }
                                info = "OK=" + f.TestOk + " CODE=" + f.TestCode + " NET=" + f.TestNetworkError + " NEED_REENTER=" + f.NeedReenter + " MSG=" + f.TestStatus;
                            }
                            catch (Exception exShot) { info = "SHOT_ERROR " + exShot.Message; Environment.ExitCode = 5; }
                            if (!f.TestOk)
                            {
                                System.Windows.Forms.Timer closeFail = new System.Windows.Forms.Timer();
                                closeFail.Interval = 350;
                                closeFail.Tick += delegate { closeFail.Stop(); closeFail.Dispose(); f.CloseNowForTest(); };
                                closeFail.Start();
                            }
                        };
                        f.Shown += delegate
                        {
                            System.Windows.Forms.Timer guard = new System.Windows.Forms.Timer();
                            guard.Interval = 25000;
                            guard.Tick += delegate
                            {
                                guard.Stop(); guard.Dispose();
                                if (info == "NOT_RUN") { info = "TIMEOUT"; Environment.ExitCode = 6; }
                                f.CloseNowForTest();
                            };
                            guard.Start();
                        };
                        Application.Run(f);
                    }
                    if (startOk) Environment.ExitCode = 0;
                    else if (Environment.ExitCode == 0) Environment.ExitCode = 2;
                    File.WriteAllText(startOut, info + " DIALOG=" + (startOk ? "OK" : "CLOSED"), new UTF8Encoding(false));
                }
                catch (Exception ex)
                {
                    try { File.WriteAllText(startOut, "STARTUP_ERROR " + ex.ToString(), Encoding.UTF8); } catch { }
                    Environment.ExitCode = 7;
                }
                return;
            }

            if (args != null && args.Length >= 3 && args[0] == "--aitest")
            {
                int code = 1;
                string outPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "rootssh_aitest.txt");
                try
                {
                    RuntimePack.EnsureExtracted();
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    MainForm f = new MainForm();
                    string info = f.ExerciseAiNetworkForTest(args[1], args[2]);
                    File.WriteAllText(outPath, info, new UTF8Encoding(false));
                    code = 0;
                }
                catch (Exception ex)
                {
                    try { File.WriteAllText(outPath, "AI_NET_ERROR " + ex.ToString(), Encoding.UTF8); } catch { }
                    code = 5;
                }
                Environment.ExitCode = code;
                return;
            }

            if (args != null && args.Length >= 4 && args[0] == "--gatetest")
            {
                string gateOut = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "rootssh_gatetest.txt");
                string gatePng = args[3] + ".png";
                string info = "NOT_RUN";
                bool gateOk = false;
                string testLicRoot = args.Length >= 5 ? args[4] : null;
                if (!string.IsNullOrEmpty(testLicRoot)) LicenseStore.RootOverride = testLicRoot;
                try
                {
                    try { SetProcessDPIAware(); } catch { }
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    using (ActivationForm f = new ActivationForm(args[1], args[2], !string.IsNullOrEmpty(testLicRoot)))
                    {
                        f.ResultReady += delegate
                        {
                            gateOk = f.TestOk;
                            try
                            {
                                f.Refresh();
                                Application.DoEvents();
                                Rectangle rc = f.Bounds;
                                using (Bitmap bmp = new Bitmap(rc.Width, rc.Height))
                                {
                                    using (Graphics g = Graphics.FromImage(bmp))
                                        g.CopyFromScreen(rc.Location, Point.Empty, rc.Size);
                                    bmp.Save(gatePng, ImageFormat.Png);
                                }
                                info = "OK=" + f.TestOk + " CODE=" + f.TestCode + " NET=" + f.TestNetworkError + " MSG=" + f.TestStatus;
                            }
                            catch (Exception exShot) { info = "SHOT_ERROR " + exShot.Message; Environment.ExitCode = 5; }
                            if (!f.TestOk)
                            {
                                System.Windows.Forms.Timer closeFail = new System.Windows.Forms.Timer();
                                closeFail.Interval = 300;
                                closeFail.Tick += delegate { closeFail.Stop(); closeFail.Dispose(); if (!f.IsDisposed) f.Close(); };
                                closeFail.Start();
                            }
                        };
                        f.Shown += delegate
                        {
                            System.Windows.Forms.Timer t = new System.Windows.Forms.Timer();
                            t.Interval = 450;
                            t.Tick += delegate { t.Stop(); t.Dispose(); f.SetCardForTest(args[2]); f.SubmitForTest(); };
                            t.Start();
                            System.Windows.Forms.Timer guard = new System.Windows.Forms.Timer();
                            guard.Interval = 25000;
                            guard.Tick += delegate
                            {
                                guard.Stop(); guard.Dispose();
                                if (info == "NOT_RUN") { info = "TIMEOUT"; Environment.ExitCode = 6; }
                                if (!f.IsDisposed) f.Close();
                            };
                            guard.Start();
                        };
                        Application.Run(f);
                    }
                    if (gateOk) Environment.ExitCode = 0;
                    else if (Environment.ExitCode == 0) Environment.ExitCode = 2;
                    bool savedLic = false;
                    try { savedLic = LicenseStore.IsLocallyActivated(); } catch { }
                    File.WriteAllText(gateOut, info + " DIALOG=" + (gateOk ? "OK" : "CLOSED") + " SAVED=" + savedLic, new UTF8Encoding(false));
                }
                catch (Exception ex)
                {
                    try { File.WriteAllText(gateOut, "GATE_ERROR " + ex.ToString(), Encoding.UTF8); } catch { }
                    Environment.ExitCode = 7;
                }
                finally { LicenseStore.RootOverride = null; }
                return;
            }

            if (args != null && args.Length > 0 && args[0] == "--carplaystatus")
            {
                string outPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "rootssh_carplaystatus.txt");
                try
                {
                    using (MainForm f = new MainForm())
                    {
                        string s = f.RunCarPlayStatusForTest();
                        File.WriteAllText(outPath, s, new UTF8Encoding(false));
                    }
                }
                catch (Exception ex) { try { File.WriteAllText(outPath, "ERROR " + ex, Encoding.UTF8); } catch { } Environment.ExitCode = 1; }
                return;
            }

            if (args != null && args.Length > 0 && args[0] == "--carplaytest")
            {
                string outPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "rootssh_carplaytest.txt");
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e)
                {
                    try { File.WriteAllText(outPath, "UNHANDLED " + e.Exception, Encoding.UTF8); } catch { }
                    Environment.ExitCode = 9;
                };
                try
                {
                    using (MainForm f = new MainForm())
                    {
                        string r = f.RunCarPlayInstallForTest();
                        File.WriteAllText(outPath, r, new UTF8Encoding(false));
                        Environment.ExitCode = r.IndexOf("RESULT_OK=True", StringComparison.Ordinal) >= 0 ? 0 : 1;
                    }
                }
                catch (Exception ex)
                {
                    try { File.WriteAllText(outPath, "ERROR " + ex, Encoding.UTF8); } catch { }
                    Environment.ExitCode = 2;
                }
                return;
            }

            if (args != null && args.Length > 0 && args[0] == "--carplayuitest")
            {
                string outPng = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "rootssh_carplayuitest.png");
                string outTxt = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "rootssh_carplayuitest.txt");
                string info = "NOT_RUN";
                try
                {
                    using (MainForm f = new MainForm())
                    {
                        f.StartPosition = FormStartPosition.Manual;
                        f.Location = new Point(0, 0);
                        f.Shown += delegate
                        {
                            System.Windows.Forms.Timer t = new System.Windows.Forms.Timer();
                            t.Interval = 900;
                            t.Tick += delegate
                            {
                                t.Stop(); t.Dispose();
                                try
                                {
                                    f.SwitchToCarPlayPageForTest();
                                    Application.DoEvents();
                                    Thread.Sleep(400);
                                    Application.DoEvents();
                                    f.Activate();
                                    f.Refresh();
                                    Application.DoEvents();
                                    Rectangle rc = f.Bounds;
                                    using (Bitmap bmp = new Bitmap(rc.Width, rc.Height))
                                    {
                                        f.DrawToBitmap(bmp, new Rectangle(0, 0, rc.Width, rc.Height));
                                        bmp.Save(outPng, ImageFormat.Png);
                                    }
                                    info = f.CarPlayUiSnapshotForTest();
                                    File.WriteAllText(outTxt, info, new UTF8Encoding(false));
                                }
                                catch (Exception exShot)
                                {
                                    info = "SHOT_ERROR " + exShot.Message;
                                    try { File.WriteAllText(outTxt, info, Encoding.UTF8); } catch { }
                                    Environment.ExitCode = 5;
                                }
                                if (!f.IsDisposed) f.Close();
                            };
                            t.Start();
                            System.Windows.Forms.Timer guard = new System.Windows.Forms.Timer();
                            guard.Interval = 15000;
                            guard.Tick += delegate
                            {
                                guard.Stop(); guard.Dispose();
                                if (info == "NOT_RUN") { info = "TIMEOUT"; try { File.WriteAllText(outTxt, info, Encoding.UTF8); } catch { } Environment.ExitCode = 6; }
                                if (!f.IsDisposed) f.Close();
                            };
                            guard.Start();
                        };
                        Application.Run(f);
                    }
                }
                catch (Exception ex)
                {
                    try { File.WriteAllText(outTxt, "ERROR " + ex, Encoding.UTF8); } catch { }
                    Environment.ExitCode = 7;
                }
                return;
            }

            if (args != null && args.Length > 0 && args[0] == "--selftest")
            {
                int code = 1;
                string outPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "rootssh_selftest.txt");
                try
                {
                    string baseDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
                    string runtimeDir = RuntimePack.EnsureExtracted();
                    string tpl = File.ReadAllText(Path.Combine(runtimeDir, "fixip.template.sh"), new UTF8Encoding(false));
                    bool runtimeReady = RuntimePack.IsReady() && File.Exists(Path.Combine(runtimeDir, @"pyruntime\pythonw.exe"));
                    bool tokens = tpl.IndexOf("__PC_IPS__", StringComparison.Ordinal) >= 0 && tpl.IndexOf("__PC_MAC__", StringComparison.Ordinal) >= 0
                        && tpl.IndexOf("__CAR_PUBKEY__", StringComparison.Ordinal) >= 0 && tpl.IndexOf("__REV_PRIVKEY__", StringComparison.Ordinal) >= 0;
                    bool keysOk = true;
                    foreach (string krel in new string[] { @"ssh\id_car", @"ssh\id_car.pub", @"ssh\id_rev", @"ssh\id_rev.pub", @"ssh\host_rev_key", @"ssh\host_rev_key.pub" })
                    {
                        string kp = Path.Combine(runtimeDir, krel);
                        if (!File.Exists(kp) || new FileInfo(kp).Length == 0) keysOk = false;
                    }
                    string cmd = MainForm.BuildCommand("192.168.137.1");
                    byte[] sec = MainForm.BuildSector(cmd);
                    bool payloadOk = sec.Length == 512 && Encoding.ASCII.GetString(sec, 0, 34).StartsWith("Intel Raid");
                    bool rejectNl = false;
                    try { MainForm.BuildSector("a\nb"); } catch { rejectNl = true; }
                    bool rejectLong = false;
                    try { MainForm.BuildSector(new string('x', 600)); } catch { rejectLong = true; }
                    List<NetAdapterInfo> nets = NetAdapterInfo.GetActiveAdapters();
                    bool skipped;
                    List<DiskInfo> disks = DiskInfo.GetUsbDisks(out skipped);
                    StringBuilder sb = new StringBuilder();
                    sb.AppendLine("tokens=" + tokens);
                    sb.AppendLine("keys_auto=" + keysOk);
                    sb.AppendLine("runtime_ready=" + runtimeReady);
                    sb.AppendLine("command=" + cmd);
                    sb.AppendLine("payload_len=" + (Encoding.ASCII.GetBytes("Intel Raid ISM Cfg Sig. \nE:REMOVE_CMD=").Length + Encoding.UTF8.GetBytes(cmd).Length));
                    sb.AppendLine("payload_ok=" + payloadOk);
                    sb.AppendLine("reject_newline=" + rejectNl);
                    sb.AppendLine("reject_long=" + rejectLong);
                    sb.AppendLine("net_count=" + nets.Count);
                    foreach (NetAdapterInfo n in nets) sb.AppendLine("NET " + n.Name + " " + n.IP + " " + n.Mac);
                    sb.AppendLine("usb_count=" + disks.Count);
                    foreach (DiskInfo d in disks) sb.AppendLine("USB " + d.ToString());
                    ConfigCatalogTestInfo cinfo = ConfigCatalog.SelfTest();
                    sb.AppendLine("config_ok=" + cinfo.Ok);
                    sb.AppendLine("config_total=" + cinfo.Total);
                    sb.AppendLine("config_bool=" + cinfo.BoolCount);
                    sb.AppendLine("config_text=" + cinfo.TextCount);
                    sb.AppendLine("config_readonly=" + cinfo.ReadOnlyCount);
                    int sampleRows = 0;
                    string samplePath = Path.Combine(baseDir, "ldvs_live_20261220_0015.txt");
                    if (File.Exists(samplePath)) sampleRows = MainForm.ParseLdvsFileForTest(samplePath);
                    sb.AppendLine("parse_sample_rows=" + sampleRows);
                    string parseCompatTest = MainForm.ParseLdvsCompatSelfTest();
                    sb.AppendLine("config_parse_test=" + parseCompatTest);
                    bool parseCompatOk = parseCompatTest.StartsWith("ok=True", StringComparison.Ordinal);
                    string licenseTest = LicenseStore.SelfTest();
                    sb.AppendLine("license_test=" + licenseTest);
                    bool licenseOk = licenseTest.StartsWith("ok=True", StringComparison.Ordinal);
                    string usbToolsTest = MainForm.UsbToolsSelfTest();
                    sb.AppendLine("usbtools_test=" + usbToolsTest);
                    bool usbToolsOk = usbToolsTest.StartsWith("ok=True", StringComparison.Ordinal);
                    string lvmTest = LvmUsb.SelfTest(runtimeDir);
                    sb.AppendLine("lvm_test=" + lvmTest);
                    bool lvmOk = lvmTest.StartsWith("ok=True", StringComparison.Ordinal);
                    File.WriteAllText(outPath, sb.ToString(), new UTF8Encoding(false));
                    code = (tokens && keysOk && runtimeReady && payloadOk && rejectNl && rejectLong && nets.Count >= 1 && cinfo.Ok && licenseOk && usbToolsOk && lvmOk && parseCompatOk && (sampleRows == 0 || sampleRows >= 6000)) ? 0 : 1;
                }
                catch (Exception ex)
                {
                    try { File.WriteAllText(outPath, "ERROR " + ex.ToString(), Encoding.UTF8); } catch { }
                    code = 2;
                }
                Environment.ExitCode = code;
                return;
            }

            if (args != null && args.Length > 0 && args[0] == "--uitest")
            {
                string uiOut = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "rootssh_uitest.txt");
                string uiPng = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "rootssh_uitest.png");
                string uiPngCfg = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "rootssh_uitest_config.png");
                string uiPngMaxCfg = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "rootssh_uitest_max_config.png");
                string uiPngMaxMain = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "rootssh_uitest_max_main.png");
                string uiPngCmd = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "rootssh_uitest_cmd.png");
                string uiPngMaxCmd = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "rootssh_uitest_max_cmd.png");
                string uiPngAi = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "rootssh_uitest_ai.png");
                string uiPngMaxAi = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "rootssh_uitest_max_ai.png");
                string uiPngFiles = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "rootssh_uitest_files.png");
                try
                {
                    try { SetProcessDPIAware(); } catch { }
                    RuntimePack.EnsureExtracted();
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    MainForm f = new MainForm();
                    string cfgUiInfo = "NOT_RUN";
                    System.Windows.Forms.Timer t = new System.Windows.Forms.Timer();
                    t.Interval = 1800;
                    t.Tick += (s, e) =>
                    {
                        t.Stop();
                        try
                        {
                            Rectangle rc = f.Bounds;
                            using (Bitmap bmp = new Bitmap(rc.Width, rc.Height))
                            {
                                using (Graphics g = Graphics.FromImage(bmp))
                                    g.CopyFromScreen(rc.Location, Point.Empty, rc.Size);
                                bmp.Save(uiPng, ImageFormat.Png);
                            }
                            f.SwitchToConfigPageForTest();
                            f.Refresh();
                            Application.DoEvents();
                            Thread.Sleep(350);
                            Application.DoEvents();
                            Rectangle rc2 = f.Bounds;
                            using (Bitmap bmp2 = new Bitmap(rc2.Width, rc2.Height))
                            {
                                using (Graphics g = Graphics.FromImage(bmp2))
                                    g.CopyFromScreen(rc2.Location, Point.Empty, rc2.Size);
                                bmp2.Save(uiPngCfg, ImageFormat.Png);
                            }
                            try { cfgUiInfo = f.ExerciseConfigPageForTest(); }
                            catch (Exception exCfg) { cfgUiInfo = "CFG_UI_ERROR " + exCfg.Message; }
                            try { cfgUiInfo += " live=" + f.ExerciseLiveMonitorForTest(); }
                            catch (Exception exLive) { cfgUiInfo = "CFG_UI_ERROR live:" + exLive.Message; }
                            try { cfgUiInfo += " " + f.ExerciseAutoReapplyForTest(); }
                            catch (Exception exAuto) { cfgUiInfo = "AUTO_UI_ERROR " + exAuto.Message; }
                            try { cfgUiInfo += " " + f.ExerciseCmdPageForTest(); }
                            catch (Exception exCmd) { cfgUiInfo = "CMD_UI_ERROR " + exCmd.Message; }
                            f.SwitchToCmdPageForTest();
                            f.Refresh();
                            Application.DoEvents();
                            Thread.Sleep(200);
                            Application.DoEvents();
                            Rectangle rcCmd = f.Bounds;
                            using (Bitmap bmpCmd = new Bitmap(rcCmd.Width, rcCmd.Height))
                            {
                                using (Graphics g = Graphics.FromImage(bmpCmd))
                                    g.CopyFromScreen(rcCmd.Location, Point.Empty, rcCmd.Size);
                                bmpCmd.Save(uiPngCmd, ImageFormat.Png);
                            }
                            try { cfgUiInfo += " " + f.ExerciseAiPageForTest(); }
                            catch (Exception exAi) { cfgUiInfo = "AI_UI_ERROR " + exAi.Message; }
                            f.SwitchToAiPageForTest();
                            f.Refresh();
                            Application.DoEvents();
                            Thread.Sleep(200);
                            Application.DoEvents();
                            Rectangle rcAi = f.Bounds;
                            using (Bitmap bmpAi = new Bitmap(rcAi.Width, rcAi.Height))
                            {
                                using (Graphics g = Graphics.FromImage(bmpAi))
                                    g.CopyFromScreen(rcAi.Location, Point.Empty, rcAi.Size);
                                bmpAi.Save(uiPngAi, ImageFormat.Png);
                            }
                            try { cfgUiInfo += " " + f.ExerciseFilesPageForTest(); }
                            catch (Exception exFiles) { cfgUiInfo = "FILES_UI_ERROR " + exFiles.Message; }
                            f.SwitchToFilesPageForTest();
                            f.Refresh();
                            Application.DoEvents();
                            Thread.Sleep(200);
                            Application.DoEvents();
                            using (Bitmap bmpFiles = new Bitmap(f.Width, f.Height))
                            {
                                f.DrawToBitmap(bmpFiles, new Rectangle(0, 0, f.Width, f.Height));
                                bmpFiles.Save(uiPngFiles, ImageFormat.Png);
                            }
                            f.SwitchToConfigPageForTest();
                            f.Refresh();
                            Application.DoEvents();
                            f.WindowState = FormWindowState.Maximized;
                            Application.DoEvents();
                            Thread.Sleep(450);
                            Application.DoEvents();
                            Rectangle rc3 = f.Bounds;
                            using (Bitmap bmp3 = new Bitmap(rc3.Width, rc3.Height))
                            {
                                using (Graphics g = Graphics.FromImage(bmp3))
                                    g.CopyFromScreen(rc3.Location, Point.Empty, rc3.Size);
                                bmp3.Save(uiPngMaxCfg, ImageFormat.Png);
                            }
                            f.SwitchToLinkPageForTest();
                            f.Refresh();
                            Application.DoEvents();
                            Thread.Sleep(250);
                            Application.DoEvents();
                            Rectangle rc4 = f.Bounds;
                            using (Bitmap bmp4 = new Bitmap(rc4.Width, rc4.Height))
                            {
                                using (Graphics g = Graphics.FromImage(bmp4))
                                    g.CopyFromScreen(rc4.Location, Point.Empty, rc4.Size);
                                bmp4.Save(uiPngMaxMain, ImageFormat.Png);
                            }
                            f.SwitchToCmdPageForTest();
                            f.Refresh();
                            Application.DoEvents();
                            Thread.Sleep(200);
                            Application.DoEvents();
                            Rectangle rc5 = f.Bounds;
                            using (Bitmap bmp5 = new Bitmap(rc5.Width, rc5.Height))
                            {
                                using (Graphics g = Graphics.FromImage(bmp5))
                                    g.CopyFromScreen(rc5.Location, Point.Empty, rc5.Size);
                                bmp5.Save(uiPngMaxCmd, ImageFormat.Png);
                            }
                            f.SwitchToAiPageForTest();
                            f.Refresh();
                            Application.DoEvents();
                            Thread.Sleep(200);
                            Application.DoEvents();
                            Rectangle rc6 = f.Bounds;
                            using (Bitmap bmp6 = new Bitmap(rc6.Width, rc6.Height))
                            {
                                using (Graphics g = Graphics.FromImage(bmp6))
                                    g.CopyFromScreen(rc6.Location, Point.Empty, rc6.Size);
                                bmp6.Save(uiPngMaxAi, ImageFormat.Png);
                            }
                        }
                        catch (Exception exShot) { cfgUiInfo = "SHOT_ERROR " + exShot.Message; }
                        f.Close();
                    };
                    f.Shown += (s, e) => { f.TopMost = true; f.Activate(); t.Start(); };
                    Application.Run(f);
                    string scaleText = "1";
                    try
                    {
                        System.Reflection.FieldInfo fi = typeof(MainForm).GetField("_scale", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                        if (fi != null) scaleText = Convert.ToSingle(fi.GetValue(f)).ToString("F2");
                    }
                    catch { }
                    string cfgRows = "0";
                    try
                    {
                        System.Reflection.MethodInfo mi = typeof(MainForm).GetMethod("GetConfigListCountForTest", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                        if (mi != null) cfgRows = Convert.ToString(mi.Invoke(f, null));
                    }
                    catch { }
                    File.WriteAllText(uiOut, "UI_OK scale=" + scaleText + " config_rows=" + cfgRows + " cfg_ui=" + cfgUiInfo, new UTF8Encoding(false));
                    Environment.ExitCode = cfgUiInfo.StartsWith("CFG_UI_ERROR") || cfgUiInfo.StartsWith("CMD_UI_ERROR") || cfgUiInfo.StartsWith("AI_UI_ERROR") || cfgUiInfo.StartsWith("FILES_UI_ERROR") || cfgUiInfo.StartsWith("SHOT_ERROR") ? 4 : 0;
                }
                catch (Exception ex)
                {
                    try { File.WriteAllText(uiOut, "UI_ERROR " + ex.ToString(), Encoding.UTF8); } catch { }
                    Environment.ExitCode = 3;
                }
                return;
            }

            if (args != null && args.Length > 0 && args[0] == "--usbuitest")
            {
                string usbOut = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "rootssh_usbuitest.txt");
                string sectorPng = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "rootssh_usbtest_sector.png");
                string restorePng = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "rootssh_usbtest_restore.png");
                try
                {
                    try { SetProcessDPIAware(); } catch { }
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    DiskInfo d = new DiskInfo();
                    d.Index = 1;
                    d.Model = "Kingston DataTraveler 3.0 USB Device";
                    d.Size = 31625052160UL;
                    d.SizeExact = true;
                    d.BytesPerSector = 512;
                    d.Interface = "USB";
                    byte[] sec = MainForm.BuildSector(MainForm.BuildCommand("192.168.1.68"));
                    string statusText, hexText, cmdText;
                    using (SectorCheckForm sf = new SectorCheckForm(null, d, sec))
                    {
                        sf.StartPosition = FormStartPosition.Manual;
                        sf.Location = new Point(40, 40);
                        sf.ShowInTaskbar = false;
                        sf.Show();
                        Application.DoEvents();
                        Thread.Sleep(300);
                        Application.DoEvents();
                        using (Bitmap bmp = new Bitmap(sf.Width, sf.Height))
                        {
                            sf.DrawToBitmap(bmp, new Rectangle(0, 0, sf.Width, sf.Height));
                            bmp.Save(sectorPng, ImageFormat.Png);
                        }
                        statusText = sf.StatusTextForTest;
                        hexText = sf.HexTextForTest;
                        cmdText = sf.CommandTextForTest;
                        sf.Close();
                    }
                    List<UsbBackupEntry> backups = new List<UsbBackupEntry>();
                    UsbBackupEntry e1 = new UsbBackupEntry();
                    e1.BinPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Disk1_LBA61767678_20261220_183500.bin");
                    e1.Lba = 61767678;
                    e1.Time = new DateTime(2026, 12, 20, 18, 35, 0);
                    e1.Original = new byte[512];
                    e1.AllZero = true;
                    backups.Add(e1);
                    UsbBackupEntry e2 = new UsbBackupEntry();
                    e2.BinPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Disk1_LBA61753858_20261220_180438.bin");
                    e2.Lba = 61753858;
                    e2.Time = new DateTime(2026, 12, 20, 18, 4, 38);
                    e2.Original = new byte[512];
                    e2.AllZero = true;
                    backups.Add(e2);
                    int rows = 0;
                    using (UsbRestoreForm rf = new UsbRestoreForm(d, backups))
                    {
                        rf.StartPosition = FormStartPosition.Manual;
                        rf.Location = new Point(60, 60);
                        rf.ShowInTaskbar = false;
                        rf.Show();
                        Application.DoEvents();
                        Thread.Sleep(300);
                        Application.DoEvents();
                        using (Bitmap bmp2 = new Bitmap(rf.Width, rf.Height))
                        {
                            rf.DrawToBitmap(bmp2, new Rectangle(0, 0, rf.Width, rf.Height));
                            bmp2.Save(restorePng, ImageFormat.Png);
                        }
                        rows = rf.ItemCountForTest;
                        rf.Close();
                    }
                    bool hexOk = hexText.IndexOf("Intel Raid") >= 0;
                    bool cmdOk = cmdText.IndexOf("/bin/sh -c") >= 0;
                    bool ok = statusText.IndexOf("已检测到触发命令") >= 0 && hexOk && cmdOk && rows == 2;
                    File.WriteAllText(usbOut, "USBUI_OK=" + ok + " sector_status=" + statusText + " hex=" + hexOk + " cmd=" + cmdOk + " restore_rows=" + rows, new UTF8Encoding(false));
                    Environment.ExitCode = ok ? 0 : 5;
                }
                catch (Exception ex)
                {
                    try { File.WriteAllText(usbOut, "USBUI_ERROR " + ex.ToString(), Encoding.UTF8); } catch { }
                    Environment.ExitCode = 6;
                }
                return;
            }

            if (!IsAdministrator())
            {
                try
                {
                    ProcessStartInfo psi = new ProcessStartInfo();
                    psi.FileName = Application.ExecutablePath;
                    psi.UseShellExecute = true;
                    psi.Verb = "runas";
                    Process.Start(psi);
                }
                catch
                {
                    MessageBox.Show("本工具需要管理员权限（写 U 盘扇区）。请右键选择“以管理员身份运行”。", "需要管理员权限", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                return;
            }

            try { SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            PrepareRuntimeWithSplash();
            Application.Run(new MainForm());
        }

        static void PrepareRuntimeWithSplash()
        {
            if (RuntimePack.IsReady()) { RuntimePack.EnsureExtracted(); return; }
            Exception err = null;
            using (Form splash = new Form())
            {
                splash.FormBorderStyle = FormBorderStyle.FixedDialog;
                splash.StartPosition = FormStartPosition.CenterScreen;
                splash.ClientSize = new Size(420, 110);
                splash.Text = "RootSSHCarPlay";
                splash.BackColor = Color.FromArgb(24, 26, 32);
                splash.ForeColor = Color.White;
                splash.ControlBox = false;
                Label lbl = new Label();
                lbl.Text = "首次启动，正在准备运行环境（约 3~8 秒）...";
                lbl.Location = new Point(20, 18);
                lbl.Size = new Size(380, 24);
                lbl.ForeColor = Color.FromArgb(235, 238, 245);
                splash.Controls.Add(lbl);
                ProgressBar pb = new ProgressBar();
                pb.Location = new Point(20, 52);
                pb.Size = new Size(380, 18);
                pb.Minimum = 0; pb.Maximum = 100; pb.Value = 0;
                splash.Controls.Add(pb);
                System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
                timer.Interval = 80;
                timer.Tick += (s, e) =>
                {
                    try { splash.BeginInvoke(new Action(splash.Close)); } catch { splash.Close(); }
                };
                Task.Run(delegate
                {
                    try
                    {
                        RuntimePack.EnsureExtractedWithProgress(delegate(int p)
                        {
                            try { splash.BeginInvoke(new Action(delegate { if (!splash.IsDisposed) pb.Value = Math.Max(0, Math.Min(100, p)); })); } catch { }
                        });
                    }
                    catch (Exception ex) { err = ex; }
                    finally
                    {
                        try { splash.BeginInvoke(new Action(delegate { if (!splash.IsDisposed) timer.Start(); })); } catch { }
                    }
                });
                Application.Run(splash);
                timer.Stop();
                timer.Dispose();
            }
            if (err != null || !RuntimePack.IsReady())
            {
                string msg = err == null ? "内置运行环境释放不完整" : err.Message;
                MessageBox.Show("首次启动准备运行环境失败：\n" + msg, "启动失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                Environment.Exit(1);
            }
        }
    }
}