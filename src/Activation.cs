using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Management;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace RootSSHCarPlay
{
    public static class ActivationConfig
    {
        // Cloudflare Pages 核销接口（国内实测可直连）
        public const string Endpoint = "https://trs-activate.pages.dev/activate";
        public const string CheckEndpoint = "https://trs-activate.pages.dev/check";
        public const string CardAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    }

    public class ActivationResult
    {
        public bool Ok = false;
        public string Code = "";
        public string Message = "";
        public bool NetworkError = false;
        public string ActivatedAt = "";
    }

    public static class LicenseStore
    {
        static readonly object gate = new object();
        static string cachedMachine = null;
        internal static string RootOverride = null;

        public static string RootDir
        {
            get
            {
                if (!string.IsNullOrEmpty(RootOverride)) return RootOverride;
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OneClickRootSSH");
            }
        }

        public static string LicensePath { get { return Path.Combine(RootDir, "license.dat"); } }

        public static string GetMachineCode()
        {
            lock (gate)
            {
                if (!string.IsNullOrEmpty(cachedMachine)) return cachedMachine;
                string mg = "";
                string uuid = "";
                string vol = "";
                try
                {
                    using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography"))
                    {
                        if (k != null)
                        {
                            object v = k.GetValue("MachineGuid");
                            if (v != null) mg = Convert.ToString(v);
                        }
                    }
                }
                catch { }
                try
                {
                    using (ManagementObjectSearcher s = new ManagementObjectSearcher("SELECT UUID FROM Win32_ComputerSystemProduct"))
                    {
                        foreach (ManagementObject mo in s.Get())
                        {
                            uuid = Convert.ToString(mo["UUID"]);
                            break;
                        }
                    }
                }
                catch { }
                try
                {
                    string sysDrive = Path.GetPathRoot(Environment.SystemDirectory);
                    if (!string.IsNullOrEmpty(sysDrive))
                    {
                        string dev = sysDrive.TrimEnd('\\').Replace("'", "");
                        using (ManagementObjectSearcher s = new ManagementObjectSearcher("SELECT VolumeSerialNumber FROM Win32_LogicalDisk WHERE DeviceID='" + dev + "'"))
                        {
                            foreach (ManagementObject mo in s.Get())
                            {
                                vol = Convert.ToString(mo["VolumeSerialNumber"]);
                                break;
                            }
                        }
                    }
                }
                catch { }
                string raw = "MG=" + mg + "|UUID=" + (uuid ?? "") + "|VOL=" + (vol ?? "");
                if (string.IsNullOrEmpty(mg) && string.IsNullOrEmpty(uuid) && string.IsNullOrEmpty(vol))
                    raw = "FALLBACK=" + Environment.MachineName + "|" + Environment.UserName;
                byte[] hash;
                using (SHA256 sha = SHA256.Create()) hash = sha.ComputeHash(Encoding.UTF8.GetBytes(raw));
                StringBuilder sb = new StringBuilder();
                for (int i = 0; i < 8; i++) sb.Append(hash[i].ToString("X2"));
                string hex = sb.ToString();
                cachedMachine = hex.Substring(0, 4) + "-" + hex.Substring(4, 4) + "-" + hex.Substring(8, 4) + "-" + hex.Substring(12, 4);
                return cachedMachine;
            }
        }

        static string Sign(string machine, string card, string activated)
        {
            string keyMaterial = "OneClickRootSSH-License-v1|" + machine;
            byte[] key;
            using (SHA256 sha = SHA256.Create()) key = sha.ComputeHash(Encoding.UTF8.GetBytes(keyMaterial));
            using (HMACSHA256 h = new HMACSHA256(key))
            {
                byte[] mac = h.ComputeHash(Encoding.UTF8.GetBytes(machine + "|" + card + "|" + activated));
                StringBuilder sb = new StringBuilder();
                for (int i = 0; i < mac.Length; i++) sb.Append(mac[i].ToString("X2"));
                return sb.ToString();
            }
        }

        static bool FixedEquals(string a, string b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            int diff = 0;
            for (int i = 0; i < a.Length; i++) diff |= a[i] ^ b[i];
            return diff == 0;
        }

        public static bool SaveLocalLicense(string card)
        {
            return SaveLocalLicense(card, DateTime.UtcNow.ToString("o"));
        }

        public static bool SaveLocalLicense(string card, string activatedAt)
        {
            try
            {
                string machine = GetMachineCode();
                if (string.IsNullOrEmpty(activatedAt)) activatedAt = DateTime.UtcNow.ToString("o");
                string sig = Sign(machine, card, activatedAt);
                Directory.CreateDirectory(RootDir);
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("TRSLIC1");
                sb.AppendLine("machine=" + machine);
                sb.AppendLine("card=" + card);
                sb.AppendLine("activated=" + activatedAt);
                sb.AppendLine("sig=" + sig);
                File.WriteAllText(LicensePath, sb.ToString(), new UTF8Encoding(false));
                return true;
            }
            catch { return false; }
        }

        public static bool TryReadLocal(out string card, out string activatedAt)
        {
            card = "";
            activatedAt = "";
            try
            {
                if (!File.Exists(LicensePath)) return false;
                string[] lines = File.ReadAllLines(LicensePath, Encoding.UTF8);
                if (lines.Length < 5 || lines[0].Trim() != "TRSLIC1") return false;
                Dictionary<string, string> kv = new Dictionary<string, string>();
                for (int i = 1; i < lines.Length; i++)
                {
                    string line = lines[i];
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    kv[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
                }
                string machine, lcard, activated, sig;
                if (!kv.TryGetValue("machine", out machine) || !kv.TryGetValue("card", out lcard) ||
                    !kv.TryGetValue("activated", out activated) || !kv.TryGetValue("sig", out sig)) return false;
                if (string.IsNullOrEmpty(lcard) || !lcard.StartsWith("TRS-", StringComparison.Ordinal)) return false;
                string local = GetMachineCode();
                if (!string.Equals(machine, local, StringComparison.OrdinalIgnoreCase)) return false;
                string expected = Sign(local, lcard, activated);
                if (!FixedEquals(sig.ToUpperInvariant(), expected.ToUpperInvariant())) return false;
                card = lcard;
                activatedAt = activated;
                return true;
            }
            catch { return false; }
        }

        public static bool IsLocallyActivated()
        {
            string card, activated;
            return TryReadLocal(out card, out activated);
        }

        public static void ClearLocalLicense()
        {
            try { if (File.Exists(LicensePath)) File.Delete(LicensePath); } catch { }
        }

        public static string SelfTest()
        {
            string old = RootOverride;
            string tmp = Path.Combine(Path.GetTempPath(), "trs_lic_test_" + Guid.NewGuid().ToString("N"));
            try
            {
                RootOverride = tmp;
                bool before = !IsLocallyActivated();
                bool saved = SaveLocalLicense("TRS-AAAA-BBBB-CCCC-DDDD", "2026-12-20T00:00:00Z");
                bool after = IsLocallyActivated();
                bool tamperRejected = false;
                if (after && File.Exists(LicensePath))
                {
                    string txt = File.ReadAllText(LicensePath, Encoding.UTF8);
                    string mc = GetMachineCode();
                    string fake = mc == "0000-0000-0000-0000" ? "1111-1111-1111-1111" : "0000-0000-0000-0000";
                    File.WriteAllText(LicensePath, txt.Replace(mc, fake), new UTF8Encoding(false));
                    tamperRejected = !IsLocallyActivated();
                }
                bool ok = before && saved && after && tamperRejected;
                return "ok=" + ok + " before=" + before + " saved=" + saved + " after=" + after + " tamper_rejected=" + tamperRejected;
            }
            catch (Exception ex)
            {
                return "ok=False error=" + ex.Message;
            }
            finally
            {
                RootOverride = old;
                try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch { }
            }
        }
    }

    public static class ActivationClient
    {
        public static string NormalizeCardInput(string raw, out string error)
        {
            error = "";
            string s = (raw ?? "").ToUpperInvariant();
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if ((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')) sb.Append(c);
            }
            string t = sb.ToString();
            if (t.StartsWith("TRS", StringComparison.Ordinal)) t = t.Substring(3);
            if (t.Length != 16)
            {
                error = "卡密格式不对，应该是 TRS-XXXX-XXXX-XXXX-XXXX";
                return "";
            }
            for (int i = 0; i < t.Length; i++)
            {
                if (ActivationConfig.CardAlphabet.IndexOf(t[i]) < 0)
                {
                    error = "卡密里有不认识的字符，请核对后重新输入";
                    return "";
                }
            }
            return "TRS-" + t.Substring(0, 4) + "-" + t.Substring(4, 4) + "-" + t.Substring(8, 4) + "-" + t.Substring(12, 4);
        }

        public static ActivationResult VerifyOnline(string card, string endpoint)
        {
            if (string.IsNullOrEmpty(endpoint)) endpoint = ActivationConfig.Endpoint;
            return PostCard(endpoint, card);
        }

        public static ActivationResult VerifyBoundOnline(string card, string endpoint)
        {
            if (string.IsNullOrEmpty(endpoint)) endpoint = ActivationConfig.CheckEndpoint;
            return PostCard(endpoint, card);
        }

        static ActivationResult PostCard(string endpoint, string card)
        {
            ActivationResult res = new ActivationResult();
            try
            {
                try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch { }
                string machine = LicenseStore.GetMachineCode();
                JavaScriptSerializer ser = new JavaScriptSerializer();
                Dictionary<string, string> payload = new Dictionary<string, string>();
                payload["card"] = card;
                payload["machine"] = machine.Replace("-", "");
                byte[] body = Encoding.UTF8.GetBytes(ser.Serialize(payload));

                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(endpoint);
                req.Method = "POST";
                req.ContentType = "application/json; charset=utf-8";
                req.Accept = "application/json";
                req.UserAgent = "OneClickRootSSH/1.0";
                req.Timeout = 15000;
                req.ReadWriteTimeout = 15000;
                req.KeepAlive = false;
                req.ContentLength = body.Length;
                using (Stream s = req.GetRequestStream()) s.Write(body, 0, body.Length);

                string responseText = "";
                HttpStatusCode status = HttpStatusCode.OK;
                try
                {
                    using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                    using (Stream rs = resp.GetResponseStream())
                    using (StreamReader sr = new StreamReader(rs, Encoding.UTF8))
                    {
                        status = resp.StatusCode;
                        responseText = sr.ReadToEnd();
                    }
                }
                catch (WebException wex)
                {
                    HttpWebResponse eresp = wex.Response as HttpWebResponse;
                    if (eresp != null)
                    {
                        using (eresp)
                        using (Stream ers = eresp.GetResponseStream())
                        using (StreamReader esr = new StreamReader(ers, Encoding.UTF8))
                        {
                            status = eresp.StatusCode;
                            responseText = esr.ReadToEnd();
                        }
                    }
                    else throw;
                }

                Dictionary<string, object> obj = null;
                try { obj = ser.DeserializeObject(responseText) as Dictionary<string, object>; } catch { }
                if (obj == null)
                {
                    res.Ok = false;
                    res.Code = "BAD_RESPONSE";
                    res.Message = "验证服务返回异常（HTTP " + (int)status + "），请稍后重试";
                    return res;
                }
                object v;
                if (obj.TryGetValue("ok", out v) && v is bool) res.Ok = (bool)v;
                if (obj.TryGetValue("code", out v) && v != null) res.Code = Convert.ToString(v);
                if (obj.TryGetValue("message", out v) && v != null) res.Message = Convert.ToString(v);
                if (obj.TryGetValue("activatedAt", out v) && v != null) res.ActivatedAt = Convert.ToString(v);
                if (string.IsNullOrEmpty(res.Message)) res.Message = res.Ok ? "验证成功" : "验证失败";
                return res;
            }
            catch
            {
                res.Ok = false;
                res.Code = "NETWORK";
                res.NetworkError = true;
                res.Message = "连接验证服务器失败，请检查网络后重试";
                return res;
            }
        }
    }

    public class ActivationForm : Form
    {
        readonly string endpoint;
        readonly bool persistLicense;
        readonly float s;
        TextBox txtCard;
        Button btnVerify;
        Button btnExit;
        Label lblStatus;
        Label lblMachine;
        System.Windows.Forms.Timer doneTimer;
        bool busy = false;
        bool resultHandled = false;

        public string TestStatus = "";
        public string TestCode = "";
        public bool TestOk = false;
        public bool TestNetworkError = false;
        public event Action ResultReady;

        public ActivationForm() : this(null, null, true) { }

        public ActivationForm(string endpointOverride, string initialCard, bool persist)
        {
            endpoint = string.IsNullOrEmpty(endpointOverride) ? ActivationConfig.Endpoint : endpointOverride;
            persistLicense = persist;
            s = GetDpiScale();
            AutoScaleMode = AutoScaleMode.None;
            Text = "RootSSHCarPlay";
            try { Icon appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); if (appIcon != null) this.Icon = appIcon; } catch { }
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = true;
            ClientSize = new Size(Px(480), Px(350));
            Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            BackColor = Color.FromArgb(24, 26, 32);
            ForeColor = Color.FromArgb(235, 238, 245);

            Label title = new Label();
            title.Text = "卡密验证";
            title.Font = new Font("Microsoft YaHei UI", 17F, FontStyle.Bold);
            title.AutoSize = false;
            title.Location = new Point(Px(26), Px(20));
            title.Size = new Size(Px(428), Px(36));
            Controls.Add(title);

            Label sub = new Label();
            sub.Text = "请输入卡密。首次验证会绑定当前电脑，同一张卡密换电脑会失效。";
            sub.ForeColor = Color.FromArgb(160, 170, 188);
            sub.AutoSize = false;
            sub.Location = new Point(Px(28), Px(64));
            sub.Size = new Size(Px(424), Px(42));
            Controls.Add(sub);

            Label lblCard = new Label();
            lblCard.Text = "卡密";
            lblCard.ForeColor = Color.FromArgb(180, 190, 208);
            lblCard.AutoSize = false;
            lblCard.Location = new Point(Px(28), Px(112));
            lblCard.Size = new Size(Px(100), Px(22));
            Controls.Add(lblCard);

            txtCard = new TextBox();
            txtCard.Location = new Point(Px(28), Px(136));
            txtCard.Size = new Size(Px(424), Px(38));
            txtCard.Font = new Font("Consolas", 13F, FontStyle.Regular, GraphicsUnit.Point);
            txtCard.BackColor = Color.FromArgb(14, 16, 20);
            txtCard.ForeColor = Color.FromArgb(240, 244, 252);
            txtCard.BorderStyle = BorderStyle.FixedSingle;
            txtCard.MaxLength = 48;
            if (!string.IsNullOrEmpty(initialCard)) txtCard.Text = initialCard;
            txtCard.TextChanged += delegate
            {
                if (busy) return;
                if (lblStatus.Text != "" && lblStatus.Text != " " && txtCard.Focused)
                {
                    lblStatus.Text = " ";
                    lblStatus.ForeColor = Color.FromArgb(160, 170, 188);
                }
            };
            txtCard.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;
                    StartVerify();
                }
            };
            Controls.Add(txtCard);

            Label hint = new Label();
            hint.Text = "格式：TRS-XXXX-XXXX-XXXX-XXXX，空格和横线会自动去掉";
            hint.ForeColor = Color.FromArgb(130, 141, 162);
            hint.Font = new Font("Microsoft YaHei UI", 8F, FontStyle.Regular, GraphicsUnit.Point);
            hint.AutoSize = false;
            hint.Location = new Point(Px(28), Px(180));
            hint.Size = new Size(Px(424), Px(20));
            Controls.Add(hint);

            lblStatus = new Label();
            lblStatus.Text = "请先验证卡密再进入";
            lblStatus.ForeColor = Color.FromArgb(160, 170, 188);
            lblStatus.Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Regular, GraphicsUnit.Point);
            lblStatus.AutoSize = false;
            lblStatus.Location = new Point(Px(28), Px(208));
            lblStatus.Size = new Size(Px(424), Px(46));
            Controls.Add(lblStatus);

            btnVerify = MakeButton("验证并进入", Color.FromArgb(36, 130, 78), Color.FromArgb(62, 176, 112));
            btnVerify.Location = new Point(Px(28), Px(260));
            btnVerify.Size = new Size(Px(210), Px(40));
            btnVerify.Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold);
            btnVerify.Click += delegate { StartVerify(); };
            Controls.Add(btnVerify);

            btnExit = MakeButton("退出", Color.FromArgb(42, 46, 58), Color.FromArgb(70, 78, 95));
            btnExit.Location = new Point(Px(252), Px(260));
            btnExit.Size = new Size(Px(100), Px(40));
            btnExit.Click += delegate { Close(); };
            Controls.Add(btnExit);

            lblMachine = new Label();
            lblMachine.Text = "本机识别码：" + LicenseStore.GetMachineCode();
            lblMachine.ForeColor = Color.FromArgb(110, 121, 143);
            lblMachine.Font = new Font("Microsoft YaHei UI", 8F, FontStyle.Regular, GraphicsUnit.Point);
            lblMachine.AutoSize = false;
            lblMachine.Location = new Point(Px(28), Px(314));
            lblMachine.Size = new Size(Px(424), Px(20));
            Controls.Add(lblMachine);

            AcceptButton = btnVerify;
            doneTimer = new System.Windows.Forms.Timer();
            doneTimer.Interval = 420;
            doneTimer.Tick += delegate
            {
                doneTimer.Stop();
                DialogResult = DialogResult.OK;
                Close();
            };
        }

        float GetDpiScale()
        {
            try
            {
                using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) return g.DpiX / 96f;
            }
            catch { return 1f; }
        }

        int Px(int v) { return (int)Math.Round(v * s); }

        Button MakeButton(string text, Color back, Color border)
        {
            Button b = new Button();
            b.Text = text;
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 1;
            b.FlatAppearance.BorderColor = border;
            b.BackColor = back;
            b.ForeColor = Color.White;
            b.Cursor = Cursors.Hand;
            b.UseVisualStyleBackColor = false;
            return b;
        }

        public void SetCardForTest(string card) { txtCard.Text = card; }

        public void SubmitForTest() { StartVerify(); }

        void StartVerify()
        {
            if (busy) return;
            string err;
            string card = ActivationClient.NormalizeCardInput(txtCard.Text, out err);
            if (string.IsNullOrEmpty(card))
            {
                lblStatus.ForeColor = Color.FromArgb(255, 130, 130);
                lblStatus.Text = err;
                txtCard.Focus();
                txtCard.SelectAll();
                return;
            }
            txtCard.Text = card;
            txtCard.SelectionStart = txtCard.Text.Length;
            txtCard.SelectionLength = 0;
            busy = true;
            resultHandled = false;
            btnVerify.Text = "正在验证...";
            lblStatus.ForeColor = Color.FromArgb(255, 200, 110);
            lblStatus.Text = "正在联网验证卡密，请稍等...";
            Application.DoEvents();
            string ep = endpoint;
            Task.Run(delegate
            {
                ActivationResult r = ActivationClient.VerifyOnline(card, ep);
                try
                {
                    if (!IsDisposed && !Disposing)
                    {
                        BeginInvoke(new Action(delegate { OnVerifyDone(r, card); }));
                    }
                }
                catch { }
            });
        }

        void OnVerifyDone(ActivationResult r, string card)
        {
            if (resultHandled) return;
            resultHandled = true;
            busy = false;
            TestOk = r.Ok;
            TestCode = r.Code;
            TestStatus = r.Message;
            TestNetworkError = r.NetworkError;
            if (r.Ok)
            {
                busy = true;
                if (persistLicense) LicenseStore.SaveLocalLicense(card, r.ActivatedAt);
                lblStatus.ForeColor = Color.FromArgb(90, 215, 130);
                lblStatus.Text = (r.Code == "ALREADY_THIS_PC" ? "此电脑已激活，正在进入..." : "激活成功，正在进入...");
                btnVerify.Text = "验证通过";
                try { if (ResultReady != null) ResultReady(); } catch { }
                if (persistLicense) doneTimer.Start();
                else
                {
                    DialogResult = DialogResult.OK;
                    System.Windows.Forms.Timer closeT = new System.Windows.Forms.Timer();
                    closeT.Interval = 450;
                    closeT.Tick += delegate { closeT.Stop(); closeT.Dispose(); if (!IsDisposed) Close(); };
                    closeT.Start();
                }
            }
            else
            {
                busy = false;
                btnVerify.Text = "验证并进入";
                lblStatus.ForeColor = Color.FromArgb(255, 125, 125);
                lblStatus.Text = string.IsNullOrEmpty(r.Message) ? "验证失败，请重试" : r.Message;
                txtCard.Focus();
                txtCard.SelectAll();
                try { if (ResultReady != null) ResultReady(); } catch { }
            }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            try { doneTimer.Stop(); doneTimer.Dispose(); } catch { }
            base.OnFormClosed(e);
        }
    }

    public class StartupCheckForm : Form
    {
        readonly string endpoint;
        readonly string card;
        readonly float s;
        Label lblStatus;
        Label lblFoot;
        Button btnRetry;
        Button btnExit;
        System.Windows.Forms.Timer closeTimer;
        bool busy = false;
        bool resultHandled = false;

        public bool NeedReenter = false;
        public string TestStatus = "";
        public string TestCode = "";
        public bool TestOk = false;
        public bool TestNetworkError = false;
        public event Action ResultReady;

        public StartupCheckForm() : this(null, null) { }

        public StartupCheckForm(string endpointOverride, string cardOverride)
        {
            endpoint = string.IsNullOrEmpty(endpointOverride) ? ActivationConfig.CheckEndpoint : endpointOverride;
            card = cardOverride ?? "";
            s = GetDpiScale();
            AutoScaleMode = AutoScaleMode.None;
            Text = "RootSSHCarPlay";
            try { Icon appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); if (appIcon != null) this.Icon = appIcon; } catch { }
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = true;
            ClientSize = new Size(Px(480), Px(248));
            Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            BackColor = Color.FromArgb(24, 26, 32);
            ForeColor = Color.FromArgb(235, 238, 245);

            Label title = new Label();
            title.Text = "联网核对激活状态";
            title.Font = new Font("Microsoft YaHei UI", 15F, FontStyle.Bold);
            title.AutoSize = false;
            title.Location = new Point(Px(26), Px(20));
            title.Size = new Size(Px(428), Px(34));
            Controls.Add(title);

            Label sub = new Label();
            sub.Text = "每次启动都要联网确认卡密仍绑定在本机，断网无法进入。";
            sub.ForeColor = Color.FromArgb(160, 170, 188);
            sub.AutoSize = false;
            sub.Location = new Point(Px(28), Px(62));
            sub.Size = new Size(Px(424), Px(24));
            Controls.Add(sub);

            lblStatus = new Label();
            lblStatus.Text = "正在联网核对激活状态，请稍等...";
            lblStatus.ForeColor = Color.FromArgb(255, 200, 110);
            lblStatus.Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold);
            lblStatus.AutoSize = false;
            lblStatus.Location = new Point(Px(28), Px(102));
            lblStatus.Size = new Size(Px(424), Px(48));
            Controls.Add(lblStatus);

            string tail = card.Length >= 4 ? card.Substring(card.Length - 4) : "----";
            lblFoot = new Label();
            lblFoot.Text = "卡密尾号：" + tail + "    本机识别码：" + LicenseStore.GetMachineCode();
            lblFoot.ForeColor = Color.FromArgb(110, 121, 143);
            lblFoot.Font = new Font("Microsoft YaHei UI", 8F, FontStyle.Regular, GraphicsUnit.Point);
            lblFoot.AutoSize = false;
            lblFoot.Location = new Point(Px(28), Px(158));
            lblFoot.Size = new Size(Px(424), Px(20));
            Controls.Add(lblFoot);

            btnRetry = MakeButton("重试", Color.FromArgb(36, 130, 78), Color.FromArgb(62, 176, 112));
            btnRetry.Location = new Point(Px(28), Px(188));
            btnRetry.Size = new Size(Px(140), Px(38));
            btnRetry.Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Bold);
            btnRetry.Visible = false;
            btnRetry.Click += delegate { StartCheck(); };
            Controls.Add(btnRetry);

            btnExit = MakeButton("退出", Color.FromArgb(42, 46, 58), Color.FromArgb(70, 78, 95));
            btnExit.Location = new Point(Px(28), Px(188));
            btnExit.Size = new Size(Px(100), Px(38));
            btnExit.Click += delegate { Close(); };
            Controls.Add(btnExit);

            closeTimer = new System.Windows.Forms.Timer();
            closeTimer.Interval = 320;
            closeTimer.Tick += delegate
            {
                closeTimer.Stop();
                DialogResult = NeedReenter ? DialogResult.Retry : DialogResult.OK;
                Close();
            };

            Shown += delegate { StartCheck(); };
        }

        float GetDpiScale()
        {
            try
            {
                using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) return g.DpiX / 96f;
            }
            catch { return 1f; }
        }

        int Px(int v) { return (int)Math.Round(v * s); }

        Button MakeButton(string text, Color back, Color border)
        {
            Button b = new Button();
            b.Text = text;
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 1;
            b.FlatAppearance.BorderColor = border;
            b.BackColor = back;
            b.ForeColor = Color.White;
            b.Cursor = Cursors.Hand;
            b.UseVisualStyleBackColor = false;
            return b;
        }

        void StartCheck()
        {
            if (busy) return;
            busy = true;
            resultHandled = false;
            btnRetry.Visible = false;
            btnExit.Left = Px(28);
            lblStatus.ForeColor = Color.FromArgb(255, 200, 110);
            lblStatus.Text = "正在联网核对激活状态，请稍等...";
            string ep = endpoint;
            string c = card;
            Task.Run(delegate
            {
                ActivationResult r = ActivationClient.VerifyBoundOnline(c, ep);
                try
                {
                    if (!IsDisposed && !Disposing)
                        BeginInvoke(new Action(delegate { OnCheckDone(r); }));
                }
                catch { }
            });
        }

        void OnCheckDone(ActivationResult r)
        {
            if (resultHandled) return;
            resultHandled = true;
            busy = false;
            TestOk = r.Ok;
            TestCode = r.Code;
            TestStatus = r.Message;
            TestNetworkError = r.NetworkError;
            if (r.Ok)
            {
                lblStatus.ForeColor = Color.FromArgb(90, 215, 130);
                lblStatus.Text = "联网核对通过，正在进入...";
                btnExit.Visible = false;
                try { if (ResultReady != null) ResultReady(); } catch { }
                closeTimer.Interval = 260;
                closeTimer.Start();
            }
            else if (r.NetworkError || r.Code == "SERVER_ERROR" || r.Code == "BAD_RESPONSE")
            {
                lblStatus.ForeColor = Color.FromArgb(255, 125, 125);
                lblStatus.Text = string.IsNullOrEmpty(r.Message) ? "无法连接验证服务器，请检查网络后重试" : r.Message;
                btnRetry.Visible = true;
                btnRetry.Left = Px(28);
                btnExit.Left = Px(178);
                try { if (ResultReady != null) ResultReady(); } catch { }
            }
            else
            {
                NeedReenter = true;
                lblStatus.ForeColor = Color.FromArgb(255, 125, 125);
                lblStatus.Text = string.IsNullOrEmpty(r.Message) ? "激活状态异常，请重新输入卡密" : r.Message;
                btnRetry.Visible = false;
                btnExit.Visible = false;
                try { if (ResultReady != null) ResultReady(); } catch { }
                closeTimer.Interval = 650;
                closeTimer.Start();
            }
        }

        public void CloseNowForTest() { if (!IsDisposed) Close(); }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            try { closeTimer.Stop(); closeTimer.Dispose(); } catch { }
            base.OnFormClosed(e);
        }
    }
}