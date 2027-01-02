using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace RootSSHCarPlay
{
    public class UsbBackupEntry
    {
        public string BinPath = "";
        public string TxtPath = "";
        public long Lba;
        public DateTime Time;
        public byte[] Original = new byte[512];
        public bool AllZero;

        public string FileName { get { return Path.GetFileName(BinPath ?? ""); } }
        public string TimeText { get { return Time.ToString("yyyy-MM-dd HH:mm:ss"); } }
    }

    public static class UsbBackupStore
    {
        public static long ParseBackupLba(string fileName, string txtContent)
        {
            if (!string.IsNullOrEmpty(txtContent))
            {
                Match m = Regex.Match(txtContent, @"(?m)^\s*lba\s*=\s*(\d+)\s*$");
                if (m.Success)
                {
                    long v;
                    if (long.TryParse(m.Groups[1].Value, out v)) return v;
                }
            }
            string name = Path.GetFileName(fileName ?? "");
            Match m2 = Regex.Match(name, @"^Disk\d+_LBA(\d+)_", RegexOptions.IgnoreCase);
            if (m2.Success)
            {
                long v;
                if (long.TryParse(m2.Groups[1].Value, out v)) return v;
            }
            return -1;
        }

        public static List<UsbBackupEntry> Load(int diskIndex, DiskInfo disk, string baseDir)
        {
            List<UsbBackupEntry> list = new List<UsbBackupEntry>();
            string dir = Path.Combine(baseDir, "backups");
            if (!Directory.Exists(dir)) return list;
            string pattern = "Disk" + diskIndex + "_LBA*.bin";
            foreach (string path in Directory.GetFiles(dir, pattern))
            {
                try
                {
                    FileInfo fi = new FileInfo(path);
                    if (fi.Length < 512) continue;
                    string txtPath = path + ".txt";
                    string txt = File.Exists(txtPath) ? File.ReadAllText(txtPath, Encoding.UTF8) : "";
                    long lba = ParseBackupLba(path, txt);
                    if (lba < 0 || lba >= disk.TotalSectors) continue;
                    byte[] buf = new byte[512];
                    using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    {
                        int got = fs.Read(buf, 0, 512);
                        if (got != 512) continue;
                    }
                    UsbBackupEntry e = new UsbBackupEntry();
                    e.BinPath = path;
                    e.TxtPath = txtPath;
                    e.Lba = lba;
                    e.Time = fi.LastWriteTime;
                    e.Original = buf;
                    e.AllZero = MainForm.IsAllZero(buf);
                    list.Add(e);
                }
                catch { }
            }
            return list.OrderByDescending(x => x.Time).ThenByDescending(x => x.Lba).ToList();
        }

        public static void Restore(DiskInfo disk, UsbBackupEntry e)
        {
            if (disk == null) throw new ArgumentNullException("disk");
            if (e == null) throw new ArgumentNullException("e");
            if (e.Original == null || e.Original.Length != 512) throw new IOException("备份文件不是完整的 512 字节扇区");
            if (e.Lba < 0 || e.Lba >= disk.TotalSectors) throw new IOException("备份的 LBA 超出当前 U 盘范围");
            bool ok = false;
            for (int attempt = 1; attempt <= 2 && !ok; attempt++)
            {
                RawDisk.WriteSector(disk.Index, e.Lba, e.Original);
                byte[] back = RawDisk.ReadSector(disk.Index, e.Lba);
                if (MainForm.BytesEqual(back, e.Original)) { ok = true; break; }
                Thread.Sleep(200);
            }
            if (!ok) throw new IOException("写回后回读不一致，恢复失败（LBA " + e.Lba + "）");
        }
    }

    public partial class MainForm
    {
        public static bool IsAllZero(byte[] data)
        {
            if (data == null) return true;
            for (int i = 0; i < data.Length; i++) if (data[i] != 0) return false;
            return true;
        }

        public static bool DecodeTriggerSector(byte[] data, out string command)
        {
            command = "";
            if (data == null) return false;
            byte[] prefix = Encoding.ASCII.GetBytes(PrefixText);
            if (data.Length < prefix.Length || prefix.Length == 0) return false;
            for (int i = 0; i < prefix.Length; i++)
                if (data[i] != prefix[i]) return false;
            int end = prefix.Length;
            while (end < data.Length && data[end] != 0) end++;
            byte[] body = new byte[end - prefix.Length];
            Buffer.BlockCopy(data, prefix.Length, body, 0, body.Length);
            command = Encoding.UTF8.GetString(body);
            return true;
        }

        public static string FormatNumber(long value)
        {
            bool neg = value < 0;
            string s = Math.Abs(value).ToString();
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                if (i > 0 && (s.Length - i) % 3 == 0) sb.Append(',');
                sb.Append(s[i]);
            }
            return neg ? "-" + sb.ToString() : sb.ToString();
        }

        public static string BuildHexDump(byte[] data, int maxBytes)
        {
            if (data == null) return "";
            int max = Math.Min(Math.Min(maxBytes, data.Length), 128);
            StringBuilder sb = new StringBuilder();
            for (int row = 0; row < max; row += 16)
            {
                if (row > 0) sb.Append("\r\n");
                sb.Append(row.ToString("X4")).Append("  ");
                StringBuilder ascii = new StringBuilder();
                for (int c = 0; c < 16; c++)
                {
                    int idx = row + c;
                    byte b = idx < data.Length ? data[idx] : (byte)0;
                    sb.Append(b.ToString("X2")).Append(' ');
                    ascii.Append(b >= 32 && b <= 126 ? (char)b : '.');
                }
                sb.Append(' ').Append(ascii.ToString());
            }
            return sb.ToString();
        }

        public static Color UsbStatusColor(string kind)
        {
            if (kind == "ok") return Color.FromArgb(132, 224, 174);
            if (kind == "warn") return Color.FromArgb(255, 198, 110);
            if (kind == "other") return Color.FromArgb(255, 176, 165);
            return Color.FromArgb(180, 190, 208);
        }

        public static void AnalyzeUsbSector(byte[] data, long lba, long targetLba,
            out string kind, out string label, out string command, out string note)
        {
            command = "";
            bool trigger = DecodeTriggerSector(data, out command);
            bool allZero = IsAllZero(data);
            string pos = "当前检查：LBA " + lba + " ｜ 字节偏移 " + FormatNumber(lba * 512L);
            if (trigger)
            {
                if (lba == targetLba)
                {
                    kind = "ok";
                    label = "已检测到触发命令";
                    note = "位置正确：触发命令在真实 N-2 扇区，插到车机后可被读取。\r\n" + pos;
                }
                else
                {
                    kind = "warn";
                    label = "检测到触发命令（非 N-2）";
                    if (lba < targetLba)
                        note = "这里不是真实 N-2（" + targetLba + "），可能是旧版本按 WMI 取整容量写入的残留位置；可用「恢复 U 盘原扇区」选旧备份清除。\r\n" + pos;
                    else
                        note = "这里不是真实 N-2 目标位置（" + targetLba + "）。\r\n" + pos;
                }
                return;
            }
            if (allZero)
            {
                kind = "empty";
                label = "空扇区（全 00）";
                note = (lba == targetLba ? "目标 N-2 扇区全部为 00，当前没有 root 触发命令（可能已恢复，或还没制作）。" : "该扇区全部为 00。") + "\r\n" + pos;
                return;
            }
            if (lba == 0 && data != null && data.Length >= 512 && data[510] == 0x55 && data[511] == 0xAA)
            {
                kind = "other";
                label = "MBR 分区表";
                note = "这是磁盘 LBA 0 的分区表；触发命令应在真实 N-2 = " + targetLba + "。\r\n" + pos;
                return;
            }
            kind = "other";
            label = "其他数据";
            note = "当前扇区不是触发命令，也不是全 00。\r\n" + pos;
        }

        internal static string UsbToolsSelfTest()
        {
            string cmd = BuildCommand("192.168.1.68");
            byte[] sec = BuildSector(cmd);
            string decoded;
            bool trig = DecodeTriggerSector(sec, out decoded);
            bool trigOk = trig && decoded == cmd;
            string zeroCmd;
            bool zeroNot = !DecodeTriggerSector(new byte[512], out zeroCmd);
            bool zeroOk = IsAllZero(new byte[512]) && !IsAllZero(sec);
            ulong exactSize = DiskInfo.ResolveSize(31617976320UL, 31625052160L);
            ulong fallbackSize = DiskInfo.ResolveSize(31617976320UL, 0);
            bool sizeExact = exactSize == 31625052160UL;
            bool sizeFallback = fallbackSize == 31617976320UL;
            long l1 = UsbBackupStore.ParseBackupLba("Disk1_LBA61753858_20261220_180438.bin", "");
            long l2 = UsbBackupStore.ParseBackupLba("anything.bin", "disk=PhysicalDrive1\r\nlba=61767678\r\n");
            bool parseOk = l1 == 61753858L && l2 == 61767678L;
            long targetSectors = (long)(exactSize / 512UL);
            bool lbaOk = targetSectors == 61767680L && targetSectors - 2 == 61767678L;
            string dump = BuildHexDump(sec, 128);
            bool hexOk = dump.Split(new string[] { "\r\n" }, StringSplitOptions.None).Length == 8 && dump.IndexOf("Intel Raid") >= 0;
            string kind, label, note, cmdOut;
            AnalyzeUsbSector(sec, targetSectors - 2, targetSectors - 2, out kind, out label, out cmdOut, out note);
            bool analyzeOk = kind == "ok" && cmdOut == cmd;
            bool ok = trigOk && zeroNot && zeroOk && sizeExact && sizeFallback && parseOk && lbaOk && hexOk && analyzeOk;
            return string.Format("ok={0} trigger={1} zero={2} size_exact={3} size_fallback={4} lba_parse={5} target_lba={6} hex={7} analyze={8}",
                ok, trigOk, zeroOk, sizeExact, sizeFallback, parseOk, targetSectors - 2, hexOk, analyzeOk);
        }

        void ResetUsbMaintenanceHint()
        {
            if (lblUsbMaint == null) return;
            DiskInfo d = SelectedDisk();
            if (d == null)
            {
                lblUsbMaint.Text = "当前 N-2：等待选择 U 盘";
                lblUsbMaint.ForeColor = Color.FromArgb(150, 160, 178);
                return;
            }
            if (!d.SizeExact)
            {
                lblUsbMaint.Text = "当前 N-2：无法读取真实容量（需要管理员权限）";
                lblUsbMaint.ForeColor = Color.FromArgb(255, 176, 165);
                return;
            }
            lblUsbMaint.Text = "当前 N-2：未检查（点「老系统检查」读取末尾扇区，只读）";
            lblUsbMaint.ForeColor = Color.FromArgb(150, 160, 178);
        }

        void UpdateUsbMaintenanceHintFromDisk(DiskInfo d)
        {
            if (lblUsbMaint == null || d == null) return;
            if (d.BytesPerSector != 512)
            {
                lblUsbMaint.Text = "当前 N-2：扇区大小不是 512 字节";
                lblUsbMaint.ForeColor = Color.FromArgb(255, 198, 110);
                return;
            }
            if (!d.SizeExact)
            {
                lblUsbMaint.Text = "当前 N-2：无法读取真实容量（需要管理员权限）";
                lblUsbMaint.ForeColor = Color.FromArgb(255, 176, 165);
                return;
            }
            try
            {
                long target = d.TotalSectors - 2;
                byte[] data = RawDisk.ReadSector(d.Index, target);
                string kind, label, command, note;
                AnalyzeUsbSector(data, target, target, out kind, out label, out command, out note);
                lblUsbMaint.Text = "当前 N-2：" + label + "（LBA " + target + "）";
                lblUsbMaint.ForeColor = UsbStatusColor(kind);
            }
            catch (Exception ex)
            {
                lblUsbMaint.Text = "当前 N-2：读取失败（" + ex.Message + "）";
                lblUsbMaint.ForeColor = Color.FromArgb(255, 176, 165);
            }
        }

        void OpenSectorCheckDialog()
        {
            DiskInfo d = SelectedDisk();
            if (d == null)
            {
                MessageBox.Show(this, "请先插入 U 盘，然后点「刷新 U 盘」。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (d.BytesPerSector != 512)
            {
                MessageBox.Show(this, "这块 U 盘扇区大小不是 512 字节，无法检查。", "不支持", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (!d.SizeExact)
            {
                MessageBox.Show(this, "无法读取 U 盘真实容量（可能没有管理员权限或 U 盘被占用），请以管理员身份重新运行本工具。", "无法读取真实容量", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            bool wantRestore = false;
            try
            {
                using (SectorCheckForm f = new SectorCheckForm(this, d))
                {
                    DialogResult dr = f.ShowDialog(this);
                    if (dr == DialogResult.Retry) wantRestore = true;
                }
                UpdateUsbMaintenanceHintFromDisk(d);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "扇区检查失败：\n" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            if (wantRestore) OpenUsbRestoreDialog();
        }

        void OpenUsbRestoreDialog()
        {
            DiskInfo d = SelectedDisk();
            if (d == null)
            {
                MessageBox.Show(this, "请先插入 U 盘，然后点「刷新 U 盘」。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (d.BytesPerSector != 512)
            {
                MessageBox.Show(this, "这块 U 盘扇区大小不是 512 字节，无法恢复。", "不支持", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (!d.SizeExact)
            {
                MessageBox.Show(this, "无法读取 U 盘真实容量（可能没有管理员权限或 U 盘被占用），请以管理员身份重新运行本工具。", "无法读取真实容量", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            try
            {
                List<UsbBackupEntry> backups = UsbBackupStore.Load(d.Index, d, BaseDir);
                using (UsbRestoreForm f = new UsbRestoreForm(d, backups))
                {
                    if (f.ShowDialog(this) == DialogResult.OK)
                    {
                        AppendLog("U 盘原扇区恢复成功并回读一致：" + f.RestoredSummary);
                        UpdateUsbMaintenanceHintFromDisk(d);
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "恢复 U 盘原扇区失败：\n" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }

    public sealed class SectorCheckForm : Form
    {
        readonly DiskInfo disk;
        readonly long total;
        readonly long targetLba;
        readonly byte[] mockSector;
        long currentLba;

        Label lblSummary = new Label();
        Label lblStatus = new Label();
        Label lblNote = new Label();
        Label lblLba = new Label();
        TextBox txtLba = new TextBox();
        TextBox txtHex = new TextBox();
        TextBox txtCmd = new TextBox();
        Button btnTarget = new Button();
        Button btnLast = new Button();
        Button btnMbr = new Button();
        Button btnRead = new Button();
        Button btnClose = new Button();
        Button btnReload = new Button();
        Button btnRestore = new Button();

        public SectorCheckForm(MainForm owner, DiskInfo d) : this(owner, d, null) { }

        internal SectorCheckForm(MainForm owner, DiskInfo d, byte[] mockSector)
        {
            disk = d;
            total = d.TotalSectors;
            targetLba = total - 2;
            this.mockSector = mockSector;
            Text = "扇区检查 · PhysicalDrive" + d.Index;
            AutoScaleMode = AutoScaleMode.None;
            Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            BackColor = Color.FromArgb(24, 26, 32);
            ForeColor = Color.FromArgb(235, 238, 245);
            ClientSize = new Size(764, 584);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            KeyPreview = true;
            try { if (owner != null && owner.Icon != null) Icon = owner.Icon; } catch { }

            lblSummary.Location = new Point(14, 12);
            lblSummary.Size = new Size(736, 70);
            lblSummary.ForeColor = Color.FromArgb(170, 182, 202);
            string model = d.Model ?? "";
            if (model.Length > 50) model = model.Substring(0, 50) + "...";
            lblSummary.Text = "磁盘：PhysicalDrive" + d.Index + " ｜ " + model + "\r\n" +
                "真实容量：" + MainForm.FormatNumber((long)d.Size) + " 字节 ｜ 扇区大小：" + d.BytesPerSector + " 字节 ｜ 总扇区 N=" + MainForm.FormatNumber(total) + "\r\n" +
                "目标位置：N-2 ｜ LBA " + targetLba + " ｜ 字节偏移 " + MainForm.FormatNumber(targetLba * 512L);
            Controls.Add(lblSummary);

            lblStatus.Location = new Point(14, 90);
            lblStatus.Size = new Size(736, 24);
            lblStatus.Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold);
            Controls.Add(lblStatus);

            lblNote.Location = new Point(14, 116);
            lblNote.Size = new Size(736, 40);
            lblNote.ForeColor = Color.FromArgb(160, 172, 192);
            Controls.Add(lblNote);

            MakeTab(btnTarget, "N-2 目标扇区", 14, 162, 132);
            btnTarget.Click += (s, e) => Inspect(targetLba);
            Controls.Add(btnTarget);
            MakeTab(btnLast, "N-1 末扇区", 152, 162, 114);
            btnLast.Click += (s, e) => Inspect(total - 1);
            Controls.Add(btnLast);
            MakeTab(btnMbr, "LBA 0（MBR）", 272, 162, 118);
            btnMbr.Click += (s, e) => Inspect(0);
            Controls.Add(btnMbr);

            lblLba.Text = "自定义 LBA";
            lblLba.Location = new Point(400, 167);
            lblLba.Size = new Size(78, 20);
            lblLba.ForeColor = Color.FromArgb(160, 172, 192);
            Controls.Add(lblLba);

            txtLba.Location = new Point(480, 164);
            txtLba.Size = new Size(124, 25);
            txtLba.BackColor = Color.FromArgb(17, 21, 29);
            txtLba.ForeColor = Color.FromArgb(240, 245, 253);
            txtLba.BorderStyle = BorderStyle.FixedSingle;
            txtLba.Font = new Font("Consolas", 9.5F, FontStyle.Regular, GraphicsUnit.Point);
            txtLba.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; ReadCustomLba(); } };
            Controls.Add(txtLba);

            MakeDlgButton(btnRead, "读取", 612, 162, 68, 28);
            btnRead.Click += (s, e) => ReadCustomLba();
            Controls.Add(btnRead);

            Label lblHexTitle = new Label();
            lblHexTitle.Text = "前 128 字节（完整扇区 512 字节）｜只读检查，不会改动 U 盘";
            lblHexTitle.Location = new Point(14, 202);
            lblHexTitle.Size = new Size(736, 20);
            lblHexTitle.ForeColor = Color.FromArgb(140, 152, 172);
            Controls.Add(lblHexTitle);

            txtHex.Location = new Point(14, 224);
            txtHex.Size = new Size(736, 190);
            txtHex.Multiline = true;
            txtHex.ReadOnly = true;
            txtHex.WordWrap = false;
            txtHex.ScrollBars = ScrollBars.Both;
            txtHex.BackColor = Color.FromArgb(14, 18, 24);
            txtHex.ForeColor = Color.FromArgb(205, 216, 232);
            txtHex.Font = new Font("Consolas", 9.5F, FontStyle.Regular, GraphicsUnit.Point);
            Controls.Add(txtHex);

            Label lblCmdTitle = new Label();
            lblCmdTitle.Text = "解码出的触发命令：";
            lblCmdTitle.Location = new Point(14, 424);
            lblCmdTitle.Size = new Size(736, 20);
            lblCmdTitle.ForeColor = Color.FromArgb(140, 152, 172);
            Controls.Add(lblCmdTitle);

            txtCmd.Location = new Point(14, 446);
            txtCmd.Size = new Size(736, 56);
            txtCmd.Multiline = true;
            txtCmd.ReadOnly = true;
            txtCmd.ScrollBars = ScrollBars.Vertical;
            txtCmd.BackColor = Color.FromArgb(16, 32, 24);
            txtCmd.ForeColor = Color.FromArgb(168, 230, 198);
            txtCmd.Font = new Font("Consolas", 9F, FontStyle.Regular, GraphicsUnit.Point);
            Controls.Add(txtCmd);

            MakeDlgButton(btnClose, "关闭", 14, 532, 90, 32);
            btnClose.Click += (s, e) => Close();
            Controls.Add(btnClose);

            MakeDlgButton(btnReload, "重新读取", 112, 532, 100, 32);
            btnReload.Click += (s, e) => Inspect(currentLba);
            Controls.Add(btnReload);

            MakeDlgButton(btnRestore, "恢复 U 盘原扇区…", 548, 532, 202, 32);
            btnRestore.BackColor = Color.FromArgb(52, 42, 31);
            btnRestore.ForeColor = Color.FromArgb(255, 214, 170);
            btnRestore.Click += (s, e) => { DialogResult = DialogResult.Retry; };
            Controls.Add(btnRestore);

            ApplyDialogDpiScale(this);
            Shown += (s, e) => Inspect(targetLba);
        }

        internal static float GetDialogDpiScale()
        {
            try
            {
                using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
                    return g.DpiX / 96f;
            }
            catch { return 1f; }
        }

        internal static void ScaleDialogTree(Control parent, float scale)
        {
            foreach (Control c in parent.Controls)
            {
                c.Bounds = new Rectangle((int)Math.Round(c.Left * scale), (int)Math.Round(c.Top * scale),
                    (int)Math.Round(c.Width * scale), (int)Math.Round(c.Height * scale));
                ScaleDialogTree(c, scale);
            }
        }

        internal static void ApplyDialogDpiScale(Form form)
        {
            float s = GetDialogDpiScale();
            if (Math.Abs(s - 1f) < 0.01f) return;
            ScaleDialogTree(form, s);
            form.ClientSize = new Size((int)Math.Round(form.ClientSize.Width * s), (int)Math.Round(form.ClientSize.Height * s));
        }

        internal string StatusTextForTest { get { return lblStatus.Text; } }
        internal string HexTextForTest { get { return txtHex.Text; } }
        internal string CommandTextForTest { get { return txtCmd.Text; } }

        static void MakeDlgButton(Button b, string text, int x, int y, int w, int h)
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

        static void MakeTab(Button b, string text, int x, int y, int w)
        {
            MakeDlgButton(b, text, x, y, w, 28);
        }

        void SetTabActive(Button b, bool active)
        {
            b.BackColor = active ? Color.FromArgb(33, 76, 58) : Color.FromArgb(42, 46, 58);
            b.FlatAppearance.BorderColor = active ? Color.FromArgb(58, 152, 112) : Color.FromArgb(70, 78, 95);
            b.ForeColor = active ? Color.FromArgb(217, 255, 235) : Color.FromArgb(206, 216, 232);
        }

        void ReadCustomLba()
        {
            string raw = Regex.Replace(txtLba.Text ?? "", @"[^0-9]", "");
            long v;
            if (string.IsNullOrEmpty(raw) || !long.TryParse(raw, out v))
            {
                MessageBox.Show(this, "请输入要查看的 LBA 扇区号（纯数字）。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (v < 0 || v >= total)
            {
                MessageBox.Show(this, "LBA 超出范围：应在 0 ~ " + (total - 1) + " 之间。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            Inspect(v);
        }

        void Inspect(long lba)
        {
            if (lba < 0 || lba >= total)
            {
                MessageBox.Show(this, "LBA 超出范围：应在 0 ~ " + (total - 1) + " 之间。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            currentLba = lba;
            txtLba.Text = lba.ToString();
            SetTabActive(btnTarget, lba == targetLba);
            SetTabActive(btnLast, lba == total - 1);
            SetTabActive(btnMbr, lba == 0);
            byte[] data;
            try
            {
                data = mockSector != null ? (byte[])mockSector.Clone() : RawDisk.ReadSector(disk.Index, lba);
            }
            catch (Exception ex)
            {
                lblStatus.Text = "扇区状态：读取失败";
                lblStatus.ForeColor = Color.FromArgb(255, 176, 165);
                lblNote.Text = ex.Message;
                lblNote.ForeColor = Color.FromArgb(255, 176, 165);
                txtHex.Text = "";
                txtCmd.Text = "（读取失败）";
                txtCmd.ForeColor = Color.FromArgb(160, 172, 192);
                return;
            }
            string kind, label, command, note;
            MainForm.AnalyzeUsbSector(data, lba, targetLba, out kind, out label, out command, out note);
            lblStatus.Text = "扇区状态：" + label;
            lblStatus.ForeColor = MainForm.UsbStatusColor(kind);
            lblNote.Text = note;
            lblNote.ForeColor = kind == "warn" ? Color.FromArgb(255, 198, 110) : Color.FromArgb(160, 172, 192);
            txtHex.Text = MainForm.BuildHexDump(data, 128);
            if (string.IsNullOrEmpty(command))
            {
                txtCmd.Text = "（当前扇区未检测到触发命令）";
                txtCmd.ForeColor = Color.FromArgb(140, 152, 172);
            }
            else
            {
                txtCmd.Text = command;
                txtCmd.ForeColor = Color.FromArgb(168, 230, 198);
            }
        }
    }

    public sealed class UsbRestoreForm : Form
    {
        readonly DiskInfo disk;
        readonly List<UsbBackupEntry> backups;
        readonly long targetLba;
        ListView lstBackups = new ListView();
        Label lblDetail = new Label();
        Label lblStatus = new Label();
        Button btnClose = new Button();
        Button btnRestore = new Button();
        public string RestoredSummary = "";
        internal int ItemCountForTest { get { return lstBackups.Items.Count; } }

        public UsbRestoreForm(DiskInfo d, List<UsbBackupEntry> list)
        {
            disk = d;
            backups = list ?? new List<UsbBackupEntry>();
            targetLba = d.TotalSectors - 2;
            Text = "恢复 U 盘原扇区 · PhysicalDrive" + d.Index;
            AutoScaleMode = AutoScaleMode.None;
            Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            BackColor = Color.FromArgb(24, 26, 32);
            ForeColor = Color.FromArgb(235, 238, 245);
            ClientSize = new Size(724, 548);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;

            Label warn = new Label();
            warn.Location = new Point(14, 12);
            warn.Size = new Size(696, 52);
            warn.BackColor = Color.FromArgb(52, 42, 30);
            warn.ForeColor = Color.FromArgb(255, 211, 154);
            warn.Padding = new Padding(8, 6, 8, 6);
            warn.Text = "只撤销末尾触发扇区，不会恢复已被清空的原有文件。\r\n写回后，这块 U 盘插到车机不会再触发 root；车机里已有的 root 和 SSH 通道不受影响。";
            Controls.Add(warn);

            string model = d.Model ?? "";
            if (model.Length > 50) model = model.Substring(0, 50) + "...";
            Label summary = new Label();
            summary.Location = new Point(14, 72);
            summary.Size = new Size(696, 44);
            summary.ForeColor = Color.FromArgb(170, 182, 202);
            summary.Text = "磁盘：PhysicalDrive" + d.Index + " ｜ 型号：" + model + "\r\n" +
                "真实容量：" + MainForm.FormatNumber((long)d.Size) + " 字节 ｜ 总扇区 N=" + MainForm.FormatNumber(d.TotalSectors) + " ｜ 真实 N-2 LBA=" + targetLba;
            Controls.Add(summary);

            Label lblPick = new Label();
            lblPick.Location = new Point(14, 122);
            lblPick.Size = new Size(696, 20);
            lblPick.ForeColor = Color.FromArgb(190, 200, 218);
            lblPick.Text = "选择要写回的备份（默认最新一份）：";
            Controls.Add(lblPick);

            lstBackups.Location = new Point(14, 146);
            lstBackups.Size = new Size(696, 154);
            lstBackups.View = View.Details;
            lstBackups.FullRowSelect = true;
            lstBackups.MultiSelect = false;
            lstBackups.HideSelection = false;
            lstBackups.HeaderStyle = ColumnHeaderStyle.Nonclickable;
            lstBackups.BackColor = Color.FromArgb(18, 22, 30);
            lstBackups.ForeColor = Color.FromArgb(228, 235, 246);
            lstBackups.BorderStyle = BorderStyle.FixedSingle;
            lstBackups.Columns.Add("备份时间", 142);
            lstBackups.Columns.Add("目标 LBA", 108);
            lstBackups.Columns.Add("原扇区", 82);
            lstBackups.Columns.Add("备份文件名", 348);
            lstBackups.SelectedIndexChanged += (s, e) => UpdateSelectedDetails();
            Controls.Add(lstBackups);

            lblDetail.Location = new Point(14, 308);
            lblDetail.Size = new Size(696, 48);
            lblDetail.ForeColor = Color.FromArgb(160, 172, 192);
            Controls.Add(lblDetail);

            lblStatus.Location = new Point(14, 360);
            lblStatus.Size = new Size(696, 44);
            lblStatus.ForeColor = Color.FromArgb(140, 152, 172);
            Controls.Add(lblStatus);

            btnClose.Text = "关闭";
            btnClose.Location = new Point(14, 496);
            btnClose.Size = new Size(92, 34);
            btnClose.FlatStyle = FlatStyle.Flat;
            btnClose.FlatAppearance.BorderColor = Color.FromArgb(70, 78, 95);
            btnClose.BackColor = Color.FromArgb(42, 46, 58);
            btnClose.ForeColor = Color.White;
            btnClose.Cursor = Cursors.Hand;
            btnClose.Click += (s, e) => Close();
            Controls.Add(btnClose);

            btnRestore.Text = "写回原扇区并恢复";
            btnRestore.Location = new Point(504, 496);
            btnRestore.Size = new Size(206, 34);
            btnRestore.FlatStyle = FlatStyle.Flat;
            btnRestore.FlatAppearance.BorderColor = Color.FromArgb(50, 144, 106);
            btnRestore.BackColor = Color.FromArgb(36, 110, 78);
            btnRestore.ForeColor = Color.White;
            btnRestore.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold);
            btnRestore.Cursor = Cursors.Hand;
            btnRestore.Click += (s, e) => DoRestore();
            Controls.Add(btnRestore);

            float ds = SectorCheckForm.GetDialogDpiScale();
            if (Math.Abs(ds - 1f) >= 0.01f)
            {
                SectorCheckForm.ScaleDialogTree(this, ds);
                ClientSize = new Size((int)Math.Round(ClientSize.Width * ds), (int)Math.Round(ClientSize.Height * ds));
                foreach (ColumnHeader ch in lstBackups.Columns) ch.Width = (int)Math.Round(ch.Width * ds);
            }
            PopulateBackups();
        }

        void PopulateBackups()
        {
            lstBackups.Items.Clear();
            if (backups.Count == 0)
            {
                lblDetail.Text = "没有找到这块 U 盘的制作前扇区备份。可能还没有用本工具制作过这块 U 盘。";
                lblDetail.ForeColor = Color.FromArgb(255, 198, 110);
                lblStatus.Text = "没有备份时无法恢复原扇区。";
                btnRestore.Enabled = false;
                return;
            }
            foreach (UsbBackupEntry e in backups)
            {
                ListViewItem item = new ListViewItem(e.TimeText);
                item.SubItems.Add(e.Lba.ToString());
                item.SubItems.Add(e.AllZero ? "全 00" : "非全零");
                item.SubItems.Add(e.FileName);
                item.Tag = e;
                lstBackups.Items.Add(item);
            }
            lstBackups.Items[0].Selected = true;
            lstBackups.Select();
            UpdateSelectedDetails();
        }

        void UpdateSelectedDetails()
        {
            if (lstBackups.SelectedItems.Count == 0)
            {
                lblDetail.Text = "请选择一个备份。";
                btnRestore.Enabled = false;
                return;
            }
            UsbBackupEntry e = lstBackups.SelectedItems[0].Tag as UsbBackupEntry;
            if (e == null) { btnRestore.Enabled = false; return; }
            string basic = "将写回：LBA " + e.Lba + " ｜ 字节偏移 " + MainForm.FormatNumber(e.Lba * 512L) +
                " ｜ 原扇区内容：" + (e.AllZero ? "全 00" : "非全零") + " ｜ 备份时间：" + e.TimeText;
            if (e.Lba != targetLba)
            {
                lblDetail.Text = basic + "\r\n注意：该备份的 LBA 不是当前真实 N-2（" + targetLba + "），它是旧版本写错位置的备份，写回可清除旧位置残留。";
                lblDetail.ForeColor = Color.FromArgb(255, 198, 110);
            }
            else
            {
                lblDetail.Text = basic + "\r\n这是当前真实 N-2 位置的备份，写回后会撤销该位置上的 root 触发命令。";
                lblDetail.ForeColor = Color.FromArgb(160, 172, 192);
            }
            lblStatus.Text = "写回时只改这一个扇区，不会动 U 盘里的其他文件；写回后立即回读校验。";
            lblStatus.ForeColor = Color.FromArgb(140, 152, 172);
            btnRestore.Enabled = true;
        }

        void DoRestore()
        {
            if (lstBackups.SelectedItems.Count == 0) return;
            UsbBackupEntry e = lstBackups.SelectedItems[0].Tag as UsbBackupEntry;
            if (e == null) return;
            string confirm = "确定把这 1 个扇区的原始内容写回 U 盘吗？\n\n" +
                "磁盘：PhysicalDrive" + disk.Index + "\n" +
                "目标 LBA：" + e.Lba + "\n" +
                "原扇区内容：" + (e.AllZero ? "全 00" : "非全零") + "\n" +
                "备份文件：" + e.FileName + "\n\n" +
                "写回后会立刻回读比对；只改这一个扇区，不动 U 盘其他文件。";
            if (MessageBox.Show(this, confirm, "确认恢复 U 盘原扇区", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;
            btnClose.Enabled = false;
            btnRestore.Enabled = false;
            lstBackups.Enabled = false;
            Cursor = Cursors.WaitCursor;
            lblStatus.Text = "正在写回原扇区并回读校验...";
            lblStatus.ForeColor = Color.FromArgb(255, 198, 110);
            Application.DoEvents();
            try
            {
                UsbBackupStore.Restore(disk, e);
                RestoredSummary = "PhysicalDrive" + disk.Index + "，LBA=" + e.Lba + "，来源 " + e.FileName + "，原扇区 " + (e.AllZero ? "全 00" : "已写回");
                MessageBox.Show(this, "恢复成功：\n\nLBA " + e.Lba + " 已写回原扇区，并回读一致。\r\n" + (e.AllZero ? "该扇区现在全部为 00，触发命令已清除。" : "该扇区已恢复为备份时的内容。"),
                    "恢复成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
                DialogResult = DialogResult.OK;
            }
            catch (Exception ex)
            {
                Cursor = Cursors.Default;
                btnClose.Enabled = true;
                btnRestore.Enabled = true;
                lstBackups.Enabled = true;
                lblStatus.Text = "恢复失败：" + ex.Message;
                lblStatus.ForeColor = Color.FromArgb(255, 176, 165);
                MessageBox.Show(this, "恢复失败：\n" + ex.Message, "失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}