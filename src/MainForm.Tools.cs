using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RootSSHCarPlay
{
    public partial class MainForm
    {
        UiButton btnGuide = new UiButton();
        UiButton btnHealth = new UiButton();
        UiButton btnLvmRestore = new UiButton();
        bool healthDialogOpen = false;
        Button guideHlButton = null;
        Color guideHlColor;
        int guideHlSize = 1;
        System.Windows.Forms.Timer guideHlTimer = null;

        class HealthCheckItem
        {
            public string Name = "";
            public int State = 0; // 0=正常 1=提示 2=需要处理
            public string Detail = "";
            public string StateText
            {
                get { return State == 0 ? "正常" : (State == 1 ? "提示" : "需要处理"); }
            }
        }

        void InitializeSmartTools()
        {
            StyleButton(btnGuide, "? 新手引导", 410, 14, 96, 26);
            btnGuide.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular);
            btnGuide.BackColor = Color.FromArgb(30, 52, 78);
            btnGuide.FlatAppearance.BorderColor = Color.FromArgb(66, 122, 172);
            btnGuide.ForeColor = Color.FromArgb(190, 228, 255);
            btnGuide.UseVisualStyleBackColor = false;
            btnGuide.Click += (s, e) => ShowGuideDialog();
            Controls.Add(btnGuide);
            btnGuide.BringToFront();

            btnHealth.Click += async (s, e) => await OpenHealthDialogAsync();
            btnLvmRestore.Click += async (s, e) => await LvmRestoreAsync();

            Shown += (s, e) =>
            {
                try
                {
                    bool testArg = false;
                    string[] a = Environment.GetCommandLineArgs();
                    for (int i = 0; i < a.Length; i++) if (a[i].StartsWith("--", StringComparison.Ordinal)) testArg = true;
                    if (testArg) return;
                    BeginInvoke(new Action(delegate
                    {
                        if (!IsDisposed) MaybeShowFirstRunGuide();
                    }));
                }
                catch { }
            };
        }

        static bool IsAdminNow()
        {
            try
            {
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                    return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }
        // ================= 首次启动新手引导 =================
        string GuideSeenPath()
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RootSSHCarPlay");
            return Path.Combine(dir, "guide_seen_v1.txt");
        }

        bool IsGuideSeen()
        {
            try { return File.Exists(GuideSeenPath()); } catch { return false; }
        }

        void MarkGuideSeen()
        {
            try
            {
                string p = GuideSeenPath();
                Directory.CreateDirectory(Path.GetDirectoryName(p));
                File.WriteAllText(p, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), new UTF8Encoding(false));
            }
            catch { }
        }

        void MaybeShowFirstRunGuide()
        {
            if (IsGuideSeen()) return;
            ShowGuideDialog();
        }

        void ShowGuideDialog()
        {
            string picked = "";
            using (Form f = new Form())
            {
                f.Text = "新手引导 - 3 步会用 RootSSHCarPlay";
                f.FormBorderStyle = FormBorderStyle.FixedDialog;
                f.MaximizeBox = false;
                f.MinimizeBox = false;
                f.StartPosition = FormStartPosition.CenterParent;
                f.ClientSize = new Size(580, 430);
                f.BackColor = Color.FromArgb(24, 26, 32);
                f.ForeColor = Color.FromArgb(235, 238, 245);
                f.Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Regular);

                Label stepLbl = new Label();
                stepLbl.AutoSize = false;
                stepLbl.Location = new Point(26, 22);
                stepLbl.Size = new Size(528, 20);
                stepLbl.ForeColor = Color.FromArgb(130, 190, 240);
                stepLbl.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold);
                f.Controls.Add(stepLbl);

                Label titleLbl = new Label();
                titleLbl.AutoSize = false;
                titleLbl.Location = new Point(26, 48);
                titleLbl.Size = new Size(528, 38);
                titleLbl.Font = new Font("Microsoft YaHei UI", 15F, FontStyle.Bold);
                f.Controls.Add(titleLbl);

                Label bodyLbl = new Label();
                bodyLbl.AutoSize = false;
                bodyLbl.Location = new Point(26, 96);
                bodyLbl.Size = new Size(528, 190);
                bodyLbl.ForeColor = Color.FromArgb(205, 214, 230);
                bodyLbl.Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Regular);
                f.Controls.Add(bodyLbl);

                Button optOld = new Button();
                Button optAmd = new Button();
                Button optAtom = new Button();
                Button[] opts = new Button[] { optOld, optAmd, optAtom };
                string[] optTexts = new string[] { "300.12 以下\r\n老系统", "300.12\r\nAMD 车机", "300.12\r\nAtom 车机" };
                Color[] optBg = new Color[] { Color.FromArgb(32, 96, 66), Color.FromArgb(82, 66, 34), Color.FromArgb(28, 74, 104) };
                for (int i = 0; i < opts.Length; i++)
                {
                    StyleButton(opts[i], optTexts[i], 26 + i * 180, 250, 168, 58);
                    opts[i].BackColor = optBg[i];
                    opts[i].FlatAppearance.BorderColor = Color.FromArgb(110, 140, 170);
                    opts[i].Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Bold);
                    opts[i].Visible = false;
                    f.Controls.Add(opts[i]);
                }

                Button prevBtn = new Button();
                StyleButton(prevBtn, "上一步", 26, 374, 100, 32);
                f.Controls.Add(prevBtn);
                Button nextBtn = new Button();
                StyleButton(nextBtn, "下一步", 426, 374, 128, 32);
                nextBtn.BackColor = Color.FromArgb(36, 130, 78);
                nextBtn.FlatAppearance.BorderColor = Color.FromArgb(92, 190, 135);
                nextBtn.Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Bold);
                f.Controls.Add(nextBtn);
                Button skipBtn = new Button();
                StyleButton(skipBtn, "跳过引导", 150, 374, 100, 32);
                skipBtn.BackColor = Color.FromArgb(24, 26, 32);
                skipBtn.FlatAppearance.BorderColor = Color.FromArgb(24, 26, 32);
                skipBtn.ForeColor = Color.FromArgb(150, 160, 178);
                f.Controls.Add(skipBtn);

                int step = 0;
                string modeName = "";
                Action render = null;
                render = delegate
                {
                    bool choosing = step == 0;
                    for (int i = 0; i < opts.Length; i++) opts[i].Visible = choosing;
                    prevBtn.Visible = step > 0;
                    skipBtn.Visible = true;
                    nextBtn.Visible = !choosing;
                    if (step == 0)
                    {
                        stepLbl.Text = "第 1 步 / 共 3 步";
                        titleLbl.Text = "你的车机是哪一种？";
                        bodyLbl.Text = "不用懂技术，按车机系统版本和硬件选一个就行：\r\n\r\n• 300.12 以下老系统：最常见，做盘不会清空 U 盘里的文件。\r\n• 300.12 AMD：AMD 硬件车机（整盘写 128 MiB）。\r\n• 300.12 Atom：Atom 硬件车机（整盘写 128 MiB）。\r\n\r\n拿不准就先看车机「软件」页的系统版本；选错也不会坏车，重新选对的再做一次即可。";
                        nextBtn.Text = "下一步";
                    }
                    else if (step == 1)
                    {
                        stepLbl.Text = "第 2 步 / 共 3 步";
                        titleLbl.Text = "做 U 盘：核对 U 盘，再点对应颜色的大按钮";
                        bodyLbl.Text = "你选的是：" + modeName + "\r\n\r\n① 把专用 U 盘插到电脑，等「2. 专用 U 盘」下面显示出这块盘。\r\n② 看清盘符和容量，别选成移动硬盘或系统盘。\r\n③ 回到第 4 区，点对应颜色的大按钮：\r\n    绿色 = 300.12 以下老系统　黄色 = 300.12 AMD　蓝色 = 300.12 Atom\r\n④ 等弹窗提示「制作完成并校验通过」，就可以拿去插车了。";
                        nextBtn.Text = "已经选好了，下一步";
                    }
                    else
                    {
                        stepLbl.Text = "第 3 步 / 共 3 步";
                        titleLbl.Text = "插到车上，4 件事记住就行";
                        bodyLbl.Text = "① 插车后等 5～10 秒再拔 U 盘（工具检测到已连通可提前）。\r\n② 300.12 AMD / Atom 插车时必须：P 档 + 车辆静止 + 屏幕点亮完全唤醒 + 只插这一块 U 盘。\r\n③ 以后车机重启，通道会断开：把同一个 U 盘再插一次，等 5～10 秒拔掉即可。\r\n④ 做盘时如果 Windows 提示「需要格式化」，点取消，不要格式化，也不要运行磁盘检查。\r\n\r\n连上车机后顶部会显示「车机在线」，再去 ②～⑥ 页改设置、传文件或安装 CarPlay。";
                        nextBtn.Text = "完成，开始使用";
                    }
                };

                optOld.Click += delegate { picked = "old"; modeName = "300.12 以下老系统（绿色按钮）"; step = 1; render(); };
                optAmd.Click += delegate { picked = "amd"; modeName = "300.12 AMD（黄色按钮）"; step = 1; render(); };
                optAtom.Click += delegate { picked = "atom"; modeName = "300.12 Atom（蓝色按钮）"; step = 1; render(); };
                prevBtn.Click += delegate { if (step > 0) { step--; render(); } };
                nextBtn.Click += delegate
                {
                    if (step < 2) { step++; render(); }
                    else { f.DialogResult = DialogResult.OK; f.Close(); }
                };
                skipBtn.Click += delegate { picked = ""; f.DialogResult = DialogResult.Cancel; f.Close(); };
                render();
                f.ShowDialog(this);
            }
            MarkGuideSeen();
            if (picked.Length > 0)
            {
                SwitchPage(false);
                HighlightGuideChoice(picked);
                AppendLog("新手引导完成：已按你的车机选择「" + (picked == "old" ? "300.12 以下老系统（绿色按钮）" : (picked == "amd" ? "300.12 AMD（黄色按钮）" : "300.12 Atom（蓝色按钮）")) + "」，插车后等 5~10 秒再拔。");
            }
        }

        void HighlightGuideChoice(string mode)
        {
            Button b = mode == "old" ? btnOneClick : (mode == "amd" ? btnLvmMake : btnLvmAtom);
            if (b == null) return;
            if (guideHlTimer != null)
            {
                try { guideHlTimer.Stop(); guideHlTimer.Dispose(); } catch { }
                guideHlTimer = null;
            }
            if (guideHlButton != null)
            {
                try { guideHlButton.FlatAppearance.BorderSize = guideHlSize; guideHlButton.FlatAppearance.BorderColor = guideHlColor; } catch { }
            }
            guideHlButton = b;
            guideHlSize = b.FlatAppearance.BorderSize;
            guideHlColor = b.FlatAppearance.BorderColor;
            b.FlatAppearance.BorderSize = 3;
            b.FlatAppearance.BorderColor = Color.FromArgb(255, 232, 140);
            b.Focus();
            guideHlTimer = new System.Windows.Forms.Timer();
            guideHlTimer.Interval = 6000;
            guideHlTimer.Tick += delegate
            {
                try
                {
                    if (guideHlButton != null)
                    {
                        guideHlButton.FlatAppearance.BorderSize = guideHlSize;
                        guideHlButton.FlatAppearance.BorderColor = guideHlColor;
                    }
                }
                catch { }
                try { guideHlTimer.Stop(); guideHlTimer.Dispose(); } catch { }
                guideHlTimer = null;
                guideHlButton = null;
            };
            guideHlTimer.Start();
        }

        // ================= 通用确认框（带勾选） =================
        bool ConfirmDangerDialog(string title, string message, string checkText, string okText)
        {
            using (Form f = new Form())
            {
                f.Text = title;
                f.FormBorderStyle = FormBorderStyle.FixedDialog;
                f.MaximizeBox = false;
                f.MinimizeBox = false;
                f.StartPosition = FormStartPosition.CenterParent;
                f.ClientSize = new Size(540, 330);
                f.BackColor = Color.FromArgb(24, 26, 32);
                f.ForeColor = Color.FromArgb(235, 238, 245);
                f.Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Regular);

                Label lbl = new Label();
                lbl.AutoSize = false;
                lbl.Location = new Point(24, 22);
                lbl.Size = new Size(492, 180);
                lbl.Text = message;
                lbl.ForeColor = Color.FromArgb(230, 234, 242);
                f.Controls.Add(lbl);

                CheckBox chk = new CheckBox();
                chk.AutoSize = false;
                chk.Location = new Point(26, 214);
                chk.Size = new Size(490, 28);
                chk.Text = checkText;
                chk.ForeColor = Color.FromArgb(255, 208, 150);
                f.Controls.Add(chk);

                Button cancel = new Button();
                StyleButton(cancel, "取消", 300, 274, 104, 34);
                cancel.DialogResult = DialogResult.Cancel;
                f.Controls.Add(cancel);

                Button ok = new Button();
                StyleButton(ok, okText, 414, 274, 104, 34);
                ok.BackColor = Color.FromArgb(150, 58, 58);
                ok.FlatAppearance.BorderColor = Color.FromArgb(218, 110, 110);
                ok.ForeColor = Color.White;
                ok.Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Bold);
                ok.Enabled = false;
                ok.DialogResult = DialogResult.OK;
                f.Controls.Add(ok);
                chk.CheckedChanged += delegate { ok.Enabled = chk.Checked; };
                f.AcceptButton = ok;
                f.CancelButton = cancel;
                return f.ShowDialog(this) == DialogResult.OK;
            }
        }

        // ================= 300.12 还原 U 盘 =================
        async Task LvmRestoreAsync()
        {
            if (busy) return;
            DiskInfo disk = SelectedDisk();
            if (disk == null)
            {
                MessageBox.Show(this, "请先插入要还原的 U 盘，等「2. 专用 U 盘」显示出这块盘后再点。", "未选择 U 盘", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string msg = "即将把下面这块 U 盘清空，并还原成普通 U 盘：\r\n\r\n" +
                disk.ToString() + "\r\n\r\n" +
                "将删除这块 U 盘上的全部分区和文件，并格式化为 exFAT；原来的 300.12 触发盘内容会被清除，无法恢复。\r\n" +
                "如果 U 盘里有重要照片或文件，请先取消并备份。";
            if (!ConfirmDangerDialog("300.12 还原 U 盘（会清空整块 U 盘）", msg, "我已知晓，确认清空并格式化为 exFAT", "确认还原"))
                return;
            SetBusy(true);
            AppendLog("开始 300.12 还原 U 盘：磁盘 " + disk.Index + "（" + disk.Model + "）...");
            try
            {
                LvmOpResult r = await Task.Run(() => LvmUsb.RestoreUsb(disk.Index));
                if (r.Ok)
                {
                    AppendLog(r.Msg);
                    RefreshDisks(true);
                    MessageBox.Show(this, "U 盘已还原完成！\r\n\r\n已清空并格式化为 exFAT，现在可以当普通 U 盘使用。\r\n如果要用它重新制作触发盘，直接点上方对应的制作按钮即可。", "300.12 还原完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                else
                {
                    AppendLog("300.12 还原失败：" + r.Msg);
                    MessageBox.Show(this, "还原 U 盘失败：\r\n" + r.Msg + "\r\n\r\n请关闭资源管理器中打开的 U 盘窗口、退出杀毒软件后重试；也可以把 U 盘换到电脑后面的 USB 口再试。", "还原失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
            catch (Exception ex)
            {
                AppendLog("300.12 还原出错：" + ex.Message);
                MessageBox.Show(this, "还原出错：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                SetBusy(false);
                RefreshStatus();
            }
        }

        // ================= 一键体检与修复 =================
        static int RunCaptureProcess(string exe, string args, int timeoutMs, out string output)
        {
            output = "";
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(exe, args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                using (Process p = new Process())
                {
                    p.StartInfo = psi;
                    if (!p.Start()) return -1;
                    byte[] raw;
                    using (MemoryStream ms = new MemoryStream())
                    {
                        Stream s = p.StandardOutput.BaseStream;
                        byte[] buf = new byte[4096];
                        int n;
                        while ((n = s.Read(buf, 0, buf.Length)) > 0) ms.Write(buf, 0, n);
                        raw = ms.ToArray();
                    }
                    string errText = p.StandardError.ReadToEnd();
                    if (!p.WaitForExit(timeoutMs))
                    {
                        try { p.Kill(); } catch { }
                        output = "timeout";
                        return -1;
                    }
                    p.WaitForExit();
                    string utf8 = Encoding.UTF8.GetString(raw);
                    string gbk = "";
                    try { gbk = Encoding.GetEncoding(936).GetString(raw); } catch { }
                    output = (utf8 + "\n" + gbk + "\n" + errText).Trim();
                    return p.ExitCode;
                }
            }
            catch (Exception ex)
            {
                output = ex.Message;
                return -1;
            }
        }

        static bool FirewallRuleExists(int port)
        {
            string so;
            int rc = RunCaptureProcess("netsh.exe", "advfirewall firewall show rule name=\"RootSSH TCP " + port + "\"", 6000, out so);
            if (rc != 0) return false;
            string low = (so ?? "").ToLowerInvariant();
            if (low.IndexOf("no") >= 0 && low.IndexOf("yes") < 0) return false;
            if (low.IndexOf("yes") >= 0) return true;
            if (so.IndexOf("是") >= 0) return true;
            return false;
        }

        List<HealthCheckItem> CollectHealthChecks(int usbCount, bool cfgLoadedSnap, int cfgCount, bool channelSnap, Action<string> progress)
        {
            List<HealthCheckItem> list = new List<HealthCheckItem>();
            if (progress != null) progress("正在检查管理员权限与网络…");
            HealthCheckItem admin = new HealthCheckItem();
            admin.Name = "管理员权限";
            bool isAdmin = IsAdminNow();
            admin.State = isAdmin ? 0 : 2;
            admin.Detail = isAdmin ? "已以管理员身份运行，可写 U 盘和修复防火墙" : "未以管理员身份运行：请关闭程序，右键选择「以管理员身份运行」";
            list.Add(admin);

            HealthCheckItem net = new HealthCheckItem();
            net.Name = "电脑网络";
            List<NetAdapterInfo> nets = NetAdapterInfo.GetActiveAdapters();
            if (nets.Count > 0)
            {
                net.State = 0;
                List<string> ips = new List<string>();
                for (int i = 0; i < nets.Count && ips.Count < 4; i++) if (!ips.Contains(nets[i].IP)) ips.Add(nets[i].IP);
                net.Detail = "检测到 " + nets.Count + " 个可用网络地址：" + string.Join(" / ", ips.ToArray());
            }
            else
            {
                net.State = 2;
                net.Detail = "未检测到可用网卡：请先连接 Wi-Fi 或手机热点";
            }
            list.Add(net);

            if (progress != null) progress("正在检查 Windows 防火墙规则…");
            HealthCheckItem fw = new HealthCheckItem();
            fw.Name = "Windows 防火墙";
            bool fw8000 = FirewallRuleExists(PORT_HTTP);
            bool fw2222 = FirewallRuleExists(PORT_REV);
            fw.State = (fw8000 && fw2222) ? 0 : 2;
            fw.Detail = (fw8000 && fw2222) ? "已放行入站 TCP 8000 / 2222（点「一键修复」可自动重建）" : ("缺少或停用了放行规则：" + (!fw8000 ? "TCP 8000 " : "") + (!fw2222 ? "TCP 2222" : "") + "（点「一键修复」自动处理）");
            list.Add(fw);

            if (progress != null) progress("正在检查本地 HTTP 与反向 SSH 服务…");
            HealthCheckItem srv = new HealthCheckItem();
            srv.Name = "本地服务 8000 / 2222";
            bool h8000 = IsPortListening(PORT_HTTP);
            bool r2222 = IsPortListening(PORT_REV);
            string probe = "";
            bool fixOk = h8000 && ProbeLocalFixip(out probe);
            if (fixOk && r2222)
            {
                srv.State = 0;
                srv.Detail = "HTTP 8000 正常，反向 SSH 2222 正常";
            }
            else
            {
                srv.State = 2;
                string d = "";
                if (!h8000) d += "HTTP 8000 未启动；";
                else if (!fixOk) d += "HTTP 8000 异常（" + (probe.Length > 60 ? probe.Substring(0, 60) : probe) + "）；";
                if (!r2222) d += "反向 SSH 2222 未启动；";
                srv.Detail = d + "点「一键修复」自动重启（仍失败请检查杀毒软件拦截）";
            }
            list.Add(srv);

            HealthCheckItem tun = new HealthCheckItem();
            tun.Name = "车机隧道 2200";
            bool t2200 = IsPortListening(PORT_TUNNEL);
            if (channelSnap && t2200)
            {
                tun.State = 0;
                tun.Detail = "已连通，车机命令和 CarPlay 功能可以使用";
            }
            else if (t2200)
            {
                tun.State = 1;
                tun.Detail = "端口已监听，正在等待车机连接（把触发 U 盘插车，等 5~10 秒）";
            }
            else
            {
                tun.State = 1;
                tun.Detail = "未连接：插触发 U 盘到车机，或点「只连接车机」后等车机回连";
            }
            list.Add(tun);

            HealthCheckItem usb = new HealthCheckItem();
            usb.Name = "当前 U 盘";
            if (usbCount > 0)
            {
                usb.State = 0;
                usb.Detail = "检测到 " + usbCount + " 块 USB 移动磁盘";
            }
            else
            {
                usb.State = 1;
                usb.Detail = "未插入 U 盘（只影响制作 U 盘，不影响连车机）";
            }
            list.Add(usb);

            HealthCheckItem cfg = new HealthCheckItem();
            cfg.Name = "车机配置读取";
            if (cfgLoadedSnap && cfgCount > 0)
            {
                cfg.State = 0;
                cfg.Detail = "已读取 " + cfgCount + " 项车机配置";
            }
            else
            {
                cfg.State = 1;
                cfg.Detail = "尚未读取：连上车机后会自动读取，也可到「② 改车机设置」刷新";
            }
            list.Add(cfg);

            if (progress != null) progress("正在检查 CarPlay 状态…");
            HealthCheckItem cp = new HealthCheckItem();
            cp.Name = "CarPlay 状态";
            if (!channelSnap)
            {
                cp.State = 1;
                cp.Detail = "车机未连接，连上后再检查";
            }
            else
            {
                CarPlayHealth h = QueryCarPlayHealth();
                if (h == null)
                {
                    cp.State = 1;
                    cp.Detail = "检查超时或车机未响应";
                }
                else if (h.Core && h.Bt && h.Ap)
                {
                    cp.State = 0;
                    cp.Detail = "已安装并运行正常（核心、蓝牙、热点都正常）";
                }
                else if (h.Core)
                {
                    cp.State = 1;
                    cp.Detail = "核心已启动，蓝牙或热点还在恢复";
                }
                else if (h.Installed)
                {
                    cp.State = 1;
                    cp.Detail = "已安装但当前未运行：到「⑥ 安装 CarPlay」重新安装或回退";
                }
                else
                {
                    cp.State = 1;
                    cp.Detail = "未安装：需要时到「⑥ 安装 CarPlay」安装";
                }
            }
            list.Add(cp);
            return list;
        }

        static string BuildHealthReport(List<HealthCheckItem> items)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("RootSSHCarPlay 一键体检报告");
            sb.AppendLine("时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("系统：" + Environment.OSVersion.VersionString + " / " + Environment.Is64BitOperatingSystem);
            sb.AppendLine("程序版本：" + typeof(MainForm).Assembly.GetName().Version);
            sb.AppendLine();
            int bad = 0, warn = 0;
            foreach (HealthCheckItem it in items)
            {
                sb.AppendLine("【" + it.StateText + "】" + it.Name + "：" + it.Detail);
                if (it.State == 2) bad++;
                else if (it.State == 1) warn++;
            }
            sb.AppendLine();
            sb.AppendLine("汇总：需要处理 " + bad + " 项，提示 " + warn + " 项");
            sb.AppendLine("说明：报告不包含 SSH 私钥、密码或激活卡密。");
            return sb.ToString();
        }

        async Task<List<HealthCheckItem>> RefreshHealthChecksAsync(Action<string> progress)
        {
            RefreshNetworks();
            RefreshDisks(true);
            int usbCount = disks.Count;
            bool cfgLoadedSnap = cfgLoaded;
            int cfgCount = cfgItems != null ? cfgItems.Count : 0;
            bool channelSnap = channelReady;
            return await Task.Run(() => CollectHealthChecks(usbCount, cfgLoadedSnap, cfgCount, channelSnap, progress));
        }

        void ShowHealthDialog(List<HealthCheckItem> initial, string initialSummary)
        {
            using (Form f = new Form())
            {
                f.Text = "一键体检与修复";
                f.FormBorderStyle = FormBorderStyle.FixedDialog;
                f.MaximizeBox = false;
                f.MinimizeBox = false;
                f.StartPosition = FormStartPosition.CenterParent;
                f.ClientSize = new Size(740, 520);
                f.BackColor = Color.FromArgb(24, 26, 32);
                f.ForeColor = Color.FromArgb(235, 238, 245);
                f.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular);

                Label title = new Label();
                title.AutoSize = false;
                title.Location = new Point(20, 16);
                title.Size = new Size(700, 30);
                title.Font = new Font("Microsoft YaHei UI", 13F, FontStyle.Bold);
                title.Text = "一键体检";
                f.Controls.Add(title);

                Label summary = new Label();
                summary.AutoSize = false;
                summary.Location = new Point(20, 50);
                summary.Size = new Size(700, 28);
                summary.Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold);
                summary.Text = initialSummary;
                f.Controls.Add(summary);

                ListView lv = new ListView();
                lv.Location = new Point(20, 84);
                lv.Size = new Size(700, 290);
                lv.View = View.Details;
                lv.FullRowSelect = true;
                lv.HeaderStyle = ColumnHeaderStyle.Nonclickable;
                lv.BackColor = Color.FromArgb(18, 21, 27);
                lv.ForeColor = Color.FromArgb(220, 228, 240);
                lv.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular);
                lv.Columns.Add("检查项", 148);
                lv.Columns.Add("结果", 76);
                lv.Columns.Add("说明", 452);
                f.Controls.Add(lv);

                Label status = new Label();
                status.AutoSize = false;
                status.Location = new Point(20, 384);
                status.Size = new Size(700, 40);
                status.ForeColor = Color.FromArgb(150, 170, 195);
                status.Text = "点「一键修复」会重新放行防火墙并启动本地服务，不会重启车机。";
                f.Controls.Add(status);

                Button fixBtn = new Button();
                StyleButton(fixBtn, "一键修复", 20, 450, 120, 38);
                fixBtn.BackColor = Color.FromArgb(36, 130, 78);
                fixBtn.FlatAppearance.BorderColor = Color.FromArgb(92, 190, 135);
                fixBtn.Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold);
                f.Controls.Add(fixBtn);

                Button recheck = new Button();
                StyleButton(recheck, "重新检查", 150, 450, 108, 38);
                f.Controls.Add(recheck);

                Button copyBtn = new Button();
                StyleButton(copyBtn, "复制诊断信息", 268, 450, 132, 38);
                f.Controls.Add(copyBtn);

                Button saveBtn = new Button();
                StyleButton(saveBtn, "保存诊断报告", 410, 450, 132, 38);
                f.Controls.Add(saveBtn);

                Button closeBtn = new Button();
                StyleButton(closeBtn, "关闭", 600, 450, 120, 38);
                f.Controls.Add(closeBtn);
                closeBtn.Click += delegate { f.Close(); };

                List<HealthCheckItem> cur = initial;
                Action<List<HealthCheckItem>> fill = delegate(List<HealthCheckItem> items)
                {
                    cur = items;
                    lv.BeginUpdate();
                    lv.Items.Clear();
                    int bad = 0, warn = 0;
                    foreach (HealthCheckItem it in items)
                    {
                        ListViewItem row = new ListViewItem(it.Name);
                        row.SubItems.Add(it.StateText);
                        row.SubItems.Add(it.Detail);
                        if (it.State == 2) { row.ForeColor = Color.FromArgb(255, 128, 118); bad++; }
                        else if (it.State == 1) { row.ForeColor = Color.FromArgb(255, 204, 120); warn++; }
                        else row.ForeColor = Color.FromArgb(135, 230, 172);
                        lv.Items.Add(row);
                    }
                    lv.EndUpdate();
                    if (bad > 0)
                    {
                        summary.Text = "发现 " + bad + " 项需要处理" + (warn > 0 ? "，" + warn + " 项提示" : "") + "。防火墙/本地服务问题可点「一键修复」。";
                        summary.ForeColor = Color.FromArgb(255, 150, 132);
                    }
                    else if (warn > 0)
                    {
                        summary.Text = "没有发现阻断问题；有 " + warn + " 项提示（插 U 盘或连上车机后会自动恢复）。";
                        summary.ForeColor = Color.FromArgb(255, 205, 120);
                    }
                    else
                    {
                        summary.Text = "全部正常，可以正常制作 U 盘和连接车机。";
                        summary.ForeColor = Color.FromArgb(135, 230, 172);
                    }
                };
                fill(initial);
                if (initialSummary.Length > 0)
                {
                    summary.Text = initialSummary;
                    summary.ForeColor = Color.FromArgb(255, 205, 120);
                }

                Action<string> safeStatus = delegate(string t)
                {
                    if (f.IsDisposed) return;
                    if (f.InvokeRequired) { try { f.BeginInvoke(new Action<string>(delegate(string x) { if (!f.IsDisposed) status.Text = x; }), t); } catch { } }
                    else status.Text = t;
                };

                bool working = false;
                Action<bool> setWorking = delegate(bool w)
                {
                    working = w;
                    fixBtn.Enabled = !w;
                    recheck.Enabled = !w;
                    copyBtn.Enabled = !w;
                    saveBtn.Enabled = !w;
                    Cursor = w ? Cursors.WaitCursor : Cursors.Default;
                };

                fixBtn.Click += async delegate
                {
                    if (working) return;
                    setWorking(true);
                    status.Text = "准备修复…";
                    try
                    {
                        if (!IsAdminNow())
                            throw new Exception("当前不是管理员权限，无法修复防火墙/本地服务。请关闭程序后右键选择「以管理员身份运行」。");
                        await Task.Run((Action)delegate
                        {
                            safeStatus("正在修复 1/4：重新放行 Windows 防火墙 TCP 8000 / 2222 …");
                            EnsureFirewall();
                            safeStatus("正在修复 2/4：检查并启动本地 HTTP / 反向 SSH 服务…");
                            EnsureServers();
                            safeStatus("正在修复 3/4：等待通道恢复稳定…");
                            Thread.Sleep(800);
                        });
                        safeStatus("正在修复 4/4：重新体检…");
                        List<HealthCheckItem> next = await RefreshHealthChecksAsync(delegate(string msg) { safeStatus(msg); });
                        fill(next);
                        RefreshStatus();
                        status.Text = "修复完成，已重新检查。标黄项需要插 U 盘或连车机后才会恢复。";
                    }
                    catch (Exception ex)
                    {
                        status.Text = "修复未完成：" + (ex.Message.Length > 120 ? ex.Message.Substring(0, 120) : ex.Message);
                        AppendLog("一键修复失败：" + ex.Message);
                    }
                    finally
                    {
                        setWorking(false);
                    }
                };

                recheck.Click += async delegate
                {
                    if (working) return;
                    setWorking(true);
                    status.Text = "正在重新检查…";
                    try
                    {
                        List<HealthCheckItem> next = await RefreshHealthChecksAsync(delegate(string msg) { safeStatus(msg); });
                        fill(next);
                        status.Text = "体检完成。";
                    }
                    catch (Exception ex) { status.Text = "检查出错：" + ex.Message; }
                    finally { setWorking(false); }
                };

                copyBtn.Click += delegate
                {
                    try
                    {
                        Clipboard.SetText(BuildHealthReport(cur));
                        status.Text = "诊断信息已复制到剪贴板，可以直接粘贴发给别人。";
                    }
                    catch (Exception ex) { status.Text = "复制失败：" + ex.Message; }
                };

                saveBtn.Click += delegate
                {
                    try
                    {
                        using (SaveFileDialog sfd = new SaveFileDialog())
                        {
                            sfd.Title = "保存诊断报告";
                            sfd.Filter = "文本文件 (*.txt)|*.txt";
                            sfd.DefaultExt = "txt";
                            sfd.AddExtension = true;
                            sfd.FileName = "RootSSHCarPlay_诊断报告_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".txt";
                            sfd.InitialDirectory = DefaultSaveDir();
                            if (sfd.ShowDialog(f) == DialogResult.OK)
                            {
                                File.WriteAllText(sfd.FileName, BuildHealthReport(cur), new UTF8Encoding(true));
                                status.Text = "诊断报告已保存：" + sfd.FileName;
                            }
                        }
                    }
                    catch (Exception ex) { status.Text = "保存失败：" + ex.Message; }
                };

                f.FormClosed += delegate { healthDialogOpen = false; };
                healthDialogOpen = true;
                f.ShowDialog(this);
            }
        }

        async Task OpenHealthDialogAsync()
        {
            if (healthDialogOpen) return;
            healthDialogOpen = true;
            try
            {
                List<HealthCheckItem> items = await RefreshHealthChecksAsync(null);
                ShowHealthDialog(items, "");
            }
            catch (Exception ex)
            {
                healthDialogOpen = false;
                MessageBox.Show(this, "一键体检出错：" + ex.Message, "体检出错", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        // ================= CarPlay 回退 / 卸载 =================
        static string CarPlayOpsScriptText()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("#!/bin/sh");
            sb.AppendLine("set -u");
            sb.AppendLine("ACTION=\"${1:-}\"");
            sb.AppendLine("stop_pidfile() {");
            sb.AppendLine("  pf=\"$1\"");
            sb.AppendLine("  [ -f \"$pf\" ] || return 0");
            sb.AppendLine("  p=$(cat \"$pf\" 2>/dev/null)");
            sb.AppendLine("  case \"$p\" in ''|*[!0-9]*) return 0 ;; esac");
            sb.AppendLine("  kill -TERM -\"$p\" 2>/dev/null || kill -TERM \"$p\" 2>/dev/null || true");
            sb.AppendLine("}");
            sb.AppendLine("stop_cp() {");
            sb.AppendLine("  for pf in /tmp/video_unlock_watch.pid /tmp/megaphone_unlock_watch.pid /tmp/bt_watchdog.pid /run/car/vid_watch.pid /run/car/mp_watch.pid /run/car/bt/bt_watchdog.pid /run/car/carplay_boot.pid /run/car/qtcar_guard.pid; do stop_pidfile \"$pf\"; done");
            sb.AppendLine("  if [ -f /tmp/carplay_boot.pid ]; then p=$(cat /tmp/carplay_boot.pid 2>/dev/null); case \"$p\" in ''|*[!0-9]*) ;; *) kill -TERM \"$p\" 2>/dev/null || true ;; esac; fi");
            sb.AppendLine("  for n in carplay-supervi carplay-view carplay-allplay allplay-rootd allplay-ota-gua allplay-usb qtcar-guard carplay-boot; do for p in $(pgrep -x \"$n\" 2>/dev/null); do kill -TERM \"$p\" 2>/dev/null || true; done; done");
            sb.AppendLine("  pkill -TERM -f '/home/car/carplay_boot.sh' 2>/dev/null || true");
            sb.AppendLine("  pkill -TERM -f '/home/car/bin/qtcar-guard' 2>/dev/null || true");
            sb.AppendLine("  sleep 1");
            sb.AppendLine("  for n in carplay-supervi carplay-view carplay-allplay allplay-rootd allplay-ota-gua allplay-usb qtcar-guard carplay-boot; do for p in $(pgrep -x \"$n\" 2>/dev/null); do kill -KILL \"$p\" 2>/dev/null || true; done; done");
            sb.AppendLine("  pkill -KILL -f '/home/car/carplay_boot.sh' 2>/dev/null || true");
            sb.AppendLine("  pkill -KILL -f '/home/car/bin/qtcar-guard' 2>/dev/null || true");
            sb.AppendLine("  rm -f /tmp/video_unlock_watch.pid /tmp/megaphone_unlock_watch.pid /tmp/bt_watchdog.pid /tmp/carplay_boot.pid /tmp/carplay_boot.launch.pid /run/allplay-rootd.sock /run/car/vid_watch.pid /run/car/mp_watch.pid /run/car/carplay_boot.pid /run/car/qtcar_guard.pid 2>/dev/null || true");
            sb.AppendLine("  umount -l /usr/car/UI/apps /run/car/allplay-ui-apps /home/car/ap /home/car/phone-state /home/car/allplay/pkg/phone-state /home/car/allplay/pkg/allplay-appbox.xpin 2>/dev/null || true");
            sb.AppendLine("  rm -rf /tmp/allplay-car /run/car/allplay-ui-apps 2>/dev/null || true");
            sb.AppendLine("}");
            sb.AppendLine("if [ \"$ACTION\" = \"uninstall\" ]; then");
            sb.AppendLine("  stop_cp");
            sb.AppendLine("  rm -rf /home/car/allplay /home/car/carplay_ap 2>/dev/null || true");
            sb.AppendLine("  rm -f /home/car/carplay_boot.sh /home/car/bt_recover.sh /home/car/bt_watchdog.sh /home/car/carplay_install.info 2>/dev/null || true");
            sb.AppendLine("  rm -f /run/car/carplay_boot.pid /tmp/carplay_boot.pid /tmp/carplay_boot.launch.pid /run/allplay-rootd.sock 2>/dev/null || true");
            sb.AppendLine("  echo 'UNINSTALL_OK=1'");
            sb.AppendLine("  exit 0");
            sb.AppendLine("fi");
            sb.AppendLine("if [ \"$ACTION\" = \"rollback\" ]; then");
            sb.AppendLine("  B=\"\"");
            sb.AppendLine("  for d in $(ls -dt /home/car/carplay_backup_* 2>/dev/null); do if [ -f \"$d/carplay_boot.sh\" ] && [ -d \"$d/allplay/pkg\" ]; then B=\"$d\"; break; fi; done");
            sb.AppendLine("  if [ -z \"$B\" ]; then echo 'ERROR: 没有可回退的上一版备份（首次安装前没有旧版）'; exit 2; fi");
            sb.AppendLine("  echo \"BACKUP=$B\"");
            sb.AppendLine("  stop_cp");
            sb.AppendLine("  PS_TMP=/tmp/rootssh_phone_state_$$");
            sb.AppendLine("  rm -rf \"$PS_TMP\"");
            sb.AppendLine("  if [ -d /home/car/allplay/phone-state ]; then cp -a /home/car/allplay/phone-state \"$PS_TMP\" 2>/dev/null || true; fi");
            sb.AppendLine("  for f in allplay carplay_ap fakecloud video_unlock megaphone_unlock; do if [ -e \"$B/$f\" ]; then rm -rf \"/home/car/$f\"; mkdir -p \"/home/car/$f\"; cp -a \"$B/$f/.\" \"/home/car/$f/\" || { echo \"ERROR: 恢复 $f 失败\"; exit 3; }; fi; done");
            sb.AppendLine("  for f in carplay_boot.sh bt_recover.sh bt_watchdog.sh fakecloud_start.sh; do if [ -f \"$B/$f\" ]; then cp -a \"$B/$f\" \"/home/car/$f\" || { echo \"ERROR: 恢复 $f 失败\"; exit 3; }; fi; done");
            sb.AppendLine("  if [ -d \"$PS_TMP\" ]; then mkdir -p /home/car/allplay; rm -rf /home/car/allplay/phone-state; cp -a \"$PS_TMP\" /home/car/allplay/phone-state 2>/dev/null || true; fi");
            sb.AppendLine("  rm -rf \"$PS_TMP\"");
            sb.AppendLine("  printf 'version=rolled_back\\ncompat=回退到上一版自动备份\\ninstalled=%s\\n' \"$(date '+%Y-%m-%d %H:%M:%S')\" > /home/car/carplay_install.info");
            sb.AppendLine("  chmod 755 /home/car/carplay_boot.sh 2>/dev/null || true");
            sb.AppendLine("  rm -f /run/car/carplay_boot.pid /tmp/carplay_boot.pid /tmp/carplay_boot.launch.pid 2>/dev/null || true");
            sb.AppendLine("  : > /home/car/carplay_boot.log 2>/dev/null || true");
            sb.AppendLine("  if [ -f /home/car/carplay_boot.sh ]; then setsid /bin/sh /home/car/carplay_boot.sh >>/home/car/carplay_boot.log 2>&1 </dev/null & echo 'STARTED=1'; else echo 'STARTED=0'; fi");
            sb.AppendLine("  mv \"$B\" \"${B}.used_$(date +%Y%m%d-%H%M%S)\" 2>/dev/null || true");
            sb.AppendLine("  echo 'ROLLBACK_OK=1'");
            sb.AppendLine("  exit 0");
            sb.AppendLine("fi");
            sb.AppendLine("echo 'ERROR: unknown action'");
            sb.AppendLine("exit 1");
            return sb.ToString().Replace("\r\n", "\n");
        }

        bool RunCarPlayOps(string action, int timeoutMs, out string so, out string se, out string err)
        {
            so = "";
            se = "";
            err = "";
            string local = Path.Combine(BaseDir, "rootssh_carplay_ops.sh");
            try
            {
                File.WriteAllText(local, CarPlayOpsScriptText(), new UTF8Encoding(false));
                if (!ScpUpload(local, "/tmp/rootssh_carplay_ops.sh", 15000, out err)) return false;
                string cmd = "chmod 755 /tmp/rootssh_carplay_ops.sh; sh /tmp/rootssh_carplay_ops.sh " + action + "; rc=$?; rm -f /tmp/rootssh_carplay_ops.sh; exit $rc";
                return SshExec(cmd, timeoutMs, out so, out se);
            }
            finally
            {
                try { if (File.Exists(local)) File.Delete(local); } catch { }
            }
        }

        async Task RollbackCarPlayAsync()
        {
            if (cpBusy || cpStatusChecking || busy) return;
            if (!channelReady)
            {
                MessageBox.Show(this, "SSH 通道还没连通，连上车机后再回退 CarPlay。", "还没连上车机", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (MessageBox.Show(this, "回退上一版 CarPlay？\r\n\r\n车机会停止当前 CarPlay，从最近一次安装前的自动备份恢复上一版并重新启动（约 20~60 秒）。\r\n保留当前手机配对记录，不会重启车机整机。", "回退上一版 CarPlay", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;
            cpBusy = true;
            cpStatusFetched = true;
            UpdateCarPlayButtons();
            SetCarPlayState("正在回退到上一版 CarPlay…", Color.FromArgb(255, 190, 90));
            AppendCarPlayLog("=== 开始回退上一版 CarPlay ===");
            try
            {
                string so = "", se = "", err = "";
                bool ok = await Task.Run(() => RunCarPlayOps("rollback", 90000, out so, out se, out err));
                foreach (string line in SplitRemoteLines(so)) AppendCarPlayLog("      [车机] " + line);
                if (!ok || (so ?? "").IndexOf("ROLLBACK_OK=1", StringComparison.Ordinal) < 0)
                {
                    string msg = "";
                    foreach (string line in SplitRemoteLines(so)) if (line.StartsWith("ERROR:", StringComparison.Ordinal)) msg = line.Substring(6).Trim();
                    if (msg.Length == 0) msg = err.Length > 0 ? err : "回退脚本没有返回成功";
                    AppendCarPlayLog("回退失败：" + msg);
                    SetCarPlayState("回退失败：" + (msg.Length > 40 ? msg.Substring(0, 40) : msg), Color.FromArgb(255, 110, 100));
                    MessageBox.Show(this, "回退失败：\r\n" + msg, "回退失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                SetCarPlayState("上一版文件已恢复，正在启动 CarPlay（约 20~60 秒）…", Color.FromArgb(255, 190, 90));
                DateTime start = DateTime.Now;
                CarPlayHealth last = null;
                while ((DateTime.Now - start).TotalSeconds < 90)
                {
                    await Task.Delay(2500);
                    CarPlayHealth h = await Task.Run(() => QueryCarPlayHealth());
                    if (h == null) continue;
                    last = h;
                    if (h.Core && h.Bt && h.Ap) break;
                    if (h.Core)
                        SetCarPlayState("上一版核心已启动，蓝牙/热点恢复中… 已等待 " + (int)(DateTime.Now - start).TotalSeconds + " 秒", Color.FromArgb(255, 190, 90));
                }
                cpUninstalled = false;
                if (last != null && last.Core)
                {
                    bool allOk = last.Bt && last.Ap;
                    SetCarPlayState(allOk ? "已恢复：上一版 CarPlay 已启动（蓝牙、热点正常）。" : "已恢复：上一版 CarPlay 核心已启动，蓝牙/热点还在恢复。", allOk ? Color.FromArgb(120, 225, 150) : Color.FromArgb(255, 205, 110));
                    AppendCarPlayLog("回退完成：上一版 CarPlay 已启动（蓝牙=" + (last.Bt ? "正常" : "恢复中") + "，热点=" + (last.Ap ? "正常" : "恢复中") + "）。");
                    MessageBox.Show(this, allOk ? "已回退并启动上一版 CarPlay。" : "已回退到上一版，CarPlay 核心已启动，蓝牙/热点稍等片刻恢复。", "回退完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                else
                {
                    SetCarPlayState("上一版文件已恢复，但 CarPlay 还没启动完成，请看下方日志。", Color.FromArgb(255, 205, 110));
                    AppendCarPlayLog("回退文件已恢复，但等待 90 秒仍未检测到核心进程。可点「检查运行状态」或重新安装。");
                    MessageBox.Show(this, "上一版文件已恢复，但 CarPlay 还没启动完成。\r\n请稍等后点「检查运行状态」；如果仍不行，点绿色按钮重新安装。", "正在启动", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
            catch (Exception ex)
            {
                AppendCarPlayLog("回退出错：" + ex.Message);
                SetCarPlayState("回退出错，请查看下方日志。", Color.FromArgb(255, 110, 100));
                MessageBox.Show(this, "回退出错：" + ex.Message, "出错", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                cpBusy = false;
                UpdateCarPlayButtons();
            }
        }

        static List<string> SplitRemoteLines(string text)
        {
            List<string> lines = new List<string>();
            if (string.IsNullOrEmpty(text)) return lines;
            foreach (string raw in text.Replace("\r", "").Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length > 0) lines.Add(line.Length > 280 ? line.Substring(0, 280) : line);
            }
            return lines;
        }

        async Task UninstallCarPlayAsync()
        {
            if (cpBusy || cpStatusChecking || busy) return;
            if (!channelReady)
            {
                MessageBox.Show(this, "SSH 通道还没连通，连上车机后再卸载 CarPlay。", "还没连上车机", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string msg = "将停止并卸载车机上的 CarPlay：\r\n\r\n" +
                "• 会停止 CarPlay 及配套蓝牙/热点守护，删除 /home/car 下 CarPlay 主程序（含 CarPlay 内的行车剧场全屏功能）。\r\n" +
                "• 会保留 SSH 通道、手机配对数据、自动安装备份文件。\r\n" +
                "• 独立的 QtCar 防重启补丁文件保留，不会删除。\r\n" +
                "• 卸载后可以在本页点「重新安装 CarPlay」再次装回。";
            if (!ConfirmDangerDialog("卸载 CarPlay", msg, "我已知晓，确认卸载 CarPlay", "确认卸载"))
                return;
            cpBusy = true;
            cpStatusFetched = true;
            UpdateCarPlayButtons();
            SetCarPlayState("正在卸载 CarPlay…", Color.FromArgb(255, 190, 90));
            AppendCarPlayLog("=== 开始卸载 CarPlay ===");
            try
            {
                string so = "", se = "", err = "";
                bool ok = await Task.Run(() => RunCarPlayOps("uninstall", 60000, out so, out se, out err));
                foreach (string line in SplitRemoteLines(so)) AppendCarPlayLog("      [车机] " + line);
                if (!ok || (so ?? "").IndexOf("UNINSTALL_OK=1", StringComparison.Ordinal) < 0)
                {
                    string msg2 = err.Length > 0 ? err : "卸载脚本没有返回成功";
                    AppendCarPlayLog("卸载失败：" + msg2);
                    SetCarPlayState("卸载失败，请查看下方日志。", Color.FromArgb(255, 110, 100));
                    MessageBox.Show(this, "卸载失败：\r\n" + msg2, "卸载失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
                cpUninstalled = true;
                SetCarPlayState("未安装：已卸载 CarPlay，需要时可点「重新安装 CarPlay」。", Color.FromArgb(140, 220, 165));
                AppendCarPlayLog("卸载完成：已停止并移除 CarPlay，SSH/假云端/备份/手机配对数据都已保留。");
                MessageBox.Show(this, "CarPlay 已卸载。\r\n\r\nSSH 通道、自动备份和手机配对数据都已保留；需要时点「重新安装 CarPlay」即可。", "卸载完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                AppendCarPlayLog("卸载出错：" + ex.Message);
                SetCarPlayState("卸载出错，请查看下方日志。", Color.FromArgb(255, 110, 100));
                MessageBox.Show(this, "卸载出错：" + ex.Message, "出错", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                cpBusy = false;
                UpdateCarPlayButtons();
            }
        }

        internal static string DumpCarPlayOpsScriptForTest()
        {
            return CarPlayOpsScriptText();
        }

        internal string RunHealthChecksForTest()
        {
            try
            {
                List<HealthCheckItem> items = CollectHealthChecks(0, false, 0, false, null);
                int bad = 0, warn = 0;
                StringBuilder sb = new StringBuilder();
                foreach (HealthCheckItem it in items)
                {
                    if (it.State == 2) bad++;
                    else if (it.State == 1) warn++;
                    if (sb.Length > 0) sb.Append(",");
                    sb.Append(it.Name).Append(":").Append(it.State);
                }
                return "items=" + items.Count + " bad=" + bad + " warn=" + warn + " [" + sb.ToString() + "]";
            }
            catch (Exception ex) { return "health_error=" + ex.Message; }
        }

        internal static string SmartToolsSelfTest()
        {
            try
            {
                string script = CarPlayOpsScriptText();
                bool opsOk = script.IndexOf("rollback", StringComparison.Ordinal) >= 0
                    && script.IndexOf("uninstall", StringComparison.Ordinal) >= 0
                    && script.IndexOf("ROLLBACK_OK=1", StringComparison.Ordinal) >= 0
                    && script.IndexOf("UNINSTALL_OK=1", StringComparison.Ordinal) >= 0
                    && script.IndexOf("phone-state", StringComparison.Ordinal) >= 0
                    && script.IndexOf('\r') < 0;
                string restore = LvmUsb.RestoreSelfTest();
                return "ok=" + (opsOk && restore.StartsWith("ok=True", StringComparison.Ordinal)) + " ops=" + opsOk + " restore=" + restore;
            }
            catch (Exception ex) { return "ok=False " + ex.Message; }
        }
    }
}
