using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RootSSHCarPlay
{
    public class AutoReapplyEntry
    {
        public string Key = "";
        public string Value = "";
        public string Updated = "";
    }

    public class AutoReapplyRowInfo
    {
        public string Key = "";
        public string Value = "";
        public string Current = "";
        public string Status = "";
        public string Description = "";
    }

    public partial class MainForm
    {
        List<AutoReapplyEntry> autoReapplyEntries = new List<AutoReapplyEntry>();
        bool autoReapplyEnabled = true;
        bool autoReapplyLoaded = false;
        bool autoReapplyRunning = false;
        bool autoReapplyPendingOnConnect = false;
        string autoReapplySummary = "自动补写尚未执行";
        AutoReapplyForm autoReapplyDialog = null;

        string AutoReapplyFilePath
        {
            get { return Path.Combine(Path.Combine(BaseDir, "backups"), "auto_reapply.tsv"); }
        }

        void LoadAutoReapplyStore()
        {
            if (autoReapplyLoaded) return;
            autoReapplyLoaded = true;
            autoReapplyEntries.Clear();
            autoReapplyEnabled = true;
            try
            {
                string path = AutoReapplyFilePath;
                if (!File.Exists(path)) return;
                string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                foreach (string raw in lines)
                {
                    if (raw == null) continue;
                    string line = raw.TrimEnd('\r');
                    if (line.Length == 0) continue;
                    if (line.StartsWith("#enabled=", StringComparison.Ordinal))
                    {
                        autoReapplyEnabled = line.Substring(9).Trim() == "1";
                        continue;
                    }
                    if (line.StartsWith("key\t", StringComparison.Ordinal)) continue;
                    string[] p = line.Split('\t');
                    if (p.Length < 2) continue;
                    string k = p[0].Trim();
                    string v = p[1];
                    if (k.Length == 0 || v.Length == 0) continue;
                    if (FindAutoReapplyEntry(k) != null) continue;
                    AutoReapplyEntry e = new AutoReapplyEntry();
                    e.Key = k;
                    e.Value = v;
                    e.Updated = p.Length >= 3 ? p[2].Trim() : "";
                    autoReapplyEntries.Add(e);
                }
            }
            catch { }
        }

        void SaveAutoReapplyStore()
        {
            try
            {
                string path = AutoReapplyFilePath;
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                StringBuilder sb = new StringBuilder();
                sb.Append("#enabled=").Append(autoReapplyEnabled ? "1" : "0").Append("\r\n");
                sb.Append("key\tvalue\tupdated\r\n");
                foreach (AutoReapplyEntry e in autoReapplyEntries)
                {
                    string key = (e.Key ?? "").Replace("\t", " ").Replace("\r", " ").Replace("\n", " ");
                    string val = (e.Value ?? "").Replace("\t", " ").Replace("\r", " ").Replace("\n", " ");
                    string upd = (e.Updated ?? "").Replace("\t", " ").Replace("\r", " ").Replace("\n", " ");
                    sb.Append(key).Append('\t').Append(val).Append('\t').Append(upd).Append("\r\n");
                }
                File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
            }
            catch (Exception ex)
            {
                AppendLog("保存自动补写清单失败：" + ex.Message);
            }
        }

        AutoReapplyEntry FindAutoReapplyEntry(string key)
        {
            if (key == null) return null;
            foreach (AutoReapplyEntry e in autoReapplyEntries)
                if (string.Equals(e.Key, key, StringComparison.Ordinal)) return e;
            return null;
        }

        bool IsAutoReapplyValueUsable(string value)
        {
            if (value == null) return false;
            string v = value.Trim();
            if (v.Length == 0) return false;
            if (v == "<车机无此项>") return false;
            if (v.Length > 4096) return false;
            if (v.IndexOf('\r') >= 0 || v.IndexOf('\n') >= 0 || v.IndexOf('\0') >= 0 || v.IndexOf('\t') >= 0) return false;
            return true;
        }

        static bool AutoReapplyValueEqual(ConfigItem it, string current, string target)
        {
            if (current == null) current = "";
            if (target == null) target = "";
            if (current.Trim() == "<车机无此项>") return false;
            if (it != null && it.Kind == 1)
                return string.Equals(current.Trim(), target.Trim(), StringComparison.OrdinalIgnoreCase);
            return string.Equals(current.Trim(), target.Trim(), StringComparison.Ordinal);
        }

        string NormalizeAutoReapplyValue(string key, string value)
        {
            string v = value ?? "";
            ConfigItem it;
            if (cfgByKey.TryGetValue(key, out it) && it.Kind == 1) v = v.Trim().ToLowerInvariant();
            return v;
        }

        void UpdateAutoReapplyDetailUi(ConfigItem it)
        {
            if (btnCfgAuto != null)
            {
                bool tracked = it != null && FindAutoReapplyEntry(it.Key) != null;
                bool editable = it != null && it.Kind > 0 && !it.Locked;
                bool canToggle = tracked || (editable && cfgLoaded && channelReady && !cfgBusy && !cfgFetching && IsAutoReapplyValueUsable(it.CurrentVal));
                btnCfgAuto.Text = tracked ? "移出自动补写" : "加入自动补写";
                btnCfgAuto.Enabled = it != null && !autoReapplyRunning && !cfgBusy && !cfgFetching && (tracked || canToggle);
                btnCfgAuto.BackColor = tracked ? Color.FromArgb(102, 78, 36) : Color.FromArgb(42, 46, 58);
                btnCfgAuto.ForeColor = tracked ? Color.FromArgb(255, 220, 170) : Color.White;
            }
            if (btnCfgAutoManage != null)
            {
                btnCfgAutoManage.Enabled = true;
                btnCfgAutoManage.Text = "自动补写清单";
                btnCfgAutoManage.BackColor = autoReapplyEntries.Count > 0
                    ? (autoReapplyEnabled ? Color.FromArgb(46, 86, 118) : Color.FromArgb(72, 74, 84))
                    : Color.FromArgb(42, 46, 58);
                btnCfgAutoManage.ForeColor = autoReapplyEntries.Count > 0 ? Color.FromArgb(220, 240, 255) : Color.White;
            }
            if (lblCfgNote != null)
            {
                if (autoReapplyEntries.Count > 0)
                    lblCfgNote.Text = "自动补写：" + autoReapplyEntries.Count + " 项" + (autoReapplyEnabled ? "（已启用）" : "（已暂停）");
                else
                    lblCfgNote.Text = "初读值存于 backups";
            }
        }

        void ToggleAutoReapplyForSelected()
        {
            ConfigItem it = GetSelectedConfigItem();
            if (it == null) return;
            AutoReapplyEntry ex = FindAutoReapplyEntry(it.Key);
            if (ex != null)
            {
                autoReapplyEntries.Remove(ex);
                SaveAutoReapplyStore();
                autoReapplySummary = "已移除 " + it.Key;
                AppendLog("已移出自动补写清单：" + it.Key);
                UpdateConfigDetail();
                RefreshAutoReapplyDialogIfOpen();
                return;
            }
            if (it.Kind == 0 || it.Locked) return;
            if (!cfgLoaded || !channelReady)
            {
                MessageBox.Show("请先连接车机并读取到当前配置表，再把这个开关加入自动补写。", "尚未连接", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string val = it.CurrentVal ?? "";
            if (!IsAutoReapplyValueUsable(val))
            {
                MessageBox.Show("当前值不可用或车机没有这一项，不能加入自动补写。", "无法加入", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            AutoReapplyEntry e = new AutoReapplyEntry();
            e.Key = it.Key;
            e.Value = NormalizeAutoReapplyValue(it.Key, val);
            e.Updated = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            autoReapplyEntries.Add(e);
            SaveAutoReapplyStore();
            autoReapplySummary = "已加入 " + it.Key + " = " + FormatConfigValue(e.Value, 50);
            AppendLog("已加入自动补写清单：" + it.Key + " = " + FormatConfigValue(e.Value, 60) + "（重连或重启后自动写回）");
            UpdateConfigDetail();
            RefreshAutoReapplyDialogIfOpen();
        }

        internal void UpdateAutoReapplyTargetIfTracked(string key, string newVal)
        {
            AutoReapplyEntry e = FindAutoReapplyEntry(key);
            if (e == null) return;
            if (!IsAutoReapplyValueUsable(newVal)) return;
            string v = NormalizeAutoReapplyValue(key, newVal);
            if (string.Equals(e.Value, v, StringComparison.Ordinal)) return;
            e.Value = v;
            e.Updated = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            SaveAutoReapplyStore();
            autoReapplySummary = "补写目标已更新：" + key + " = " + FormatConfigValue(v, 40);
            AppendLog("自动补写目标已更新：" + key + " = " + FormatConfigValue(v, 60));
            RefreshAutoReapplyDialogIfOpen();
        }

        void TriggerAutoReapplyAfterReconnect(bool automatic)
        {
            if (!autoReapplyPendingOnConnect) return;
            autoReapplyPendingOnConnect = false;
            if (autoReapplyEntries.Count == 0) return;
            if (!autoReapplyEnabled)
            {
                autoReapplySummary = "自动补写已暂停，本次重连跳过（清单 " + autoReapplyEntries.Count + " 项）";
                AppendLog("车机已重连：" + autoReapplySummary);
                RefreshAutoReapplyDialogIfOpen();
                return;
            }
            AppendLog("检测到车机重新连接：开始检查自动补写清单（" + autoReapplyEntries.Count + " 项）…");
            RunAutoReapply(false);
        }

        internal bool IsAutoReapplyRunning()
        {
            return autoReapplyRunning;
        }

        internal bool IsAutoReapplyEnabled()
        {
            return autoReapplyEnabled;
        }

        internal bool IsAutoReapplyChannelReady()
        {
            return channelReady && cfgLoaded && !cfgFetching;
        }

        internal string GetAutoReapplySummary()
        {
            return autoReapplySummary ?? "";
        }

        internal void SetAutoReapplyEnabled(bool enabled)
        {
            if (autoReapplyEnabled == enabled) return;
            autoReapplyEnabled = enabled;
            SaveAutoReapplyStore();
            autoReapplySummary = enabled ? "自动补写已启用" : "自动补写已暂停";
            AppendLog("自动补写：" + (enabled ? "已启用" : "已暂停") + "（清单 " + autoReapplyEntries.Count + " 项）");
            UpdateConfigDetail();
            RefreshAutoReapplyDialogIfOpen();
        }

        internal List<AutoReapplyRowInfo> BuildAutoReapplyRows()
        {
            List<AutoReapplyRowInfo> rows = new List<AutoReapplyRowInfo>();
            foreach (AutoReapplyEntry e in autoReapplyEntries)
            {
                AutoReapplyRowInfo r = new AutoReapplyRowInfo();
                r.Key = e.Key;
                r.Value = e.Value;
                r.Current = "<未读取>";
                r.Status = "等待读取";
                ConfigItem it;
                if (!cfgByKey.TryGetValue(e.Key, out it))
                {
                    r.Description = "内置配置表没有此项";
                    r.Status = "只读/不可写";
                }
                else
                {
                    r.Description = "[" + it.Module + "] " + it.Description;
                    if (it.Kind == 0 || it.Locked)
                    {
                        r.Current = it.CurrentVal ?? "";
                        r.Status = "只读/不可写";
                    }
                    else if (!cfgLoaded)
                    {
                        r.Status = "等待连接";
                    }
                    else
                    {
                        r.Current = it.CurrentVal ?? "";
                        if (AutoReapplyValueEqual(it, r.Current, e.Value))
                            r.Status = "已一致";
                        else if (!autoReapplyEnabled)
                            r.Status = "不一致（已暂停）";
                        else if (autoReapplyRunning)
                            r.Status = "正在补写…";
                        else
                            r.Status = "不一致（待补写）";
                    }
                }
                rows.Add(r);
            }
            return rows;
        }

        internal void RemoveAutoReapplyEntry(string key)
        {
            AutoReapplyEntry e = FindAutoReapplyEntry(key);
            if (e == null) return;
            autoReapplyEntries.Remove(e);
            SaveAutoReapplyStore();
            autoReapplySummary = "已移除 " + key;
            AppendLog("已移出自动补写清单：" + key);
            UpdateConfigDetail();
            RefreshAutoReapplyDialogIfOpen();
        }

        internal void ClearAutoReapplyAll()
        {
            int n = autoReapplyEntries.Count;
            autoReapplyEntries.Clear();
            SaveAutoReapplyStore();
            autoReapplySummary = "自动补写清单已清空";
            AppendLog("自动补写清单已清空（原 " + n + " 项）");
            UpdateConfigDetail();
            RefreshAutoReapplyDialogIfOpen();
        }

        internal void RunAutoReapplyNow()
        {
            RunAutoReapply(true);
        }

        void RunAutoReapply(bool manual)
        {
            if (autoReapplyRunning)
            {
                if (manual) MessageBox.Show("自动补写正在执行，请稍候。", "自动补写", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (!channelReady || !cfgLoaded || cfgFetching || cfgBusy)
            {
                if (manual) MessageBox.Show("车机 SSH 还没连通或配置表还没读取完成，等通道连通后再点「立即补写」。", "尚未就绪", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (autoReapplyEntries.Count == 0)
            {
                if (manual) MessageBox.Show("自动补写清单是空的。先在配置列表选中可改项，点「加入自动补写」。", "清单为空", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            List<AutoReapplyEntry> todo = new List<AutoReapplyEntry>();
            List<string> oldVals = new List<string>();
            int skipped = 0;
            int sameCount = 0;
            foreach (AutoReapplyEntry e in autoReapplyEntries)
            {
                ConfigItem it;
                if (!cfgByKey.TryGetValue(e.Key, out it) || it.Kind == 0 || it.Locked || !IsAutoReapplyValueUsable(e.Value))
                {
                    skipped++;
                    continue;
                }
                string cur = it.CurrentVal ?? "";
                if (AutoReapplyValueEqual(it, cur, e.Value))
                {
                    sameCount++;
                    continue;
                }
                AutoReapplyEntry copy = new AutoReapplyEntry();
                copy.Key = e.Key;
                copy.Value = e.Value;
                copy.Updated = e.Updated;
                todo.Add(copy);
                oldVals.Add(cur);
            }
            if (todo.Count == 0)
            {
                string nmsg = "自动补写检查：" + sameCount + " 项已一致，无需写回" + (skipped > 0 ? "；跳过 " + skipped + " 项（只读/锁定）" : "");
                autoReapplySummary = nmsg;
                AppendLog(nmsg);
                RefreshAutoReapplyDialogIfOpen();
                if (manual) MessageBox.Show(nmsg, "自动补写结果", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            autoReapplyRunning = true;
            SetCfgBusy(true);
            string startMsg = "自动补写中：准备写回 " + todo.Count + " 项…";
            autoReapplySummary = startMsg;
            SetCfgStatus(startMsg);
            AppendLog("自动补写开始：需写回 " + todo.Count + " 项，已一致 " + sameCount + " 项" + (skipped > 0 ? "，跳过 " + skipped + " 项" : ""));
            RefreshAutoReapplyDialogIfOpen();

            List<AutoReapplyEntry> fTodo = todo;
            List<string> fOldVals = oldVals;
            int fSame = sameCount;
            int fSkipped = skipped;
            Task.Run(delegate
            {
                bool execOk = false;
                string stdout = "";
                string stderr = "";
                StringBuilder script = new StringBuilder();
                script.Append("printf '__TRS_AUTO_BEGIN__\\n'; ");
                for (int i = 0; i < fTodo.Count; i++)
                {
                    script.Append("/usr/local/bin/sdv ").Append(ShQuoteConfig(fTodo[i].Key)).Append(" ").Append(ShQuoteConfig(fTodo[i].Value));
                    script.Append("; echo \"__TRS_AR=").Append(i).Append(":$?\"; ");
                }
                script.Append("printf '__TRS_AUTO_END__\\n'");
                try { execOk = SshExec(script.ToString(), 30000, out stdout, out stderr); }
                catch (Exception ex) { stderr = ex.Message; execOk = false; }

                HashSet<int> ackOk = new HashSet<int>();
                if (stdout != null)
                {
                    string[] lines = stdout.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
                    foreach (string rawLine in lines)
                    {
                        string line = rawLine.Trim();
                        if (!line.StartsWith("__TRS_AR=", StringComparison.Ordinal)) continue;
                        string rest = line.Substring(9);
                        int colon = rest.IndexOf(':');
                        if (colon <= 0) continue;
                        int idx;
                        if (!int.TryParse(rest.Substring(0, colon), out idx)) continue;
                        string rc = rest.Substring(colon + 1).Trim();
                        if (idx >= 0 && idx < fTodo.Count && rc == "0") ackOk.Add(idx);
                    }
                }

                bool readOk = false;
                Dictionary<string, string> fresh = null;
                string lso = "", lse = "";
                try
                {
                    readOk = SshExec("printf '__TRS_BEGIN__\\n'; /usr/local/bin/ldvs; printf '\\n__TRS_END__\\n'", 30000, out lso, out lse)
                        && ParseLdvs(lso, out fresh);
                }
                catch { readOk = false; }

                int okCount = 0;
                int failCount = 0;
                StringBuilder failKeys = new StringBuilder();
                List<string> results = new List<string>();
                for (int i = 0; i < fTodo.Count; i++)
                {
                    AutoReapplyEntry e = fTodo[i];
                    string oldVal = fOldVals[i];
                    bool ack = ackOk.Contains(i);
                    bool matched = false;
                    string resultTag = "failed";
                    string detail = "";
                    if (!ack)
                    {
                        failCount++;
                        detail = "写入失败";
                        if (!execOk) detail += "（" + TrimSshError(stderr.Length > 0 ? stderr : "SSH 无返回") + "）";
                        else detail += "（sdv 返回非 0 或没有回执）";
                        resultTag = "auto_reapply_fail";
                    }
                    else if (readOk && fresh != null)
                    {
                        string fv;
                        if (!fresh.TryGetValue(e.Key, out fv)) fv = "";
                        matched = string.Equals(fv.Trim(), e.Value.Trim(), StringComparison.OrdinalIgnoreCase);
                        if (matched)
                        {
                            okCount++;
                            resultTag = "auto_reapply_ok";
                        }
                        else
                        {
                            failCount++;
                            resultTag = "auto_reapply_diff";
                            detail = "被车机改回为 " + FormatConfigValue(fv.Length == 0 ? "<无此项>" : fv, 36);
                        }
                    }
                    else
                    {
                        failCount++;
                        detail = "已发送，但回读配置表失败";
                        resultTag = "auto_reapply_readfail";
                    }
                    if (!matched && failKeys.Length < 180) failKeys.Append(e.Key).Append(" ");
                    results.Add(e.Key + "=" + FormatConfigValue(e.Value, 40) + "：" + (matched ? "成功" : detail));
                    AppendConfigChangeLog(e.Key, oldVal, e.Value, resultTag);
                }

                string summary = "自动补写完成：需写回 " + fTodo.Count + " 项，成功 " + okCount + " 项，失败/被还原 " + failCount + " 项";
                if (fSame > 0) summary += "；原已一致 " + fSame + " 项";
                if (fSkipped > 0) summary += "；跳过只读/锁定 " + fSkipped + " 项";
                if (failKeys.Length > 0) summary += "；问题项：" + failKeys.ToString().Trim();
                bool fReadOk = readOk;
                Dictionary<string, string> fFresh = fresh;
                string fSummary = summary;
                string fDetails = string.Join("；", results.ToArray());
                PostUi(delegate
                {
                    if (fReadOk && fFresh != null) ApplyLiveValuesOnly(fFresh);
                    autoReapplyRunning = false;
                    autoReapplySummary = fSummary;
                    SetCfgBusy(false);
                    SetCfgStatus(fSummary, failCount > 0 || !fReadOk);
                    AppendLog("自动补写：" + fSummary);
                    if (fDetails.Length > 0) AppendLog("自动补写明细：" + fDetails);
                    UpdateConfigDetail();
                    RefreshAutoReapplyDialogIfOpen();
                    if (manual)
                        MessageBox.Show(fSummary + (fDetails.Length > 0 ? "\r\n\r\n" + fDetails : ""), "自动补写结果",
                            MessageBoxButtons.OK, failCount > 0 || !fReadOk ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
                });
            });
        }

        void OpenAutoReapplyDialog()
        {
            if (autoReapplyDialog != null && !autoReapplyDialog.IsDisposed)
            {
                autoReapplyDialog.Activate();
                autoReapplyDialog.RefreshFromOwner();
                return;
            }
            autoReapplyDialog = new AutoReapplyForm(this);
            autoReapplyDialog.FormClosed += delegate { autoReapplyDialog = null; };
            autoReapplyDialog.Show(this);
            autoReapplyDialog.RefreshFromOwner();
        }

        void RefreshAutoReapplyDialogIfOpen()
        {
            if (autoReapplyDialog != null && !autoReapplyDialog.IsDisposed)
            {
                try { autoReapplyDialog.RefreshFromOwner(); } catch { }
            }
        }

        internal string ExerciseAutoReapplyForTest()
        {
            string path = AutoReapplyFilePath;
            bool hadFile = File.Exists(path);
            byte[] oldBytes = hadFile ? File.ReadAllBytes(path) : null;
            string testKey = "FEATURE_CamViewerServiceEnabled";
            ConfigItem it;
            if (!cfgByKey.TryGetValue(testKey, out it)) throw new Exception("自动补写测试找不到开关");
            string oldState = it.CurrentVal ?? "";
            string oldLoadedVal = autoReapplyLoaded ? "1" : "0";
            try
            {
                if (!AutoReapplyValueEqual(it, "true", "TRUE")) throw new Exception("布尔值比较失败");
                if (AutoReapplyValueEqual(it, "false", "true")) throw new Exception("布尔值比较误判");
                autoReapplyEntries.Clear();
                autoReapplyEnabled = true;
                AutoReapplyEntry e = new AutoReapplyEntry();
                e.Key = testKey;
                e.Value = "true";
                e.Updated = "2026-01-01 00:00:00";
                autoReapplyEntries.Add(e);
                autoReapplyLoaded = true;
                SaveAutoReapplyStore();
                autoReapplyEntries.Clear();
                autoReapplyLoaded = false;
                LoadAutoReapplyStore();
                if (autoReapplyEntries.Count != 1 || autoReapplyEntries[0].Key != testKey || autoReapplyEntries[0].Value != "true")
                    throw new Exception("自动补写清单保存/读取失败");
                if (!autoReapplyEnabled) throw new Exception("自动补写启用状态保存失败");
                autoReapplySummary = "测试：1 项待补写（等待通道）";
                OpenAutoReapplyDialog();
                Application.DoEvents();
                Thread.Sleep(150);
                Application.DoEvents();
                if (autoReapplyDialog != null && !autoReapplyDialog.IsDisposed)
                {
                    Bitmap bmp = new Bitmap(autoReapplyDialog.Width, autoReapplyDialog.Height);
                    autoReapplyDialog.DrawToBitmap(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height));
                    string shot = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "rootssh_uitest_auto.png");
                    bmp.Save(shot, System.Drawing.Imaging.ImageFormat.Png);
                    bmp.Dispose();
                    autoReapplyDialog.Close();
                    Application.DoEvents();
                }
                return "auto=OK rows=1";
            }
            finally
            {
                autoReapplyEntries.Clear();
                autoReapplyEnabled = true;
                autoReapplyLoaded = false;
                try
                {
                    if (hadFile) File.WriteAllBytes(path, oldBytes);
                    else if (File.Exists(path)) File.Delete(path);
                }
                catch { }
                LoadAutoReapplyStore();
                autoReapplySummary = "自动补写尚未执行";
                it.CurrentVal = oldState;
                if (autoReapplyDialog != null && !autoReapplyDialog.IsDisposed)
                {
                    try { autoReapplyDialog.Close(); } catch { }
                }
                UpdateConfigDetail();
            }
        }
    }

    public class AutoReapplyForm : Form
    {
        MainForm owner;
        Label lblTop = new Label();
        CheckBox chkEnabled = new CheckBox();
        Label lblSummary = new Label();
        ListView lvEntries = new ListView();
        Button btnRun = new Button();
        Button btnRemove = new Button();
        Button btnClear = new Button();
        Button btnClose = new Button();
        bool loadingUi = false;

        public AutoReapplyForm(MainForm ownerForm)
        {
            owner = ownerForm;
            Text = "自动补写清单（重连或重启后自动写回）";
            AutoScaleMode = AutoScaleMode.None;
            Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            BackColor = Color.FromArgb(24, 26, 32);
            ForeColor = Color.FromArgb(235, 238, 245);
            ClientSize = new Size(760, 500);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;

            lblTop.Text = "每次车机 SSH 重新连上并读取完配置后，软件会检查下面这些项：值和补写值不一致就自动用 sdv 写回，并回读确认。\r\n只处理可改项，只读/锁定项会被跳过；重启或 OTA 后被车机恢复的开关适合放这里。";
            lblTop.Location = new Point(12, 10);
            lblTop.Size = new Size(736, 42);
            lblTop.ForeColor = Color.FromArgb(180, 192, 212);
            Controls.Add(lblTop);

            chkEnabled.Text = "启用自动补写（取消勾选＝暂停，不会删除清单）";
            chkEnabled.AutoSize = false;
            chkEnabled.Location = new Point(12, 58);
            chkEnabled.Size = new Size(500, 24);
            chkEnabled.ForeColor = Color.FromArgb(130, 220, 170);
            chkEnabled.CheckedChanged += delegate
            {
                if (loadingUi) return;
                owner.SetAutoReapplyEnabled(chkEnabled.Checked);
            };
            Controls.Add(chkEnabled);

            lblSummary.Location = new Point(12, 88);
            lblSummary.Size = new Size(736, 20);
            lblSummary.ForeColor = Color.FromArgb(255, 200, 120);
            lblSummary.AutoEllipsis = true;
            lblSummary.Text = "自动补写尚未执行";
            Controls.Add(lblSummary);

            lvEntries.Location = new Point(12, 114);
            lvEntries.Size = new Size(736, 320);
            lvEntries.View = View.Details;
            lvEntries.FullRowSelect = true;
            lvEntries.MultiSelect = false;
            lvEntries.HideSelection = false;
            lvEntries.HeaderStyle = ColumnHeaderStyle.Nonclickable;
            lvEntries.BackColor = Color.FromArgb(30, 33, 41);
            lvEntries.ForeColor = Color.FromArgb(220, 226, 240);
            lvEntries.BorderStyle = BorderStyle.FixedSingle;
            lvEntries.Columns.Add("原始键名", 240);
            lvEntries.Columns.Add("补写值", 88);
            lvEntries.Columns.Add("当前值", 80);
            lvEntries.Columns.Add("状态", 120);
            lvEntries.Columns.Add("说明", 188);
            Controls.Add(lvEntries);

            MakeDlgButton(btnRun, "立即补写", 12, 448, 116, 34);
            btnRun.BackColor = Color.FromArgb(36, 130, 78);
            btnRun.ForeColor = Color.White;
            btnRun.Click += delegate { owner.RunAutoReapplyNow(); RefreshFromOwner(); };
            Controls.Add(btnRun);

            MakeDlgButton(btnRemove, "删除选中", 136, 448, 108, 34);
            btnRemove.Click += delegate
            {
                if (lvEntries.SelectedItems.Count == 0) return;
                string key = lvEntries.SelectedItems[0].Tag as string;
                if (string.IsNullOrEmpty(key)) return;
                owner.RemoveAutoReapplyEntry(key);
                RefreshFromOwner();
            };
            Controls.Add(btnRemove);

            MakeDlgButton(btnClear, "清空清单", 252, 448, 104, 34);
            btnClear.Click += delegate
            {
                if (MessageBox.Show(this, "确定清空自动补写清单吗？清空后重连不会再自动写回这些项。", "清空清单", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                    return;
                owner.ClearAutoReapplyAll();
                RefreshFromOwner();
            };
            Controls.Add(btnClear);

            MakeDlgButton(btnClose, "关闭", 648, 448, 100, 34);
            btnClose.Click += delegate { Close(); };
            Controls.Add(btnClose);

            float s = SectorCheckForm.GetDialogDpiScale();
            if (Math.Abs(s - 1f) >= 0.01f)
            {
                SectorCheckForm.ScaleDialogTree(this, s);
                ClientSize = new Size((int)Math.Round(ClientSize.Width * s), (int)Math.Round(ClientSize.Height * s));
                foreach (ColumnHeader ch in lvEntries.Columns) ch.Width = (int)Math.Round(ch.Width * s);
            }
            RefreshFromOwner();
        }

        void MakeDlgButton(Button b, string text, int x, int y, int w, int h)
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

        public void RefreshFromOwner()
        {
            if (owner == null || IsDisposed) return;
            loadingUi = true;
            try { chkEnabled.Checked = owner.IsAutoReapplyEnabled(); }
            finally { loadingUi = false; }
            bool running = owner.IsAutoReapplyRunning();
            chkEnabled.Enabled = !running;
            btnRun.Text = running ? "正在补写…" : "立即补写";
            btnRun.Enabled = !running && owner.IsAutoReapplyChannelReady();
            btnRun.BackColor = btnRun.Enabled ? Color.FromArgb(36, 130, 78) : Color.FromArgb(48, 60, 56);
            btnRun.ForeColor = btnRun.Enabled ? Color.White : Color.FromArgb(130, 150, 140);
            List<AutoReapplyRowInfo> rows = owner.BuildAutoReapplyRows();
            string selectedKey = "";
            if (lvEntries.SelectedItems.Count > 0) selectedKey = lvEntries.SelectedItems[0].Tag as string;
            lvEntries.BeginUpdate();
            try
            {
                lvEntries.Items.Clear();
                int selectIndex = -1;
                for (int i = 0; i < rows.Count; i++)
                {
                    AutoReapplyRowInfo r = rows[i];
                    ListViewItem li = new ListViewItem(r.Key);
                    li.SubItems.Add(r.Value);
                    li.SubItems.Add(r.Current);
                    li.SubItems.Add(r.Status);
                    li.SubItems.Add(r.Description);
                    li.Tag = r.Key;
                    if (r.Status.IndexOf("失败", StringComparison.Ordinal) >= 0 || r.Status.IndexOf("只读", StringComparison.Ordinal) >= 0)
                        li.ForeColor = Color.FromArgb(255, 150, 130);
                    else if (r.Status.IndexOf("不一致", StringComparison.Ordinal) >= 0)
                        li.ForeColor = Color.FromArgb(255, 205, 130);
                    else if (r.Status == "已一致")
                        li.ForeColor = Color.FromArgb(150, 230, 175);
                    lvEntries.Items.Add(li);
                    if (r.Key == selectedKey) selectIndex = i;
                }
                if (selectIndex >= 0)
                {
                    lvEntries.Items[selectIndex].Selected = true;
                    lvEntries.Items[selectIndex].EnsureVisible();
                }
            }
            finally { lvEntries.EndUpdate(); }
            lblSummary.Text = owner.GetAutoReapplySummary();
            chkEnabled.ForeColor = owner.IsAutoReapplyEnabled() ? Color.FromArgb(130, 220, 170) : Color.FromArgb(255, 190, 120);
            btnRemove.Enabled = !running && rows.Count > 0;
            btnClear.Enabled = !running && rows.Count > 0;
        }
    }
}