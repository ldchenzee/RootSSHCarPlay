using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RootSSHCarPlay
{
    public partial class MainForm
    {
        Panel panelCmd = new Panel();
        UiButton btnNavCmd = new UiButton();
        TextBox txtCmdInput = new TextBox();
        UiButton btnCmdSend = new UiButton();
        UiButton btnCmdStop = new UiButton();
        UiButton btnCmdClear = new UiButton();
        Label lblCmdStatus = new Label();
        RichTextBox rtbCmdOutput = new RichTextBox();
        UiButton[] btnCmdQuick = new UiButton[4];

        readonly List<string> cmdHistory = new List<string>();
        int cmdHistoryIndex = -1;
        string cmdHistoryDraft = "";
        bool cmdRunning = false;
        volatile bool cmdStopRequested = false;
        Process cmdActiveProc = null;
        readonly object cmdProcLock = new object();
        Font cmdFontRegular = null;
        Font cmdFontBold = null;

        UiCard cmdHintCard = null;
        UiCard cmdTermCard = null;
        Panel cmdHeaderBar = null;
        UiButton btnCmdToAi = null;
        UiBadge cmdConnBadge = null;
        UiCard cmdInputBox = null;
        Label lblCmdPrompt = null;
        Label lblCmdFootHint = null;

        void InitializeCmdPage()
        {
            cmdFontRegular = UiTheme.Mono(9.2f, FontStyle.Regular);
            cmdFontBold = UiTheme.Mono(9.2f, FontStyle.Bold);
            panelCmd.Controls.Clear();
            panelCmd.BackColor = UiTheme.Bg;

            cmdHintCard = UiMakeCard(UiTheme.Panel2, UiTheme.Line, 12);
            panelCmd.Controls.Add(cmdHintCard);
            Label h1 = UiLabel("不知道要敲什么？", 9.5f, FontStyle.Bold, UiTheme.Text, cmdHintCard.FillColor);
            h1.Name = "cmdHintTitle";
            cmdHintCard.Controls.Add(h1);
            Label h2 = UiLabel("不用背命令，直接告诉 AI 你想干什么。", 7.8f, FontStyle.Regular, UiTheme.Muted, cmdHintCard.FillColor);
            h2.Name = "cmdHintDesc";
            cmdHintCard.Controls.Add(h2);
            btnCmdToAi = new UiButton();
            UiSetButton(btnCmdToAi, "去 AI 帮改", UiTheme.Green, UiTheme.GreenText, UiTheme.Green, 9);
            btnCmdToAi.Font = UiTheme.Font(8.5f, FontStyle.Bold);
            btnCmdToAi.Click += delegate { SwitchPage(4); };
            cmdHintCard.Controls.Add(btnCmdToAi);

            cmdTermCard = UiMakeCard(UiTheme.Panel, UiTheme.Line, 16);
            panelCmd.Controls.Add(cmdTermCard);

            cmdHeaderBar = new Panel();
            cmdHeaderBar.BackColor = UiTheme.Panel;
            cmdTermCard.Controls.Add(cmdHeaderBar);

            string[] dotColors = new string[] { "#ff6b78", "#f2c14e", "#3ee08f" };
            Color[] dc = new Color[] { UiTheme.Red, UiTheme.Yellow, UiTheme.Green };
            for (int i = 0; i < 3; i++)
            {
                Label dot = UiLabel("●", 8f, FontStyle.Regular, dc[i], UiTheme.Panel);
                dot.Name = "cmdDot" + i;
                cmdHeaderBar.Controls.Add(dot);
            }
            Label termTitle = UiLabel("车机命令行（高级）", 9.5f, FontStyle.Bold, UiTheme.Text, UiTheme.Panel);
            termTitle.Name = "cmdTermTitle";
            cmdHeaderBar.Controls.Add(termTitle);
            cmdConnBadge = new UiBadge();
            cmdConnBadge.Text = "未连接";
            cmdConnBadge.Dot = true;
            cmdConnBadge.Font = UiTheme.Font(7.3f, FontStyle.Bold);
            cmdConnBadge.FillColor = Color.FromArgb(32, 28, 18);
            cmdConnBadge.BorderColor = Color.FromArgb(86, 70, 30);
            cmdConnBadge.TextColor = UiTheme.Yellow;
            cmdConnBadge.BackColor = UiTheme.Panel;
            cmdHeaderBar.Controls.Add(cmdConnBadge);

            StyleButton(btnCmdClear, "清空屏幕", 0, 0, 64, 26);
            UiSetButton(btnCmdClear, "清空屏幕", Color.FromArgb(15, 31, 40), Color.FromArgb(195, 220, 232), UiTheme.Line, 8);
            btnCmdClear.Font = UiTheme.Font(8f, FontStyle.Regular);
            btnCmdClear.Click += delegate { ClearCmdOutput(); };
            cmdHeaderBar.Controls.Add(btnCmdClear);

            StyleButton(btnCmdStop, "停止运行", 0, 0, 70, 26);
            UiSetButton(btnCmdStop, "停止运行", Color.FromArgb(45, 23, 27), Color.FromArgb(255, 182, 188), Color.FromArgb(80, 40, 48), 8);
            btnCmdStop.Font = UiTheme.Font(8f, FontStyle.Regular);
            btnCmdStop.Enabled = false;
            btnCmdStop.Click += delegate { StopCustomCommand(); };
            cmdHeaderBar.Controls.Add(btnCmdStop);

            InitializeCaptureControls();
            if (btnCmdShot != null)
            {
                UiSetButton(btnCmdShot, "截屏", Color.FromArgb(16, 42, 62), Color.FromArgb(190, 232, 255), Color.FromArgb(37, 88, 126), 8);
                btnCmdShot.Font = UiTheme.Font(8f, FontStyle.Bold);
                if (btnCmdShot.Parent != cmdHeaderBar)
                {
                    if (btnCmdShot.Parent != null) btnCmdShot.Parent.Controls.Remove(btnCmdShot);
                    cmdHeaderBar.Controls.Add(btnCmdShot);
                }
            }
            if (btnCmdRec != null)
            {
                UiSetButton(btnCmdRec, "录屏", Color.FromArgb(49, 25, 38), Color.FromArgb(255, 196, 222), Color.FromArgb(108, 54, 78), 8);
                btnCmdRec.Font = UiTheme.Font(8f, FontStyle.Bold);
                if (btnCmdRec.Parent != cmdHeaderBar)
                {
                    if (btnCmdRec.Parent != null) btnCmdRec.Parent.Controls.Remove(btnCmdRec);
                    cmdHeaderBar.Controls.Add(btnCmdRec);
                }
            }

            rtbCmdOutput.Parent = null;
            rtbCmdOutput.ReadOnly = true;
            rtbCmdOutput.BackColor = UiTheme.Panel3;
            rtbCmdOutput.ForeColor = Color.FromArgb(169, 189, 199);
            rtbCmdOutput.BorderStyle = BorderStyle.None;
            rtbCmdOutput.Font = cmdFontRegular;
            rtbCmdOutput.WordWrap = false;
            rtbCmdOutput.DetectUrls = false;
            rtbCmdOutput.ScrollBars = RichTextBoxScrollBars.Both;
            rtbCmdOutput.Text = "自定义命令 · 通过 SSH 发送到车机执行\r\n按 Enter 发送；↑/↓ 调出历史命令；单条命令最长执行 120 秒，可点「停止」。\r\n举例：cat /proc/version ｜ df ｜ ls /data ｜ /usr/local/bin/ldvs | head -n 30\r\n\r\n";
            cmdTermCard.Controls.Add(rtbCmdOutput);

            string[] quickLabels = new string[] { "看系统版本", "看还剩多少空间", "看内存够不够", "看配置表" };
            string[] quickCommands = new string[] { "cat /proc/version; cat /proc/sys/kernel/hostname", "df", "cat /proc/meminfo", "/usr/local/bin/ldvs | head -n 30" };
            for (int i = 0; i < btnCmdQuick.Length; i++)
            {
                UiButton b = new UiButton();
                UiSetButton(b, quickLabels[i], Color.FromArgb(14, 29, 38), Color.FromArgb(185, 210, 222), UiTheme.Line, 7);
                b.Font = UiTheme.Font(7.8f, FontStyle.Regular);
                string preset = quickCommands[i];
                b.Click += delegate
                {
                    txtCmdInput.Text = preset;
                    txtCmdInput.SelectionStart = txtCmdInput.TextLength;
                    txtCmdInput.Focus();
                };
                btnCmdQuick[i] = b;
                cmdTermCard.Controls.Add(b);
            }

            lblCmdStatus = new Label();
            lblCmdStatus.AutoSize = false;
            lblCmdStatus.AutoEllipsis = true;
            lblCmdStatus.ForeColor = UiTheme.Orange;
            lblCmdStatus.BackColor = UiTheme.Panel;
            lblCmdStatus.Font = UiTheme.Font(7.6f, FontStyle.Regular);
            lblCmdStatus.Text = "车机 SSH 通道未连通，暂时不能发送命令";
            cmdTermCard.Controls.Add(lblCmdStatus);

            cmdInputBox = UiMakeCard(UiTheme.Panel3, UiTheme.Line, 9);
            cmdInputBox.BackColor = UiTheme.Panel;
            cmdTermCard.Controls.Add(cmdInputBox);
            lblCmdPrompt = UiMonoLabel("root@car:~#", 9f, FontStyle.Bold, UiTheme.Green, UiTheme.Panel3);
            cmdInputBox.Controls.Add(lblCmdPrompt);

            txtCmdInput.Parent = null;
            txtCmdInput.BorderStyle = BorderStyle.None;
            txtCmdInput.BackColor = UiTheme.Panel3;
            txtCmdInput.ForeColor = UiTheme.Text;
            txtCmdInput.Font = UiTheme.Mono(10f, FontStyle.Regular);
            txtCmdInput.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;
                    SendCustomCommand();
                }
                else if (e.KeyCode == Keys.Up)
                {
                    e.SuppressKeyPress = true;
                    RecallCmdHistory(-1);
                }
                else if (e.KeyCode == Keys.Down)
                {
                    e.SuppressKeyPress = true;
                    RecallCmdHistory(1);
                }
            };
            cmdInputBox.Controls.Add(txtCmdInput);

            UiSetButton(btnCmdSend, "➤  发送", UiTheme.Green, UiTheme.GreenText, UiTheme.Green, 8);
            btnCmdSend.Font = UiTheme.Font(8.5f, FontStyle.Bold);
            btnCmdSend.Click += delegate { SendCustomCommand(); };
            cmdInputBox.Controls.Add(btnCmdSend);

            lblCmdFootHint = UiLabel("命令前不用加 sudo；点「发送」才会真的运行，不确定的命令先别试。", 7.5f, FontStyle.Regular, Color.FromArgb(120, 150, 165), UiTheme.Bg);
            panelCmd.Controls.Add(lblCmdFootHint);

            UpdateCmdChannelState(false);
        }

        void ApplyCmdResponsiveLayout(int pw, int ph)
        {
            if (panelCmd == null || cmdTermCard == null) return;
            int hintH = Sc(42);
            cmdHintCard.Bounds = new Rectangle(0, 0, pw, hintH);
            Label h1 = FindFirst(cmdHintCard, "cmdHintTitle") as Label;
            Label h2 = FindFirst(cmdHintCard, "cmdHintDesc") as Label;
            if (h1 != null) h1.Bounds = new Rectangle(Sc(14), Sc(5), Sc(190), Sc(17));
            if (btnCmdToAi != null) btnCmdToAi.Bounds = new Rectangle(pw - Sc(12) - Sc(88), Sc(7), Sc(88), Sc(28));
            if (h2 != null) h2.Bounds = new Rectangle(Sc(14), Sc(22), Math.Max(Sc(100), pw - Sc(120)), Sc(15));
            if (btnCmdToAi != null) btnCmdToAi.BringToFront();

            int footH = Sc(18);
            int termY = hintH + Sc(8);
            int termH = Math.Max(Sc(260), ph - termY - footH - Sc(2));
            cmdTermCard.Bounds = new Rectangle(0, termY, pw, termH);
            if (lblCmdFootHint != null) lblCmdFootHint.Bounds = new Rectangle(Sc(4), termY + termH + Sc(4), Math.Max(Sc(100), pw - Sc(8)), Sc(14));

            int cpad = Sc(14);
            int cardW = cmdTermCard.Width;
            if (cmdHeaderBar != null) cmdHeaderBar.Bounds = new Rectangle(cpad, Sc(10), Math.Max(Sc(100), cardW - cpad * 2), Sc(28));

            // 头部栏
            int hx = 0;
            for (int i = 0; i < 3; i++)
            {
                Control dot = FindFirst(cmdHeaderBar, "cmdDot" + i);
                if (dot != null) dot.Bounds = new Rectangle(hx + i * Sc(13), Sc(4), Sc(10), Sc(18));
            }
            Label tt = FindFirst(cmdHeaderBar, "cmdTermTitle") as Label;
            if (tt != null) tt.Bounds = new Rectangle(Sc(42), Sc(4), Sc(150), Sc(20));
            if (cmdConnBadge != null) cmdConnBadge.Bounds = new Rectangle(Sc(190), Sc(4), Sc(82), Sc(20));

            int hbW = cmdHeaderBar.Width;
            int stopW = Sc(66), clearW = Sc(62), shotW = Sc(48), recW = Sc(118), gap = Sc(5);
            int rx = hbW;
            rx -= stopW; btnCmdStop.Bounds = new Rectangle(rx, 0, stopW, Sc(26));
            rx -= gap + clearW; btnCmdClear.Bounds = new Rectangle(rx, 0, clearW, Sc(26));
            rx -= gap + recW; if (btnCmdRec != null) btnCmdRec.Bounds = new Rectangle(rx, 0, recW, Sc(26));
            rx -= gap + shotW; if (btnCmdShot != null) btnCmdShot.Bounds = new Rectangle(rx, 0, shotW, Sc(26));

            // 输出区
            int inputH = Sc(38);
            int inputY = termH - Sc(10) - inputH;
            int quickH = Sc(26);
            int quickY = inputY - Sc(10) - quickH;
            int outY = Sc(44);
            int outH = Math.Max(Sc(120), quickY - Sc(10) - outY);
            rtbCmdOutput.Bounds = new Rectangle(cpad, outY, Math.Max(Sc(120), cardW - cpad * 2), outH);

            // 快捷按钮
            int qx = cpad;
            int qw = Sc(112);
            for (int i = 0; i < btnCmdQuick.Length; i++)
            {
                if (btnCmdQuick[i] == null) continue;
                btnCmdQuick[i].Bounds = new Rectangle(qx, quickY, qw, quickH);
                qx += qw + Sc(6);
            }
            lblCmdStatus.Bounds = new Rectangle(Math.Min(qx + Sc(6), cardW - cpad - Sc(60)), quickY + Sc(3), Math.Max(Sc(40), cardW - cpad - qx - Sc(12)), Sc(20));

            // 输入行
            cmdInputBox.Bounds = new Rectangle(cpad, inputY, Math.Max(Sc(120), cardW - cpad * 2), inputH);
            lblCmdPrompt.Bounds = new Rectangle(Sc(12), 0, Sc(88), inputH);
            int sendW = Sc(76);
            btnCmdSend.Bounds = new Rectangle(cmdInputBox.Width - Sc(6) - sendW, Sc(5), sendW, inputH - Sc(10));
            txtCmdInput.Bounds = new Rectangle(Sc(100), Sc(8), Math.Max(Sc(40), cmdInputBox.Width - Sc(100) - sendW - Sc(16)), inputH - Sc(16));
        }

        void OnCmdPageShown()
        {
            UpdateCmdChannelState(channelReady);
            UpdateCmdCaptureButtons();
            if (!cmdRunning)
            {
                txtCmdInput.Focus();
                txtCmdInput.SelectionStart = txtCmdInput.TextLength;
            }
        }

        void UpdateCmdChannelState(bool connected)
        {
            if (IsDisposed || panelCmd == null) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action<bool>(UpdateCmdChannelState), connected); } catch { }
                return;
            }
            if (cmdRunning) return;
            if (cmdConnBadge != null)
            {
                cmdConnBadge.Text = connected ? "已连上车机" : "未连接";
                if (connected) cmdConnBadge.SetColors(UiTheme.Green, Color.FromArgb(13, 42, 32), Color.FromArgb(29, 92, 66));
                else cmdConnBadge.SetColors(UiTheme.Yellow, Color.FromArgb(32, 28, 18), Color.FromArgb(86, 70, 30));
            }
            btnCmdSend.Enabled = connected;
            btnCmdSend.BackColor = connected ? Color.FromArgb(36, 130, 78) : Color.FromArgb(58, 64, 78);
            btnCmdSend.ForeColor = connected ? Color.White : Color.FromArgb(150, 158, 172);
            lblCmdStatus.Text = connected
                ? "SSH 通道已连通，可以发送命令（每个命令独立执行）"
                : "车机 SSH 通道未连通，暂时不能发送命令";
            lblCmdStatus.ForeColor = connected ? Color.FromArgb(120, 220, 160) : Color.FromArgb(255, 190, 90);
            UpdateCmdCaptureButtons();
        }

        void SetCmdUiBusy(bool busy)
        {
            cmdRunning = busy;
            txtCmdInput.Enabled = !busy;
            btnCmdSend.Enabled = !busy && channelReady;
            btnCmdSend.BackColor = (!busy && channelReady) ? Color.FromArgb(36, 130, 78) : Color.FromArgb(58, 64, 78);
            btnCmdSend.ForeColor = (!busy && channelReady) ? Color.White : Color.FromArgb(150, 158, 172);
            btnCmdStop.Enabled = busy;
            btnCmdStop.BackColor = busy ? Color.FromArgb(142, 76, 58) : Color.FromArgb(42, 46, 58);
            btnCmdClear.Enabled = true;
            UpdateCmdCaptureButtons();
        }

        void AppendCmdOutput(string text, Color color, bool bold)
        {
            if (IsDisposed || rtbCmdOutput == null) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action<string, Color, bool>(AppendCmdOutput), text, color, bold); } catch { }
                return;
            }
            try
            {
                if (rtbCmdOutput.TextLength > 300000)
                {
                    rtbCmdOutput.Select(0, 120000);
                    rtbCmdOutput.SelectedText = "";
                }
                rtbCmdOutput.SelectionStart = rtbCmdOutput.TextLength;
                rtbCmdOutput.SelectionLength = 0;
                rtbCmdOutput.SelectionColor = color;
                rtbCmdOutput.SelectionFont = bold ? cmdFontBold : cmdFontRegular;
                rtbCmdOutput.AppendText(text);
                rtbCmdOutput.SelectionStart = rtbCmdOutput.TextLength;
                rtbCmdOutput.ScrollToCaret();
            }
            catch { }
        }

        void ClearCmdOutput()
        {
            if (IsDisposed || rtbCmdOutput == null) return;
            rtbCmdOutput.Clear();
            AppendCmdOutput("输出已清空。\r\n", Color.FromArgb(140, 152, 172), false);
        }

        void RecallCmdHistory(int direction)
        {
            if (cmdHistory.Count == 0) return;
            if (direction < 0)
            {
                if (cmdHistoryIndex < 0)
                {
                    cmdHistoryDraft = txtCmdInput.Text ?? "";
                    cmdHistoryIndex = cmdHistory.Count - 1;
                }
                else if (cmdHistoryIndex > 0)
                {
                    cmdHistoryIndex--;
                }
                txtCmdInput.Text = cmdHistory[cmdHistoryIndex];
            }
            else
            {
                if (cmdHistoryIndex < 0) return;
                cmdHistoryIndex++;
                if (cmdHistoryIndex >= cmdHistory.Count)
                {
                    cmdHistoryIndex = -1;
                    txtCmdInput.Text = cmdHistoryDraft;
                }
                else
                {
                    txtCmdInput.Text = cmdHistory[cmdHistoryIndex];
                }
            }
            txtCmdInput.SelectionStart = txtCmdInput.TextLength;
        }

        void SendCustomCommand()
        {
            if (cmdRunning) return;
            if (!channelReady)
            {
                MessageBox.Show("车机 SSH 通道还没连通，等界面显示「车机隧道 2200：已连通」后再发送命令。", "未连接", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string cmd = (txtCmdInput.Text ?? "").Trim();
            if (cmd.Length == 0) return;
            if (cmd.Length > 8000)
            {
                MessageBox.Show("命令太长，请控制在 8000 个字符以内。", "命令无效", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (cmd.IndexOf('\r') >= 0 || cmd.IndexOf('\n') >= 0 || cmd.IndexOf('\0') >= 0)
            {
                MessageBox.Show("请输入单行命令，多条命令请用 ; 或 && 连接。", "命令无效", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            string ssh = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"System32\OpenSSH\ssh.exe");
            if (!File.Exists(ssh))
            {
                AppendCmdOutput("错误：系统缺少 OpenSSH 客户端 ssh.exe\r\n", Color.FromArgb(255, 130, 120), false);
                return;
            }
            string key = Path.Combine(BaseDir, @"ssh\id_car");
            if (!File.Exists(key))
            {
                AppendCmdOutput("错误：缺少 ssh\\id_car\r\n", Color.FromArgb(255, 130, 120), false);
                return;
            }

            if (cmdHistory.Count == 0 || cmdHistory[cmdHistory.Count - 1] != cmd)
            {
                cmdHistory.Add(cmd);
                if (cmdHistory.Count > 100) cmdHistory.RemoveAt(0);
            }
            cmdHistoryIndex = -1;
            cmdHistoryDraft = "";
            txtCmdInput.Text = "";
            cmdStopRequested = false;

            AppendCmdOutput("root@car # " + cmd + "\r\n", Color.FromArgb(110, 220, 255), true);
            SetCmdUiBusy(true);
            lblCmdStatus.Text = "正在发送到车机，等待返回…";
            lblCmdStatus.ForeColor = Color.FromArgb(170, 190, 215);

            string args = string.Format("-T -o BatchMode=yes -o StrictHostKeyChecking=no -o UserKnownHostsFile=NUL -o ConnectTimeout=4 -o ServerAliveInterval=10 -i \"{0}\" -p {1} root@127.0.0.1", key, PORT_TUNNEL);
            Process p = null;
            Stopwatch sw = Stopwatch.StartNew();
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(ssh, args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardInput = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.StandardOutputEncoding = Encoding.UTF8;
                psi.StandardErrorEncoding = Encoding.UTF8;
                p = new Process();
                p.StartInfo = psi;
                p.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e)
                {
                    if (e.Data != null) AppendCmdOutput(e.Data + "\r\n", Color.FromArgb(210, 220, 235), false);
                };
                p.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e)
                {
                    if (e.Data != null) AppendCmdOutput(e.Data + "\r\n", Color.FromArgb(255, 130, 120), false);
                };
                if (!p.Start())
                {
                    sw.Stop();
                    SetCmdUiBusy(false);
                    lblCmdStatus.Text = "无法启动 ssh.exe";
                    lblCmdStatus.ForeColor = Color.FromArgb(255, 130, 120);
                    AppendCmdOutput("错误：无法启动 ssh.exe\r\n", Color.FromArgb(255, 130, 120), false);
                    return;
                }
                lock (cmdProcLock) { cmdActiveProc = p; }
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                try
                {
                    p.StandardInput.WriteLine(cmd);
                    p.StandardInput.Close();
                }
                catch { }
            }
            catch (Exception ex)
            {
                sw.Stop();
                lock (cmdProcLock) { if (cmdActiveProc == p) cmdActiveProc = null; }
                SetCmdUiBusy(false);
                lblCmdStatus.Text = "发送命令失败";
                lblCmdStatus.ForeColor = Color.FromArgb(255, 130, 120);
                AppendCmdOutput("错误：" + ex.Message + "\r\n", Color.FromArgb(255, 130, 120), false);
                return;
            }

            Process proc = p;
            Task.Run(delegate
            {
                bool finished = false;
                try { finished = proc.WaitForExit(120000); } catch { finished = false; }
                if (!finished)
                {
                    try { if (!proc.HasExited) proc.Kill(); } catch { }
                }
                try { proc.WaitForExit(); } catch { }
                int exitCode = -1;
                try { exitCode = proc.ExitCode; } catch { }
                sw.Stop();
                double seconds = sw.Elapsed.TotalSeconds;
                bool stopped = cmdStopRequested;
                lock (cmdProcLock) { if (cmdActiveProc == proc) cmdActiveProc = null; }
                try { proc.Dispose(); } catch { }
                PostUi(delegate
                {
                    SetCmdUiBusy(false);
                    if (stopped)
                    {
                        lblCmdStatus.Text = string.Format("已停止 ｜ 用时 {0:0.00} 秒", seconds);
                        lblCmdStatus.ForeColor = Color.FromArgb(255, 190, 90);
                        AppendCmdOutput("—— 已停止 ——\r\n\r\n", Color.FromArgb(255, 190, 90), false);
                    }
                    else if (!finished)
                    {
                        lblCmdStatus.Text = string.Format("执行超时（120 秒）已停止 ｜ 用时 {0:0.00} 秒", seconds);
                        lblCmdStatus.ForeColor = Color.FromArgb(255, 130, 120);
                        AppendCmdOutput("—— 执行超过 120 秒，已超时停止 ——\r\n\r\n", Color.FromArgb(255, 130, 120), false);
                    }
                    else
                    {
                        lblCmdStatus.Text = string.Format("执行完成 ｜ 退出码 {0} ｜ 用时 {1:0.00} 秒", exitCode, seconds);
                        lblCmdStatus.ForeColor = exitCode == 0 ? Color.FromArgb(120, 220, 160) : Color.FromArgb(255, 190, 90);
                        AppendCmdOutput(string.Format("—— 完成 ｜ 退出码 {0} ｜ 用时 {1:0.00} 秒 ——\r\n\r\n", exitCode, seconds), Color.FromArgb(130, 145, 168), false);
                    }
                    UpdateCmdChannelState(channelReady);
                });
            });
        }

        void StopCustomCommand()
        {
            if (!cmdRunning) return;
            cmdStopRequested = true;
            lblCmdStatus.Text = "正在停止命令…";
            lblCmdStatus.ForeColor = Color.FromArgb(255, 190, 90);
            Process p = null;
            lock (cmdProcLock) { p = cmdActiveProc; }
            if (p != null)
            {
                try { if (!p.HasExited) p.Kill(); } catch { }
            }
        }

        internal void SwitchToCmdPageForTest()
        {
            SwitchPage(2);
        }

        internal string ExerciseCmdPageForTest()
        {
            SwitchToCmdPageForTest();
            Application.DoEvents();
            if (!panelCmd.Visible) throw new Exception("自定义命令页未显示");
            if (!txtCmdInput.Enabled) throw new Exception("命令输入框被禁用");
            if (btnCmdQuick[0] == null) throw new Exception("快捷按钮未初始化");
            btnCmdQuick[0].PerformClick();
            Application.DoEvents();
            if (txtCmdInput.Text != "cat /proc/version; cat /proc/sys/kernel/hostname") throw new Exception("快捷按钮未填入命令");
            if (rtbCmdOutput.Width < panelCmd.Width - Sc(40)) throw new Exception("输出框没有随窗口铺满");
            txtCmdInput.Text = "";
            return "OK cmd_input=1 cmd_output=1 quick_fill=1";
        }
    }
}