using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace RootSSHCarPlay
{
    public partial class MainForm
    {
        class AiSuggestion
        {
            public string Key;
            public string Target;
            public string Reason;
            public string Display;
        }
        class AiAction
        {
            public string Key;
            public string Value;
            public string Reason;
        }
        class AiApiResult
        {
            public string Reply = "";
            public string Command = "";
            public List<AiAction> Actions = new List<AiAction>();
        }
        class AiWriteJob
        {
            public string Key;
            public string OldVal;
            public string Target;
        }

        Panel panelAi;
        UiButton btnNavAi = new UiButton();
        UiCard grpAiConfig;
        Label lblAiCfgTitle;
        Label lblAiBaseLabel, lblAiKeyLabel, lblAiModelLabel, lblAiReasonLabel;
        TextBox txtAiBaseUrl, txtAiApiKey, txtAiInput;
        ComboBox cmbAiModel, cmbAiReasoning;
        UiButton btnAiSave = new UiButton(), btnAiDetect = new UiButton(), btnAiTest = new UiButton(), btnAiDemoFill = new UiButton(), btnAiSend = new UiButton();
        Label lblAiStatus, lblAiFoot;
        RichTextBox rtbAiChat;
        UiCard panelAiProposal;
        Label lblAiProposalTitle;
        CheckedListBox clbAiActions;
        TextBox txtAiCmd;
        Label lblAiProposalNote;
        UiButton btnAiConfirm, btnAiCancel, btnAiFillCmd, btnAiRunCmd;
        UiButton[] btnAiQuick = new UiButton[6];

        Font aiChatRegular, aiChatBold, aiMonoFont;
        const string AiReasonAuto = "自动（推荐）";
        static readonly string[] aiReasonItems = new string[] { "自动（推荐）", "低", "中", "高" };
        static readonly string[] aiQuickLabels = new string[] { "看看系统版本", "看看磁盘空间", "查看配置表", "打开摄像头", "语言改英文", "清空对话" };
        static readonly string[] aiQuickPrompts = new string[] { "看看系统版本", "看看磁盘空间", "查看配置表前 30 条", "打开摄像头实时查看", "把语言改成英文", "" };
        static readonly int[] aiQuickBaseWidths = new int[] { 92, 92, 82, 82, 82, 72 };

        bool aiCfgSaved = false;
        bool aiBusy = false;
        bool aiSuppressEvents = false;
        bool aiProposalCommand = false;
        bool aiProposalActive = false;
        string aiPendingCommand = "";
        List<AiSuggestion> aiPendingSuggestions = new List<AiSuggestion>();
        string aiCfgBaseUrl = "", aiCfgApiKey = "", aiCfgModel = "", aiCfgReasoning = AiReasonAuto;

        static string AiConfigPath { get { return Path.Combine(RuntimePack.RuntimeDir, "ai_config.ini"); } }

        void InitializeAiPage()
        {
            aiChatRegular = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            aiChatBold = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold, GraphicsUnit.Point);
            aiMonoFont = new Font("Consolas", 9.5F, FontStyle.Regular, GraphicsUnit.Point);

            grpAiConfig = new UiCard();
            grpAiConfig.Radius = 14;
            grpAiConfig.FillColor = UiTheme.Panel;
            grpAiConfig.BorderColor = UiTheme.Line;
            grpAiConfig.BackColor = UiTheme.Bg;
            grpAiConfig.Location = new Point(4, 0);
            grpAiConfig.Size = new Size(768, 128);
            panelAi.Controls.Add(grpAiConfig);
            lblAiCfgTitle = new Label();
            lblAiCfgTitle.AutoSize = false;
            lblAiCfgTitle.UseMnemonic = false;
            lblAiCfgTitle.Font = UiTheme.Font(8.6f, FontStyle.Bold);
            lblAiCfgTitle.ForeColor = UiTheme.Text;
            lblAiCfgTitle.BackColor = UiTheme.Panel;
            lblAiCfgTitle.Text = "API 中转设置（只保存在本机，不打包进 EXE）";
            lblAiCfgTitle.Location = new Point(10, 7);
            lblAiCfgTitle.Size = new Size(420, 18);
            grpAiConfig.Controls.Add(lblAiCfgTitle);

            lblAiBaseLabel = MakeLabel("中转地址", 10, 26, 68);
            grpAiConfig.Controls.Add(lblAiBaseLabel);
            txtAiBaseUrl = new TextBox();
            txtAiBaseUrl.Location = new Point(80, 22);
            txtAiBaseUrl.Size = new Size(350, 24);
            StyleAiTextBox(txtAiBaseUrl, false);
            txtAiBaseUrl.TextChanged += (s, e) => MarkAiConfigDirty();
            grpAiConfig.Controls.Add(txtAiBaseUrl);

            lblAiKeyLabel = MakeLabel("API Key", 448, 26, 58);
            grpAiConfig.Controls.Add(lblAiKeyLabel);
            txtAiApiKey = new TextBox();
            txtAiApiKey.Location = new Point(512, 22);
            txtAiApiKey.Size = new Size(238, 24);
            StyleAiTextBox(txtAiApiKey, true);
            txtAiApiKey.UseSystemPasswordChar = true;
            txtAiApiKey.TextChanged += (s, e) => MarkAiConfigDirty();
            grpAiConfig.Controls.Add(txtAiApiKey);

            lblAiModelLabel = MakeLabel("模型", 10, 56, 40);
            grpAiConfig.Controls.Add(lblAiModelLabel);
            cmbAiModel = new ComboBox();
            cmbAiModel.DropDownStyle = ComboBoxStyle.DropDownList;
            cmbAiModel.Location = new Point(54, 52);
            cmbAiModel.Size = new Size(190, 24);
            cmbAiModel.BackColor = Color.FromArgb(38, 42, 52);
            cmbAiModel.ForeColor = Color.White;
            cmbAiModel.FlatStyle = FlatStyle.Flat;
            cmbAiModel.SelectedIndexChanged += (s, e) => OnAiModelChanged();
            grpAiConfig.Controls.Add(cmbAiModel);

            lblAiReasonLabel = MakeLabel("推理等级", 256, 56, 64);
            grpAiConfig.Controls.Add(lblAiReasonLabel);
            cmbAiReasoning = new ComboBox();
            cmbAiReasoning.DropDownStyle = ComboBoxStyle.DropDownList;
            cmbAiReasoning.Location = new Point(322, 52);
            cmbAiReasoning.Size = new Size(136, 24);
            cmbAiReasoning.BackColor = Color.FromArgb(38, 42, 52);
            cmbAiReasoning.ForeColor = Color.White;
            cmbAiReasoning.FlatStyle = FlatStyle.Flat;
            foreach (string r in aiReasonItems) cmbAiReasoning.Items.Add(r);
            cmbAiReasoning.SelectedIndex = 0;
            cmbAiReasoning.SelectedIndexChanged += (s, e) => MarkAiConfigDirty();
            grpAiConfig.Controls.Add(cmbAiReasoning);

            StyleButton(btnAiSave, "保存配置", 10, 82, 82, 24);
            btnAiSave.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular);
            btnAiSave.Click += (s, e) => { if (SaveAiConfigFromUi(true)) AppendAiChat("系统", "API 配置已保存到本机。", Color.FromArgb(130, 210, 170), false); };
            grpAiConfig.Controls.Add(btnAiSave);

            StyleButton(btnAiDetect, "自动检测模型和推理等级", 98, 82, 162, 24);
            btnAiDetect.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular);
            btnAiDetect.Click += (s, e) => DetectAiModelsAndReasoning();
            grpAiConfig.Controls.Add(btnAiDetect);

            StyleButton(btnAiTest, "测试连接", 266, 82, 82, 24);
            btnAiTest.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular);
            btnAiTest.Click += (s, e) => TestAiConnection();
            grpAiConfig.Controls.Add(btnAiTest);

            StyleButton(btnAiDemoFill, "填入示例", 354, 82, 82, 24);
            btnAiDemoFill.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular);
            btnAiDemoFill.Click += (s, e) => FillAiDemo();
            grpAiConfig.Controls.Add(btnAiDemoFill);

            lblAiStatus = new Label();
            lblAiStatus.AutoSize = false;
            lblAiStatus.AutoEllipsis = true;
            lblAiStatus.Location = new Point(444, 84);
            lblAiStatus.Size = new Size(310, 22);
            lblAiStatus.ForeColor = Color.FromArgb(150, 160, 178);
            lblAiStatus.Text = "未配置 API 中转：请填写中转地址、API Key 并检测模型";
            grpAiConfig.Controls.Add(lblAiStatus);

            rtbAiChat = new RichTextBox();
            rtbAiChat.Location = new Point(8, 120);
            rtbAiChat.Size = new Size(760, 300);
            rtbAiChat.ReadOnly = true;
            rtbAiChat.BackColor = UiTheme.Panel2;
            rtbAiChat.ForeColor = Color.FromArgb(215, 224, 238);
            rtbAiChat.BorderStyle = BorderStyle.None;
            rtbAiChat.BackColor = UiTheme.Panel2;
            rtbAiChat.Font = aiChatRegular;
            rtbAiChat.DetectUrls = false;
            rtbAiChat.WordWrap = true;
            rtbAiChat.ScrollBars = RichTextBoxScrollBars.Vertical;
            rtbAiChat.Text = "AI 帮改 · 用法：\r\n1. 在上面填写你的 API 中转地址（如 https://你的中转/v1）、API Key，点「自动检测模型和推理等级」后保存。\r\n2. 在下方用大白话告诉 AI 想改什么，例如「打开摄像头实时查看」「把语言改成英文」「看看系统版本」。\r\n3. AI 只给建议，勾选后点「确认写入」才会真正写入；车机离线时不能写入或执行命令。\r\n\r\n";
            panelAi.Controls.Add(rtbAiChat);

            panelAiProposal = new UiCard();
            panelAiProposal.Radius = 12;
            panelAiProposal.FillColor = Color.FromArgb(13, 30, 39);
            panelAiProposal.BorderColor = Color.FromArgb(28, 66, 58);
            panelAiProposal.BackColor = UiTheme.Bg;
            panelAiProposal.Visible = false;
            panelAiProposal.Location = new Point(8, 320);
            panelAiProposal.Size = new Size(760, 166);
            panelAi.Controls.Add(panelAiProposal);

            lblAiProposalTitle = new Label();
            lblAiProposalTitle.AutoSize = false;
            lblAiProposalTitle.AutoEllipsis = true;
            lblAiProposalTitle.Location = new Point(8, 4);
            lblAiProposalTitle.Size = new Size(720, 18);
            lblAiProposalTitle.Font = aiChatBold;
            lblAiProposalTitle.ForeColor = Color.FromArgb(235, 240, 250);
            lblAiProposalTitle.Text = "AI 建议";
            panelAiProposal.Controls.Add(lblAiProposalTitle);

            clbAiActions = new CheckedListBox();
            clbAiActions.Location = new Point(6, 24);
            clbAiActions.Size = new Size(744, 90);
            clbAiActions.CheckOnClick = true;
            clbAiActions.IntegralHeight = false;
            clbAiActions.BackColor = UiTheme.Panel2;
            clbAiActions.ForeColor = Color.FromArgb(220, 232, 240);
            clbAiActions.BorderStyle = BorderStyle.None;
            clbAiActions.Font = aiChatRegular;
            clbAiActions.HorizontalScrollbar = true;
            clbAiActions.ItemCheck += (s, e) => { try { BeginInvoke(new Action(UpdateAiProposalButtonsSafe)); } catch { } };
            panelAiProposal.Controls.Add(clbAiActions);

            txtAiCmd = new TextBox();
            txtAiCmd.Location = new Point(6, 24);
            txtAiCmd.Size = new Size(744, 90);
            txtAiCmd.Multiline = true;
            txtAiCmd.ReadOnly = true;
            txtAiCmd.ScrollBars = ScrollBars.Vertical;
            txtAiCmd.BackColor = UiTheme.Panel2;
            txtAiCmd.ForeColor = Color.FromArgb(120, 225, 255);
            txtAiCmd.BorderStyle = BorderStyle.None;
            txtAiCmd.Font = aiMonoFont;
            txtAiCmd.Visible = false;
            panelAiProposal.Controls.Add(txtAiCmd);

            btnAiConfirm = new UiButton();
            StyleButton(btnAiConfirm, "确认写入", 520, 120, 96, 26);
            btnAiConfirm.BackColor = Color.FromArgb(23, 179, 108);
            btnAiConfirm.Font = aiChatBold;
            btnAiConfirm.Click += (s, e) => ConfirmAiConfigWrites();
            panelAiProposal.Controls.Add(btnAiConfirm);

            btnAiCancel = new UiButton();
            StyleButton(btnAiCancel, "取消", 622, 120, 96, 26);
            btnAiCancel.Click += (s, e) => HideAiProposal("已取消本次建议。", Color.FromArgb(150, 160, 178));
            panelAiProposal.Controls.Add(btnAiCancel);

            btnAiFillCmd = new UiButton();
            StyleButton(btnAiFillCmd, "填入③命令页", 500, 120, 116, 26);
            btnAiFillCmd.Click += (s, e) => FillAiCommandToCmdPage();
            btnAiFillCmd.Visible = false;
            panelAiProposal.Controls.Add(btnAiFillCmd);

            btnAiRunCmd = new UiButton();
            StyleButton(btnAiRunCmd, "直接执行", 622, 120, 96, 26);
            btnAiRunCmd.BackColor = Color.FromArgb(23, 179, 108);
            btnAiRunCmd.Click += (s, e) => RunAiCommandDirectly();
            btnAiRunCmd.Visible = false;
            panelAiProposal.Controls.Add(btnAiRunCmd);

            lblAiProposalNote = new Label();
            lblAiProposalNote.AutoSize = false;
            lblAiProposalNote.AutoEllipsis = true;
            lblAiProposalNote.Location = new Point(8, 148);
            lblAiProposalNote.Size = new Size(720, 15);
            lblAiProposalNote.Font = new Font("Microsoft YaHei UI", 7.8F, FontStyle.Regular);
            lblAiProposalNote.ForeColor = Color.FromArgb(150, 160, 178);
            lblAiProposalNote.Text = "";
            panelAiProposal.Controls.Add(lblAiProposalNote);

            for (int i = 0; i < btnAiQuick.Length; i++)
            {
                UiButton b = new UiButton();
                StyleButton(b, aiQuickLabels[i], 8 + i * 90, 0, 84, 24);
                b.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular);
                b.Tag = i;
                b.Click += (s, e) =>
                {
                    int idx = (int)((Button)s).Tag;
                    if (idx == 5) { ClearAiChat(); return; }
                    if (aiBusy) return;
                    txtAiInput.Text = aiQuickPrompts[idx];
                    txtAiInput.SelectionStart = txtAiInput.TextLength;
                    SendAiMessage(aiQuickPrompts[idx]);
                };
                btnAiQuick[i] = b;
                panelAi.Controls.Add(b);
            }

            txtAiInput = new TextBox();
            txtAiInput.Location = new Point(8, 508);
            txtAiInput.Size = new Size(660, 28);
            StyleAiTextBox(txtAiInput, false);
            txtAiInput.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;
                    SendAiMessage(txtAiInput.Text);
                }
            };
            panelAi.Controls.Add(txtAiInput);

            btnAiSend = new UiButton();
            StyleButton(btnAiSend, "发送给 AI", 676, 507, 92, 28);
            btnAiSend.BackColor = Color.FromArgb(23, 179, 108);
            btnAiSend.Font = aiChatBold;
            btnAiSend.Click += (s, e) => SendAiMessage(txtAiInput.Text);
            panelAi.Controls.Add(btnAiSend);

            lblAiFoot = new Label();
            lblAiFoot.AutoSize = false;
            lblAiFoot.AutoEllipsis = true;
            lblAiFoot.Location = new Point(8, 542);
            lblAiFoot.Size = new Size(760, 16);
            lblAiFoot.Font = new Font("Microsoft YaHei UI", 7.5F, FontStyle.Regular);
            lblAiFoot.ForeColor = Color.FromArgb(135, 145, 165);
            lblAiFoot.Text = "提示：API Key 只保存在本机用户目录，不包含在分发的 EXE 里；AI 生成的内容请确认后再写入。";
            panelAi.Controls.Add(lblAiFoot);

            LoadAiConfigFromFile();
            UpdateAiProposalButtonsSafe();
        }

        void StyleAiTextBox(TextBox t, bool mono)
        {
            t.BackColor = Color.FromArgb(8, 22, 29);
            t.ForeColor = UiTheme.Text;
            t.BorderStyle = BorderStyle.None;
            if (mono) t.Font = new Font("Consolas", 9F, FontStyle.Regular, GraphicsUnit.Point);
        }

        void ApplyAiAfterScale()
        {
        }

        void ApplyAiResponsiveLayout(int pw, int ph)
        {
            if (panelAi == null || grpAiConfig == null || rtbAiChat == null || txtAiInput == null) return;
            pw = Math.Max(pw, Sc(300));
            ph = Math.Max(ph, Sc(300));
            int gx = Sc(0);
            int gw = pw;
            grpAiConfig.Bounds = new Rectangle(gx, 0, gw, Sc(132));
            if (lblAiCfgTitle != null) lblAiCfgTitle.Bounds = new Rectangle(Sc(12), Sc(7), Math.Max(Sc(120), gw - Sc(24)), Sc(18));
            int insideW = Math.Max(Sc(300), gw - Sc(8));
            int cfgTop = Sc(14);
            int keyLabelW = Sc(56);
            int keyW = Sc(228);
            int keyX = insideW - Sc(12) - keyW;
            int keyLabelX = keyX - Sc(8) - keyLabelW;
            int baseX = Sc(80);
            int baseW = Math.Max(Sc(140), keyLabelX - Sc(10) - baseX);
            if (lblAiBaseLabel != null) lblAiBaseLabel.Bounds = new Rectangle(Sc(14), Sc(38), Sc(68), Sc(22));
            if (lblAiKeyLabel != null) lblAiKeyLabel.Bounds = new Rectangle(keyLabelX, Sc(38), keyLabelW, Sc(22));
            txtAiBaseUrl.Bounds = new Rectangle(baseX, Sc(36), baseW, Sc(26));
            txtAiApiKey.Bounds = new Rectangle(keyX, Sc(36), keyW, Sc(26));
            if (lblAiModelLabel != null) lblAiModelLabel.Bounds = new Rectangle(Sc(14), Sc(68), Sc(48), Sc(22));
            if (cmbAiModel != null) cmbAiModel.Bounds = new Rectangle(Sc(64), Sc(64), Sc(190), Sc(26));
            if (lblAiReasonLabel != null) lblAiReasonLabel.Bounds = new Rectangle(Sc(270), Sc(68), Sc(70), Sc(22));
            if (cmbAiReasoning != null) cmbAiReasoning.Bounds = new Rectangle(Sc(344), Sc(64), Sc(140), Sc(26));
            btnAiSave.Bounds = new Rectangle(Sc(14), Sc(98), Sc(82), Sc(26));
            btnAiDetect.Bounds = new Rectangle(Sc(104), Sc(98), Sc(162), Sc(26));
            btnAiTest.Bounds = new Rectangle(Sc(274), Sc(98), Sc(82), Sc(26));
            btnAiDemoFill.Bounds = new Rectangle(Sc(364), Sc(98), Sc(82), Sc(26));
            if (lblAiStatus != null) lblAiStatus.Bounds = new Rectangle(Sc(456), Sc(100), Math.Max(Sc(120), insideW - Sc(466)), Sc(22));

            int footY = Math.Max(Sc(440), ph - Sc(20));
            int inputH = Sc(28);
            int inputY = footY - Sc(6) - inputH;
            int quickH = Sc(24);
            int quickY = inputY - Sc(4) - quickH;
            lblAiFoot.Bounds = new Rectangle(Sc(8), footY, pw - Sc(16), Sc(16));
            txtAiInput.Bounds = new Rectangle(Sc(8), inputY, Math.Max(Sc(160), pw - Sc(16) - Sc(112)), inputH);
            btnAiSend.Bounds = new Rectangle(pw - Sc(8) - Sc(100), inputY - Sc(1), Sc(100), Sc(28));

            int gap = Sc(5);
            int totalBase = 0;
            foreach (int w0 in aiQuickBaseWidths) totalBase += Sc(w0);
            int totalW = totalBase + gap * (btnAiQuick.Length - 1);
            int extra = Math.Max(0, (pw - Sc(16)) - totalW);
            int addEach = extra / btnAiQuick.Length;
            int rem = extra % btnAiQuick.Length;
            int qx = Sc(8);
            for (int i = 0; i < btnAiQuick.Length; i++)
            {
                int bw = Sc(aiQuickBaseWidths[i]) + addEach + (i < rem ? 1 : 0);
                btnAiQuick[i].Bounds = new Rectangle(qx, quickY, bw, quickH);
                qx += bw + gap;
            }

            bool propVisible = aiProposalActive;
            int propH = Sc(166);
            int propY = quickY - propH - Sc(4);
            if (panelAiProposal != null)
                panelAiProposal.Bounds = new Rectangle(Sc(8), propY, pw - Sc(16), propH);
            int chatBottom = propVisible ? (propY - Sc(4)) : (quickY - Sc(4));
            int chatY = Sc(144);
            rtbAiChat.Bounds = new Rectangle(Sc(12), chatY, Math.Max(Sc(120), pw - Sc(24)), Math.Max(Sc(90), chatBottom - chatY));

            if (panelAiProposal != null)
            {
                int ppw = panelAiProposal.Width;
                if (lblAiProposalTitle != null)
                    lblAiProposalTitle.Bounds = new Rectangle(Sc(8), Sc(4), Math.Max(Sc(100), ppw - Sc(16)), Sc(18));
                if (clbAiActions != null)
                    clbAiActions.Bounds = new Rectangle(Sc(6), Sc(24), Math.Max(Sc(120), ppw - Sc(12)), Sc(92));
                if (txtAiCmd != null)
                    txtAiCmd.Bounds = new Rectangle(Sc(6), Sc(24), Math.Max(Sc(120), ppw - Sc(12)), Sc(92));
                int btnH = Sc(26);
                int btnY = Sc(120);
                int btnW = Sc(96);
                int cmdW = Sc(116);
                int rightX = ppw - Sc(6);
                btnAiCancel.Bounds = new Rectangle(rightX - btnW, btnY, btnW, btnH);
                btnAiConfirm.Bounds = new Rectangle(rightX - btnW * 2 - Sc(6), btnY, btnW, btnH);
                btnAiRunCmd.Bounds = new Rectangle(rightX - btnW, btnY, btnW, btnH);
                btnAiFillCmd.Bounds = new Rectangle(rightX - btnW - Sc(6) - cmdW, btnY, cmdW, btnH);
                if (lblAiProposalNote != null)
                    lblAiProposalNote.Bounds = new Rectangle(Sc(8), Sc(148), Math.Max(Sc(100), ppw - Sc(16)), Sc(15));
            }
        }

        void OnAiPageShown()
        {
            if (panelAiProposal != null) panelAiProposal.Visible = aiProposalActive;
            if (panelAi != null) ApplyAiResponsiveLayout(panelAi.Width, panelAi.Height);
            UpdateAiProposalButtonsSafe();
            if (!aiBusy && txtAiInput != null && txtAiInput.Enabled)
            {
                txtAiInput.Focus();
                txtAiInput.SelectionStart = txtAiInput.TextLength;
            }
        }

        void UpdateAiChannelState(bool connected)
        {
            UpdateAiProposalButtonsSafe();
        }

        void UpdateAiProposalButtonsSafe()
        {
            if (IsDisposed || panelAi == null || panelAiProposal == null) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action(UpdateAiProposalButtonsSafe)); } catch { }
                return;
            }
            if (!aiProposalActive) return;
            if (aiProposalCommand)
            {
                bool canFill = !aiBusy && !string.IsNullOrEmpty(aiPendingCommand);
                bool canRun = !aiBusy && channelReady && !cmdRunning && !string.IsNullOrEmpty(aiPendingCommand);
                btnAiFillCmd.Enabled = canFill;
                btnAiRunCmd.Enabled = canRun;
                btnAiRunCmd.BackColor = canRun ? Color.FromArgb(23, 179, 108) : Color.FromArgb(58, 64, 78);
                btnAiRunCmd.ForeColor = canRun ? Color.White : Color.FromArgb(150, 158, 172);
                lblAiProposalNote.Text = canRun
                    ? "可先填入③自定义命令页修改，也可直接执行（只读查看类命令更安全）。"
                    : (channelReady ? (cmdRunning ? "③命令页正在执行命令，等它结束再试。" : "空闲后可执行。") : "车机离线：可以点「填入③命令页」先存着，通道连通后再发送。");
            }
            else
            {
                int checkedCount = 0;
                try { checkedCount = clbAiActions.CheckedItems.Count; } catch { }
                bool canWrite = !aiBusy && channelReady && cfgLoaded && !cfgBusy && !cfgFetching && checkedCount > 0;
                btnAiConfirm.Enabled = canWrite;
                btnAiConfirm.BackColor = canWrite ? Color.FromArgb(23, 179, 108) : Color.FromArgb(58, 64, 78);
                btnAiConfirm.ForeColor = canWrite ? Color.White : Color.FromArgb(150, 158, 172);
                if (!channelReady) lblAiProposalNote.Text = "车机离线：先连上 SSH 通道才能写入；现在可以先勾选查看。";
                else if (!cfgLoaded || cfgFetching) lblAiProposalNote.Text = "配置表还没读取完成，稍等自动读取后再确认写入。";
                else if (cfgBusy) lblAiProposalNote.Text = "正在处理配置写入，请稍候…";
                else if (checkedCount == 0) lblAiProposalNote.Text = "请至少勾选一项要写入的配置。";
                else lblAiProposalNote.Text = "只写入勾选项；写入后会回读校验，并记录到 backups\\config_changes.csv。";
            }
        }

        void SetAiBusy(bool b, string status)
        {
            aiBusy = b;
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action(delegate { SetAiBusy(b, status); })); } catch { }
                return;
            }
            btnAiSave.Enabled = !b;
            btnAiDetect.Enabled = !b;
            btnAiTest.Enabled = !b;
            btnAiDemoFill.Enabled = !b;
            btnAiSend.Enabled = !b;
            btnAiSend.BackColor = b ? Color.FromArgb(58, 64, 78) : Color.FromArgb(23, 179, 108);
            btnAiSend.ForeColor = b ? Color.FromArgb(150, 158, 172) : Color.White;
            foreach (Button qb in btnAiQuick) qb.Enabled = !b;
            if (status != null) ShowAiStatus(status, false);
            UpdateAiProposalButtonsSafe();
        }

        void ShowAiStatus(string text, bool error)
        {
            if (IsDisposed || lblAiStatus == null) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action<string, bool>(ShowAiStatus), text, error); } catch { }
                return;
            }
            lblAiStatus.Text = text ?? "";
            lblAiStatus.ForeColor = error ? Color.FromArgb(255, 135, 120) : Color.FromArgb(125, 215, 165);
        }

        void MarkAiConfigDirty()
        {
            if (aiSuppressEvents) return;
            aiCfgSaved = false;
            if (!aiBusy) ShowAiStatus("配置有改动，点「保存配置」后生效（发消息时也会自动保存）", false);
        }

        bool IsAiReasoningModel(string model)
        {
            string m = (model ?? "").ToLowerInvariant();
            return Regex.IsMatch(m, @"(reasoner|thinking|(^|[-_/])o[134]([-_/]|$)|gpt-5|(^|[-_/])r1([-_/]|$))");
        }

        string PickDefaultAiModel(List<string> models)
        {
            if (models == null || models.Count == 0) return "";
            string[] prefers = new string[] { "gpt-4o-mini", "gpt-4o", "deepseek-chat", "gpt-5-mini", "qwen-plus", "qwen-turbo", "claude-sonnet", "claude-3" };
            foreach (string pref in prefers)
            {
                foreach (string m in models)
                    if (m.IndexOf(pref, StringComparison.OrdinalIgnoreCase) >= 0) return m;
            }
            foreach (string m in models)
                if (!IsAiReasoningModel(m)) return m;
            return models[0];
        }

        void OnAiModelChanged()
        {
            if (aiSuppressEvents) return;
            string model = cmbAiModel.SelectedItem == null ? "" : cmbAiModel.SelectedItem.ToString();
            if (model.Length > 0)
            {
                aiSuppressEvents = true;
                string want = IsAiReasoningModel(model) ? "中" : AiReasonAuto;
                int idx = cmbAiReasoning.Items.IndexOf(want);
                if (idx >= 0) cmbAiReasoning.SelectedIndex = idx;
                aiSuppressEvents = false;
            }
            MarkAiConfigDirty();
        }

        void FillAiDemo()
        {
            if (aiBusy) return;
            aiSuppressEvents = true;
            txtAiBaseUrl.Text = "https://relay.example.com/v1";
            txtAiApiKey.Text = "sk-preview-demo-key";
            cmbAiModel.Items.Clear();
            string[] demo = new string[] { "gpt-4o-mini", "gpt-4o", "gpt-5-mini", "deepseek-chat", "deepseek-reasoner", "qwen-plus", "claude-sonnet-4" };
            foreach (string m in demo) cmbAiModel.Items.Add(m);
            cmbAiModel.SelectedItem = "gpt-4o-mini";
            cmbAiReasoning.SelectedItem = AiReasonAuto;
            aiSuppressEvents = false;
            aiCfgSaved = false;
            ShowAiStatus("已填入示例，请替换成你的真实中转地址和 Key 后保存", false);
        }

        bool ValidateAiBaseAndKey(out string error)
        {
            error = "";
            string baseUrl = (txtAiBaseUrl.Text ?? "").Trim();
            string key = (txtAiApiKey.Text ?? "").Trim();
            if (baseUrl.Length == 0) { error = "请填写 API 中转地址"; return false; }
            if (!Regex.IsMatch(baseUrl, @"^https?://[^\s]+$", RegexOptions.IgnoreCase)) { error = "中转地址必须以 http:// 或 https:// 开头"; return false; }
            if (key.Length == 0) { error = "请填写 API Key"; return false; }
            return true;
        }

        bool SaveAiConfigFromUi(bool showMessage)
        {
            string err;
            if (!ValidateAiBaseAndKey(out err))
            {
                ShowAiStatus(err, true);
                if (showMessage) MessageBox.Show(err, "API 配置不完整", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            string model = cmbAiModel.SelectedItem == null ? "" : cmbAiModel.SelectedItem.ToString().Trim();
            if (model.Length == 0)
            {
                string msg = "请先点「自动检测模型和推理等级」选择模型，或手动选择模型";
                ShowAiStatus(msg, true);
                if (showMessage) MessageBox.Show(msg, "还没选模型", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            string reasoning = cmbAiReasoning.SelectedItem == null ? AiReasonAuto : cmbAiReasoning.SelectedItem.ToString();
            aiCfgBaseUrl = (txtAiBaseUrl.Text ?? "").Trim();
            aiCfgApiKey = (txtAiApiKey.Text ?? "").Trim();
            aiCfgModel = model;
            aiCfgReasoning = reasoning;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(AiConfigPath));
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("baseUrl=" + aiCfgBaseUrl.Replace("\r", "").Replace("\n", ""));
                sb.AppendLine("apiKey=" + aiCfgApiKey.Replace("\r", "").Replace("\n", ""));
                sb.AppendLine("model=" + aiCfgModel.Replace("\r", "").Replace("\n", ""));
                sb.AppendLine("reasoning=" + aiCfgReasoning.Replace("\r", "").Replace("\n", ""));
                File.WriteAllText(AiConfigPath, sb.ToString(), new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                ShowAiStatus("保存配置到本机失败：" + ex.Message, true);
                if (showMessage) MessageBox.Show("保存配置失败：\n" + ex.Message, "保存失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            aiCfgSaved = true;
            ShowAiStatus("配置已保存：模型 " + aiCfgModel + " · 推理 " + aiCfgReasoning, false);
            return true;
        }

        void LoadAiConfigFromFile()
        {
            try
            {
                if (!File.Exists(AiConfigPath))
                {
                    ShowAiStatus("未配置 API 中转：请填写中转地址、API Key 并检测模型", false);
                    return;
                }
                string baseUrl = "", key = "", model = "", reasoning = AiReasonAuto;
                foreach (string raw in File.ReadAllLines(AiConfigPath, Encoding.UTF8))
                {
                    int eq = raw.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = raw.Substring(0, eq).Trim();
                    string v = raw.Substring(eq + 1).Trim();
                    if (k == "baseUrl") baseUrl = v;
                    else if (k == "apiKey") key = v;
                    else if (k == "model") model = v;
                    else if (k == "reasoning") reasoning = v;
                }
                aiSuppressEvents = true;
                txtAiBaseUrl.Text = baseUrl;
                txtAiApiKey.Text = key;
                if (model.Length > 0)
                {
                    cmbAiModel.Items.Clear();
                    cmbAiModel.Items.Add(model);
                    cmbAiModel.SelectedItem = model;
                }
                if (cmbAiReasoning.Items.IndexOf(reasoning) >= 0) cmbAiReasoning.SelectedItem = reasoning;
                else cmbAiReasoning.SelectedIndex = 0;
                aiSuppressEvents = false;
                aiCfgBaseUrl = baseUrl;
                aiCfgApiKey = key;
                aiCfgModel = model;
                aiCfgReasoning = cmbAiReasoning.SelectedItem == null ? AiReasonAuto : cmbAiReasoning.SelectedItem.ToString();
                aiCfgSaved = baseUrl.Length > 0 && key.Length > 0 && model.Length > 0;
                if (aiCfgSaved) ShowAiStatus("已读取上次保存的配置：模型 " + model + " · 推理 " + aiCfgReasoning, false);
                else ShowAiStatus("上次保存的配置不完整，请重新填写并检测模型", true);
            }
            catch (Exception ex)
            {
                aiCfgSaved = false;
                ShowAiStatus("读取本机 AI 配置失败：" + ex.Message, true);
            }
        }

        static string AiNormalizeRoot(string baseUrl)
        {
            string s = (baseUrl ?? "").Trim().TrimEnd('/');
            if (s.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase))
                s = s.Substring(0, s.Length - "/chat/completions".Length).TrimEnd('/');
            if (!Regex.IsMatch(s, @"/v\d+$", RegexOptions.IgnoreCase)) s += "/v1";
            return s;
        }

        static string ClipInline(string s, int maxLen)
        {
            if (s == null) return "";
            string t = s.Replace("\r", " ").Replace("\n", " ").Trim();
            while (t.IndexOf("  ", StringComparison.Ordinal) >= 0) t = t.Replace("  ", " ");
            if (t.Length > maxLen) t = t.Substring(0, Math.Max(1, maxLen - 1)) + "…";
            return t;
        }

        static bool HttpText(string url, string method, string bearer, string jsonBody, int timeoutMs, out string body, out int statusCode, out string error)
        {
            body = ""; statusCode = 0; error = "";
            try
            {
                try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch { }
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = method;
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                req.Accept = "application/json";
                req.UserAgent = "OneClickRootSSH/1.0";
                req.ServicePoint.Expect100Continue = false;
                if (!string.IsNullOrEmpty(bearer)) req.Headers["Authorization"] = "Bearer " + bearer;
                if (!string.IsNullOrEmpty(jsonBody))
                {
                    req.ContentType = "application/json; charset=utf-8";
                    byte[] data = Encoding.UTF8.GetBytes(jsonBody);
                    req.ContentLength = data.Length;
                    using (Stream rs = req.GetRequestStream()) rs.Write(data, 0, data.Length);
                }
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    statusCode = (int)resp.StatusCode;
                    using (Stream st = resp.GetResponseStream())
                    using (StreamReader sr = new StreamReader(st, Encoding.UTF8))
                        body = sr.ReadToEnd();
                }
                return statusCode >= 200 && statusCode < 300;
            }
            catch (WebException wex)
            {
                HttpWebResponse resp = wex.Response as HttpWebResponse;
                if (resp != null)
                {
                    try
                    {
                        statusCode = (int)resp.StatusCode;
                        using (Stream st = resp.GetResponseStream())
                        using (StreamReader sr = new StreamReader(st, Encoding.UTF8))
                            body = sr.ReadToEnd();
                    }
                    catch { }
                    finally { try { resp.Close(); } catch { } }
                }
                if (statusCode == 401) error = "API Key 无效或无权限（HTTP 401）" + (body.Length > 0 ? "：" + ClipInline(body, 160) : "");
                else if (statusCode == 404) error = "接口地址不对（HTTP 404），请检查中转地址，例如 https://你的中转/v1";
                else if (statusCode == 0) error = "网络连接失败：" + wex.Message;
                else error = "HTTP " + statusCode + (body.Length > 0 ? "：" + ClipInline(body, 180) : "：" + wex.Message);
                return false;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        bool TryFetchAiModels(string baseUrl, string apiKey, out List<string> models, out string error, out int elapsedMs)
        {
            models = new List<string>();
            error = "";
            elapsedMs = 0;
            string root = AiNormalizeRoot(baseUrl);
            string url = root + "/models";
            DateTime t0 = DateTime.Now;
            string body; int status;
            bool ok = HttpText(url, "GET", apiKey, null, 15000, out body, out status, out error);
            elapsedMs = (int)Math.Max(0, (DateTime.Now - t0).TotalMilliseconds);
            if (!ok) return false;
            try
            {
                MatchCollection mc = Regex.Matches(body ?? "", "\"id\"\\s*:\\s*\"([^\"]+)\"");
                HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (Match m in mc)
                {
                    string id = m.Groups[1].Value.Trim();
                    if (id.Length == 0) continue;
                    if (seen.Add(id)) models.Add(id);
                }
            }
            catch { }
            models.Sort(StringComparer.OrdinalIgnoreCase);
            if (models.Count == 0)
            {
                error = "接口返回里没有模型列表，请确认中转地址是否正确（通常以 /v1 结尾）";
                return false;
            }
            return true;
        }

        void DetectAiModelsAndReasoning()
        {
            if (aiBusy) return;
            string err;
            if (!ValidateAiBaseAndKey(out err))
            {
                ShowAiStatus(err, true);
                AppendAiChat("系统", err, Color.FromArgb(255, 170, 120), false);
                return;
            }
            string baseUrl = txtAiBaseUrl.Text.Trim();
            string key = txtAiApiKey.Text.Trim();
            SetAiBusy(true, "正在请求中转模型列表…");
            AppendAiChat("系统", "正在自动检测可用模型和推理等级…", Color.FromArgb(150, 170, 195), false);
            Task.Run(delegate
            {
                List<string> models; string error; int ms;
                bool ok = TryFetchAiModels(baseUrl, key, out models, out error, out ms);
                PostUi(delegate
                {
                    SetAiBusy(false, null);
                    if (!ok)
                    {
                        ShowAiStatus("检测模型失败：" + error, true);
                        AppendAiChat("系统", "检测模型失败：" + error, Color.FromArgb(255, 135, 120), false);
                        return;
                    }
                    aiSuppressEvents = true;
                    cmbAiModel.Items.Clear();
                    foreach (string m in models) cmbAiModel.Items.Add(m);
                    string pick = PickDefaultAiModel(models);
                    cmbAiModel.SelectedItem = pick;
                    string reason = IsAiReasoningModel(pick) ? "中" : AiReasonAuto;
                    int ridx = cmbAiReasoning.Items.IndexOf(reason);
                    if (ridx >= 0) cmbAiReasoning.SelectedIndex = ridx;
                    aiSuppressEvents = false;
                    aiCfgSaved = false;
                    string msg = "检测到 " + models.Count + " 个模型：已自动选用 " + pick + " · 推理等级：" + reason + "（用时 " + ms + " ms）";
                    ShowAiStatus(msg, false);
                    AppendAiChat("系统", msg, Color.FromArgb(125, 215, 165), false);
                });
            });
        }

        void TestAiConnection()
        {
            if (aiBusy) return;
            string err;
            if (!ValidateAiBaseAndKey(out err))
            {
                ShowAiStatus(err, true);
                return;
            }
            string baseUrl = txtAiBaseUrl.Text.Trim();
            string key = txtAiApiKey.Text.Trim();
            SetAiBusy(true, "正在测试 API 中转连接…");
            Task.Run(delegate
            {
                List<string> models; string error; int ms;
                bool ok = TryFetchAiModels(baseUrl, key, out models, out error, out ms);
                PostUi(delegate
                {
                    SetAiBusy(false, null);
                    if (!ok)
                    {
                        ShowAiStatus("连接失败：" + error, true);
                        AppendAiChat("系统", "测试连接失败：" + error, Color.FromArgb(255, 135, 120), false);
                    }
                    else
                    {
                        string msg = "连接成功 · 延迟 " + ms + " ms · 可用模型 " + models.Count + " 个";
                        ShowAiStatus(msg, false);
                        AppendAiChat("系统", msg, Color.FromArgb(125, 215, 165), false);
                    }
                });
            });
        }

        void AppendAiChat(string who, string text, Color color, bool bold)
        {
            if (IsDisposed || rtbAiChat == null) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action<string, string, Color, bool>(AppendAiChat), who, text, color, bold); } catch { }
                return;
            }
            try
            {
                if (rtbAiChat.TextLength > 200000)
                {
                    rtbAiChat.Clear();
                    rtbAiChat.AppendText("（历史对话过长，已清空旧内容）\r\n\r\n");
                }
                rtbAiChat.SelectionStart = rtbAiChat.TextLength;
                rtbAiChat.SelectionLength = 0;
                rtbAiChat.SelectionColor = color;
                rtbAiChat.SelectionFont = bold ? aiChatBold : aiChatRegular;
                rtbAiChat.AppendText("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + who + "：" + (text ?? "") + "\r\n");
                rtbAiChat.SelectionStart = rtbAiChat.TextLength;
                rtbAiChat.ScrollToCaret();
            }
            catch { }
        }

        void ClearAiChat()
        {
            if (aiBusy) return;
            rtbAiChat.Clear();
            rtbAiChat.SelectionColor = Color.FromArgb(215, 224, 238);
            rtbAiChat.SelectionFont = aiChatRegular;
            rtbAiChat.AppendText("对话已清空。\r\n\r\n");
            HideAiProposalClean();
        }

        List<ConfigItem> CollectAiCandidates(string prompt)
        {
            List<ConfigItem> result = new List<ConfigItem>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Action<string> addKey = delegate(string k)
            {
                ConfigItem it;
                if (!cfgByKey.TryGetValue(k, out it)) return;
                if (it.Kind == 0 || it.Locked) return;
                if (seen.Add(it.Key)) result.Add(it);
            };
            string p = (prompt ?? "").ToLowerInvariant();
            if (p.Contains("fsd") || prompt.Contains("自动驾驶") || prompt.Contains("辅助驾驶") || prompt.Contains("可视化"))
            {
                addKey("FEATURE_fullSelfDriving");
                addKey("FEATURE_enableUnrealApViz");
                addKey("GUI_enableFSDFunctions");
                addKey("GUI_fsdAppAllowed");
                addKey("GUI_fsdControlEnabled");
                addKey("GUI_fsdSpeedProfileActive");
            }
            if (prompt.Contains("摄像头") || prompt.Contains("实时查看") || p.Contains("camviewer")) addKey("FEATURE_CamViewerServiceEnabled");
            if (prompt.Contains("弹窗") || prompt.Contains("软件更新") || prompt.Contains("更新提示") || prompt.Contains("ota"))
            {
                addKey("GUI_suppressSoftwareUpdatePopup");
                addKey("GUI_suppressEarlyUpdatePopup");
                addKey("GUI_softwareUpdateWifiWait");
                addKey("GUI_disableAutopilotUploadForSoftwareUpdate");
            }
            if (prompt.Contains("上传")) { addKey("GUI_disableAutopilotUploadForSoftwareUpdate"); addKey("FEATURE_fullSelfDriving"); }
            if (p.Contains("wifi") || p.Contains("wi-fi") || prompt.Contains("无线") || prompt.Contains("热点"))
            {
                addKey("GUI_softwareUpdateWifiWait");
                addKey("FEATURE_LimitAutoJoinRssi");
            }
            if (prompt.Contains("语言") || prompt.Contains("英文") || prompt.Contains("中文")) addKey("GUI_language");
            if (prompt.Contains("记录仪") || prompt.Contains("行车记录")) addKey("FEATURE_allowDashcamOverride");
            if (p.Contains("a2b") || prompt.Contains("音频")) addKey("FEATURE_audioCheckA2bAfterRepump");

            string cleaned = prompt ?? "";
            string[] stopWords = new string[] { "请", "帮我", "一下", "把", "打开", "开启", "关闭", "关掉", "设置", "改成", "改为", "换成", "修改", "调成", "设置成", "的", "了", "吗", "可以", "能不能", "想要", "我要", "车机", "配置", "开关", "功能", "选项", "现在", "然后", "并且", "以及", "如何", "怎么", "能不能", "能否", "想要" };
            foreach (string sw in stopWords) cleaned = cleaned.Replace(sw, " ");
            cleaned = Regex.Replace(cleaned, @"[，。！？、,.!?:：;；()（）\[\]【】\s]+", " ");
            List<string> terms = new List<string>();
            HashSet<string> termSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Action<string> addTerm = delegate(string t)
            {
                t = (t ?? "").Trim().ToLowerInvariant();
                if (t.Length < 2) return;
                if (termSeen.Add(t)) terms.Add(t);
            };
            foreach (string tok in cleaned.Split(' '))
            {
                addTerm(tok);
                if (tok.Length >= 3 && Regex.IsMatch(tok, @"[\u4e00-\u9fff]"))
                {
                    for (int i = 0; i + 2 <= tok.Length; i++) addTerm(tok.Substring(i, 2));
                    if (tok.Length >= 4)
                        for (int i = 0; i + 3 <= tok.Length; i++) addTerm(tok.Substring(i, 3));
                }
            }
            if (terms.Count > 0)
            {
                List<KeyValuePair<int, ConfigItem>> scored = new List<KeyValuePair<int, ConfigItem>>();
                foreach (ConfigItem it in cfgItems)
                {
                    if (it.Kind == 0 || it.Locked || seen.Contains(it.Key)) continue;
                    string hay = (it.Key + " " + it.Description + " " + it.Category + " " + it.Module).ToLowerInvariant();
                    int score = 0;
                    foreach (string term in terms)
                    {
                        if (term.Length >= 2 && hay.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0)
                            score += term.Length >= 3 ? 3 : 2;
                    }
                    if (score > 0) scored.Add(new KeyValuePair<int, ConfigItem>(score, it));
                }
                scored.Sort(delegate(KeyValuePair<int, ConfigItem> a, KeyValuePair<int, ConfigItem> b)
                {
                    int c = b.Key.CompareTo(a.Key);
                    if (c != 0) return c;
                    return a.Value.Seq.CompareTo(b.Value.Seq);
                });
                for (int i = 0; i < scored.Count && result.Count < 32; i++)
                {
                    ConfigItem it = scored[i].Value;
                    if (seen.Add(it.Key)) result.Add(it);
                }
            }
            if (result.Count > 32) result = result.GetRange(0, 32);
            return result;
        }

        string BuildAiSystemPrompt(List<ConfigItem> candidates)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("你是车机配置助手。只能根据下面提供的候选配置给出修改建议，禁止编造配置键名。");
            sb.AppendLine("候选配置（每行：KEY | 中文说明 | 类型 | 当前值）：");
            if (candidates == null || candidates.Count == 0)
            {
                sb.AppendLine("（没有匹配到候选配置）");
            }
            else
            {
                foreach (ConfigItem it in candidates)
                {
                    string kind = it.Kind == 1 ? "开关" : "文本";
                    sb.Append(it.Key).Append(" | ")
                      .Append(ClipInline(it.Description, 70)).Append(" | ")
                      .Append(kind).Append(" | ")
                      .Append(ClipInline(it.CurrentVal, 80)).AppendLine();
                }
            }
            sb.AppendLine("用户可能要求修改配置，也可能只是询问或让你生成一条查看系统/磁盘/文件/进程信息的 Linux 命令。");
            sb.AppendLine("只输出一个 JSON 对象，不要输出 markdown 代码块，不要输出多余解释。格式必须严格为：");
            sb.AppendLine("{\"reply\":\"给用户的简短中文说明\",\"actions\":[{\"key\":\"候选里的KEY\",\"value\":\"true/false或文本\",\"reason\":\"修改原因\"}],\"command\":\"\"}");
            sb.AppendLine("规则：");
            sb.AppendLine("1. 只能从候选配置里选 key；没有合适的项时 actions 必须是空数组 []。");
            sb.AppendLine("2. 开关的 value 只能是 true 或 false；文本保持原样，不要加引号。");
            sb.AppendLine("3. 如果用户只是想查看系统/磁盘/内存/版本/目录/文件/进程/IP/温度或运行时间，在 command 字段生成一条单行 Linux 只读命令；否则 command 给空字符串 \"\"。");
            sb.AppendLine("4. 不要给只读项或锁定项生成改动。");
            return sb.ToString();
        }

        bool CallAiChat(string baseUrl, string apiKey, string model, string reasoning, string systemPrompt, string userPrompt, out AiApiResult result, out string error)
        {
            result = null;
            error = "";
            string root = AiNormalizeRoot(baseUrl);
            string url = root + "/chat/completions";
            string effort = "";
            if (reasoning == "低") effort = "low";
            else if (reasoning == "中") effort = "medium";
            else if (reasoning == "高") effort = "high";
            string body; int status; string httpErr;
            bool ok = PostAiChat(url, apiKey, model, effort, systemPrompt, userPrompt, out body, out status, out httpErr);
            if (!ok && effort.Length > 0 && (status == 400 || status == 422))
            {
                string retryBody; int retryStatus; string retryErr;
                if (PostAiChat(url, apiKey, model, "", systemPrompt, userPrompt, out retryBody, out retryStatus, out retryErr))
                {
                    ok = true; body = retryBody; status = retryStatus; httpErr = "";
                }
            }
            if (!ok)
            {
                error = httpErr.Length > 0 ? httpErr : "HTTP " + status;
                return false;
            }
            string content = ExtractAiResponseContent(body, out error);
            if (content == null) return false;
            string parsedErr;
            result = ParseAiReplyContent(content, out parsedErr);
            return true;
        }

        bool PostAiChat(string url, string apiKey, string model, string effort, string systemPrompt, string userPrompt, out string body, out int statusCode, out string error)
        {
            JavaScriptSerializer ser = new JavaScriptSerializer();
            ser.MaxJsonLength = 8 * 1024 * 1024;
            Dictionary<string, object> payload = new Dictionary<string, object>();
            payload["model"] = model;
            List<Dictionary<string, string>> msgs = new List<Dictionary<string, string>>();
            Dictionary<string, string> sm = new Dictionary<string, string>();
            sm["role"] = "system"; sm["content"] = systemPrompt; msgs.Add(sm);
            Dictionary<string, string> um = new Dictionary<string, string>();
            um["role"] = "user"; um["content"] = userPrompt; msgs.Add(um);
            payload["messages"] = msgs;
            payload["temperature"] = 0.1;
            payload["stream"] = false;
            if (!string.IsNullOrEmpty(effort)) payload["reasoning_effort"] = effort;
            string json = ser.Serialize(payload);
            return HttpText(url, "POST", apiKey, json, 60000, out body, out statusCode, out error);
        }

        string ExtractAiResponseContent(string responseBody, out string error)
        {
            error = "";
            try
            {
                JavaScriptSerializer ser = new JavaScriptSerializer();
                ser.MaxJsonLength = 16 * 1024 * 1024;
                Dictionary<string, object> root = ser.DeserializeObject(responseBody ?? "") as Dictionary<string, object>;
                if (root == null) { error = "AI 返回不是有效 JSON：" + ClipInline(responseBody, 160); return null; }
                object choicesObj;
                if (!root.TryGetValue("choices", out choicesObj) || choicesObj == null)
                {
                    error = "AI 返回缺少 choices：" + ClipInline(responseBody, 180);
                    return null;
                }
                IList choices = choicesObj as IList;
                if (choices == null || choices.Count == 0) { error = "AI 返回的 choices 为空"; return null; }
                Dictionary<string, object> first = choices[0] as Dictionary<string, object>;
                if (first == null) { error = "AI 返回格式异常"; return null; }
                Dictionary<string, object> msg = null;
                object msgObj;
                if (first.TryGetValue("message", out msgObj)) msg = msgObj as Dictionary<string, object>;
                if (msg == null) { error = "AI 返回缺少 message"; return null; }
                string content = "";
                object cObj;
                if (msg.TryGetValue("content", out cObj) && cObj != null) content = Convert.ToString(cObj, CultureInfo.InvariantCulture);
                if (string.IsNullOrWhiteSpace(content) && msg.TryGetValue("reasoning_content", out cObj) && cObj != null)
                    content = Convert.ToString(cObj, CultureInfo.InvariantCulture);
                if (string.IsNullOrWhiteSpace(content)) { error = "AI 返回了空内容"; return null; }
                return content;
            }
            catch (Exception ex)
            {
                error = "解析 AI 返回失败：" + ex.Message;
                return null;
            }
        }

        string ExtractJsonObject(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            string s = raw.Trim();
            s = Regex.Replace(s, "^```[a-zA-Z]*\\s*", "");
            s = Regex.Replace(s, "\\s*```$", "");
            int a = s.IndexOf('{');
            int b = s.LastIndexOf('}');
            if (a >= 0 && b > a) return s.Substring(a, b - a + 1);
            return null;
        }

        AiApiResult ParseAiReplyContent(string content, out string parseError)
        {
            parseError = "";
            AiApiResult r = new AiApiResult();
            string raw = (content ?? "").Trim();
            string json = ExtractJsonObject(raw);
            if (json == null)
            {
                r.Reply = raw;
                return r;
            }
            try
            {
                JavaScriptSerializer ser = new JavaScriptSerializer();
                ser.MaxJsonLength = 8 * 1024 * 1024;
                Dictionary<string, object> d = ser.DeserializeObject(json) as Dictionary<string, object>;
                if (d == null) { r.Reply = raw; return r; }
                object o;
                if (d.TryGetValue("reply", out o) && o != null)
                    r.Reply = Convert.ToString(o, CultureInfo.InvariantCulture);
                if (string.IsNullOrWhiteSpace(r.Reply)) r.Reply = "已收到 AI 回复。";
                if (d.TryGetValue("command", out o) && o != null)
                    r.Command = Convert.ToString(o, CultureInfo.InvariantCulture).Trim();
                if (d.TryGetValue("actions", out o) && o != null)
                {
                    IList arr = o as IList;
                    if (arr != null)
                    {
                        foreach (object item in arr)
                        {
                            Dictionary<string, object> ad = item as Dictionary<string, object>;
                            if (ad == null) continue;
                            AiAction act = new AiAction();
                            object v;
                            if (ad.TryGetValue("key", out v) && v != null) act.Key = Convert.ToString(v, CultureInfo.InvariantCulture).Trim();
                            if (ad.TryGetValue("value", out v) && v != null)
                            {
                                if (v is bool) act.Value = ((bool)v) ? "true" : "false";
                                else act.Value = Convert.ToString(v, CultureInfo.InvariantCulture).Trim();
                            }
                            if (ad.TryGetValue("reason", out v) && v != null) act.Reason = Convert.ToString(v, CultureInfo.InvariantCulture).Trim();
                            if (act.Key.Length > 0) r.Actions.Add(act);
                        }
                    }
                }
                return r;
            }
            catch (Exception ex)
            {
                parseError = ex.Message;
                r.Reply = raw;
                r.Actions.Clear();
                r.Command = "";
                return r;
            }
        }

        string NormalizeAiConfigValue(ConfigItem item, string raw)
        {
            if (item == null || item.Kind == 0 || item.Locked) return null;
            string v = (raw ?? "").Trim();
            if (item.Kind == 1)
            {
                v = v.ToLowerInvariant();
                if (v == "开" || v == "打开" || v == "开启" || v == "on" || v == "1") v = "true";
                else if (v == "关" || v == "关闭" || v == "off" || v == "0") v = "false";
                if (v != "true" && v != "false") return null;
                return v;
            }
            if (v.Length == 0 || v.Length > 4096) return null;
            if (v.IndexOf('\n') >= 0 || v.IndexOf('\r') >= 0 || v.IndexOf('\0') >= 0) return null;
            return v;
        }

        void SendAiMessage(string prompt)
        {
            if (aiBusy) return;
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action<string>(SendAiMessage), prompt); } catch { }
                return;
            }
            prompt = (prompt ?? "").Trim();
            if (prompt.Length == 0) return;
            if (prompt.Length > 2000)
            {
                AppendAiChat("系统", "问题太长，请控制在 2000 字以内。", Color.FromArgb(255, 170, 120), false);
                return;
            }
            if (!aiCfgSaved)
            {
                if (!SaveAiConfigFromUi(false))
                {
                    AppendAiChat("系统", "请先填写 API 中转地址、API Key，并检测/选择模型后再发送。", Color.FromArgb(255, 170, 120), false);
                    return;
                }
            }
            AppendAiChat("你", prompt, Color.FromArgb(110, 220, 255), true);
            txtAiInput.Text = "";
            HideAiProposalClean();
            string baseUrl = aiCfgBaseUrl, apiKey = aiCfgApiKey, model = aiCfgModel, reasoning = aiCfgReasoning;
            List<ConfigItem> candidates = CollectAiCandidates(prompt);
            string systemPrompt = BuildAiSystemPrompt(candidates);
            SetAiBusy(true, "AI 正在分析并匹配配置表…");
            AppendAiChat("系统", "已发送给 AI，候选配置 " + candidates.Count + " 项，请稍候…", Color.FromArgb(150, 170, 195), false);

            Task.Run(delegate
            {
                AiApiResult res; string error;
                bool ok = false;
                try { ok = CallAiChat(baseUrl, apiKey, model, reasoning, systemPrompt, prompt, out res, out error); }
                catch (Exception ex) { ok = false; res = null; error = ex.Message; }
                PostUi(delegate
                {
                    SetAiBusy(false, null);
                    if (!ok || res == null)
                    {
                        ShowAiStatus("AI 请求失败", true);
                        AppendAiChat("系统", "AI 请求失败：" + (error ?? "未知错误"), Color.FromArgb(255, 135, 120), false);
                        return;
                    }
                    ApplyAiApiResult(res, model, reasoning);
                });
            });
        }

        void ApplyAiApiResult(AiApiResult res, string model, string reasoning)
        {
            string who = "AI 助手（" + model + " · 推理：" + reasoning + "）";
            AppendAiChat(who, string.IsNullOrWhiteSpace(res.Reply) ? "已收到回复。" : res.Reply, Color.FromArgb(190, 205, 235), false);

            List<AiSuggestion> sugs = new List<AiSuggestion>();
            int skipped = 0;
            foreach (AiAction act in res.Actions)
            {
                ConfigItem it;
                if (!cfgByKey.TryGetValue(act.Key, out it)) { skipped++; continue; }
                string target = NormalizeAiConfigValue(it, act.Value);
                if (target == null) { skipped++; continue; }
                if (string.Equals((it.CurrentVal ?? "").Trim(), target, StringComparison.OrdinalIgnoreCase))
                {
                    skipped++;
                    continue;
                }
                AiSuggestion s = new AiSuggestion();
                s.Key = it.Key;
                s.Target = target;
                s.Reason = act.Reason ?? "";
                string kind = it.Kind == 1 ? "开关" : "文本";
                s.Display = "[" + kind + "] " + it.Key + " ｜ " + ClipInline(it.Description, 34) + " ｜ "
                    + FormatConfigValue(it.CurrentVal, 28) + " → " + FormatConfigValue(target, 28)
                    + (s.Reason.Length > 0 ? " ｜ " + ClipInline(s.Reason, 30) : "");
                sugs.Add(s);
            }
            if (sugs.Count > 0)
            {
                ShowAiConfigProposal(sugs);
                return;
            }
            string cmd = (res.Command ?? "").Trim();
            if (cmd.Length > 0)
            {
                if (cmd.IndexOf('\n') >= 0 || cmd.IndexOf('\r') >= 0 || cmd.Length > 8000)
                {
                    AppendAiChat("系统", "AI 生成的命令不是单行或过长，已忽略。", Color.FromArgb(255, 170, 120), false);
                    return;
                }
                ShowAiCommandProposal(cmd);
                return;
            }
            if (skipped > 0)
                AppendAiChat("系统", "AI 提到的改动未通过校验（不存在、只读、已相同或值无效），没有可写入项。", Color.FromArgb(255, 170, 120), false);
        }

        void ShowAiConfigProposal(List<AiSuggestion> sugs)
        {
            if (sugs == null || sugs.Count == 0) return;
            aiProposalCommand = false;
            aiPendingCommand = "";
            aiPendingSuggestions = new List<AiSuggestion>(sugs);
            aiProposalActive = true;
            clbAiActions.Items.Clear();
            for (int i = 0; i < sugs.Count; i++)
            {
                clbAiActions.Items.Add(sugs[i].Display, true);
            }
            lblAiProposalTitle.Text = "AI 建议修改以下配置（共 " + sugs.Count + " 项，勾选后点「确认写入」才会真正改）";
            clbAiActions.Visible = true;
            txtAiCmd.Visible = false;
            btnAiConfirm.Visible = true;
            btnAiCancel.Visible = true;
            btnAiFillCmd.Visible = false;
            btnAiRunCmd.Visible = false;
            panelAiProposal.Visible = true;
            if (panelAi != null) ApplyAiResponsiveLayout(panelAi.Width, panelAi.Height);
            UpdateAiProposalButtonsSafe();
            AppendAiChat("系统", "已生成 " + sugs.Count + " 项可改配置，请在下方勾选并确认写入。", Color.FromArgb(125, 215, 165), false);
        }

        void ShowAiCommandProposal(string cmd)
        {
            aiProposalCommand = true;
            aiPendingSuggestions.Clear();
            aiPendingCommand = cmd ?? "";
            aiProposalActive = true;
            txtAiCmd.Text = aiPendingCommand;
            lblAiProposalTitle.Text = "AI 生成的命令（可填入③命令页先修改，也可直接执行）";
            clbAiActions.Visible = false;
            txtAiCmd.Visible = true;
            btnAiConfirm.Visible = false;
            btnAiCancel.Visible = false;
            btnAiFillCmd.Visible = true;
            btnAiRunCmd.Visible = true;
            panelAiProposal.Visible = true;
            if (panelAi != null) ApplyAiResponsiveLayout(panelAi.Width, panelAi.Height);
            UpdateAiProposalButtonsSafe();
            AppendAiChat("系统", "已生成 1 条命令，可在下方选择「填入③命令页」或「直接执行」。", Color.FromArgb(125, 215, 165), false);
        }

        void HideAiProposalClean()
        {
            aiPendingSuggestions.Clear();
            aiPendingCommand = "";
            aiProposalCommand = false;
            aiProposalActive = false;
            if (panelAiProposal != null) panelAiProposal.Visible = false;
            if (panelAi != null && panelAi.Width > 0) ApplyAiResponsiveLayout(panelAi.Width, panelAi.Height);
        }

        void HideAiProposal(string note, Color color)
        {
            HideAiProposalClean();
            if (!string.IsNullOrEmpty(note)) AppendAiChat("系统", note, color, false);
        }

        void FillAiCommandToCmdPage()
        {
            string cmd = aiPendingCommand;
            if (string.IsNullOrEmpty(cmd)) return;
            SwitchPage(2);
            txtCmdInput.Text = cmd;
            txtCmdInput.SelectionStart = txtCmdInput.TextLength;
            txtCmdInput.Focus();
            AppendLog("AI 生成的命令已填入③自定义命令页，可修改后再发送。");
        }

        void RunAiCommandDirectly()
        {
            string cmd = aiPendingCommand;
            if (string.IsNullOrEmpty(cmd)) return;
            if (cmdRunning) { MessageBox.Show("③命令页正在执行命令，请先等它结束。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            if (!channelReady)
            {
                MessageBox.Show("车机 SSH 通道还没连通，不能直接执行。可以点「填入③命令页」先存着。", "未连接", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            SwitchPage(2);
            txtCmdInput.Text = cmd;
            SendCustomCommand();
        }

        void ConfirmAiConfigWrites()
        {
            if (aiBusy || cfgBusy || cfgFetching) return;
            if (!channelReady || !cfgLoaded)
            {
                MessageBox.Show("车机 SSH 通道未连通或配置表还没读取完成，暂时不能写入。", "未连接", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            List<AiWriteJob> jobs = new List<AiWriteJob>();
            for (int ci = 0; ci < clbAiActions.CheckedIndices.Count; ci++)
            {
                int idx = clbAiActions.CheckedIndices[ci];
                if (idx < 0 || idx >= aiPendingSuggestions.Count) continue;
                AiSuggestion s = aiPendingSuggestions[idx];
                ConfigItem it;
                if (!cfgByKey.TryGetValue(s.Key, out it)) continue;
                if (it.Kind == 0 || it.Locked) continue;
                string target = NormalizeAiConfigValue(it, s.Target);
                if (target == null) continue;
                string oldVal = it.CurrentVal ?? "";
                if (string.Equals(oldVal.Trim(), target, StringComparison.OrdinalIgnoreCase)) continue;
                AiWriteJob job = new AiWriteJob();
                job.Key = it.Key; job.OldVal = oldVal; job.Target = target;
                jobs.Add(job);
            }
            if (jobs.Count == 0)
            {
                lblAiProposalNote.Text = "所选项目没有需要写入的变化，或项目已变为只读/已相同。";
                return;
            }
            StringBuilder preview = new StringBuilder();
            foreach (AiWriteJob j in jobs)
            {
                if (preview.Length > 0) preview.Append("；");
                preview.Append(j.Key).Append(": ").Append(FormatConfigValue(j.OldVal, 32)).Append(" → ").Append(FormatConfigValue(j.Target, 32));
            }
            string confirm = "将通过车机 sdv 写入 " + jobs.Count + " 项配置：\n\n" + TrimSshError(preview.ToString()) + "\n\n确认写入？";
            if (MessageBox.Show(confirm, "确认 AI 帮改写入", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;

            List<AiWriteJob> todo = new List<AiWriteJob>(jobs);
            SetCfgBusy(true);
            SetAiBusy(true, "正在写入 " + todo.Count + " 项配置…");
            SetCfgStatus("AI 帮改：正在写入 " + todo.Count + " 项配置…");
            AppendLog("AI 帮改：确认写入 " + todo.Count + " 项配置");
            AppendAiChat("系统", "正在写入 " + todo.Count + " 项配置，请稍候…", Color.FromArgb(150, 170, 195), false);

            Task.Run(delegate
            {
                int sent = 0, fail = 0;
                StringBuilder failKeys = new StringBuilder();
                foreach (AiWriteJob job in todo)
                {
                    try
                    {
                        AppendConfigChangeLog(job.Key, job.OldVal, job.Target, "ai_start");
                        string script = "printf '__TRS_SDV_BEGIN__\\n'; /usr/local/bin/sdv " + ShQuoteConfig(job.Key) + " " + ShQuoteConfig(job.Target)
                            + "; echo \"__TRS_RC=$?\"; printf '__TRS_SDV_END__\\n'";
                        string so = "", se = "";
                        SshExec(script, 20000, out so, out se);
                        bool cmdOk = so.IndexOf("__TRS_RC=0", StringComparison.Ordinal) >= 0;
                        if (cmdOk)
                        {
                            sent++;
                            AppendConfigChangeLog(job.Key, job.OldVal, job.Target, "ai_sent");
                        }
                        else
                        {
                            fail++;
                            if (failKeys.Length < 180) failKeys.Append(job.Key).Append(" ");
                            AppendConfigChangeLog(job.Key, job.OldVal, job.Target, "ai_fail");
                        }
                    }
                    catch
                    {
                        fail++;
                        if (failKeys.Length < 180) failKeys.Append(job.Key).Append(" ");
                        AppendConfigChangeLog(job.Key, job.OldVal, job.Target, "ai_exception");
                    }
                }
                bool readOk = false;
                Dictionary<string, string> fresh = null;
                try
                {
                    string lso = "", lse = "";
                    readOk = SshExec("printf '__TRS_BEGIN__\\n'; /usr/local/bin/ldvs; printf '\\n__TRS_END__\\n'", 30000, out lso, out lse)
                        && ParseLdvs(lso, out fresh);
                }
                catch { readOk = false; }
                bool fReadOk = readOk;
                Dictionary<string, string> fFresh = fresh;
                int fSent = sent;
                int fFail = fail;
                string fFailKeys = failKeys.ToString();
                List<AiWriteJob> fTodo = todo;
                PostUi(delegate
                {
                    if (fReadOk && fFresh != null) ApplyLiveValuesOnly(fFresh);
                    SetCfgBusy(false);
                    SetAiBusy(false, null);
                    int matched = 0, diff = 0;
                    StringBuilder detail = new StringBuilder();
                    if (fReadOk && fFresh != null)
                    {
                        foreach (AiWriteJob job in fTodo)
                        {
                            string rv;
                            if (fFresh.TryGetValue(job.Key, out rv) && string.Equals((rv ?? "").Trim(), job.Target, StringComparison.OrdinalIgnoreCase))
                                matched++;
                            else
                            {
                                diff++;
                                if (detail.Length < 260)
                                {
                                    if (detail.Length > 0) detail.Append("；");
                                    detail.Append(job.Key).Append(" 回读=").Append(FormatConfigValue(rv == null ? "<无此项>" : rv, 36));
                                }
                            }
                        }
                    }
                    string summary = "AI 帮改完成：发送 " + fSent + " 项，失败 " + fFail + " 项";
                    if (fReadOk) summary += "，回读确认 " + matched + " 项" + (diff > 0 ? "，不一致 " + diff + " 项" : "");
                    else summary += "，回读配置表失败";
                    bool allOk = fFail == 0 && fReadOk && diff == 0 && fSent == fTodo.Count;
                    SetCfgStatus(summary, !allOk);
                    AppendLog(summary + (fFailKeys.Length > 0 ? "；失败项：" + fFailKeys : "") + (detail.Length > 0 ? "；" + detail : ""));
                    AppendAiChat("系统", summary + (detail.Length > 0 ? "：" + detail.ToString() : ""), allOk ? Color.FromArgb(125, 215, 165) : Color.FromArgb(255, 170, 120), false);
                    HideAiProposalClean();
                    UpdateConfigDetail();
                    if (!allOk)
                        MessageBox.Show(summary + "\n\n" + (fFailKeys.Length > 0 ? "失败项：" + fFailKeys + "\n" : "") + detail.ToString(), "AI 帮改结果", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                });
            });
        }

        internal string ExerciseAiNetworkForTest(string baseUrl, string key)
        {
            InitConfigCatalog();
            List<string> models; string err; int ms;
            if (!TryFetchAiModels(baseUrl, key, out models, out err, out ms))
                throw new Exception("models: " + err);
            string pick = PickDefaultAiModel(models);
            string reasoning = IsAiReasoningModel(pick) ? "中" : AiReasonAuto;
            string prompt = "打开摄像头实时查看";
            AiApiResult res; string chatErr;
            if (!CallAiChat(baseUrl, key, pick, reasoning, BuildAiSystemPrompt(CollectAiCandidates(prompt)), prompt, out res, out chatErr))
                throw new Exception("chat: " + chatErr);
            if (res == null) throw new Exception("chat result null");
            string prompt2 = "看看系统版本";
            AiApiResult res2; string chatErr2;
            if (!CallAiChat(baseUrl, key, pick, reasoning, BuildAiSystemPrompt(CollectAiCandidates(prompt2)), prompt2, out res2, out chatErr2))
                throw new Exception("chat2: " + chatErr2);
            if (res2 == null || string.IsNullOrEmpty(res2.Command)) throw new Exception("command empty");
            string act0 = res.Actions.Count > 0 ? (res.Actions[0].Key + "=" + res.Actions[0].Value) : "<none>";
            return string.Format("AI_NET_OK models={0} pick={1} reasoning={2} ms={3} actions={4} action0={5} cmd={6} reply={7}",
                models.Count, pick, reasoning, ms, res.Actions.Count, act0, res2.Command, ClipInline(res.Reply, 50));
        }

        internal void SwitchToAiPageForTest()
        {
            SwitchPage(4);
        }

        internal string ExerciseAiPageForTest()
        {
            SwitchToAiPageForTest();
            Application.DoEvents();
            if (panelAi == null || !panelAi.Visible) throw new Exception("AI 页未显示");
            if (cmbAiReasoning == null || cmbAiReasoning.Items.Count < 4) throw new Exception("推理等级下拉未初始化");
            FillAiDemo();
            Application.DoEvents();
            if (cmbAiModel.SelectedItem == null) throw new Exception("示例模型未选中");
            if ((txtAiBaseUrl.Text ?? "").Length == 0) throw new Exception("中转地址输入框不可用");
            string testKey = "FEATURE_CamViewerServiceEnabled";
            ConfigItem it;
            if (!cfgByKey.TryGetValue(testKey, out it))
            {
                foreach (ConfigItem ci in cfgItems)
                {
                    if (ci.Kind == 1 && !ci.Locked) { it = ci; break; }
                }
            }
            if (it == null) throw new Exception("找不到可改测试项");
            AiSuggestion s = new AiSuggestion();
            s.Key = it.Key;
            s.Target = string.Equals(it.CurrentVal, "true", StringComparison.OrdinalIgnoreCase) ? "false" : "true";
            s.Reason = "UI 自检";
            s.Display = "[开关] " + it.Key + " ｜ UI 自检 ｜ " + it.CurrentVal + " → " + s.Target;
            List<AiSuggestion> list = new List<AiSuggestion>();
            list.Add(s);
            ShowAiConfigProposal(list);
            Application.DoEvents();
            if (!panelAiProposal.Visible) throw new Exception("AI 配置建议卡片未显示");
            if (clbAiActions.Items.Count != 1) throw new Exception("AI 建议勾选列表为空");
            if (btnAiConfirm.Enabled && !channelReady) throw new Exception("离线时确认写入按钮不应可用");
            if (rtbAiChat.Width < panelAi.Width - Sc(40)) throw new Exception("AI 对话区没有随窗口铺满");
            ShowAiCommandProposal("uname -a");
            Application.DoEvents();
            if (!txtAiCmd.Visible || txtAiCmd.Text != "uname -a") throw new Exception("AI 命令卡片未显示");
            if (!btnAiFillCmd.Visible || !btnAiRunCmd.Visible) throw new Exception("AI 命令按钮未显示");
            ShowAiConfigProposal(list);
            Application.DoEvents();
            if (!clbAiActions.CheckedItems.Count.Equals(1)) throw new Exception("AI 建议默认勾选失败");
            return "AI_OK ai_input=1 ai_detect_ui=1 ai_proposal=1 ai_cmd=1";
        }
    }
}