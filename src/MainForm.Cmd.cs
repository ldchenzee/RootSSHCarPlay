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
        Button btnNavCmd = new Button();
        TextBox txtCmdInput = new TextBox();
        Button btnCmdSend = new Button();
        Button btnCmdStop = new Button();
        Button btnCmdClear = new Button();
        Label lblCmdStatus = new Label();
        RichTextBox rtbCmdOutput = new RichTextBox();
        Button[] btnCmdQuick = new Button[4];

        readonly List<string> cmdHistory = new List<string>();
        int cmdHistoryIndex = -1;
        string cmdHistoryDraft = "";
        bool cmdRunning = false;
        volatile bool cmdStopRequested = false;
        Process cmdActiveProc = null;
        readonly object cmdProcLock = new object();
        Font cmdFontRegular = null;
        Font cmdFontBold = null;

        void InitializeCmdPage()
        {
            cmdFontRegular = new Font("Consolas", 9.5F, FontStyle.Regular, GraphicsUnit.Point);
            cmdFontBold = new Font("Consolas", 9.5F, FontStyle.Bold, GraphicsUnit.Point);

            Label lblCmd = new Label();
            lblCmd.Text = "命令";
            lblCmd.Location = new Point(8, 8);
            lblCmd.Size = new Size(40, 20);
            lblCmd.ForeColor = Color.FromArgb(180, 190, 208);
            panelCmd.Controls.Add(lblCmd);

            txtCmdInput.Location = new Point(50, 4);
            txtCmdInput.Size = new Size(440, 26);
            txtCmdInput.BackColor = Color.FromArgb(38, 42, 52);
            txtCmdInput.ForeColor = Color.White;
            txtCmdInput.BorderStyle = BorderStyle.FixedSingle;
            txtCmdInput.Font = cmdFontRegular;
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
            panelCmd.Controls.Add(txtCmdInput);

            StyleButton(btnCmdSend, "发送 (Enter)", 500, 2, 100, 28);
            btnCmdSend.UseVisualStyleBackColor = false;
            btnCmdSend.BackColor = Color.FromArgb(36, 130, 78);
            btnCmdSend.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold);
            btnCmdSend.Click += (s, e) => SendCustomCommand();
            panelCmd.Controls.Add(btnCmdSend);

            StyleButton(btnCmdStop, "停止", 608, 2, 64, 28);
            btnCmdStop.Enabled = false;
            btnCmdStop.Click += (s, e) => StopCustomCommand();
            panelCmd.Controls.Add(btnCmdStop);

            StyleButton(btnCmdClear, "清空输出", 680, 2, 78, 28);
            btnCmdClear.Click += (s, e) => ClearCmdOutput();
            panelCmd.Controls.Add(btnCmdClear);

            Label lblQuick = new Label();
            lblQuick.Text = "快捷";
            lblQuick.Location = new Point(8, 42);
            lblQuick.Size = new Size(40, 20);
            lblQuick.ForeColor = Color.FromArgb(180, 190, 208);
            panelCmd.Controls.Add(lblQuick);

            string[] quickLabels = new string[] { "系统信息", "磁盘空间", "内存信息", "配置表" };
            string[] quickCommands = new string[] { "cat /proc/version; cat /proc/sys/kernel/hostname", "df", "cat /proc/meminfo", "/usr/local/bin/ldvs | head -n 30" };
            for (int i = 0; i < btnCmdQuick.Length; i++)
            {
                Button b = new Button();
                StyleButton(b, quickLabels[i], 48 + i * 82, 38, 76, 24);
                b.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular);
                string preset = quickCommands[i];
                b.Click += (s, e) =>
                {
                    txtCmdInput.Text = preset;
                    txtCmdInput.SelectionStart = txtCmdInput.TextLength;
                    txtCmdInput.Focus();
                };
                btnCmdQuick[i] = b;
                panelCmd.Controls.Add(b);
            }

            lblCmdStatus.Location = new Point(380, 40);
            lblCmdStatus.Size = new Size(390, 22);
            lblCmdStatus.ForeColor = Color.FromArgb(255, 190, 90);
            lblCmdStatus.AutoEllipsis = true;
            lblCmdStatus.Text = "车机 SSH 通道未连通，暂时不能发送命令";
            panelCmd.Controls.Add(lblCmdStatus);

            rtbCmdOutput.Location = new Point(8, 70);
            rtbCmdOutput.Size = new Size(760, 482);
            rtbCmdOutput.ReadOnly = true;
            rtbCmdOutput.BackColor = Color.FromArgb(14, 16, 20);
            rtbCmdOutput.ForeColor = Color.FromArgb(210, 220, 235);
            rtbCmdOutput.BorderStyle = BorderStyle.FixedSingle;
            rtbCmdOutput.Font = cmdFontRegular;
            rtbCmdOutput.WordWrap = false;
            rtbCmdOutput.DetectUrls = false;
            rtbCmdOutput.ScrollBars = RichTextBoxScrollBars.Both;
            rtbCmdOutput.Text = "自定义命令 · 通过 SSH 发送到车机执行\r\n按 Enter 发送；↑/↓ 调出历史命令；单条命令最长执行 120 秒，可点「停止」。\r\n举例：cat /proc/version ｜ df ｜ ls /data ｜ /usr/local/bin/ldvs | head -n 30\r\n\r\n";
            panelCmd.Controls.Add(rtbCmdOutput);
            UpdateCmdChannelState(false);
        }

        void ApplyCmdResponsiveLayout(int pw, int ph)
        {
            if (panelCmd == null || txtCmdInput == null) return;
            int sendW = Sc(100);
            int stopW = Sc(64);
            int clearW = Sc(78);
            int gap = Sc(6);
            int right = pw - Sc(8);
            int clearX = right - clearW;
            int stopX = clearX - gap - stopW;
            int sendX = stopX - gap - sendW;
            txtCmdInput.Location = new Point(Sc(50), Sc(4));
            txtCmdInput.Size = new Size(Math.Max(Sc(160), sendX - Sc(8) - Sc(50)), Sc(26));
            btnCmdSend.Location = new Point(sendX, Sc(2));
            btnCmdSend.Size = new Size(sendW, Sc(28));
            btnCmdStop.Location = new Point(stopX, Sc(2));
            btnCmdStop.Size = new Size(stopW, Sc(28));
            btnCmdClear.Location = new Point(clearX, Sc(2));
            btnCmdClear.Size = new Size(clearW, Sc(28));
            lblCmdStatus.Location = new Point(Sc(380), Sc(40));
            lblCmdStatus.Size = new Size(Math.Max(Sc(160), pw - Sc(380) - Sc(8)), Sc(22));
            rtbCmdOutput.Location = new Point(Sc(8), Sc(70));
            rtbCmdOutput.Size = new Size(pw - Sc(16), Math.Max(Sc(160), ph - Sc(78)));
        }

        void OnCmdPageShown()
        {
            UpdateCmdChannelState(channelReady);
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
            btnCmdSend.Enabled = connected;
            btnCmdSend.BackColor = connected ? Color.FromArgb(36, 130, 78) : Color.FromArgb(58, 64, 78);
            btnCmdSend.ForeColor = connected ? Color.White : Color.FromArgb(150, 158, 172);
            lblCmdStatus.Text = connected
                ? "SSH 通道已连通，可以发送命令（每个命令独立执行）"
                : "车机 SSH 通道未连通，暂时不能发送命令";
            lblCmdStatus.ForeColor = connected ? Color.FromArgb(120, 220, 160) : Color.FromArgb(255, 190, 90);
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