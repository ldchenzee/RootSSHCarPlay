using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RootSSHCarPlay
{
    public partial class MainForm
    {
        const string CarPlayPayloadResource = "carplay_payload.tar.gz";

        Panel panelCarPlay = new Panel();
        Button btnNavCarPlay = new Button();
        GroupBox grpCpMain = new GroupBox();
        GroupBox grpCpLog = new GroupBox();
        Label lblCpSteps = new Label();
        Label lblCpCompat = new Label();
        Label lblCpState = new Label();
        Button btnCpInstall = new Button();
        Button btnCpCheck = new Button();
        TextBox txtCpLog = new TextBox();
        volatile bool cpBusy = false;
        bool cpStatusChecking = false;
        bool cpStatusFetched = false;

        class CarPlayHealth
        {
            public bool Rootd;
            public bool Supervisor;
            public bool Receiver;
            public bool View;
            public bool Port;
            public bool Sock;
            public bool Bt;
            public bool ApType;
            public bool ApIp;
            public bool Wpa;
            public bool Dhcp;
            public bool Boot;
            public bool BootDone;
            public bool Installed;

            public bool Core
            {
                get { return Rootd && Supervisor && Receiver && View && Port && Sock; }
            }
            public bool Ap
            {
                get { return ApType && ApIp && Wpa && Dhcp; }
            }
        }

        class CarPlayInstallResult
        {
            public bool Ok;
            public bool Partial;
            public bool CoreReady;
            public bool Bt;
            public bool Ap;
            public string Message = "";
        }

        void InitializeCarPlayPage()
        {
            panelCarPlay.Name = "panelCarPlay";
            panelCarPlay.Location = new Point(12, 114);
            panelCarPlay.Size = new Size(776, 562);
            panelCarPlay.BackColor = Color.FromArgb(24, 26, 32);
            panelCarPlay.Visible = false;
            Controls.Add(panelCarPlay);

            grpCpMain = MakeGroup("CarPlay 一键部署（支持 300.12 以下所有系统）", 4, 0, 768, 244);
            panelCarPlay.Controls.Add(grpCpMain);

            lblCpSteps = new Label();
            lblCpSteps.AutoSize = false;
            lblCpSteps.Location = new Point(14, 24);
            lblCpSteps.Size = new Size(738, 98);
            lblCpSteps.ForeColor = Color.FromArgb(205, 214, 230);
            lblCpSteps.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular);
            lblCpSteps.Text =
                "使用方法（全程自动，新手照做即可）：\r\n" +
                "① 去「① U 盘 / SSH 通道」页做盘：300.12 以下点绿色按钮，插车 5~10 秒拔；300.12 点黄色按钮，P 档+屏幕点亮+只插此 U 盘，插车等 5~10 秒再拔。\r\n" +
                "② 等本页顶部车机状态变成「已连通」（在线变绿）。\r\n" +
                "③ 回到本页，点下面绿色大按钮【一键安装 / 更新 CarPlay】，等进度显示完成即可。\r\n" +
                "以后每次车机重启：把同一个 U 盘再插一次，CarPlay、蓝牙、热点会自动启动。";
            grpCpMain.Controls.Add(lblCpSteps);

            lblCpCompat = new Label();
            lblCpCompat.AutoSize = false;
            lblCpCompat.Location = new Point(14, 126);
            lblCpCompat.Size = new Size(738, 22);
            lblCpCompat.ForeColor = Color.FromArgb(255, 190, 110);
            lblCpCompat.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Bold);
            lblCpCompat.Text = "适配说明：U 盘制作支持 300.12 以下所有系统；300.12 用黄色按钮，插车须 P 档、屏幕点亮、只插一块 U 盘，等 5~10 秒；异常可用 AI 模式调试。";
            grpCpMain.Controls.Add(lblCpCompat);

            StyleButton(btnCpInstall, "一键安装 / 更新 CarPlay", 16, 154, 390, 52);
            btnCpInstall.BackColor = Color.FromArgb(36, 130, 78);
            btnCpInstall.FlatAppearance.BorderColor = Color.FromArgb(92, 190, 135);
            btnCpInstall.ForeColor = Color.White;
            btnCpInstall.Font = new Font("Microsoft YaHei UI", 11F, FontStyle.Bold);
            btnCpInstall.Enabled = false;
            btnCpInstall.Click += async (s, e) => await InstallCarPlayAsync();
            grpCpMain.Controls.Add(btnCpInstall);

            StyleButton(btnCpCheck, "检查运行状态", 420, 154, 150, 52);
            btnCpCheck.Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Regular);
            btnCpCheck.Enabled = false;
            btnCpCheck.Click += async (s, e) => await RefreshCarPlayStatusAsync(false);
            grpCpMain.Controls.Add(btnCpCheck);

            lblCpState = new Label();
            lblCpState.AutoSize = false;
            lblCpState.AutoEllipsis = true;
            lblCpState.Location = new Point(16, 212);
            lblCpState.Size = new Size(736, 24);
            lblCpState.ForeColor = Color.FromArgb(255, 190, 90);
            lblCpState.Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold);
            lblCpState.Text = "状态：等待 SSH 通道连接…";
            grpCpMain.Controls.Add(lblCpState);

            grpCpLog = MakeGroup("部署进度与结果", 4, 252, 768, 306);
            panelCarPlay.Controls.Add(grpCpLog);

            txtCpLog = new TextBox();
            txtCpLog.Location = new Point(12, 24);
            txtCpLog.Size = new Size(744, 270);
            txtCpLog.Multiline = true;
            txtCpLog.ReadOnly = true;
            txtCpLog.ScrollBars = ScrollBars.Vertical;
            txtCpLog.BackColor = Color.FromArgb(14, 16, 20);
            txtCpLog.ForeColor = Color.FromArgb(210, 220, 235);
            txtCpLog.Font = new Font("Consolas", 9F, FontStyle.Regular, GraphicsUnit.Point);
            txtCpLog.Text = "[CarPlay 一键部署] U 盘制作支持 300.12 以下所有系统；300.12 请用「300.12 系统」制作 LVM 触发盘（整盘写 128 MiB，插车须 P 档、屏幕点亮并完全唤醒、只插这一块 U 盘，等 5~10 秒再拔）。\r\n等待 SSH 通道连接。请先按上方三步说明操作。\r\n";
            grpCpLog.Controls.Add(txtCpLog);
        }

        void ApplyCarPlayResponsiveLayout(int pw, int ph)
        {
            if (panelCarPlay == null || grpCpMain == null || txtCpLog == null) return;
            int gx = Sc(4);
            int gw = Math.Max(Sc(700), pw - Sc(8));
            int mainH = Sc(244);
            grpCpMain.Bounds = new Rectangle(gx, 0, gw, mainH);

            int innerW = gw - Sc(32);
            lblCpSteps.Bounds = new Rectangle(Sc(14), Sc(24), innerW, Sc(98));
            lblCpCompat.Bounds = new Rectangle(Sc(14), Sc(126), innerW, Sc(22));

            int btnW = Math.Max(Sc(300), Math.Min(Sc(390), innerW - Sc(180)));
            btnCpInstall.Bounds = new Rectangle(Sc(16), Sc(154), btnW, Sc(52));
            btnCpCheck.Bounds = new Rectangle(btnCpInstall.Right + Sc(12), Sc(154), Sc(150), Sc(52));
            lblCpState.Bounds = new Rectangle(Sc(16), Sc(212), innerW, Sc(24));

            int logY = mainH + Sc(8);
            int logH = Math.Max(Sc(180), ph - logY - Sc(2));
            grpCpLog.Bounds = new Rectangle(gx, logY, gw, logH);
            txtCpLog.Bounds = new Rectangle(Sc(12), Sc(24), Math.Max(Sc(200), gw - Sc(24)), Math.Max(Sc(80), logH - Sc(36)));
        }

        internal void SwitchToCarPlayPageForTest()
        {
            SwitchPage(5);
        }

        void OnCarPlayPageShown()
        {
            if (panelCarPlay == null) return;
            UpdateCarPlayChannelState(channelReady);
            if (channelReady && !cpBusy && !cpStatusChecking)
            {
                Task t = RefreshCarPlayStatusAsync(true);
            }
        }

        void UpdateCarPlayChannelState(bool connected)
        {
            if (lblCpState == null) return;
            if (!cpBusy)
            {
                if (!connected)
                {
                    cpStatusFetched = false;
                    SetCarPlayState("SSH 通道未连通：请先到「① U 盘 / SSH 通道」页点对应系统的制作按钮并插入 U 盘。", Color.FromArgb(255, 190, 90));
                }
                else if (!cpStatusFetched)
                {
                    SetCarPlayState("SSH 通道已连通：点下面绿色按钮【一键安装 / 更新 CarPlay】。", Color.FromArgb(120, 225, 150));
                }
            }
            UpdateCarPlayButtons();
        }

        void UpdateCarPlayButtons()
        {
            if (btnCpInstall == null || btnCpCheck == null) return;
            bool can = channelReady && !busy && !cpBusy && !cpStatusChecking;
            btnCpInstall.Enabled = can;
            btnCpCheck.Enabled = can;
            if (!cpBusy)
            {
                string want = "一键安装 / 更新 CarPlay";
                if (btnCpInstall.Text != want) btnCpInstall.Text = want;
            }
        }

        void SetCarPlayState(string text, Color color)
        {
            if (lblCpState == null || lblCpState.IsDisposed) return;
            lblCpState.Text = "状态：" + text;
            lblCpState.ForeColor = color;
        }

        void AppendCarPlayLog(string msg)
        {
            if (txtCpLog == null || txtCpLog.IsDisposed) return;
            txtCpLog.AppendText("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + msg + "\r\n");
        }

        void SafeCarPlayUi(Action a)
        {
            if (IsDisposed) return;
            try
            {
                if (InvokeRequired) BeginInvoke(a);
                else a();
            }
            catch { }
        }

        async Task InstallCarPlayAsync()
        {
            if (cpBusy || cpStatusChecking) return;
            if (!channelReady)
            {
                MessageBox.Show(this, "SSH 通道还没连通。\r\n请先到「① U 盘 / SSH 通道」页制作并启动：300.12 以下点左侧绿色按钮，插车等 5~10 秒拔掉；300.12 系统点右侧黄色按钮（整盘写 128 MiB），插车须 P 档、车辆静止、屏幕点亮并完全唤醒、只插这一块 U 盘（拔记录仪盘/Hub），等 5~10 秒再拔掉。等顶部车机状态变成「已连通」再回来安装。", "还没连上车机", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            cpBusy = true;
            cpStatusFetched = true;
            btnCpInstall.Text = "正在安装，请稍候…";
            SetCarPlayState("正在准备安装 CarPlay（建议驻车时操作，过程中会重启一次 CarPlay）…", Color.FromArgb(255, 190, 90));
            UpdateCarPlayButtons();
            CarPlayInstallResult res = null;
            try
            {
                res = await Task.Run(() => CarPlayInstallCore(
                    delegate(string line) { SafeCarPlayUi(delegate { AppendCarPlayLog(line); }); },
                    delegate(string st) { SafeCarPlayUi(delegate { SetCarPlayState(st, Color.FromArgb(255, 190, 90)); }); }
                ));
                if (res == null) res = new CarPlayInstallResult();
                if (res.Ok && !res.Partial)
                {
                    SetCarPlayState("安装完成：CarPlay 已启动（蓝牙、热点正常）。", Color.FromArgb(120, 225, 150));
                    MessageBox.Show(this, "CarPlay 安装完成，已自动启动。\r\n\r\n现在可以在车机上打开 CarPlay 使用。\r\n以后每次车机重启，只需重新插一次同一个 U 盘，CarPlay、蓝牙、热点会自动启动。", "部署完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                else if (res.Ok && res.Partial)
                {
                    SetCarPlayState("CarPlay 已启动，蓝牙/热点仍在恢复，可稍后点「检查运行状态」。", Color.FromArgb(255, 205, 110));
                    MessageBox.Show(this, "CarPlay 已经启动，但蓝牙或热点还在恢复。\r\n\r\n请等 30 秒后点「检查运行状态」；如果一直不正常，再点一次【一键安装 / 更新 CarPlay】。", "部分完成", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                else
                {
                    SetCarPlayState("安装或启动未完成，请查看下方日志。", Color.FromArgb(255, 110, 100));
                    MessageBox.Show(this, res.Message + "\r\n\r\n安装文件已写入车机，可点「检查运行状态」确认；或重新点【一键安装 / 更新 CarPlay】重试。", "安装未完成", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
            catch (Exception ex)
            {
                AppendCarPlayLog("异常：" + ex.Message);
                SetCarPlayState("安装出错，请查看下方日志。", Color.FromArgb(255, 110, 100));
                MessageBox.Show(this, "安装出错：" + ex.Message, "安装出错", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                cpBusy = false;
                if (btnCpInstall != null && !btnCpInstall.IsDisposed) btnCpInstall.Text = "一键安装 / 更新 CarPlay";
                UpdateCarPlayButtons();
            }
        }

        async Task RefreshCarPlayStatusAsync(bool auto)
        {
            if (!channelReady || cpBusy || cpStatusChecking) return;
            cpStatusChecking = true;
            UpdateCarPlayButtons();
            try
            {
                CarPlayHealth h = await Task.Run(() => QueryCarPlayHealth());
                if (IsDisposed) return;
                if (h == null)
                {
                    if (!auto) AppendCarPlayLog("检查状态失败：车机没有返回结果（请确认 SSH 通道仍连通）。");
                    return;
                }
                cpStatusFetched = true;
                if (h.Core && h.Bt && h.Ap)
                {
                    SetCarPlayState("已安装并运行中：CarPlay 已启动（蓝牙、热点正常）。", Color.FromArgb(120, 225, 150));
                }
                else if (h.Core)
                {
                    SetCarPlayState("CarPlay 运行中：核心已启动，蓝牙或热点还在恢复。", Color.FromArgb(255, 205, 110));
                }
                else if (h.Installed)
                {
                    SetCarPlayState("检测到已安装，但 CarPlay 当前没在运行：点绿色按钮重新安装即可恢复。", Color.FromArgb(255, 190, 90));
                }
                else
                {
                    SetCarPlayState("SSH 通道已连通，尚未安装：点绿色按钮【一键安装 / 更新 CarPlay】。", Color.FromArgb(120, 225, 150));
                }
                if (!auto)
                {
                    AppendCarPlayLog(string.Format("状态检查：CarPlay核心={0} 蓝牙={1} 热点={2} 自启程序={3} 已安装={4}",
                        h.Core ? "正常" : "未就绪",
                        h.Bt ? "正常" : "未就绪",
                        h.Ap ? "正常" : "未就绪",
                        h.BootDone ? "已完成" : (h.Boot ? "启动中" : "未运行"),
                        h.Installed ? "是" : "否"));
                }
            }
            catch (Exception ex)
            {
                if (!auto) AppendCarPlayLog("检查状态出错：" + ex.Message);
            }
            finally
            {
                cpStatusChecking = false;
                UpdateCarPlayButtons();
            }
        }

        string ExtractCarPlayPayloadToFile()
        {
            Assembly asm = Assembly.GetExecutingAssembly();
            Stream res = null;
            foreach (string n in asm.GetManifestResourceNames())
            {
                if (string.Equals(n, CarPlayPayloadResource, StringComparison.OrdinalIgnoreCase) ||
                    n.EndsWith(CarPlayPayloadResource, StringComparison.OrdinalIgnoreCase))
                {
                    res = asm.GetManifestResourceStream(n);
                    break;
                }
            }
            if (res == null) throw new Exception("EXE 缺少内置 CarPlay 安装包资源 " + CarPlayPayloadResource);
            string path = Path.Combine(BaseDir, CarPlayPayloadResource);
            using (res)
            using (FileStream fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                res.CopyTo(fs);
            }
            return path;
        }

        bool ScpUpload(string localFile, string remotePath, int timeoutMs, out string err)
        {
            err = "";
            try
            {
                string scp = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"System32\OpenSSH\scp.exe");
                if (!File.Exists(scp)) { err = "系统缺少 OpenSSH 客户端 scp.exe"; return false; }
                string key = Path.Combine(BaseDir, @"ssh\id_car");
                if (!File.Exists(key)) { err = "缺少 ssh\\id_car"; return false; }
                string args = string.Format("-q -o BatchMode=yes -o StrictHostKeyChecking=no -o UserKnownHostsFile=NUL -o ConnectTimeout=5 -i \"{0}\" -P {1} \"{2}\" root@127.0.0.1:{3}",
                    key, PORT_TUNNEL, localFile, remotePath);
                ProcessStartInfo psi = new ProcessStartInfo(scp, args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                using (Process p = Process.Start(psi))
                {
                    StringBuilder so = new StringBuilder();
                    StringBuilder se = new StringBuilder();
                    p.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e) { if (e.Data != null) so.AppendLine(e.Data); };
                    p.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e) { if (e.Data != null) se.AppendLine(e.Data); };
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                    if (!p.WaitForExit(timeoutMs))
                    {
                        try { p.Kill(); } catch { }
                        try { p.WaitForExit(1000); } catch { }
                        err = "上传超时";
                        return false;
                    }
                    p.WaitForExit();
                    if (p.ExitCode != 0)
                    {
                        string t = (se.ToString() ?? "").Trim();
                        if (t.Length == 0) t = (so.ToString() ?? "").Trim();
                        if (t.Length > 240) t = t.Substring(t.Length - 240);
                        err = t.Length > 0 ? t : ("scp 退出码 " + p.ExitCode);
                        return false;
                    }
                    return true;
                }
            }
            catch (Exception ex)
            {
                err = ex.Message;
                return false;
            }
        }

        CarPlayHealth QueryCarPlayHealth()
        {
            try
            {
                StringBuilder c = new StringBuilder();
                c.Append("echo __CP_BEGIN__; ");
                c.Append("pgrep -x allplay-rootd >/dev/null 2>&1 && echo ROOTD=1 || echo ROOTD=0; ");
                c.Append("pgrep -x carplay-supervi >/dev/null 2>&1 && echo SUP=1 || echo SUP=0; ");
                c.Append("pgrep -x carplay-allplay >/dev/null 2>&1 && echo RX=1 || echo RX=0; ");
                c.Append("pgrep -x carplay-view >/dev/null 2>&1 && echo VIEW=1 || echo VIEW=0; ");
                c.Append("ss -ltn 2>/dev/null | grep -q ':7000 ' && echo PORT=1 || echo PORT=0; ");
                c.Append("[ -S /run/allplay-rootd.sock ] && echo SOCK=1 || echo SOCK=0; ");
                c.Append("timeout 3 bluetoothctl show 2>/dev/null | grep -q 'Powered: yes' && echo BT=1 || echo BT=0; ");
                c.Append("iw dev ap0 info 2>/dev/null | grep -q 'type AP' && echo APTYPE=1 || echo APTYPE=0; ");
                c.Append("ip addr show ap0 2>/dev/null | grep -q '192.168.66.1/' && echo APIP=1 || echo APIP=0; ");
                c.Append("pgrep -x wpa_sup_ap >/dev/null 2>&1 && echo WPA=1 || echo WPA=0; ");
                c.Append("pgrep -x allplay_dhcpd >/dev/null 2>&1 && echo DHCP=1 || echo DHCP=0; ");
                c.Append("pgrep -x carplay-boot >/dev/null 2>&1 && echo BOOT=1 || echo BOOT=0; ");
                c.Append("grep -q '=== carplay boot done ===' /home/car/carplay_boot.log 2>/dev/null && echo BOOTDONE=1 || echo BOOTDONE=0; ");
                c.Append("[ -f /home/car/carplay_install.info ] && echo INSTALLED=1 || echo INSTALLED=0; ");
                c.Append("echo __CP_END__");
                string so, se;
                if (!SshExec(c.ToString(), 12000, out so, out se)) return null;
                Dictionary<string, string> kv = new Dictionary<string, string>(StringComparer.Ordinal);
                string[] lines = (so ?? "").Replace("\r", "").Split('\n');
                foreach (string raw in lines)
                {
                    string line = raw.Trim();
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim();
                    string v = line.Substring(eq + 1).Trim();
                    if (k.Length > 0) kv[k] = v;
                }
                if (!kv.ContainsKey("ROOTD")) return null;
                CarPlayHealth h = new CarPlayHealth();
                h.Rootd = Val(kv, "ROOTD");
                h.Supervisor = Val(kv, "SUP");
                h.Receiver = Val(kv, "RX");
                h.View = Val(kv, "VIEW");
                h.Port = Val(kv, "PORT");
                h.Sock = Val(kv, "SOCK");
                h.Bt = Val(kv, "BT");
                h.ApType = Val(kv, "APTYPE");
                h.ApIp = Val(kv, "APIP");
                h.Wpa = Val(kv, "WPA");
                h.Dhcp = Val(kv, "DHCP");
                h.Boot = Val(kv, "BOOT");
                h.BootDone = Val(kv, "BOOTDONE");
                h.Installed = Val(kv, "INSTALLED");
                return h;
            }
            catch { return null; }
        }

        static bool Val(Dictionary<string, string> kv, string key)
        {
            string v;
            return kv.TryGetValue(key, out v) && v == "1";
        }

        string ReadCarPlayBootTail()
        {
            try
            {
                string so, se;
                string cmd = "tail -n 14 /home/car/carplay_boot.log 2>/dev/null | tr -d '\\r'; echo; tail -n 5 /home/car/allplay/start.log 2>/dev/null | tr -d '\\r'";
                if (!SshExec(cmd, 12000, out so, out se)) return "";
                return (so ?? "").Trim();
            }
            catch { return ""; }
        }

        CarPlayInstallResult CarPlayInstallCore(Action<string> log, Action<string> status)
        {
            CarPlayInstallResult result = new CarPlayInstallResult();
            try
            {
                log("=== 开始一键部署 CarPlay（支持 300.12 以下所有系统）===");
                log("[1/6] 准备内置安装包...");
                string payloadPath = ExtractCarPlayPayloadToFile();
                long len = new FileInfo(payloadPath).Length;
                log("      安装包已就绪：" + (len / 1048576.0).ToString("0.0") + " MB（内置在 EXE 里，不需要联网下载）");

                status("正在上传安装包到车机（约 10~30 秒）…");
                log("[2/6] 上传安装包到车机 /home/car/carplay_install_payload.tar.gz ...");
                string scpErr;
                Stopwatch sw = Stopwatch.StartNew();
                if (!ScpUpload(payloadPath, "/home/car/carplay_install_payload.tar.gz", 240000, out scpErr))
                {
                    result.Ok = false;
                    result.Message = "上传安装包失败：" + scpErr;
                    log("上传失败：" + scpErr);
                    return result;
                }
                sw.Stop();
                log(string.Format("      上传完成（{0:0.0} 秒）", sw.Elapsed.TotalSeconds));

                status("正在车机端校验环境、备份旧版本并安装…");
                log("[3/6] 车机端校验环境、备份旧版本并安装...");
                string so, se;
                string cmd = "rm -rf /home/car/carplay_install_tmp && mkdir -p /home/car/carplay_install_tmp && tar -xzf /home/car/carplay_install_payload.tar.gz -C /home/car/carplay_install_tmp && chmod 755 /home/car/carplay_install_tmp/install.sh && sh /home/car/carplay_install_tmp/install.sh; rc=$?; rm -rf /home/car/carplay_install_tmp /home/car/carplay_install_payload.tar.gz; exit $rc";
                bool instOk = SshExec(cmd, 90000, out so, out se);
                AppendRemoteLines(so, log);
                if (!instOk)
                {
                    string errText = FirstErrorText(so, se);
                    if (errText.Length == 0) errText = "车机安装脚本返回失败";
                    result.Ok = false;
                    result.Message = "车机端安装失败：" + errText;
                    log("安装失败：" + errText);
                    return result;
                }

                log("[4/6] 文件安装完成，正在启动 CarPlay（约 20~60 秒，请稍等）...");
                status("正在启动 CarPlay，等待蓝牙、热点、CarPlay 就绪…");
                DateTime start = DateTime.Now;
                CarPlayHealth last = null;
                bool coreSeen = false;
                bool failedEarly = false;
                int lastPhase = -1;
                while ((DateTime.Now - start).TotalSeconds < 165)
                {
                    Thread.Sleep(2500);
                    CarPlayHealth h = QueryCarPlayHealth();
                    if (h == null) continue;
                    last = h;
                    if (h.Core && !coreSeen)
                    {
                        coreSeen = true;
                        log("      CarPlay 核心进程已启动，继续等待蓝牙/热点…");
                    }
                    if (h.Core && h.Bt && h.Ap) break;
                    if (h.BootDone && !h.Core)
                    {
                        failedEarly = true;
                        break;
                    }
                    int phase = (h.Core ? 4 : 0) + (h.Bt ? 1 : 0) + (h.Ap ? 2 : 0);
                    if (phase != lastPhase)
                    {
                        lastPhase = phase;
                        log(string.Format("      启动进度：核心={0} 蓝牙={1} 热点={2}",
                            h.Core ? "正常" : "等待", h.Bt ? "正常" : "等待", h.Ap ? "正常" : "等待"));
                    }
                    int waited = (int)(DateTime.Now - start).TotalSeconds;
                    status(string.Format("正在启动 CarPlay… 已等待 {0} 秒（核心:{1} 蓝牙:{2} 热点:{3}）",
                        waited, h.Core ? "正常" : "等待", h.Bt ? "正常" : "等待", h.Ap ? "正常" : "等待"));
                }

                CarPlayHealth fin = QueryCarPlayHealth();
                if (fin != null) last = fin;
                bool coreReady = last != null && last.Core;
                bool allReady = last != null && last.Core && last.Bt && last.Ap;
                result.CoreReady = coreReady;
                result.Bt = last != null && last.Bt;
                result.Ap = last != null && last.Ap;
                if (allReady)
                {
                    log("[5/6] CarPlay 启动成功：核心服务、蓝牙、热点全部就绪。");
                    log("[6/6] 部署完成：以后每次车机重启，只需重新插一次同一个 U 盘，整条链路会自动启动。");
                    result.Ok = true;
                    result.Partial = false;
                    result.Message = "安装完成：CarPlay 已启动（蓝牙、热点正常）。";
                    status("安装完成：CarPlay 已启动（蓝牙、热点正常）。");
                    return result;
                }
                if (coreReady)
                {
                    log("[5/6] CarPlay 核心已启动，但蓝牙或热点仍在恢复（后台会继续自动处理）。");
                    log("      请等 30 秒后点「检查运行状态」；如果一直不正常，再点一次一键安装。");
                    result.Ok = true;
                    result.Partial = true;
                    result.Message = "CarPlay 已启动，蓝牙/热点仍在恢复。";
                    status("CarPlay 已启动，蓝牙/热点仍在恢复…");
                    return result;
                }

                string tail = ReadCarPlayBootTail();
                if (tail.Length > 0)
                {
                    log("      最近车机启动日志：");
                    string[] tl = tail.Replace("\r", "").Split('\n');
                    foreach (string raw in tl)
                    {
                        string line = raw.Trim();
                        if (line.Length > 0) log("      " + line);
                    }
                }
                result.Ok = false;
                result.Message = failedEarly
                    ? "CarPlay 启动失败（文件已安装，但服务没有起来）。"
                    : "等待 CarPlay 启动超时（已等待约 165 秒）。";
                log("失败：" + result.Message);
                status("启动未完成，请查看下方日志。");
                return result;
            }
            catch (Exception ex)
            {
                result.Ok = false;
                result.Message = "部署出错：" + ex.Message;
                log("异常：" + ex.Message);
                status("部署出错，请查看日志。");
                return result;
            }
        }

        void AppendRemoteLines(string text, Action<string> log)
        {
            if (string.IsNullOrEmpty(text)) return;
            string[] lines = text.Replace("\r", "").Split('\n');
            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line.Length == 0) continue;
                if (line.Length > 300) line = line.Substring(0, 300) + "...";
                log("      [车机] " + line);
            }
        }

        string FirstErrorText(string so, string se)
        {
            string[] all = ((so ?? "") + "\n" + (se ?? "")).Replace("\r", "").Split('\n');
            for (int i = all.Length - 1; i >= 0; i--)
            {
                string line = all[i].Trim();
                if (line.StartsWith("ERROR:", StringComparison.Ordinal)) return line;
            }
            for (int i = all.Length - 1; i >= 0; i--)
            {
                string line = all[i].Trim();
                if (line.Length > 0) return line.Length > 240 ? line.Substring(0, 240) : line;
            }
            return "";
        }

        internal string RunCarPlayInstallForTest()
        {
            StringBuilder sb = new StringBuilder();
            CarPlayInstallResult r = CarPlayInstallCore(
                delegate(string line) { sb.AppendLine(line); },
                delegate(string st) { sb.AppendLine("STATE: " + st); });
            sb.AppendLine("RESULT_OK=" + r.Ok);
            sb.AppendLine("RESULT_PARTIAL=" + r.Partial);
            sb.AppendLine("RESULT_CORE=" + r.CoreReady + " BT=" + r.Bt + " AP=" + r.Ap);
            sb.AppendLine("RESULT_MSG=" + r.Message);
            return sb.ToString();
        }

        internal string RunCarPlayStatusForTest()
        {
            CarPlayHealth h = QueryCarPlayHealth();
            if (h == null) return "HEALTH_NULL";
            return string.Format("core={0} bt={1} ap={2} boot={3} bootdone={4} installed={5}",
                h.Core, h.Bt, h.Ap, h.Boot, h.BootDone, h.Installed);
        }

        internal string CarPlayUiSnapshotForTest()
        {
            return string.Format("panel={0} nav={1} install_text={2} install_enabled={3} check_enabled={4} state={5} log_lines={6}",
                panelCarPlay != null,
                btnNavCarPlay != null,
                btnCpInstall != null ? btnCpInstall.Text : "",
                btnCpInstall != null && btnCpInstall.Enabled,
                btnCpCheck != null && btnCpCheck.Enabled,
                lblCpState != null ? lblCpState.Text : "",
                txtCpLog != null ? txtCpLog.Lines.Length : -1);
        }
    }
}