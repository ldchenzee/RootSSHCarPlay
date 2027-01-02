using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RootSSHCarPlay
{
    public partial class MainForm
    {
        UiButton btnCmdShot = new UiButton();
        UiButton btnCmdRec = new UiButton();
        bool cmdCaptureBusy = false;
        bool cmdRecording = false;
        DateTime cmdRecStart = DateTime.MinValue;
        System.Windows.Forms.Timer cmdRecTimer = null;
        string lastCaptureDir = "";

        void InitializeCaptureControls()
        {
            StyleButton(btnCmdShot, "截屏", 8, 2, 64, 28);
            btnCmdShot.BackColor = Color.FromArgb(34, 70, 108);
            btnCmdShot.FlatAppearance.BorderColor = Color.FromArgb(76, 144, 205);
            btnCmdShot.ForeColor = Color.FromArgb(208, 236, 255);
            btnCmdShot.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold);
            btnCmdShot.UseVisualStyleBackColor = false;
            btnCmdShot.Click += async (s, e) => await CaptureCarScreenAsync();
            if (cmdHeaderBar != null) cmdHeaderBar.Controls.Add(btnCmdShot); else panelCmd.Controls.Add(btnCmdShot);

            StyleButton(btnCmdRec, "录屏", 8, 2, 132, 28);
            btnCmdRec.BackColor = Color.FromArgb(74, 44, 60);
            btnCmdRec.FlatAppearance.BorderColor = Color.FromArgb(176, 96, 132);
            btnCmdRec.ForeColor = Color.FromArgb(255, 214, 232);
            btnCmdRec.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold);
            btnCmdRec.UseVisualStyleBackColor = false;
            btnCmdRec.Click += async (s, e) => await ToggleCarRecordingAsync();
            if (cmdHeaderBar != null) cmdHeaderBar.Controls.Add(btnCmdRec); else panelCmd.Controls.Add(btnCmdRec);

            cmdRecTimer = new System.Windows.Forms.Timer();
            cmdRecTimer.Interval = 500;
            cmdRecTimer.Tick += delegate { UpdateCmdCaptureButtons(); };

            FormClosed += delegate
            {
                try { if (cmdRecTimer != null) { cmdRecTimer.Stop(); cmdRecTimer.Dispose(); } } catch { }
                if (cmdRecording)
                {
                    cmdRecording = false;
                    try
                    {
                        string so, se;
                        SshExec("P=$(cat /tmp/rootssh_record.pid 2>/dev/null); kill -INT $P 2>/dev/null; rm -f /tmp/rootssh_record.pid", 3000, out so, out se);
                    }
                    catch { }
                }
            };
            UpdateCmdCaptureButtons();
        }

        void UpdateCmdCaptureButtons()
        {
            if (IsDisposed || btnCmdShot == null || btnCmdRec == null) return;
            bool connected = channelReady;
            if (cmdRecording)
            {
                int sec = (int)Math.Max(0, (DateTime.Now - cmdRecStart).TotalSeconds);
                string mm = (sec / 60).ToString("00");
                string ss = (sec % 60).ToString("00");
                btnCmdShot.Enabled = false;
                btnCmdRec.Enabled = true;
                btnCmdRec.Text = "停止录屏 " + mm + ":" + ss;
                btnCmdRec.BackColor = Color.FromArgb(158, 52, 70);
                btnCmdRec.FlatAppearance.BorderColor = Color.FromArgb(248, 130, 145);
                btnCmdRec.ForeColor = Color.White;
            }
            else
            {
                btnCmdShot.Enabled = connected && !cmdCaptureBusy;
                btnCmdRec.Enabled = connected && !cmdCaptureBusy;
                btnCmdRec.Text = "录屏";
                btnCmdRec.BackColor = cmdCaptureBusy ? Color.FromArgb(58, 54, 64) : Color.FromArgb(74, 44, 60);
                btnCmdRec.FlatAppearance.BorderColor = Color.FromArgb(176, 96, 132);
                btnCmdRec.ForeColor = cmdCaptureBusy ? Color.FromArgb(170, 160, 172) : Color.FromArgb(255, 214, 232);
            }
        }

        internal string DefaultSaveDir()
        {
            if (!string.IsNullOrEmpty(lastCaptureDir) && Directory.Exists(lastCaptureDir)) return lastCaptureDir;
            try
            {
                string d = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                if (!string.IsNullOrEmpty(d) && Directory.Exists(d)) return d;
            }
            catch { }
            try
            {
                string p = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
                if (!string.IsNullOrEmpty(p) && Directory.Exists(p)) return p;
            }
            catch { }
            return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        }

        string CaptureTempFile(string prefix, string ext)
        {
            string dir = Path.Combine(BaseDir, "capture_tmp");
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, prefix + "_" + Guid.NewGuid().ToString("N").Substring(0, 10) + ext);
        }

        bool ScpDownload(string remotePath, string localPath, int timeoutMs, out string err)
        {
            err = "";
            try
            {
                string scp = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"System32\OpenSSH\scp.exe");
                if (!File.Exists(scp)) { err = "系统缺少 OpenSSH 客户端 scp.exe"; return false; }
                string key = Path.Combine(BaseDir, @"ssh\id_car");
                if (!File.Exists(key)) { err = "缺少 ssh\\id_car"; return false; }
                string args = string.Format("-q -o BatchMode=yes -o StrictHostKeyChecking=no -o UserKnownHostsFile=NUL -o ConnectTimeout=5 -i \"{0}\" -P {1} root@127.0.0.1:{2} \"{3}\"",
                    key, PORT_TUNNEL, remotePath, localPath);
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
                        err = "下载超时";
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
                }
                return File.Exists(localPath) && new FileInfo(localPath).Length > 0;
            }
            catch (Exception ex)
            {
                err = ex.Message;
                return false;
            }
        }

        void CmdCaptureLog(string msg, bool error)
        {
            if (IsDisposed || rtbCmdOutput == null) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action<string, bool>(CmdCaptureLog), msg, error); } catch { }
                return;
            }
            AppendCmdOutput("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + msg + "\r\n",
                error ? Color.FromArgb(255, 130, 120) : Color.FromArgb(135, 230, 172), false);
        }

        async Task CaptureCarScreenAsync()
        {
            if (cmdCaptureBusy || cmdRecording) return;
            if (!channelReady)
            {
                MessageBox.Show(this, "车机 SSH 通道还没连通。\r\n先到「① 做 U 盘 / 连车机」页连接车机，再回本页截屏。", "还没连上车机", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            cmdCaptureBusy = true;
            UpdateCmdCaptureButtons();
            CmdCaptureLog("开始截屏：正在抓取车机屏幕…", false);
            string localTmp = null;
            try
            {
                string remote = "/tmp/rootssh_capture.jpg";
                string so = "", se = "", err = "";
                string grabCmd = "export DISPLAY=:0; rm -f " + remote + "; imlib2_grab -width 1920 -height 1200 " + remote + " >/dev/null 2>&1; test -s " + remote + " && echo SHOT_OK || echo SHOT_FAIL";
                bool ok = await Task.Run(delegate
                {
                    if (!SshExec(grabCmd, 12000, out so, out se)) return false;
                    if ((so ?? "").IndexOf("SHOT_OK", StringComparison.Ordinal) < 0) return false;
                    string tmp = CaptureTempFile("shot", ".jpg");
                    bool dl = ScpDownload(remote, tmp, 20000, out err);
                    if (dl) localTmp = tmp;
                    else { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }
                    return dl;
                });
                if (!ok || localTmp == null)
                {
                    string reason = err.Length > 0 ? err : "车机没有返回截屏文件（车机屏幕可能没点亮或显示服务未就绪）";
                    CmdCaptureLog("截屏失败：" + reason, true);
                    return;
                }
                string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
                string saved = null;
                using (SaveFileDialog sfd = new SaveFileDialog())
                {
                    sfd.Title = "截屏另存为";
                    sfd.Filter = "PNG 图片 (*.png)|*.png";
                    sfd.DefaultExt = "png";
                    sfd.AddExtension = true;
                    sfd.OverwritePrompt = true;
                    sfd.FileName = "RootSSHCarPlay_截屏_" + stamp + ".png";
                    sfd.InitialDirectory = DefaultSaveDir();
                    if (sfd.ShowDialog(this) == DialogResult.OK)
                    {
                        string dest = sfd.FileName;
                        if (!dest.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) dest += ".png";
                        try
                        {
                            string dir = Path.GetDirectoryName(dest);
                            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                            if (File.Exists(dest)) File.Delete(dest);
                            using (Image img = Image.FromFile(localTmp))
                            {
                                img.Save(dest, ImageFormat.Png);
                            }
                            saved = dest;
                            lastCaptureDir = Path.GetDirectoryName(dest);
                        }
                        catch (Exception exSave)
                        {
                            CmdCaptureLog("截屏保存失败：" + exSave.Message, true);
                            MessageBox.Show(this, "截屏保存失败：\r\n" + exSave.Message, "保存失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                            return;
                        }
                    }
                }
                if (!string.IsNullOrEmpty(saved))
                {
                    CmdCaptureLog("截屏已另存为：" + saved, false);
                }
                else
                {
                    CmdCaptureLog("已取消保存截屏。", false);
                }
            }
            catch (Exception ex)
            {
                CmdCaptureLog("截屏失败：" + ex.Message, true);
                MessageBox.Show(this, "截屏失败：" + ex.Message, "截屏失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                if (localTmp != null) { try { if (File.Exists(localTmp)) File.Delete(localTmp); } catch { } }
                try
                {
                    string so2, se2;
                    SshExec("rm -f /tmp/rootssh_capture.jpg", 5000, out so2, out se2);
                }
                catch { }
                cmdCaptureBusy = false;
                UpdateCmdCaptureButtons();
            }
        }

        static string BuildRecStartCommand()
        {
            string gst = "gst-launch-1.0 -e ximagesrc display-name=:0 use-damage=1 ! video/x-raw,framerate=5/1 ! queue leaky=2 max-size-buffers=1 max-size-bytes=0 max-size-time=0 ! videoscale add-borders=false ! videoconvert ! video/x-raw,format=I420,width=960,height=600 ! queue leaky=2 max-size-buffers=1 max-size-bytes=0 max-size-time=0 ! x264enc tune=zerolatency speed-preset=ultrafast bitrate=800 threads=1 sliced-threads=true rc-lookahead=0 sync-lookahead=0 bframes=0 key-int-max=10 ! h264parse ! mp4mux ! filesink location=/tmp/rootssh_record.mp4";
            return "export DISPLAY=:0; export XDG_RUNTIME_DIR=/tmp; rm -f /tmp/rootssh_record.mp4 /tmp/rootssh_record.log /tmp/rootssh_record.pid; " +
                "setsid sh -c 'echo $$ > /tmp/rootssh_record.pid; exec " + gst + "' </dev/null >/tmp/rootssh_record.log 2>&1 & " +
                "sleep 1; P=$(cat /tmp/rootssh_record.pid 2>/dev/null); if kill -0 $P 2>/dev/null; then echo REC_STARTED; else echo REC_FAIL; tail -n 3 /tmp/rootssh_record.log; fi";
        }

        static string BuildRecStopCommand()
        {
            return "P=$(cat /tmp/rootssh_record.pid 2>/dev/null); kill -INT $P 2>/dev/null; n=0; while kill -0 $P 2>/dev/null && [ $n -lt 10 ]; do n=$((n+1)); sleep 1; done; " +
                "if [ -f /tmp/rootssh_record.mp4 ]; then S=$(wc -c < /tmp/rootssh_record.mp4); echo SIZE=$S; else echo SIZE=0; fi";
        }

        async Task ToggleCarRecordingAsync()
        {
            if (cmdCaptureBusy) return;
            if (cmdRecording)
            {
                await StopCarRecordingAsync();
            }
            else
            {
                await StartCarRecordingAsync();
            }
        }

        async Task StartCarRecordingAsync()
        {
            if (cmdCaptureBusy || cmdRecording) return;
            if (!channelReady)
            {
                MessageBox.Show(this, "车机 SSH 通道还没连通。\r\n先到「① 做 U 盘 / 连车机」页连接车机，再回本页录屏。", "还没连上车机", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            cmdCaptureBusy = true;
            UpdateCmdCaptureButtons();
            CmdCaptureLog("正在启动车机录屏…", false);
            try
            {
                string so = "", se = "";
                bool ok = await Task.Run(delegate
                {
                    return SshExec(BuildRecStartCommand(), 15000, out so, out se)
                        && (so ?? "").IndexOf("REC_STARTED", StringComparison.Ordinal) >= 0;
                });
                if (!ok)
                {
                    string detail = "";
                    foreach (string line in SplitRemoteLines(so))
                        if (line.IndexOf("Error", StringComparison.OrdinalIgnoreCase) >= 0 || line.IndexOf("error", StringComparison.OrdinalIgnoreCase) >= 0 || line.IndexOf("WARNING", StringComparison.OrdinalIgnoreCase) >= 0) detail = line;
                    CmdCaptureLog("录屏启动失败：" + (detail.Length > 0 ? detail : "车机录屏进程没有启动成功"), true);
                    MessageBox.Show(this, "录屏启动失败" + (detail.Length > 0 ? "：\r\n" + detail : "，请确认车机屏幕已点亮、系统版本支持录屏。"), "录屏失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                cmdRecording = true;
                cmdRecStart = DateTime.Now;
                if (cmdRecTimer != null) cmdRecTimer.Start();
                CmdCaptureLog("已开始录屏（车机全屏 960x600，5 帧/秒）。再点一次「停止录屏」，停止后会弹出保存窗口让你选保存位置。", false);
            }
            catch (Exception ex)
            {
                CmdCaptureLog("录屏启动失败：" + ex.Message, true);
                MessageBox.Show(this, "录屏启动失败：" + ex.Message, "录屏失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                cmdCaptureBusy = false;
                UpdateCmdCaptureButtons();
            }
        }

        async Task StopCarRecordingAsync()
        {
            if (!cmdRecording || cmdCaptureBusy) return;
            cmdCaptureBusy = true;
            if (cmdRecTimer != null) cmdRecTimer.Stop();
            UpdateCmdCaptureButtons();
            string localTmp = null;
            try
            {
                string so = "", se = "", err = "";
                CmdCaptureLog("正在停止录屏并生成 MP4 文件…", false);
                long size = 0;
                bool ok = await Task.Run(delegate
                {
                    string outStr, errStr;
                    bool stopped = SshExec(BuildRecStopCommand(), 25000, out outStr, out errStr);
                    so = outStr;
                    se = errStr;
                    foreach (string line in SplitRemoteLines(outStr))
                    {
                        if (line.StartsWith("SIZE=", StringComparison.Ordinal))
                        {
                            long.TryParse(line.Substring(5).Trim(), out size);
                        }
                    }
                    if (!stopped || size <= 0) return false;
                    string tmp = CaptureTempFile("rec", ".mp4");
                    bool dl = ScpDownload("/tmp/rootssh_record.mp4", tmp, 120000, out err);
                    if (dl) localTmp = tmp;
                    else { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }
                    return dl;
                });
                if (!ok || localTmp == null)
                {
                    string reason = err.Length > 0 ? err : ("录屏文件没有生成或还没收尾（大小 " + size + " 字节）；请确认车机录屏不超过内存限制，必要时重试一次");
                    CmdCaptureLog("停止录屏失败：" + reason, true);
                    MessageBox.Show(this, "停止录屏失败：\r\n" + reason, "录屏失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                cmdRecording = false;
                string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
                string saved = null;
                using (SaveFileDialog sfd = new SaveFileDialog())
                {
                    sfd.Title = "录屏另存为";
                    sfd.Filter = "MP4 视频 (*.mp4)|*.mp4";
                    sfd.DefaultExt = "mp4";
                    sfd.AddExtension = true;
                    sfd.OverwritePrompt = true;
                    sfd.FileName = "RootSSHCarPlay_录屏_" + stamp + ".mp4";
                    sfd.InitialDirectory = DefaultSaveDir();
                    if (sfd.ShowDialog(this) == DialogResult.OK)
                    {
                        string dest = sfd.FileName;
                        if (!dest.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase)) dest += ".mp4";
                        try
                        {
                            string dir = Path.GetDirectoryName(dest);
                            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                            File.Copy(localTmp, dest, true);
                            saved = dest;
                            lastCaptureDir = Path.GetDirectoryName(dest);
                        }
                        catch (Exception exSave)
                        {
                            CmdCaptureLog("录屏保存失败：" + exSave.Message, true);
                            MessageBox.Show(this, "录屏保存失败：\r\n" + exSave.Message, "保存失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                            return;
                        }
                    }
                }
                if (!string.IsNullOrEmpty(saved))
                {
                    CmdCaptureLog("录屏已另存为：" + saved, false);
                }
                else
                {
                    CmdCaptureLog("已取消保存录屏。", false);
                }
            }
            catch (Exception ex)
            {
                CmdCaptureLog("停止录屏失败：" + ex.Message, true);
                MessageBox.Show(this, "停止录屏失败：" + ex.Message, "录屏失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                if (localTmp != null) { try { if (File.Exists(localTmp)) File.Delete(localTmp); } catch { } }
                try
                {
                    string so2, se2;
                    SshExec("rm -f /tmp/rootssh_record.mp4 /tmp/rootssh_record.log /tmp/rootssh_record.pid", 5000, out so2, out se2);
                }
                catch { }
                cmdRecording = false;
                cmdCaptureBusy = false;
                UpdateCmdCaptureButtons();
            }
        }

        internal static string CaptureSelfTest()
        {
            try
            {
                string start = BuildRecStartCommand();
                string stop = BuildRecStopCommand();
                bool ok = start.IndexOf("gst-launch-1.0", StringComparison.Ordinal) >= 0
                    && start.IndexOf("queue leaky=2", StringComparison.Ordinal) >= 0
                    && start.IndexOf("threads=1", StringComparison.Ordinal) >= 0
                    && start.IndexOf("width=960,height=600", StringComparison.Ordinal) >= 0
                    && start.IndexOf("framerate=5/1", StringComparison.Ordinal) >= 0
                    && start.IndexOf("REC_STARTED", StringComparison.Ordinal) >= 0
                    && stop.IndexOf("kill -INT", StringComparison.Ordinal) >= 0
                    && stop.IndexOf("SIZE=", StringComparison.Ordinal) >= 0;
                return "ok=" + ok + " rec_start=1 rec_stop=1 low_mem=1";
            }
            catch (Exception ex) { return "ok=False " + ex.Message; }
        }
    }
}
