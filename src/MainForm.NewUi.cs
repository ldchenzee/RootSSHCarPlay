using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace RootSSHCarPlay
{
    public partial class MainForm
    {
        // ===================== 新界面外壳（侧栏 + 顶栏 + 圆角卡片） =====================
        Panel uiSidebar = null;
        Panel uiTopBar = null;
        Panel uiContent = null;
        Label uiPageKicker = null;
        Label uiPageTitle = null;
        Label uiPageSub = null;
        UiCard uiSideAdminCard = null;
        Label uiSideAdminTitle = null;
        Label uiSideAdminDesc = null;
        Label uiSideVersion = null;
        Label uiSideChannel = null;
        UiCard uiStatusPill = null;
        Label uiStatusDot = null;
        Label uiStatusState = null;
        Label uiStatusNote = null;
        UiButton uiBtnMin = null;
        UiButton uiBtnMax = null;
        UiButton uiBtnClose = null;

        // 首页
        UiCard uiHomeTop = null;
        UiCard uiHomeMake = null;
        UiCard uiHomeMaint = null;
        UiCard uiHomeLog = null;
        UiCard uiHomeStatus = null;
        UiCard uiHomeSteps = null;
        UiCard[] uiMakeCards = new UiCard[3];
        UiCard uiMaintOld = null;
        UiCard uiMaintLvm = null;
        UiBadge[] uiMakeBadges = new UiBadge[3];
        Label[] uiMakeTitles = new Label[3];
        Label[] uiMakeDescs = new Label[3];
        UiBadge uiTopNetDot = null;
        UiBadge uiTopDiskDot = null;
        Label uiTopNetCaption = null;
        Label uiTopDiskCaption = null;
        Label uiTopService = null;
        Label uiHomeStateDot = null;
        Label uiHomeStateTitle = null;
        Label uiHomeStateSub = null;

        [DllImport("user32.dll")]
        static extern bool UiReleaseCapture();
        [DllImport("user32.dll")]
        static extern IntPtr UiSendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        Label UiLabel(string text, float size, FontStyle style, Color color, Color parentBg)
        {
            Label l = new Label();
            l.Text = text;
            l.AutoSize = false;
            l.ForeColor = color;
            l.BackColor = parentBg;
            l.Font = UiTheme.Font(size, style);
            l.UseMnemonic = false;
            return l;
        }

        Label UiMonoLabel(string text, float size, FontStyle style, Color color, Color parentBg)
        {
            Label l = new Label();
            l.Text = text;
            l.AutoSize = false;
            l.ForeColor = color;
            l.BackColor = parentBg;
            l.Font = UiTheme.Mono(size, style);
            l.UseMnemonic = false;
            return l;
        }

        UiCard UiMakeCard(Color fill, Color border, int radius)
        {
            UiCard c = new UiCard();
            c.Radius = radius;
            c.FillColor = fill;
            c.BorderColor = border;
            c.BackColor = UiTheme.Bg;
            return c;
        }

        void UiSetButton(Button b, string text, Color bg, Color fg, Color border, int radius)
        {
            UiButton ub = b as UiButton;
            b.Text = text;
            b.BackColor = bg;
            b.ForeColor = fg;
            b.FlatAppearance.BorderColor = border;
            if (ub != null)
            {
                ub.Radius = radius;
                ub.Active = false;
                ub.ActiveBackColor = Color.Empty;
                ub.ActiveBorderColor = Color.Empty;
                ub.Invalidate();
            }
        }

        void UiBindDrag(Control c)
        {
            if (c == null) return;
            c.MouseDown += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left)
                {
                    if (e.Clicks == 2) { ToggleMaximize(); return; }
                    UiReleaseCapture();
                    UiSendMessage(Handle, 0xA1, (IntPtr)2, IntPtr.Zero);
                }
            };
            c.MouseDoubleClick += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) ToggleMaximize();
            };
        }

        void ToggleMaximize()
        {
            if (WindowState == FormWindowState.Maximized) WindowState = FormWindowState.Normal;
            else
            {
                try { MaximizedBounds = Screen.FromControl(this).WorkingArea; } catch { }
                WindowState = FormWindowState.Maximized;
            }
            if (uiBtnMax != null) uiBtnMax.Text = WindowState == FormWindowState.Maximized ? "❐" : "□";
            ApplyResponsiveLayout();
        }

        void AddNewNavButton(Button b, string text, string num, string icon, int page)
        {
            if (b == null) return;
            UiButton ub = b as UiButton;
            b.Parent = null;
            b.Text = text;
            b.Font = UiTheme.Font(8.3f, FontStyle.Regular);
            b.BackColor = UiTheme.SideBg;
            b.ForeColor = Color.FromArgb(178, 198, 208);
            b.FlatAppearance.BorderColor = UiTheme.SideBg;
            b.Visible = true;
            if (ub != null)
            {
                ub.Radius = 10;
                ub.LeftAlign = true;
                ub.DrawBorder = true;
                ub.IconGlyph = icon;
                ub.RightNum = num;
                ub.ActiveBackColor = Color.FromArgb(13, 46, 36);
                ub.ActiveBorderColor = Color.FromArgb(31, 128, 90);
                ub.HoverBackColor = Color.FromArgb(11, 28, 36);
                ub.FlatAppearance.BorderSize = 1;
            }
            uiSidebar.Controls.Add(b);
            int pg = page;
            b.Click += delegate(object s, EventArgs e) { SwitchPage(pg); };
        }

        void BuildNewShell()
        {
            Controls.Clear();
            SuspendLayout();

            // ---------- 侧栏 ----------
            uiSidebar = new Panel();
            uiSidebar.BackColor = UiTheme.SideBg;
            uiSidebar.Name = "uiSidebar";
            Controls.Add(uiSidebar);

            UiLogoBox logo = new UiLogoBox();
            logo.Name = "uiLogo";
            uiSidebar.Controls.Add(logo);
            Label brand = UiLabel("RootSSHCarPlay", 9.8f, FontStyle.Bold, UiTheme.Text, UiTheme.SideBg);
            brand.Name = "uiBrand";
            uiSidebar.Controls.Add(brand);
            Label brandSub = UiLabel("车机工具合集", 7.5f, FontStyle.Regular, UiTheme.Dim, UiTheme.SideBg);
            brandSub.Name = "uiBrandSub";
            uiSidebar.Controls.Add(brandSub);
            Label sec = UiLabel("按顺序做", 7.5f, FontStyle.Bold, UiTheme.Dim, UiTheme.SideBg);
            sec.Name = "uiSideSection";
            uiSidebar.Controls.Add(sec);

            AddNewNavButton(btnNavLink, "做 U 盘 / 连车机", "01", "\uE88E", 0);
            AddNewNavButton(btnNavCfg, "改车机设置", "02", "\uE713", 1);
            AddNewNavButton(btnNavCmd, "高级命令", "03", "\uE756", 2);
            AddNewNavButton(btnNavFiles, "传文件", "04", "\uE8B7", 3);
            AddNewNavButton(btnNavAi, "AI 帮改", "05", "\uE945", 4);
            AddNewNavButton(btnNavCarPlay, "安装 CarPlay", "06", "\uE7F4", 5);

            uiSideAdminCard = UiMakeCard(Color.FromArgb(9, 26, 27), Color.FromArgb(25, 61, 56), 14);
            uiSideAdminCard.Name = "uiSideAdminCard";
            uiSidebar.Controls.Add(uiSideAdminCard);
            bool admin = IsAdminNow();
            uiSideAdminTitle = UiLabel(admin ? "● 管理员模式已启用" : "● 建议以管理员身份运行", 8.5f, FontStyle.Bold,
                admin ? UiTheme.Green : UiTheme.Orange, uiSideAdminCard.FillColor);
            uiSideAdminCard.Controls.Add(uiSideAdminTitle);
            uiSideAdminDesc = UiLabel(admin ? "写 U 盘、改车机都要管理员权限。杀毒拦截请加入信任区。" : "请关闭程序，右键选择「以管理员身份运行」。",
                6.9f, FontStyle.Regular, UiTheme.Muted, uiSideAdminCard.FillColor);
            uiSideAdminDesc.AutoEllipsis = false;
            uiSideAdminCard.Controls.Add(uiSideAdminDesc);
            uiSideVersion = UiLabel("v1.0.0  ·  已就绪", 7.2f, FontStyle.Regular, UiTheme.Dim, uiSideAdminCard.FillColor);
            uiSideAdminCard.Controls.Add(uiSideVersion);

            uiSideChannel = UiLabel("● 车机通道未连接", 7.8f, FontStyle.Regular, UiTheme.Dim, UiTheme.SideBg);
            uiSideChannel.Name = "uiSideChannel";
            uiSidebar.Controls.Add(uiSideChannel);

            // ---------- 顶栏 ----------
            uiTopBar = new Panel();
            uiTopBar.BackColor = UiTheme.Bg;
            uiTopBar.Name = "uiTopBar";
            Controls.Add(uiTopBar);
            UiBindDrag(uiTopBar);

            uiPageKicker = UiLabel("第 1 步 / 共 6 步", 6.8f, FontStyle.Bold, UiTheme.Green, UiTheme.Bg);
            uiPageKicker.Font = UiTheme.Mono(6.8f, FontStyle.Bold);
            uiPageKicker.Name = "uiPageKicker";
            uiTopBar.Controls.Add(uiPageKicker);
            uiPageTitle = UiLabel("做 U 盘 / 连车机", 14.5f, FontStyle.Bold, UiTheme.Text, UiTheme.Bg);
            uiPageTitle.Name = "uiPageTitle";
            uiTopBar.Controls.Add(uiPageTitle);
            uiPageSub = UiLabel("先按车机版本做 U 盘，插到车上就连上", 8.3f, FontStyle.Regular, UiTheme.Muted, UiTheme.Bg);
            uiPageSub.Name = "uiPageSub";
            uiTopBar.Controls.Add(uiPageSub);
            UiBindDrag(uiPageKicker);
            UiBindDrag(uiPageTitle);
            UiBindDrag(uiPageSub);

            uiStatusPill = UiMakeCard(Color.FromArgb(9, 25, 25), Color.FromArgb(27, 57, 55), 17);
            uiStatusPill.Name = "uiStatusPill";
            uiStatusPill.BackColor = UiTheme.Bg;
            uiTopBar.Controls.Add(uiStatusPill);
            uiStatusDot = UiLabel("●", 10f, FontStyle.Regular, UiTheme.Red, uiStatusPill.FillColor);
            uiStatusDot.Name = "uiStatusDot";
            uiStatusPill.Controls.Add(uiStatusDot);
            uiStatusState = UiLabel("车机离线", 8.6f, FontStyle.Bold, UiTheme.Red, uiStatusPill.FillColor);
            uiStatusState.Name = "uiStatusState";
            uiStatusPill.Controls.Add(uiStatusState);
            uiStatusNote = UiLabel("连上车机后可操作", 7f, FontStyle.Regular, UiTheme.Muted, uiStatusPill.FillColor);
            uiStatusNote.Name = "uiStatusNote";
            uiStatusPill.Controls.Add(uiStatusNote);
            UiBindDrag(uiStatusPill);
            UiBindDrag(uiStatusState);

            uiBtnMin = new UiButton();
            uiBtnMin.Text = "—";
            uiBtnMin.Font = UiTheme.Mono(9f, FontStyle.Regular);
            uiBtnMin.BackColor = UiTheme.Bg;
            uiBtnMin.ForeColor = UiTheme.Muted;
            uiBtnMin.DrawBorder = false;
            uiBtnMin.Radius = 8;
            uiBtnMin.HoverBackColor = Color.FromArgb(17, 32, 40);
            uiBtnMin.Click += delegate { WindowState = FormWindowState.Minimized; };
            uiTopBar.Controls.Add(uiBtnMin);

            uiBtnMax = new UiButton();
            uiBtnMax.Text = "□";
            uiBtnMax.Font = UiTheme.Mono(9f, FontStyle.Regular);
            uiBtnMax.BackColor = UiTheme.Bg;
            uiBtnMax.ForeColor = UiTheme.Muted;
            uiBtnMax.DrawBorder = false;
            uiBtnMax.Radius = 8;
            uiBtnMax.HoverBackColor = Color.FromArgb(17, 32, 40);
            uiBtnMax.Click += delegate { ToggleMaximize(); };
            uiTopBar.Controls.Add(uiBtnMax);

            uiBtnClose = new UiButton();
            uiBtnClose.Text = "×";
            uiBtnClose.Font = UiTheme.Mono(11f, FontStyle.Regular);
            uiBtnClose.BackColor = UiTheme.Bg;
            uiBtnClose.ForeColor = UiTheme.Muted;
            uiBtnClose.DrawBorder = false;
            uiBtnClose.Radius = 8;
            uiBtnClose.HoverBackColor = Color.FromArgb(112, 36, 44);
            uiBtnClose.Click += delegate { Close(); };
            uiTopBar.Controls.Add(uiBtnClose);

            // ---------- 内容区 ----------
            uiContent = new Panel();
            uiContent.BackColor = UiTheme.Bg;
            uiContent.Name = "uiContent";
            Controls.Add(uiContent);

            Panel[] pages = new Panel[] { panelLink, panelConfig, panelCmd, panelFiles, panelAi, panelCarPlay };
            for (int i = 0; i < pages.Length; i++)
            {
                Panel p = pages[i];
                if (p == null) continue;
                p.Parent = null;
                p.BackColor = UiTheme.Bg;
                p.Visible = false;
                uiContent.Controls.Add(p);
            }
            if (panelCarStatus != null)
            {
                panelCarStatus.Parent = null;
                panelCarStatus.Visible = false;
            }
            ResumeLayout(false);
        }

        void BuildNewHomePage()
        {
            panelLink.Controls.Clear();
            panelLink.BackColor = UiTheme.Bg;
            panelLink.Padding = Padding.Empty;

            // 顶部状态条
            uiHomeTop = UiMakeCard(UiTheme.Panel, UiTheme.Line, 12);
            panelLink.Controls.Add(uiHomeTop);
            uiTopNetDot = new UiBadge();
            uiTopNetDot.Text = "";
            uiTopNetDot.Dot = true;
            uiTopNetDot.TextColor = UiTheme.Blue;
            uiTopNetDot.FillColor = Color.FromArgb(15, 30, 38);
            uiTopNetDot.BorderColor = Color.FromArgb(23, 45, 56);
            uiTopNetDot.BackColor = UiTheme.Panel;
            uiHomeTop.Controls.Add(uiTopNetDot);
            uiTopNetCaption = UiLabel("电脑网络", 7.2f, FontStyle.Regular, UiTheme.Dim, UiTheme.Panel);
            uiHomeTop.Controls.Add(uiTopNetCaption);
            UiThemeCombo(cmbNet, 8.2f);
            cmbNet.SelectedIndexChanged += delegate { UpdateNetInfo(); };
            uiHomeTop.Controls.Add(cmbNet);
            UiSetButton(btnRefreshNet, "刷新", Color.FromArgb(16, 32, 41), UiTheme.Muted, UiTheme.Line, 8);
            btnRefreshNet.Font = UiTheme.Font(7.8f, FontStyle.Regular);
            btnRefreshNet.Click += delegate { RefreshNetworks(); };
            uiHomeTop.Controls.Add(btnRefreshNet);

            uiTopDiskDot = new UiBadge();
            uiTopDiskDot.Text = "";
            uiTopDiskDot.Dot = true;
            uiTopDiskDot.TextColor = UiTheme.Green;
            uiTopDiskDot.FillColor = Color.FromArgb(15, 30, 38);
            uiTopDiskDot.BorderColor = Color.FromArgb(23, 45, 56);
            uiTopDiskDot.BackColor = UiTheme.Panel;
            uiHomeTop.Controls.Add(uiTopDiskDot);
            uiTopDiskCaption = UiLabel("目标 U 盘", 7.2f, FontStyle.Regular, UiTheme.Dim, UiTheme.Panel);
            uiHomeTop.Controls.Add(uiTopDiskCaption);
            UiThemeCombo(cmbDisk, 8.2f);
            cmbDisk.SelectedIndexChanged += delegate { UpdateDiskInfo(); };
            uiHomeTop.Controls.Add(cmbDisk);
            UiSetButton(btnRefreshDisk, "刷新", Color.FromArgb(16, 32, 41), UiTheme.Muted, UiTheme.Line, 8);
            btnRefreshDisk.Font = UiTheme.Font(7.8f, FontStyle.Regular);
            btnRefreshDisk.Click += delegate { RefreshDisks(); };
            uiHomeTop.Controls.Add(btnRefreshDisk);

            uiTopService = UiLabel("● 本地服务 正常", 8f, FontStyle.Regular, UiTheme.Green, UiTheme.Panel);
            uiHomeTop.Controls.Add(uiTopService);
            if (btnHealth != null)
            {
                UiSetButton(btnHealth, "一键检查", UiTheme.Green, UiTheme.GreenText, UiTheme.Green, 9);
                btnHealth.Font = UiTheme.Font(8.3f, FontStyle.Bold);
                uiHomeTop.Controls.Add(btnHealth);
            }
            lblNetInfo.Visible = false;
            lblDiskInfo.Visible = false;
            lblStatus.Visible = false;

            // 三版本制作大卡片
            uiHomeMake = UiMakeCard(UiTheme.Panel, UiTheme.Line, 16);
            panelLink.Controls.Add(uiHomeMake);
            Label makeEyebrow = UiLabel("第 1 步", 6.8f, FontStyle.Bold, UiTheme.Green, UiTheme.Panel);
            makeEyebrow.Font = UiTheme.Mono(6.8f, FontStyle.Bold);
            makeEyebrow.Name = "uiMakeEyebrow";
            uiHomeMake.Controls.Add(makeEyebrow);
            Label makeTitle = UiLabel("做 U 盘 / 连车机", 13f, FontStyle.Bold, UiTheme.Text, UiTheme.Panel);
            makeTitle.Name = "uiMakeTitle";
            uiHomeMake.Controls.Add(makeTitle);
            Label makeDesc = UiLabel("300.12 选 AMD 或 Atom；不确定就点右上角「不知道怎么选？」。点制作后会先确认 U 盘，再开始。", 8.1f, FontStyle.Regular, UiTheme.Muted, UiTheme.Panel);
            makeDesc.Name = "uiMakeDesc";
            uiHomeMake.Controls.Add(makeDesc);
            if (btnGuide != null)
            {
                UiSetButton(btnGuide, "不知道怎么选？", Color.FromArgb(16, 33, 42), Color.FromArgb(185, 215, 230), UiTheme.Line, 8);
                btnGuide.Font = UiTheme.Font(7.8f, FontStyle.Regular);
                uiHomeMake.Controls.Add(btnGuide);
            }
            Color[] accent = new Color[] { UiTheme.Green, UiTheme.Yellow, UiTheme.Blue };
            Color[] cardFill = new Color[] { Color.FromArgb(10, 35, 26), Color.FromArgb(32, 29, 16), Color.FromArgb(10, 28, 41) };
            Color[] cardLine = new Color[] { Color.FromArgb(31, 87, 63), Color.FromArgb(84, 71, 33), Color.FromArgb(27, 70, 99) };
            string[] tags = new string[] { "300.12 以下（老系统）", "300.12 AMD", "300.12 Atom" };
            string[] heads = new string[] { "一键制作 U 盘", "制作 AMD 触发盘", "制作 Atom 触发盘" };
            string[] descs = new string[] { "保留 U 盘原有文件，只写末尾触发。", "整盘写入，U 盘原有文件会被清空。", "整盘写入，U 盘原有文件会被清空。" };
            Button[] makers = new Button[] { btnOneClick, btnLvmMake, btnLvmAtom };
            string[] ctaText = new string[] { "点这里制作  →", "点这里制作  →", "点这里制作  →" };
            for (int i = 0; i < 3; i++)
            {
                UiCard sc = UiMakeCard(cardFill[i], cardLine[i], 13);
                sc.BackColor = UiTheme.Panel;
                uiHomeMake.Controls.Add(sc);
                uiMakeCards[i] = sc;
                UiBadge badge = new UiBadge();
                badge.Text = "● " + tags[i];
                badge.Dot = false;
                badge.FillColor = UiTheme.Mix(cardFill[i], accent[i], 0.10f);
                badge.BorderColor = cardLine[i];
                badge.TextColor = accent[i];
                badge.BackColor = cardFill[i];
                badge.Font = UiTheme.Font(7.4f, FontStyle.Bold);
                sc.Controls.Add(badge);
                uiMakeBadges[i] = badge;
                Label h = UiLabel(heads[i], 9.8f, FontStyle.Bold, UiTheme.Text, cardFill[i]);
                sc.Controls.Add(h);
                uiMakeTitles[i] = h;
                Label d = UiLabel(descs[i], 7.5f, FontStyle.Regular, UiTheme.Muted, cardFill[i]);
                sc.Controls.Add(d);
                uiMakeDescs[i] = d;
                Button mk = makers[i];
                UiSetButton(mk, ctaText[i], accent[i], i == 0 ? UiTheme.GreenText : (i == 1 ? UiTheme.YellowText : UiTheme.BlueText), accent[i], 9);
                mk.Font = UiTheme.Font(8.8f, FontStyle.Bold);
                sc.Controls.Add(mk);
            }
            // 制作按钮事件（旧构造里已移除，这里统一绑定）
            btnOneClick.Click += async delegate { await OneClickAsync(); };
            btnLvmMake.Click += async delegate { await LvmMakeAsync("amd"); };
            btnLvmAtom.Click += async delegate { await LvmMakeAsync("atom"); };

            // 制作卡片底部操作行
            UiSetButton(btnStartOnly, "▷  只连接车机", Color.FromArgb(15, 31, 40), Color.FromArgb(200, 222, 234), UiTheme.Line, 8);
            btnStartOnly.Font = UiTheme.Font(8f, FontStyle.Regular);
            btnStartOnly.Click += async delegate { await StartOnlyAsync(); };
            uiHomeMake.Controls.Add(btnStartOnly);

            UiSetButton(btnSsh, "进入 Root SSH", Color.FromArgb(15, 31, 40), UiTheme.Muted, UiTheme.Line, 8);
            btnSsh.Font = UiTheme.Font(8f, FontStyle.Regular);
            btnSsh.Enabled = false;
            btnSsh.Click += delegate { OpenSshWindow(); };
            uiHomeMake.Controls.Add(btnSsh);

            UiSetButton(btnStatus, "检查状态", Color.FromArgb(15, 31, 40), UiTheme.Muted, UiTheme.Line, 8);
            btnStatus.Font = UiTheme.Font(8f, FontStyle.Regular);
            btnStatus.Click += delegate { RefreshStatus(); AppendLog("当前状态：" + BuildStatusText()); };
            uiHomeMake.Controls.Add(btnStatus);

            UiSetButton(btnStop, "■ 停止后台服务", Color.FromArgb(38, 22, 26), Color.FromArgb(255, 175, 182), Color.FromArgb(80, 42, 49), 8);
            btnStop.Font = UiTheme.Font(8f, FontStyle.Regular);
            btnStop.Click += delegate { StopServers(); };
            uiHomeMake.Controls.Add(btnStop);

            // U盘维护
            uiHomeMaint = UiMakeCard(UiTheme.Panel, UiTheme.Line, 16);
            panelLink.Controls.Add(uiHomeMaint);
            Label mTitle = UiLabel("U 盘维护", 11f, FontStyle.Bold, UiTheme.Text, UiTheme.Panel);
            mTitle.Name = "uiMaintTitle";
            uiHomeMaint.Controls.Add(mTitle);
            Label mDesc = UiLabel("检查 U 盘，或把触发盘还原成普通 U 盘", 7.8f, FontStyle.Regular, UiTheme.Muted, UiTheme.Panel);
            mDesc.Name = "uiMaintDesc";
            uiHomeMaint.Controls.Add(mDesc);
            UiBadge mTag = new UiBadge();
            mTag.Text = "按需使用";
            mTag.FillColor = Color.FromArgb(15, 30, 38);
            mTag.BorderColor = UiTheme.Line;
            mTag.TextColor = UiTheme.Muted;
            mTag.BackColor = UiTheme.Panel;
            mTag.Font = UiTheme.Font(7.2f, FontStyle.Regular);
            mTag.Name = "uiMaintTag";
            uiHomeMaint.Controls.Add(mTag);

            uiMaintOld = UiMakeCard(Color.FromArgb(10, 22, 29), UiTheme.LineSoft, 11);
            uiMaintOld.BackColor = UiTheme.Panel;
            uiHomeMaint.Controls.Add(uiMaintOld);
            Label oldTag = UiLabel("300.12 以下（老系统）", 8.2f, FontStyle.Bold, UiTheme.Green, uiMaintOld.FillColor);
            oldTag.Name = "uiMaintOldTag";
            uiMaintOld.Controls.Add(oldTag);
            UiSetButton(btnSectorCheck, "✓  检查 U 盘", Color.FromArgb(17, 35, 45), Color.FromArgb(205, 228, 240), UiTheme.Line, 8);
            btnSectorCheck.Font = UiTheme.Font(8f, FontStyle.Regular);
            btnSectorCheck.Click += delegate { OpenSectorCheckDialog(); };
            uiMaintOld.Controls.Add(btnSectorCheck);
            UiSetButton(btnUsbRestore, "↺  还原 U 盘", Color.FromArgb(39, 32, 13), UiTheme.Yellow, Color.FromArgb(88, 73, 30), 8);
            btnUsbRestore.Font = UiTheme.Font(8f, FontStyle.Regular);
            btnUsbRestore.Click += delegate { OpenUsbRestoreDialog(); };
            uiMaintOld.Controls.Add(btnUsbRestore);
            lblUsbMaint.AutoSize = false;
            lblUsbMaint.AutoEllipsis = true;
            lblUsbMaint.ForeColor = UiTheme.Dim;
            lblUsbMaint.BackColor = uiMaintOld.FillColor;
            lblUsbMaint.Font = UiTheme.Font(7.1f, FontStyle.Regular);
            lblUsbMaint.Text = "当前 N-2：等待选择 U 盘";
            uiMaintOld.Controls.Add(lblUsbMaint);

            uiMaintLvm = UiMakeCard(Color.FromArgb(10, 22, 29), UiTheme.LineSoft, 11);
            uiMaintLvm.BackColor = UiTheme.Panel;
            uiHomeMaint.Controls.Add(uiMaintLvm);
            Label lvmTag = UiLabel("300.12 AMD / Atom", 8.2f, FontStyle.Bold, UiTheme.Yellow, uiMaintLvm.FillColor);
            lvmTag.Name = "uiMaintLvmTag";
            uiMaintLvm.Controls.Add(lvmTag);
            UiSetButton(btnLvmCheck, "✓  检查 U 盘", Color.FromArgb(17, 35, 45), Color.FromArgb(205, 228, 240), UiTheme.Line, 8);
            btnLvmCheck.Font = UiTheme.Font(8f, FontStyle.Regular);
            btnLvmCheck.Click += delegate { LvmCheck(); };
            uiMaintLvm.Controls.Add(btnLvmCheck);
            UiSetButton(btnLvmRestore, "↺  300.12 还原 U 盘", Color.FromArgb(39, 32, 13), UiTheme.Yellow, Color.FromArgb(88, 73, 30), 8);
            btnLvmRestore.Font = UiTheme.Font(8f, FontStyle.Regular);
            uiMaintLvm.Controls.Add(btnLvmRestore);
            lblLvmInfo.AutoSize = false;
            lblLvmInfo.AutoEllipsis = true;
            lblLvmInfo.ForeColor = UiTheme.Dim;
            lblLvmInfo.BackColor = uiMaintLvm.FillColor;
            lblLvmInfo.Font = UiTheme.Font(7.1f, FontStyle.Regular);
            lblLvmInfo.Text = "整盘触发盘；还原会清空并格式化成普通 U 盘";
            uiMaintLvm.Controls.Add(lblLvmInfo);

            // 右侧状态卡片
            uiHomeStatus = UiMakeCard(UiTheme.Panel, UiTheme.Line, 14);
            panelLink.Controls.Add(uiHomeStatus);
            uiHomeStateDot = UiLabel("●", 10f, FontStyle.Regular, UiTheme.Green, UiTheme.Panel);
            uiHomeStatus.Controls.Add(uiHomeStateDot);
            uiHomeStateTitle = UiLabel("本机已就绪，可以开始", 9.8f, FontStyle.Bold, UiTheme.Text, UiTheme.Panel);
            uiHomeStatus.Controls.Add(uiHomeStateTitle);
            uiHomeStateSub = UiLabel("管理员权限已就绪 · 本地服务 正常 · 车机隧道 2200 未连接", 7.4f, FontStyle.Regular, UiTheme.Muted, UiTheme.Panel);
            uiHomeStatus.Controls.Add(uiHomeStateSub);

            // 右侧 3 步说明卡片
            uiHomeSteps = UiMakeCard(UiTheme.Panel, UiTheme.Line, 14);
            panelLink.Controls.Add(uiHomeSteps);
            Label stTitle = UiLabel("怎么操作（3 步）", 10f, FontStyle.Bold, UiTheme.Text, UiTheme.Panel);
            stTitle.Name = "uiStepsTitle";
            uiHomeSteps.Controls.Add(stTitle);
            string[] stepTitles = new string[] { "选版本，点制作", "插车，等 5~10 秒拔下", "顶部显示「车机在线」" };
            string[] stepDescs = new string[] { "写盘前会再让你确认 U 盘，选错也能重做。", "只插这一块 U 盘；300.12 需 P 档、屏幕点亮。", "然后去改设置、传文件、装 CarPlay 都可以。" };
            for (int i = 0; i < 3; i++)
            {
                UiBadge nb = new UiBadge();
                nb.Text = (i + 1).ToString();
                nb.FillColor = Color.FromArgb(12, 36, 30);
                nb.BorderColor = Color.FromArgb(27, 70, 56);
                nb.TextColor = UiTheme.Green;
                nb.Radius = 7;
                nb.BackColor = UiTheme.Panel;
                nb.Name = "uiStepNo" + i;
                uiHomeSteps.Controls.Add(nb);
                Label st = UiLabel(stepTitles[i], 8.8f, FontStyle.Bold, UiTheme.Text, UiTheme.Panel);
                st.Name = "uiStepT" + i;
                uiHomeSteps.Controls.Add(st);
                Label sd = UiLabel(stepDescs[i], 7.4f, FontStyle.Regular, UiTheme.Muted, UiTheme.Panel);
                sd.Name = "uiStepD" + i;
                uiHomeSteps.Controls.Add(sd);
            }
            lblAvTip.AutoSize = false;
            lblAvTip.ForeColor = UiTheme.Orange;
            lblAvTip.BackColor = UiTheme.Panel;
            lblAvTip.Font = UiTheme.Font(7.4f, FontStyle.Regular);
            lblAvTip.Text = "300.12 触发盘必须 P 档、车辆静止、屏幕点亮完全唤醒；插盘时只插这一块 U 盘。杀毒拦截请把程序加入信任区。";
            uiHomeSteps.Controls.Add(lblAvTip);
            lblFoot.Visible = false;

            // 日志卡片
            uiHomeLog = UiMakeCard(UiTheme.Panel, UiTheme.Line, 14);
            panelLink.Controls.Add(uiHomeLog);
            Label logTitle = UiLabel("运行日志", 8.3f, FontStyle.Bold, UiTheme.Muted, UiTheme.Panel);
            logTitle.Name = "uiLogTitle";
            uiHomeLog.Controls.Add(logTitle);
            txtLog.Parent = null;
            txtLog.Multiline = true;
            txtLog.ReadOnly = true;
            txtLog.ScrollBars = ScrollBars.Vertical;
            txtLog.BorderStyle = BorderStyle.None;
            txtLog.BackColor = UiTheme.Panel3;
            txtLog.ForeColor = Color.FromArgb(169, 189, 199);
            txtLog.Font = UiTheme.Mono(8.2f, FontStyle.Regular);
            txtLog.WordWrap = false;
            uiHomeLog.Controls.Add(txtLog);
        }

        void UiThemeCombo(ComboBox cmb, float fontSize)
        {
            cmb.FlatStyle = FlatStyle.Flat;
            cmb.DropDownStyle = ComboBoxStyle.DropDownList;
            cmb.BackColor = Color.FromArgb(8, 22, 29);
            cmb.ForeColor = UiTheme.Text;
            cmb.Font = UiTheme.Font(fontSize, FontStyle.Regular);
            cmb.DropDownWidth = Math.Max(cmb.Width, Sc(420));
            cmb.IntegralHeight = false;
            cmb.MaxDropDownItems = 8;
        }

        void UpdateShellHeader(int page)
        {
            if (uiPageTitle == null) return;
            string[] kicks = new string[] { "第 1 步 / 共 6 步", "第 2 步 / 共 6 步", "第 3 步 / 共 6 步", "第 4 步 / 共 6 步", "第 5 步 / 共 6 步", "第 6 步 / 共 6 步" };
            string[] titles = new string[] { "做 U 盘 / 连车机", "改车机设置", "高级命令", "传文件", "AI 帮改", "安装 CarPlay" };
            string[] subs = new string[] {
                "先按车机版本做 U 盘，插到车上就连上",
                "搜一下想改的功能，点开改完保存，会自动检查有没有成功",
                "给懂的人用；不懂别在这里乱输，去「AI 帮改」直接说中文更安全",
                "把文件传到车机，或从车机下载；改动前会自动备份，不怕改坏",
                "用中文告诉它你想改什么，它先给建议，你点确认后才会真的改",
                "点一个大按钮就能安装或更新，装完会自动检查蓝牙和热点"
            };
            int p = page < 0 || page > 5 ? 0 : page;
            uiPageKicker.Text = kicks[p];
            uiPageTitle.Text = titles[p];
            uiPageSub.Text = subs[p];
        }

        void LayoutNewShell()
        {
            if (uiSidebar == null || uiTopBar == null || uiContent == null) return;
            int W = ClientSize.Width, H = ClientSize.Height;
            int sideW = Sc(182);
            uiSidebar.Bounds = new Rectangle(0, 0, sideW, H);

            Control[] sc = uiSidebar.Controls.Find("uiLogo", true);
            if (sc.Length > 0) sc[0].Bounds = new Rectangle(Sc(14), Sc(12), Sc(30), Sc(30));
            sc = uiSidebar.Controls.Find("uiBrand", true);
            if (sc.Length > 0) sc[0].Bounds = new Rectangle(Sc(50), Sc(9), Sc(126), Sc(19));
            sc = uiSidebar.Controls.Find("uiBrandSub", true);
            if (sc.Length > 0) sc[0].Bounds = new Rectangle(Sc(50), Sc(27), Sc(126), Sc(14));
            sc = uiSidebar.Controls.Find("uiSideSection", true);
            if (sc.Length > 0) sc[0].Bounds = new Rectangle(Sc(18), Sc(60), Sc(130), Sc(14));

            Button[] navs = new Button[] { btnNavLink, btnNavCfg, btnNavCmd, btnNavFiles, btnNavAi, btnNavCarPlay };
            for (int i = 0; i < navs.Length; i++)
            {
                if (navs[i] == null) continue;
                navs[i].Bounds = new Rectangle(Sc(10), Sc(78) + i * Sc(41), Sc(162), Sc(35));
            }
            uiSideAdminCard.Bounds = new Rectangle(Sc(10), H - Sc(148), Sc(162), Sc(90));
            uiSideAdminTitle.Bounds = new Rectangle(Sc(10), Sc(8), Sc(144), Sc(18));
            uiSideAdminDesc.Bounds = new Rectangle(Sc(10), Sc(26), Sc(144), Sc(34));
            uiSideVersion.Bounds = new Rectangle(Sc(10), Sc(65), Sc(144), Sc(15));
            uiSideChannel.Bounds = new Rectangle(Sc(18), H - Sc(30), Sc(154), Sc(18));

            int cx = sideW + Sc(14);
            int topH = Sc(58);
            uiTopBar.Bounds = new Rectangle(cx, 0, Math.Max(Sc(400), W - cx), topH);
            int tw = uiTopBar.Width;
            uiBtnClose.Bounds = new Rectangle(tw - Sc(10) - Sc(28), Sc(10), Sc(28), Sc(28));
            uiBtnMax.Bounds = new Rectangle(uiBtnClose.Left - Sc(2) - Sc(28), Sc(10), Sc(28), Sc(28));
            uiBtnMin.Bounds = new Rectangle(uiBtnMax.Left - Sc(2) - Sc(28), Sc(10), Sc(28), Sc(28));
            int pillW = Sc(156), pillH = Sc(38);
            uiStatusPill.Bounds = new Rectangle(uiBtnMin.Left - Sc(10) - pillW, Sc(10), pillW, pillH);
            uiStatusDot.Bounds = new Rectangle(Sc(10), Sc(8), Sc(16), Sc(20));
            uiStatusState.Bounds = new Rectangle(Sc(27), Sc(4), pillW - Sc(34), Sc(17));
            uiStatusNote.Bounds = new Rectangle(Sc(27), Sc(20), pillW - Sc(34), Sc(13));
            uiPageKicker.Bounds = new Rectangle(Sc(4), Sc(4), Math.Max(Sc(100), uiStatusPill.Left - Sc(10)), Sc(12));
            uiPageTitle.Bounds = new Rectangle(Sc(4), Sc(15), Math.Max(Sc(160), uiStatusPill.Left - Sc(14)), Sc(24));
            uiPageSub.Bounds = new Rectangle(Sc(4), Sc(39), Math.Max(Sc(160), uiStatusPill.Left - Sc(14)), Sc(15));

            uiContent.Bounds = new Rectangle(cx, topH, Math.Max(Sc(400), W - cx - Sc(10)), Math.Max(Sc(300), H - topH - Sc(8)));
            Panel[] pages = new Panel[] { panelLink, panelConfig, panelCmd, panelFiles, panelAi, panelCarPlay };
            for (int i = 0; i < pages.Length; i++)
            {
                if (pages[i] != null) pages[i].Bounds = new Rectangle(0, 0, uiContent.Width, uiContent.Height);
            }
        }

        void LayoutNewHome()
        {
            if (panelLink == null || uiHomeTop == null) return;
            int W = panelLink.Width, H = panelLink.Height;
            if (W < Sc(300) || H < Sc(200)) return;
            int gap = Sc(10);
            int topH = Sc(48);
            uiHomeTop.Bounds = new Rectangle(0, 0, W, topH);

            // 顶部状态条
            uiTopNetDot.Bounds = new Rectangle(Sc(12), Sc(15), Sc(20), Sc(18));
            uiTopNetCaption.Bounds = new Rectangle(Sc(26), Sc(5), Sc(180), Sc(13));
            cmbNet.Bounds = new Rectangle(Sc(26), Sc(21), Sc(198), Sc(22));
            btnRefreshNet.Bounds = new Rectangle(Sc(230), Sc(20), Sc(46), Sc(24));
            uiTopDiskDot.Bounds = new Rectangle(Sc(292), Sc(15), Sc(20), Sc(18));
            uiTopDiskCaption.Bounds = new Rectangle(Sc(306), Sc(5), Sc(180), Sc(13));
            cmbDisk.Bounds = new Rectangle(Sc(306), Sc(21), Sc(184), Sc(22));
            btnRefreshDisk.Bounds = new Rectangle(Sc(496), Sc(20), Sc(46), Sc(24));
            btnHealth.Bounds = new Rectangle(W - Sc(14) - Sc(86), Sc(9), Sc(86), Sc(30));
            uiTopService.Bounds = new Rectangle(Sc(558), Sc(14), Math.Max(Sc(80), btnHealth.Left - Sc(12) - Sc(558)), Sc(20));

            int rightW = Sc(286);
            int leftW = Math.Max(Sc(360), W - rightW - gap);
            int rx = leftW + gap;
            int bodyY = topH + gap;
            int makeH = Sc(276);
            uiHomeMake.Bounds = new Rectangle(0, bodyY, leftW, makeH);

            // 主制作卡片
            int pad = Sc(14);
            Label makeEyebrow = FindFirst(uiHomeMake, "uiMakeEyebrow") as Label;
            Label makeTitle = FindFirst(uiHomeMake, "uiMakeTitle") as Label;
            Label makeDesc = FindFirst(uiHomeMake, "uiMakeDesc") as Label;
            if (makeEyebrow != null) makeEyebrow.Bounds = new Rectangle(pad, Sc(9), Sc(160), Sc(11));
            if (makeTitle != null) makeTitle.Bounds = new Rectangle(pad, Sc(20), Sc(360), Sc(23));
            if (makeDesc != null) makeDesc.Bounds = new Rectangle(pad, Sc(43), Math.Max(Sc(100), leftW - pad * 2), Sc(16));
            if (btnGuide != null) btnGuide.Bounds = new Rectangle(leftW - pad - Sc(98), Sc(10), Sc(98), Sc(26));
            int cardGap = Sc(8);
            int subW = Math.Max(Sc(100), (leftW - pad * 2 - cardGap * 2) / 3);
            int subY = Sc(64);
            int subH = Sc(154);
            for (int i = 0; i < 3; i++)
            {
                UiCard sc = uiMakeCards[i];
                sc.Bounds = new Rectangle(pad + i * (subW + cardGap), subY, subW, subH);
                if (uiMakeBadges[i] != null) uiMakeBadges[i].Bounds = new Rectangle(Sc(9), Sc(9), subW - Sc(18), Sc(18));
                if (uiMakeTitles[i] != null) uiMakeTitles[i].Bounds = new Rectangle(Sc(10), Sc(31), subW - Sc(20), Sc(19));
                if (uiMakeDescs[i] != null) uiMakeDescs[i].Bounds = new Rectangle(Sc(10), Sc(52), subW - Sc(20), Sc(34));
                Button[] makers = new Button[] { btnOneClick, btnLvmMake, btnLvmAtom };
                makers[i].Bounds = new Rectangle(Sc(9), subH - Sc(37), subW - Sc(18), Sc(29));
            }
            int rowY = subY + subH + Sc(10);
            int rowH = Sc(29);
            btnStartOnly.Bounds = new Rectangle(pad, rowY, Sc(112), rowH);
            btnSsh.Bounds = new Rectangle(pad + Sc(118), rowY, Sc(100), rowH);
            btnStatus.Bounds = new Rectangle(pad + Sc(224), rowY, Sc(76), rowH);
            btnStop.Bounds = new Rectangle(leftW - pad - Sc(122), rowY, Sc(122), rowH);

            // 维护卡片
            int maintY = bodyY + makeH + gap;
            int maintH = Sc(142);
            uiHomeMaint.Bounds = new Rectangle(0, maintY, leftW, maintH);
            Label mTitle = FindFirst(uiHomeMaint, "uiMaintTitle") as Label;
            Label mDesc = FindFirst(uiHomeMaint, "uiMaintDesc") as Label;
            Control mTag = FindFirst(uiHomeMaint, "uiMaintTag");
            if (mTitle != null) mTitle.Bounds = new Rectangle(pad, Sc(8), Sc(78), Sc(18));
            if (mDesc != null) mDesc.Bounds = new Rectangle(pad + Sc(84), Sc(9), Sc(320), Sc(16));
            if (mTag != null) mTag.Bounds = new Rectangle(leftW - pad - Sc(64), Sc(10), Sc(64), Sc(18));
            int mCardY = Sc(36);
            int mCardH = maintH - mCardY - Sc(10);
            int mHalf = (leftW - pad * 2 - Sc(8)) / 2;
            uiMaintOld.Bounds = new Rectangle(pad, mCardY, mHalf, mCardH);
            uiMaintLvm.Bounds = new Rectangle(pad + mHalf + Sc(8), mCardY, mHalf, mCardH);
            LayoutMaintSub(uiMaintOld, "uiMaintOldTag", btnSectorCheck, btnUsbRestore, lblUsbMaint);
            LayoutMaintSub(uiMaintLvm, "uiMaintLvmTag", btnLvmCheck, btnLvmRestore, lblLvmInfo);

            // 右侧状态卡 + 步骤卡
            int statusH = Sc(84);
            uiHomeStatus.Bounds = new Rectangle(rx, bodyY, rightW, statusH);
            uiHomeStateDot.Bounds = new Rectangle(Sc(12), Sc(14), Sc(16), Sc(20));
            uiHomeStateTitle.Bounds = new Rectangle(Sc(29), Sc(11), rightW - Sc(42), Sc(21));
            uiHomeStateSub.Bounds = new Rectangle(Sc(14), Sc(40), rightW - Sc(28), Sc(34));
            int stepsY = bodyY + statusH + gap;
            int stepsH = Sc(276);
            uiHomeSteps.Bounds = new Rectangle(rx, stepsY, rightW, stepsH);
            Label stTitle = FindFirst(uiHomeSteps, "uiStepsTitle") as Label;
            if (stTitle != null) stTitle.Bounds = new Rectangle(Sc(14), Sc(11), rightW - Sc(28), Sc(19));
            for (int i = 0; i < 3; i++)
            {
                Control nb = FindFirst(uiHomeSteps, "uiStepNo" + i);
                Control st = FindFirst(uiHomeSteps, "uiStepT" + i);
                Control sd = FindFirst(uiHomeSteps, "uiStepD" + i);
                int sy = Sc(42) + i * Sc(56);
                if (nb != null) nb.Bounds = new Rectangle(Sc(14), sy + Sc(1), Sc(22), Sc(22));
                if (st != null) st.Bounds = new Rectangle(Sc(44), sy - Sc(1), rightW - Sc(58), Sc(18));
                if (sd != null) sd.Bounds = new Rectangle(Sc(44), sy + Sc(17), rightW - Sc(58), Sc(32));
            }
            if (lblAvTip != null) lblAvTip.Bounds = new Rectangle(Sc(14), stepsH - Sc(50), rightW - Sc(28), Sc(40));

            // 底部日志卡
            int colsBottom = Math.Max(maintY + maintH, stepsY + stepsH);
            int logY = colsBottom + gap;
            int logH = Math.Max(Sc(64), H - logY - Sc(2));
            if (logY + logH > H) logH = Math.Max(Sc(40), H - logY);
            uiHomeLog.Bounds = new Rectangle(0, logY, W, logH);
            Label logTitle = FindFirst(uiHomeLog, "uiLogTitle") as Label;
            if (logTitle != null) logTitle.Bounds = new Rectangle(Sc(14), Sc(7), Sc(100), Sc(15));
            txtLog.Bounds = new Rectangle(Sc(12), Sc(24), Math.Max(Sc(100), W - Sc(24)), Math.Max(Sc(20), logH - Sc(30)));
        }

        void LayoutMaintSub(UiCard card, string tagName, Button b1, Button b2, Label status)
        {
            int w = card.Width, h = card.Height;
            Control tag = FindFirst(card, tagName);
            if (tag != null) tag.Bounds = new Rectangle(Sc(11), Sc(7), w - Sc(22), Sc(15));
            int bw = Math.Max(Sc(60), (w - Sc(22) - Sc(6)) / 2);
            b1.Bounds = new Rectangle(Sc(11), Sc(26), bw, Sc(26));
            b2.Bounds = new Rectangle(Sc(11) + bw + Sc(6), Sc(26), bw, Sc(26));
            if (status != null) status.Bounds = new Rectangle(Sc(11), Sc(57), w - Sc(22), Math.Max(Sc(18), h - Sc(62)));
        }

        Control FindFirst(Control parent, string name)
        {
            if (parent == null) return null;
            Control[] arr = parent.Controls.Find(name, true);
            return arr.Length > 0 ? arr[0] : null;
        }

        void UpdateShellStatusCard(bool online, Color c, string state, string latency, string note)
        {
            if (IsDisposed || uiStatusPill == null) return;
            if (InvokeRequired) { try { BeginInvoke(new Action<bool, Color, string, string, string>(UpdateShellStatusCard), online, c, state, latency, note); } catch { } return; }
            Color sc = online ? UiTheme.Green : c;
            uiStatusDot.ForeColor = sc;
            uiStatusState.Text = online ? "车机在线" : "车机离线";
            uiStatusState.ForeColor = sc;
            uiStatusNote.Text = online ? ("已连通，可以操作" + (latency != "-- ms" ? " · " + latency : "")) : "连上车机后可操作";
            uiStatusPill.BorderColor = Color.FromArgb(
                Math.Min(255, 20 + sc.R / 5),
                Math.Min(255, 40 + sc.G / 5),
                Math.Min(255, 48 + sc.B / 5));
            uiStatusPill.Invalidate();
            if (uiSideChannel != null)
            {
                uiSideChannel.Text = online ? "● 车机通道正常" : "● 车机通道未连接";
                uiSideChannel.ForeColor = online ? UiTheme.Green : UiTheme.Dim;
            }
            UpdateHomeCardState(online, c);
        }

        void UpdateNewUiStatusLabels(bool online)
        {
            if (IsDisposed || uiServiceLabel == null) return;
            if (InvokeRequired) { try { BeginInvoke(new Action<bool>(UpdateNewUiStatusLabels), online); } catch { } return; }
            bool svc = IsPortListening(PORT_HTTP) && IsPortListening(PORT_REV);
            uiServiceLabel.Text = svc ? "● 本地服务 正常" : "● 本地服务 未就绪";
            uiServiceLabel.ForeColor = svc ? UiTheme.Green : UiTheme.Orange;
            UpdateHomeCardState(online, online ? UiTheme.Green : UiTheme.Red);
        }

        Label uiServiceLabel
        {
            get { return uiTopService; }
        }

        void UpdateHomeCardState(bool online, Color c)
        {
            if (IsDisposed || uiHomeStateTitle == null) return;
            if (InvokeRequired) { try { BeginInvoke(new Action<bool, Color>(UpdateHomeCardState), online, c); } catch { } return; }
            bool admin = IsAdminNow();
            uiHomeStateDot.ForeColor = online ? UiTheme.Green : (admin ? UiTheme.Green : UiTheme.Orange);
            uiHomeStateTitle.Text = online ? "车机在线，可以继续" : "本机已就绪，可以开始";
            uiHomeStateSub.Text = (admin ? "管理员权限已就绪" : "未以管理员运行") + " · 本地服务 " +
                (IsPortListening(PORT_HTTP) && IsPortListening(PORT_REV) ? "正常" : "未就绪") +
                " · 车机隧道 2200 " + (online ? "已连通" : "未连接");
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg == 0x84 && WindowState == FormWindowState.Normal)
            {
                try
                {
                    int lx = unchecked((short)(long)m.LParam);
                    int ly = unchecked((short)((long)m.LParam >> 16));
                    Point p = PointToClient(new Point(lx, ly));
                    int g = Sc(5);
                    bool left = p.X <= g && p.X >= 0;
                    bool right = p.X >= ClientSize.Width - g && p.X <= ClientSize.Width;
                    bool top = p.Y <= g && p.Y >= 0;
                    bool bottom = p.Y >= ClientSize.Height - g && p.Y <= ClientSize.Height;
                    if (left && top) m.Result = (IntPtr)13;
                    else if (right && top) m.Result = (IntPtr)14;
                    else if (left && bottom) m.Result = (IntPtr)16;
                    else if (right && bottom) m.Result = (IntPtr)17;
                    else if (left) m.Result = (IntPtr)10;
                    else if (right) m.Result = (IntPtr)11;
                    else if (top) m.Result = (IntPtr)12;
                    else if (bottom) m.Result = (IntPtr)15;
                }
                catch { }
            }
        }
    }
}
