using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RootSSHCarPlay
{
    public partial class MainForm
    {
        // ===================== ④ 文件管理（真实 SSH 通道） =====================
        class FmEntry
        {
            public string Name = "";
            public string FullPath = "";
            public bool IsDir;
            public long Size;
            public long Mtime;
            public string Perm = "";
            public string TypeLabel = "";
        }

        class FmListResult
        {
            public List<FmEntry> Entries;
            public string Error = "";
        }

        class FmUploadTask
        {
            public string LocalPath = "";
            public string RemoteDir = "";
            public string RemoteName = "";
            public long Size;
            public long Sent;
            public string Status = "等待上传";
            public double Speed;
            public DateTime StartedAt;
        }

        class FmExportJob
        {
            public FmEntry Entry;
            public string LocalPath = "";
        }

        Panel panelFiles;
        UiButton btnNavFiles = new UiButton();

        Panel fmSide;
        Label lblFmSideTitle, lblFmSideTip;
        Button[] fmQuickButtons = new Button[6];
        string[] fmQuickLabels = new string[] { "根目录", "/home/car", "配置备份", "运行日志", "临时目录", "/usr/local/bin" };
        string[] fmQuickPaths = new string[] { "/", "/home/car", "/home/car/backups", "/var/log", "/tmp", "/usr/local/bin" };

        Panel fmMain, fmQueuePanel;
        Button btnFmUp, btnFmRefresh, btnFmGo;
        Button btnFmUpload, btnFmNewFile, btnFmNewFolder, btnFmCopy, btnFmCut, btnFmPaste, btnFmExport, btnFmRename, btnFmPerm, btnFmDelete;
        Button btnFmRetry, btnFmClear, btnFmCancel;
        Label lblFmPath, lblFmSearch, lblFmStatus, lblFmCount, lblFmQueueSummary, lblFmFoot, lblFmDrop;
        TextBox txtFmPath, txtFmSearch, txtFmLog;
        ListView lvFm, lvFmQueue;
        ProgressBar pbFm;

        ContextMenuStrip fmCtxMenu;
        ToolStripMenuItem fmCtxOpen, fmCtxRestore, fmCtxCopy, fmCtxCut, fmCtxPaste, fmCtxExport;
        ToolStripMenuItem fmCtxRename, fmCtxPerm, fmCtxDelete, fmCtxCopyPath, fmCtxNewFile, fmCtxNewFolder, fmCtxRefresh;
        ToolStripSeparator fmCtxSep1, fmCtxSep2;

        System.Windows.Forms.Timer fmClickTimer;
        FmEntry fmPendingClickEntry = null;
        FmEntry fmCtxEntry = null;

        string fmCurrentPath = "/home/car";
        List<FmEntry> fmEntries = new List<FmEntry>();
        bool fmLoaded = false;
        bool fmBusyList = false;
        bool fmUpdatingList = false;
        bool fmSuppressSearch = false;
        bool fmFirstLoadTriedFallback = false;
        bool fmQueueHasItems = false;
        int fmRefreshSeq = 0;
        string fmStatusText = "通道未连通：文件管理需要 SSH 通道";
        bool fmStatusError = false;
        volatile bool fmClosed = false;

        List<string> fmClipboardPaths = new List<string>();
        bool fmClipboardCut = false;

        readonly object fmSshGate = new object();
        readonly object fmQueueLock = new object();
        List<FmUploadTask> fmTasks = new List<FmUploadTask>();
        volatile bool fmQueueRunning = false;
        volatile bool fmQueueStop = false;
        volatile bool fmCancelRemaining = false;
        volatile bool fmCancelCurrent = false;
        Process fmActiveProc = null;

        void InitializeFilesPage()
        {
            fmSide = new Panel();
            fmSide.BackColor = Color.FromArgb(28, 31, 39);
            fmSide.BorderStyle = BorderStyle.FixedSingle;
            panelFiles.Controls.Add(fmSide);

            lblFmSideTitle = new Label();
            lblFmSideTitle.Text = "常用位置";
            lblFmSideTitle.Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Bold);
            lblFmSideTitle.ForeColor = Color.FromArgb(220, 228, 242);
            fmSide.Controls.Add(lblFmSideTitle);

            for (int i = 0; i < fmQuickButtons.Length; i++)
            {
                Button b = new Button();
                StyleButton(b, fmQuickLabels[i], 0, 0, 108, 28);
                b.Tag = fmQuickPaths[i];
                b.Font = new Font("Microsoft YaHei UI", 8.2F, FontStyle.Regular);
                b.TextAlign = ContentAlignment.MiddleLeft;
                b.Padding = new Padding(6, 0, 0, 0);
                b.Click += (s, e) =>
                {
                    if (!channelReady)
                    {
                        FmSetFmStatus("通道未连通，等「车机隧道 2200」连通后再打开目录。", true);
                        return;
                    }
                    FmNavigatePath((string)((Button)s).Tag);
                };
                fmQuickButtons[i] = b;
                fmSide.Controls.Add(b);
            }

            lblFmSideTip = new Label();
            lblFmSideTip.Text = "通过 SSH 通道 2200 访问车机文件，不需要在车机额外装软件。\r\n\r\n提示：修改保存或删除有内容的文件前，会自动在同目录生成 .bak 备份。";
            lblFmSideTip.ForeColor = Color.FromArgb(140, 152, 172);
            lblFmSideTip.Font = new Font("Microsoft YaHei UI", 8F, FontStyle.Regular);
            fmSide.Controls.Add(lblFmSideTip);

            fmMain = new Panel();
            fmMain.BackColor = Color.FromArgb(24, 26, 32);
            fmMain.AllowDrop = true;
            panelFiles.Controls.Add(fmMain);

            btnFmUp = new Button();
            StyleButton(btnFmUp, "↑ 上一级", 0, 0, 56, 26);
            btnFmUp.Font = new Font("Microsoft YaHei UI", 8.2F, FontStyle.Regular);
            btnFmUp.Click += (s, e) =>
            {
                if (!channelReady) return;
                FmNavigate(FmParentPath(fmCurrentPath), true);
            };
            fmMain.Controls.Add(btnFmUp);

            btnFmRefresh = new Button();
            StyleButton(btnFmRefresh, "刷新", 0, 0, 52, 26);
            btnFmRefresh.Font = new Font("Microsoft YaHei UI", 8.2F, FontStyle.Regular);
            btnFmRefresh.Click += (s, e) => { if (channelReady) FmRefreshCurrent(true); };
            fmMain.Controls.Add(btnFmRefresh);

            lblFmPath = new Label();
            lblFmPath.Text = "路径";
            lblFmPath.ForeColor = Color.FromArgb(180, 190, 208);
            lblFmPath.TextAlign = ContentAlignment.MiddleLeft;
            fmMain.Controls.Add(lblFmPath);

            txtFmPath = new TextBox();
            txtFmPath.BackColor = Color.FromArgb(38, 42, 52);
            txtFmPath.ForeColor = Color.White;
            txtFmPath.BorderStyle = BorderStyle.FixedSingle;
            txtFmPath.Font = new Font("Consolas", 9.2F, FontStyle.Regular);
            txtFmPath.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; FmGoFromInput(); }
            };
            fmMain.Controls.Add(txtFmPath);

            btnFmGo = new Button();
            StyleButton(btnFmGo, "前往", 0, 0, 48, 26);
            btnFmGo.Font = new Font("Microsoft YaHei UI", 8.2F, FontStyle.Regular);
            btnFmGo.Click += (s, e) => FmGoFromInput();
            fmMain.Controls.Add(btnFmGo);

            lblFmSearch = new Label();
            lblFmSearch.Text = "搜索";
            lblFmSearch.ForeColor = Color.FromArgb(180, 190, 208);
            lblFmSearch.TextAlign = ContentAlignment.MiddleLeft;
            fmMain.Controls.Add(lblFmSearch);

            txtFmSearch = new TextBox();
            txtFmSearch.BackColor = Color.FromArgb(38, 42, 52);
            txtFmSearch.ForeColor = Color.White;
            txtFmSearch.BorderStyle = BorderStyle.FixedSingle;
            txtFmSearch.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular);
            txtFmSearch.TextChanged += (s, e) => { if (!fmSuppressSearch) FmRenderFmList(); };
            fmMain.Controls.Add(txtFmSearch);

            lvFm = new ListView();
            lvFm.Name = "lvFm";
            lvFm.View = View.Details;
            lvFm.CheckBoxes = true;
            lvFm.FullRowSelect = true;
            lvFm.MultiSelect = true;
            lvFm.HideSelection = false;
            lvFm.HeaderStyle = ColumnHeaderStyle.Nonclickable;
            lvFm.BackColor = Color.FromArgb(30, 33, 41);
            lvFm.ForeColor = Color.FromArgb(220, 226, 240);
            lvFm.BorderStyle = BorderStyle.FixedSingle;
            lvFm.Columns.Add("名称", 260);
            lvFm.Columns.Add("大小", 72);
            lvFm.Columns.Add("修改时间", 122);
            lvFm.Columns.Add("权限", 50);
            lvFm.Columns.Add("类型", 76);
            lvFm.AllowDrop = true;
            lvFm.ItemChecked += (s, e) => { if (!fmUpdatingList) FmUpdateFmCount(); };
            lvFm.SelectedIndexChanged += (s, e) => { if (!fmUpdatingList) FmUpdateFmCount(); };
            lvFm.MouseDown += (s, e) =>
            {
                if (e.Button == MouseButtons.Right)
                {
                    ListViewHitTestInfo hit = lvFm.HitTest(e.Location);
                    if (hit.Item != null)
                    {
                        fmCtxEntry = hit.Item.Tag as FmEntry;
                        fmUpdatingList = true;
                        if (!hit.Item.Checked)
                        {
                            foreach (ListViewItem it in lvFm.Items) it.Checked = false;
                        }
                        fmUpdatingList = false;
                        lvFm.SelectedItems.Clear();
                        hit.Item.Selected = true;
                        FmUpdateFmCount();
                    }
                    else
                    {
                        fmCtxEntry = null;
                        lvFm.SelectedItems.Clear();
                    }
                }
            };
            lvFm.MouseUp += (s, e) =>
            {
                if (e.Button != MouseButtons.Left || e.Clicks != 1) return;
                ListViewHitTestInfo hit = lvFm.HitTest(e.Location);
                if (hit.Item == null) return;
                if (e.X < Sc(24)) return;
                int col = -1;
                for (int i = 0; i < hit.Item.SubItems.Count; i++)
                {
                    if (hit.Item.SubItems[i] == hit.SubItem) { col = i; break; }
                }
                if (col != 0) return;
                fmPendingClickEntry = hit.Item.Tag as FmEntry;
                fmClickTimer.Stop();
                fmClickTimer.Start();
            };
            lvFm.MouseDoubleClick += (s, e) =>
            {
                if (e.Button != MouseButtons.Left) return;
                fmClickTimer.Stop();
                fmPendingClickEntry = null;
                ListViewHitTestInfo hit = lvFm.HitTest(e.Location);
                if (hit.Item != null)
                {
                    FmEntry en = hit.Item.Tag as FmEntry;
                    if (en != null) FmActivateEntry(en);
                }
            };
            lvFm.DragEnter += FmDragEnter;
            lvFm.DragOver += FmDragOver;
            lvFm.DragLeave += FmDragLeave;
            lvFm.DragDrop += FmDragDrop;
            fmMain.DragEnter += FmDragEnter;
            fmMain.DragOver += FmDragOver;
            fmMain.DragLeave += FmDragLeave;
            fmMain.DragDrop += FmDragDrop;
            fmMain.Controls.Add(lvFm);

            lblFmDrop = new Label();
            lblFmDrop.Text = "松开鼠标，上传到当前目录";
            lblFmDrop.TextAlign = ContentAlignment.MiddleCenter;
            lblFmDrop.BackColor = Color.FromArgb(30, 92, 66);
            lblFmDrop.ForeColor = Color.White;
            lblFmDrop.Font = new Font("Microsoft YaHei UI", 11F, FontStyle.Bold);
            lblFmDrop.BorderStyle = BorderStyle.FixedSingle;
            lblFmDrop.Visible = false;
            fmMain.Controls.Add(lblFmDrop);
            lblFmDrop.BringToFront();

            btnFmUpload = new Button();
            StyleButton(btnFmUpload, "上传文件", 0, 0, 72, 28);
            btnFmUpload.Font = new Font("Microsoft YaHei UI", 8.2F, FontStyle.Regular);
            btnFmUpload.BackColor = Color.FromArgb(36, 110, 78);
            btnFmUpload.Click += (s, e) => FmChooseUploadFiles();
            fmMain.Controls.Add(btnFmUpload);

            btnFmNewFile = new Button();
            StyleButton(btnFmNewFile, "新建文件", 0, 0, 68, 28);
            btnFmNewFile.Font = new Font("Microsoft YaHei UI", 8.2F, FontStyle.Regular);
            btnFmNewFile.Click += (s, e) => FmNewTextFile();
            fmMain.Controls.Add(btnFmNewFile);

            btnFmNewFolder = new Button();
            StyleButton(btnFmNewFolder, "新建文件夹", 0, 0, 76, 28);
            btnFmNewFolder.Font = new Font("Microsoft YaHei UI", 8.2F, FontStyle.Regular);
            btnFmNewFolder.Click += (s, e) => FmNewFolder();
            fmMain.Controls.Add(btnFmNewFolder);

            btnFmCopy = new Button();
            StyleButton(btnFmCopy, "复制", 0, 0, 42, 28);
            btnFmCopy.Font = new Font("Microsoft YaHei UI", 8.2F, FontStyle.Regular);
            btnFmCopy.Click += (s, e) => FmCopySelected(false);
            fmMain.Controls.Add(btnFmCopy);

            btnFmCut = new Button();
            StyleButton(btnFmCut, "剪切", 0, 0, 42, 28);
            btnFmCut.Font = new Font("Microsoft YaHei UI", 8.2F, FontStyle.Regular);
            btnFmCut.Click += (s, e) => FmCopySelected(true);
            fmMain.Controls.Add(btnFmCut);

            btnFmPaste = new Button();
            StyleButton(btnFmPaste, "粘贴", 0, 0, 42, 28);
            btnFmPaste.Font = new Font("Microsoft YaHei UI", 8.2F, FontStyle.Regular);
            btnFmPaste.Click += (s, e) => FmPasteClipboard(fmCurrentPath);
            fmMain.Controls.Add(btnFmPaste);

            btnFmExport = new Button();
            StyleButton(btnFmExport, "导出", 0, 0, 42, 28);
            btnFmExport.Font = new Font("Microsoft YaHei UI", 8.2F, FontStyle.Regular);
            btnFmExport.Click += (s, e) => FmExportSelected();
            fmMain.Controls.Add(btnFmExport);

            btnFmRename = new Button();
            StyleButton(btnFmRename, "重命名", 0, 0, 50, 28);
            btnFmRename.Font = new Font("Microsoft YaHei UI", 8.2F, FontStyle.Regular);
            btnFmRename.Click += (s, e) => FmRenameSelected();
            fmMain.Controls.Add(btnFmRename);

            btnFmPerm = new Button();
            StyleButton(btnFmPerm, "权限", 0, 0, 42, 28);
            btnFmPerm.Font = new Font("Microsoft YaHei UI", 8.2F, FontStyle.Regular);
            btnFmPerm.Click += (s, e) => FmPermissionsSelected();
            fmMain.Controls.Add(btnFmPerm);

            btnFmDelete = new Button();
            StyleButton(btnFmDelete, "删除", 0, 0, 42, 28);
            btnFmDelete.Font = new Font("Microsoft YaHei UI", 8.2F, FontStyle.Regular);
            btnFmDelete.Click += (s, e) => FmDeleteSelected();
            fmMain.Controls.Add(btnFmDelete);

            lblFmStatus = new Label();
            lblFmStatus.AutoSize = false;
            lblFmStatus.AutoEllipsis = true;
            lblFmStatus.TextAlign = ContentAlignment.MiddleLeft;
            lblFmStatus.ForeColor = Color.FromArgb(255, 190, 90);
            lblFmStatus.Text = fmStatusText;
            fmMain.Controls.Add(lblFmStatus);

            lblFmCount = new Label();
            lblFmCount.AutoSize = false;
            lblFmCount.AutoEllipsis = true;
            lblFmCount.TextAlign = ContentAlignment.MiddleRight;
            lblFmCount.ForeColor = Color.FromArgb(150, 160, 178);
            lblFmCount.Text = "";
            fmMain.Controls.Add(lblFmCount);

            fmQueuePanel = new Panel();
            fmQueuePanel.BackColor = Color.FromArgb(28, 31, 39);
            fmQueuePanel.Visible = false;
            fmMain.Controls.Add(fmQueuePanel);

            lblFmQueueSummary = new Label();
            lblFmQueueSummary.AutoSize = false;
            lblFmQueueSummary.AutoEllipsis = true;
            lblFmQueueSummary.ForeColor = Color.FromArgb(170, 200, 235);
            lblFmQueueSummary.TextAlign = ContentAlignment.MiddleLeft;
            lblFmQueueSummary.Text = "上传队列";
            fmQueuePanel.Controls.Add(lblFmQueueSummary);

            btnFmRetry = new Button();
            StyleButton(btnFmRetry, "重试失败项", 0, 0, 84, 22);
            btnFmRetry.Font = new Font("Microsoft YaHei UI", 7.8F, FontStyle.Regular);
            btnFmRetry.Click += (s, e) => FmRetryFailedTasks();
            fmQueuePanel.Controls.Add(btnFmRetry);

            btnFmClear = new Button();
            StyleButton(btnFmClear, "清空队列", 0, 0, 84, 22);
            btnFmClear.Font = new Font("Microsoft YaHei UI", 7.8F, FontStyle.Regular);
            btnFmClear.Click += (s, e) => FmClearQueue();
            fmQueuePanel.Controls.Add(btnFmClear);

            pbFm = new ProgressBar();
            pbFm.Minimum = 0;
            pbFm.Maximum = 1000;
            pbFm.Style = ProgressBarStyle.Continuous;
            fmQueuePanel.Controls.Add(pbFm);

            btnFmCancel = new Button();
            StyleButton(btnFmCancel, "取消全部", 0, 0, 68, 22);
            btnFmCancel.Font = new Font("Microsoft YaHei UI", 7.8F, FontStyle.Regular);
            btnFmCancel.Click += (s, e) => FmCancelQueue();
            fmQueuePanel.Controls.Add(btnFmCancel);

            lvFmQueue = new ListView();
            lvFmQueue.View = View.Details;
            lvFmQueue.FullRowSelect = true;
            lvFmQueue.HideSelection = false;
            lvFmQueue.HeaderStyle = ColumnHeaderStyle.Nonclickable;
            lvFmQueue.BackColor = Color.FromArgb(18, 22, 30);
            lvFmQueue.ForeColor = Color.FromArgb(215, 224, 238);
            lvFmQueue.BorderStyle = BorderStyle.FixedSingle;
            lvFmQueue.Font = new Font("Microsoft YaHei UI", 8.2F, FontStyle.Regular);
            lvFmQueue.Columns.Add("文件", 190);
            lvFmQueue.Columns.Add("状态", 170);
            lvFmQueue.Columns.Add("进度", 60);
            lvFmQueue.Columns.Add("速度 / 剩余", 160);
            fmQueuePanel.Controls.Add(lvFmQueue);

            txtFmLog = new TextBox();
            txtFmLog.Multiline = true;
            txtFmLog.ReadOnly = true;
            txtFmLog.ScrollBars = ScrollBars.Vertical;
            txtFmLog.BackColor = Color.FromArgb(14, 16, 20);
            txtFmLog.ForeColor = Color.FromArgb(200, 212, 230);
            txtFmLog.BorderStyle = BorderStyle.FixedSingle;
            txtFmLog.Font = new Font("Consolas", 8.8F, FontStyle.Regular);
            fmMain.Controls.Add(txtFmLog);

            lblFmFoot = new Label();
            lblFmFoot.AutoSize = false;
            lblFmFoot.AutoEllipsis = true;
            lblFmFoot.ForeColor = Color.FromArgb(135, 145, 165);
            lblFmFoot.Font = new Font("Microsoft YaHei UI", 8F, FontStyle.Regular);
            lblFmFoot.Text = "提示：单击文件夹进入，单击文本文件直接编辑；勾选左侧复选框可多选；右键有完整菜单；把电脑文件拖进列表即可上传；修改保存或删除有内容的文件前会自动备份为 .bak。";
            fmMain.Controls.Add(lblFmFoot);

            fmClickTimer = new System.Windows.Forms.Timer();
            fmClickTimer.Interval = 230;
            fmClickTimer.Tick += (s, e) =>
            {
                fmClickTimer.Stop();
                FmEntry en = fmPendingClickEntry;
                fmPendingClickEntry = null;
                if (en != null) FmActivateEntry(en);
            };

            InitializeFmContextMenu();
            lvFm.ContextMenuStrip = fmCtxMenu;
            fmCtxMenu.Opening += FmCtxOpening;

            FmEnableDrop(fmSide);
            FmEnableDrop(txtFmLog);
            FmEnableDrop(fmQueuePanel);
            FmEnableDrop(lvFmQueue);
            FmEnableDrop(lblFmFoot);
            FmEnableDrop(lblFmStatus);
            FmEnableDrop(lblFmCount);
            FmEnableDrop(lblFmDrop);

            AppendFmLog("文件管理已就绪：通道连通后可浏览、编辑、上传、导出和修改车机文件。");
            FmRenderQueue();
            FmUpdateEnableStates();
        }

        void PostScaleFilesPage()
        {
        }

        void InitializeFmContextMenu()
        {
            fmCtxMenu = new ContextMenuStrip();
            fmCtxMenu.ShowImageMargin = false;
            fmCtxMenu.BackColor = Color.FromArgb(34, 38, 48);
            fmCtxMenu.ForeColor = Color.White;
            fmCtxMenu.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular);

            fmCtxOpen = FmMakeCtxItem("打开并编辑");
            fmCtxOpen.Click += (s, e) => { FmEntry en = fmCtxEntry; if (en != null) FmActivateEntry(en); };
            fmCtxRestore = FmMakeCtxItem("从备份还原");
            fmCtxRestore.Click += (s, e) => { FmEntry en = fmCtxEntry; if (en != null) FmRestoreBackup(en); };
            fmCtxSep1 = new ToolStripSeparator();

            fmCtxCopy = FmMakeCtxItem("复制");
            fmCtxCopy.Click += (s, e) => FmCopySelected(false);
            fmCtxCut = FmMakeCtxItem("剪切");
            fmCtxCut.Click += (s, e) => FmCopySelected(true);
            fmCtxPaste = FmMakeCtxItem("粘贴到当前目录");
            fmCtxPaste.Click += (s, e) =>
            {
                if (fmCtxEntry != null && fmCtxEntry.IsDir) FmPasteClipboard(fmCtxEntry.FullPath);
                else FmPasteClipboard(fmCurrentPath);
            };
            fmCtxExport = FmMakeCtxItem("导出到电脑");
            fmCtxExport.Click += (s, e) => FmExportSelected();
            fmCtxRename = FmMakeCtxItem("重命名");
            fmCtxRename.Click += (s, e) => FmRenameSelected();
            fmCtxPerm = FmMakeCtxItem("修改权限");
            fmCtxPerm.Click += (s, e) => FmPermissionsSelected();
            fmCtxDelete = FmMakeCtxItem("删除");
            fmCtxDelete.Click += (s, e) => FmDeleteSelected();
            fmCtxCopyPath = FmMakeCtxItem("复制完整路径");
            fmCtxCopyPath.Click += (s, e) =>
            {
                string p = fmCtxEntry != null ? fmCtxEntry.FullPath : fmCurrentPath;
                try { Clipboard.SetText(p); FmSetFmStatus("已复制路径：" + p, false); AppendFmLog("已复制路径：" + p); }
                catch (Exception ex) { MessageBox.Show(this, "复制到剪贴板失败：" + ex.Message, "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            };
            fmCtxSep2 = new ToolStripSeparator();

            fmCtxNewFile = FmMakeCtxItem("新建文本文件");
            fmCtxNewFile.Click += (s, e) => FmNewTextFile();
            fmCtxNewFolder = FmMakeCtxItem("新建文件夹");
            fmCtxNewFolder.Click += (s, e) => FmNewFolder();
            fmCtxRefresh = FmMakeCtxItem("刷新当前目录");
            fmCtxRefresh.Click += (s, e) => { if (channelReady) FmRefreshCurrent(true); };

            fmCtxMenu.Items.AddRange(new ToolStripItem[]
            {
                fmCtxOpen, fmCtxRestore, fmCtxSep1,
                fmCtxCopy, fmCtxCut, fmCtxPaste, fmCtxExport, fmCtxRename, fmCtxPerm, fmCtxDelete, fmCtxCopyPath,
                fmCtxSep2, fmCtxNewFile, fmCtxNewFolder, fmCtxRefresh
            });
        }

        ToolStripMenuItem FmMakeCtxItem(string text)
        {
            ToolStripMenuItem it = new ToolStripMenuItem(text);
            it.BackColor = Color.FromArgb(34, 38, 48);
            it.ForeColor = Color.White;
            return it;
        }

        
        void FmCtxOpening(object sender, System.ComponentModel.CancelEventArgs e)
        {
            bool has = fmCtxEntry != null;
            fmCtxOpen.Visible = has;
            fmCtxRestore.Visible = has && !fmCtxEntry.IsDir;
            fmCtxOpen.Text = (has && fmCtxEntry.IsDir) ? "进入文件夹" : "打开并编辑";
            if (has && !fmCtxEntry.IsDir)
            {
                if (fmCtxEntry.Name.EndsWith(".bak", StringComparison.Ordinal))
                {
                    fmCtxRestore.Text = "还原此备份";
                    fmCtxRestore.Enabled = channelReady;
                }
                else
                {
                    fmCtxRestore.Text = "从备份还原";
                    bool hasBak = fmEntries.Any(delegate(FmEntry x) { return !x.IsDir && x.Name == fmCtxEntry.Name + ".bak"; });
                    fmCtxRestore.Enabled = channelReady && hasBak;
                }
            }
            fmCtxSep1.Visible = has;
            fmCtxCopy.Visible = has;
            fmCtxCut.Visible = has;
            fmCtxExport.Visible = has;
            fmCtxRename.Visible = has;
            fmCtxPerm.Visible = has;
            fmCtxDelete.Visible = has;
            fmCtxCopy.Enabled = channelReady && has;
            fmCtxCut.Enabled = channelReady && has;
            fmCtxExport.Enabled = channelReady && has;
            fmCtxRename.Enabled = channelReady && has;
            fmCtxPerm.Enabled = channelReady && has;
            fmCtxDelete.Enabled = channelReady && has;
            fmCtxOpen.Enabled = channelReady && has;
            fmCtxCopyPath.Visible = true;
            fmCtxCopyPath.Enabled = true;
            fmCtxPaste.Visible = !has || (fmCtxEntry != null && fmCtxEntry.IsDir);
            fmCtxPaste.Text = has ? "粘贴到此文件夹" : "粘贴到当前目录";
            fmCtxPaste.Enabled = channelReady && fmClipboardPaths.Count > 0;
            fmCtxSep2.Visible = !has;
            fmCtxNewFile.Visible = !has;
            fmCtxNewFolder.Visible = !has;
            fmCtxRefresh.Visible = !has;
            fmCtxNewFile.Enabled = channelReady;
            fmCtxNewFolder.Enabled = channelReady;
            fmCtxRefresh.Enabled = channelReady;
        }

        void ApplyFilesResponsiveLayout(int pw, int ph)
        {
            if (panelFiles == null || fmMain == null || fmSide == null) return;
            pw = Math.Max(pw, Sc(560));
            ph = Math.Max(ph, Sc(400));
            int pad = Sc(4);
            int sideW = Sc(128);
            fmSide.Bounds = new Rectangle(pad, pad, sideW, ph - pad * 2);
            lblFmSideTitle.Bounds = new Rectangle(Sc(8), Sc(8), sideW - Sc(16), Sc(22));
            for (int i = 0; i < fmQuickButtons.Length; i++)
            {
                fmQuickButtons[i].Bounds = new Rectangle(Sc(8), Sc(36) + i * Sc(34), sideW - Sc(16), Sc(28));
            }
            int tipY = Sc(36) + fmQuickButtons.Length * Sc(34) + Sc(4);
            int tipH = Math.Max(Sc(60), fmSide.Height - tipY - Sc(8));
            lblFmSideTip.Bounds = new Rectangle(Sc(8), tipY, sideW - Sc(16), tipH);

            int mx = pad + sideW + Sc(6);
            int mw = Math.Max(Sc(400), pw - mx - pad);
            int mh = Math.Max(Sc(360), ph - pad * 2);
            fmMain.Bounds = new Rectangle(mx, pad, mw, mh);

            int gap = Sc(4);
            int rowH = Sc(26);
            int rowY = Sc(2);
            int x = 0;
            btnFmUp.Bounds = new Rectangle(x, rowY, Sc(66), rowH); x += Sc(66) + gap;
            btnFmRefresh.Bounds = new Rectangle(x, rowY, Sc(52), rowH); x += Sc(52) + gap;
            lblFmPath.Bounds = new Rectangle(x, rowY, Sc(32), rowH); x += Sc(32) + Sc(2);
            int fixedOther = Sc(66) + gap + Sc(52) + gap + Sc(32) + Sc(2) + gap + Sc(48) + gap + Sc(32) + Sc(2);
            int boxTotal = Math.Max(Sc(120), mw - fixedOther);
            int pathW = Math.Max(Sc(110), (int)(boxTotal * 0.57));
            int searchW = Math.Max(Sc(70), boxTotal - pathW);
            txtFmPath.Bounds = new Rectangle(x, rowY + Sc(1), pathW, Sc(24)); x += pathW + gap;
            btnFmGo.Bounds = new Rectangle(x, rowY, Sc(48), rowH); x += Sc(48) + gap;
            lblFmSearch.Bounds = new Rectangle(x, rowY, Sc(32), rowH); x += Sc(32) + Sc(2);
            txtFmSearch.Bounds = new Rectangle(x, rowY + Sc(1), searchW, Sc(24));

            int footH = Sc(18);
            int footY = mh - footH;
            lblFmFoot.Bounds = new Rectangle(0, footY, mw, footH);

            bool qVis = fmQueueHasItems;
            int logH = qVis ? Math.Max(Sc(60), (int)(mh * 0.155)) : Math.Max(Sc(80), (int)(mh * 0.27));
            int logY = footY - Sc(4) - logH;
            txtFmLog.Bounds = new Rectangle(0, logY, mw, logH);

            int yQueue = logY;
            if (qVis && fmQueuePanel != null)
            {
                int qH = Sc(130);
                yQueue = logY - Sc(4) - qH;
                fmQueuePanel.Bounds = new Rectangle(0, yQueue, mw, qH);
                int btnW = Sc(84);
                int btnH = Sc(22);
                int gap2 = Sc(4);
                btnFmClear.Bounds = new Rectangle(mw - btnW, 0, btnW, btnH);
                btnFmRetry.Bounds = new Rectangle(mw - btnW * 2 - gap2, 0, btnW, btnH);
                lblFmQueueSummary.Bounds = new Rectangle(0, 0, Math.Max(Sc(100), mw - btnW * 2 - gap2 - Sc(8)), btnH);
                int cancelW = Sc(68);
                pbFm.Bounds = new Rectangle(0, Sc(24), Math.Max(Sc(60), mw - cancelW - Sc(6)), Sc(8));
                btnFmCancel.Bounds = new Rectangle(mw - cancelW, Sc(18), cancelW, btnH);
                lvFmQueue.Bounds = new Rectangle(0, Sc(42), mw, Math.Max(Sc(40), qH - Sc(42)));
                try
                {
                    int qOtherW = Sc(170) + Sc(60) + Sc(170);
                    lvFmQueue.Columns[0].Width = Math.Max(Sc(100), mw - qOtherW - Sc(6));
                    lvFmQueue.Columns[1].Width = Sc(170);
                    lvFmQueue.Columns[2].Width = Sc(60);
                    lvFmQueue.Columns[3].Width = Sc(170);
                }
                catch { }
            }

            int statusH = Sc(18);
            int statusY = yQueue - Sc(4) - statusH;
            lblFmCount.Bounds = new Rectangle(mw - Sc(190), statusY, Sc(190), statusH);
            lblFmStatus.Bounds = new Rectangle(0, statusY, Math.Max(Sc(80), mw - Sc(196)), statusH);

            int actionH = Sc(28);
            int actionY = statusY - Sc(4) - actionH;
            Button[] acts = new Button[] { btnFmUpload, btnFmNewFile, btnFmNewFolder, btnFmCopy, btnFmCut, btnFmPaste, btnFmExport, btnFmRename, btnFmPerm, btnFmDelete };
            int[] baseW = new int[] { 72, 68, 76, 42, 42, 42, 42, 50, 42, 42 };
            int gap3 = Sc(4);
            int totalBase = gap3 * (acts.Length - 1);
            for (int i = 0; i < baseW.Length; i++) totalBase += Sc(baseW[i]);
            int extra = Math.Max(0, mw - totalBase);
            int addEach = extra / acts.Length;
            int rem = extra % acts.Length;
            int ax = 0;
            for (int i = 0; i < acts.Length; i++)
            {
                int bw = Sc(baseW[i]) + addEach + (i < rem ? 1 : 0);
                acts[i].Bounds = new Rectangle(ax, actionY, bw, actionH);
                ax += bw + gap3;
            }

            int listY = Sc(34);
            int listH = Math.Max(Sc(120), actionY - Sc(6) - listY);
            lvFm.Bounds = new Rectangle(0, listY, mw, listH);
            if (lblFmDrop != null)
            {
                lblFmDrop.Bounds = new Rectangle(Sc(10), listY + Sc(12), Math.Max(Sc(100), mw - Sc(20)), Sc(42));
                if (lblFmDrop.Visible) lblFmDrop.BringToFront();
            }
            try
            {
                int fixedCols = Sc(72) + Sc(122) + Sc(50) + Sc(76);
                lvFm.Columns[0].Width = Math.Max(Sc(110), lvFm.Width - fixedCols - Sc(24));
                lvFm.Columns[1].Width = Sc(72);
                lvFm.Columns[2].Width = Sc(122);
                lvFm.Columns[3].Width = Sc(50);
                lvFm.Columns[4].Width = Sc(76);
            }
            catch { }
        }

        void OnFilesPageShown()
        {
            FmUpdateEnableStates();
            if (channelReady)
            {
                if (!fmLoaded && !fmBusyList) FmNavigate(fmCurrentPath, true);
                else FmRefreshQueueOnly();
                bool hasWaiting = false;
                lock (fmQueueLock) { hasWaiting = fmTasks.Any(delegate(FmUploadTask t) { return t.Status == "等待上传"; }); }
                if (hasWaiting && !fmQueueRunning) FmStartQueue();
            }
            FmUpdateStatusVisual();
        }

        void UpdateFilesChannelState(bool connected)
        {
            if (fmClosed || panelFiles == null || panelFiles.IsDisposed) return;
            if (!connected)
            {
                lock (fmQueueLock)
                {
                    fmQueueStop = true;
                    fmCancelCurrent = true;
                    if (fmActiveProc != null)
                    {
                        try { fmActiveProc.Kill(); } catch { }
                    }
                }
                AppendFmLog("SSH 通道已断开，文件操作暂停。");
                FmSetFmStatus("通道未连通：文件管理需要 SSH 通道（当前显示上次列表）", true);
                FmUpdateEnableStates();
                FmRenderQueue();
                return;
            }
            lock (fmQueueLock) { fmQueueStop = false; }
            AppendFmLog("SSH 通道 2200 已连通，文件管理就绪。");
            FmSetFmStatus("通道已连通，可以浏览和修改文件", false);
            FmUpdateEnableStates();
            if (panelFiles.Visible && !fmBusyList) FmRefreshCurrent(true);
            bool hasWaiting = false;
            lock (fmQueueLock) { hasWaiting = fmTasks.Any(delegate(FmUploadTask t) { return t.Status == "等待上传"; }); }
            if (hasWaiting && !fmQueueRunning) FmStartQueue();
        }

        void FmUpdateEnableStates()
        {
            if (btnFmUp == null) return;
            bool on = channelReady && !fmBusyList;
            btnFmUp.Enabled = on && fmCurrentPath != "/";
            btnFmRefresh.Enabled = on;
            btnFmGo.Enabled = on;
            btnFmUpload.Enabled = on;
            btnFmNewFile.Enabled = on;
            btnFmNewFolder.Enabled = on;
            btnFmCopy.Enabled = on;
            btnFmCut.Enabled = on;
            btnFmPaste.Enabled = on && fmClipboardPaths.Count > 0;
            btnFmExport.Enabled = on;
            btnFmRename.Enabled = on;
            btnFmPerm.Enabled = on;
            btnFmDelete.Enabled = on;
            for (int i = 0; i < fmQuickButtons.Length; i++)
            {
                if (fmQuickButtons[i] != null) fmQuickButtons[i].Enabled = channelReady;
            }
            bool anyFailed = false;
            lock (fmQueueLock)
            {
                foreach (FmUploadTask t in fmTasks)
                {
                    if (t.Status.StartsWith("失败", StringComparison.Ordinal)) { anyFailed = true; break; }
                }
            }
            if (btnFmRetry != null) btnFmRetry.Enabled = !fmQueueRunning && anyFailed;
            if (btnFmClear != null) btnFmClear.Enabled = !fmQueueRunning && fmTasks.Count > 0;
            if (btnFmCancel != null) btnFmCancel.Enabled = fmQueueRunning;
            if (btnFmUpload != null) btnFmUpload.BackColor = on ? Color.FromArgb(36, 110, 78) : Color.FromArgb(58, 64, 78);
            if (panelFiles != null) panelFiles.Cursor = fmBusyList ? Cursors.WaitCursor : Cursors.Default;
        }

        void FmSetFmStatus(string text, bool error)
        {
            fmStatusText = text ?? "";
            fmStatusError = error;
            if (lblFmStatus != null && !lblFmStatus.IsDisposed) lblFmStatus.Text = fmStatusText;
            FmUpdateStatusVisual();
        }

        void FmUpdateStatusVisual()
        {
            if (lblFmStatus == null || lblFmStatus.IsDisposed) return;
            lblFmStatus.ForeColor = fmStatusError ? Color.FromArgb(255, 130, 120) : (channelReady ? Color.FromArgb(125, 215, 165) : Color.FromArgb(255, 190, 90));
        }

        void FmUpdateFmCount()
        {
            if (lblFmCount == null || lblFmCount.IsDisposed || lvFm == null) return;
            int shown = lvFm.Items.Count;
            int checkedCount = 0;
            try { checkedCount = lvFm.CheckedItems.Count; } catch { }
            string s = "共 " + shown + " 项";
            if (shown != fmEntries.Count) s += "（筛选后）";
            s += " · 已勾选 " + checkedCount + " 项";
            lblFmCount.Text = s;
        }

        void AppendFmLog(string text)
        {
            try
            {
                if (txtFmLog == null || txtFmLog.IsDisposed) return;
                if (txtFmLog.InvokeRequired)
                {
                    try { txtFmLog.BeginInvoke(new Action<string>(AppendFmLog), text); } catch { }
                    return;
                }
                string line = "[" + DateTime.Now.ToString("HH:mm:ss") + "] " + (text ?? "") + "\r\n";
                if (txtFmLog.TextLength > 60000) txtFmLog.Text = txtFmLog.Text.Substring(txtFmLog.TextLength - 30000);
                txtFmLog.AppendText(line);
                txtFmLog.SelectionStart = txtFmLog.TextLength;
                txtFmLog.ScrollToCaret();
            }
            catch { }
        }

        void FmUi(Action action)
        {
            if (action == null || fmClosed || IsDisposed) return;
            try
            {
                if (InvokeRequired) BeginInvoke(action);
                else action();
            }
            catch { }
        }

        void FmSetListBusy(bool busy)
        {
            fmBusyList = busy;
            FmUpdateEnableStates();
        }

        // ===================== 路径与格式化 =====================
        static string FmQ(string s)
        {
            return "'" + (s ?? "").Replace("'", "'\\''") + "'";
        }

        static string FmWinArg(string arg)
        {
            if (arg == null) arg = "";
            StringBuilder sb = new StringBuilder();
            sb.Append('"');
            int bs = 0;
            foreach (char c in arg)
            {
                if (c == '\\') { bs++; continue; }
                if (c == '"')
                {
                    sb.Append('\\', bs * 2 + 1);
                    sb.Append('"');
                    bs = 0;
                    continue;
                }
                if (bs > 0) { sb.Append('\\', bs); bs = 0; }
                sb.Append(c);
            }
            sb.Append('\\', bs * 2);
            sb.Append('"');
            return sb.ToString();
        }

        static string FmNormalizePath(string raw)
        {
            if (raw == null) return "";
            raw = raw.Trim();
            if (raw.Length == 0 || raw.IndexOf('\0') >= 0 || raw.IndexOf('\n') >= 0 || raw.IndexOf('\r') >= 0) return "";
            raw = raw.Replace('\\', '/');
            string[] parts = raw.Split('/');
            List<string> st = new List<string>();
            foreach (string p in parts)
            {
                if (p.Length == 0 || p == ".") continue;
                if (p == "..")
                {
                    if (st.Count > 0) st.RemoveAt(st.Count - 1);
                    continue;
                }
                st.Add(p);
            }
            return "/" + string.Join("/", st.ToArray());
        }

        static string FmJoin(string dir, string name)
        {
            if (dir == null || dir.Length == 0) dir = "/";
            if (dir == "/") return "/" + name;
            return dir.TrimEnd('/') + "/" + name;
        }

        static string FmParentPath(string path)
        {
            if (string.IsNullOrEmpty(path) || path == "/") return "/";
            int idx = path.LastIndexOf('/');
            if (idx <= 0) return "/";
            return path.Substring(0, idx);
        }

        static string FmBaseName(string path)
        {
            if (string.IsNullOrEmpty(path)) return "";
            int idx = path.LastIndexOf('/');
            if (idx < 0) return path;
            if (idx == path.Length - 1) return "";
            return path.Substring(idx + 1);
        }

        static bool FmIsProtectedPath(string path)
        {
            string p = FmNormalizePath(path);
            string[] ps = new string[] { "/", "/home", "/home/car", "/tmp", "/var", "/var/log", "/usr", "/usr/local", "/usr/local/bin", "/etc", "/bin", "/sbin", "/lib", "/lib64", "/lib32", "/root", "/dev", "/proc", "/sys", "/boot", "/run", "/opt", "/mnt", "/media" };
            foreach (string x in ps) if (p == x) return true;
            return false;
        }

        static bool FmValidNewName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            if (name.Length > 200) return false;
            if (name == "." || name == "..") return false;
            if (name.IndexOf('/') >= 0 || name.IndexOf('\\') >= 0 || name.IndexOf('\0') >= 0 || name.IndexOf('\n') >= 0 || name.IndexOf('\r') >= 0) return false;
            return true;
        }

        static string FmFormatSize(long size)
        {
            if (size < 0) return "—";
            if (size < 1024) return size + " B";
            if (size < 1024L * 1024L) return (size / 1024.0).ToString("0.0") + " KB";
            if (size < 1024L * 1024L * 1024L) return (size / 1048576.0).ToString("0.00") + " MB";
            return (size / 1073741824.0).ToString("0.00") + " GB";
        }

        static string FmFormatTime(long epoch)
        {
            try
            {
                if (epoch <= 0) return "—";
                return DateTimeOffset.FromUnixTimeSeconds(epoch).ToLocalTime().ToString("yyyy-MM-dd HH:mm");
            }
            catch { return "—"; }
        }

        static string FmTypeLabel(string name, bool isDir)
        {
            if (isDir) return "文件夹";
            string ext = Path.GetExtension(name).ToLowerInvariant();
            if (ext == ".json") return "JSON 数据";
            if (ext == ".csv") return "CSV 表格";
            if (ext == ".tsv") return "TSV 表格";
            if (ext == ".bak") return "自动备份";
            if (ext == ".txt" || ext == ".log" || ext == ".md") return "文本文件";
            if (ext == ".sh" || ext == ".py") return "脚本";
            if (ext == ".ini" || ext == ".conf" || ext == ".cfg" || ext == ".service") return "配置文件";
            if (ext == ".xml") return "XML";
            if (ext == ".js" || ext == ".ts" || ext == ".html" || ext == ".css") return "网页/代码";
            return "文件";
        }

        static bool FmIsKnownBinaryExt(string name)
        {
            string ext = Path.GetExtension(name ?? "").ToLowerInvariant();
            string[] ex = new string[] { ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".ico", ".webp", ".zip", ".gz", ".xz", ".bz2", ".tar", ".7z", ".rar", ".bin", ".exe", ".dll", ".so", ".a", ".db", ".sqlite", ".sqlite3", ".pdf", ".mp3", ".mp4", ".mkv", ".avi", ".mov", ".wav", ".ogg", ".woff", ".woff2", ".ttf", ".otf", ".class", ".jar" };
            foreach (string x in ex) if (ext == x) return true;
            return false;
        }

        // ===================== SSH 命令执行 =====================
        ProcessStartInfo FmSshPsi(string remoteCommand, bool redirectIn, bool redirectOut, bool redirectErr)
        {
            string ssh = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"System32\OpenSSH\ssh.exe");
            if (!File.Exists(ssh)) throw new Exception("系统缺少 OpenSSH 客户端 ssh.exe");
            string key = Path.Combine(BaseDir, @"ssh\id_car");
            if (!File.Exists(key)) throw new Exception("缺少 ssh\\id_car");
            string args = string.Format("-T -o BatchMode=yes -o StrictHostKeyChecking=no -o UserKnownHostsFile=NUL -o ConnectTimeout=4 -o ServerAliveInterval=10 -i {0} -p {1} root@127.0.0.1 {2}",
                FmWinArg(key), PORT_TUNNEL, FmWinArg(remoteCommand));
            ProcessStartInfo psi = new ProcessStartInfo(ssh, args);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardInput = redirectIn;
            psi.RedirectStandardOutput = redirectOut;
            psi.RedirectStandardError = redirectErr;
            if (redirectOut || redirectErr)
            {
                psi.StandardOutputEncoding = Encoding.UTF8;
                psi.StandardErrorEncoding = Encoding.UTF8;
            }
            return psi;
        }

        bool FmSshExec(string remoteCommand, int timeoutMs, out string stdout, out string stderr)
        {
            lock (fmSshGate)
            {
                stdout = "";
                stderr = "";
                Process p = null;
                try
                {
                    ProcessStartInfo psi = FmSshPsi(remoteCommand, false, true, true);
                    p = new Process();
                    p.StartInfo = psi;
                    if (!p.Start()) { stderr = "无法启动 ssh.exe"; return false; }
                    Task<string> soTask = p.StandardOutput.ReadToEndAsync();
                    Task<string> seTask = p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(timeoutMs))
                    {
                        try { p.Kill(); } catch { }
                        stderr = "SSH 执行超时";
                        return false;
                    }
                    p.WaitForExit();
                    stdout = soTask.Result;
                    stderr = seTask.Result;
                    return p.ExitCode == 0;
                }
                catch (Exception ex)
                {
                    stderr = ex.Message;
                    return false;
                }
                finally
                {
                    if (p != null) { try { p.Dispose(); } catch { } }
                }
            }
        }

        bool FmRemoteExists(string path)
        {
            string so, se;
            return FmSshExec("test -e " + FmQ(path) + " || test -L " + FmQ(path), 8000, out so, out se);
        }

        bool FmRemoteIsDir(string path)
        {
            string so, se;
            return FmSshExec("test -d " + FmQ(path), 8000, out so, out se);
        }

        string FmUniqueRemoteName(string dir, string name, bool isDir)
        {
            if (!FmRemoteExists(FmJoin(dir, name))) return name;
            string baseName = name;
            string ext = "";
            if (!isDir)
            {
                int dot = name.LastIndexOf('.');
                if (dot > 0) { baseName = name.Substring(0, dot); ext = name.Substring(dot); }
            }
            for (int i = 2; i < 1000; i++)
            {
                string cand = baseName + " (" + i + ")" + ext;
                if (!FmRemoteExists(FmJoin(dir, cand))) return cand;
            }
            return name + "." + DateTime.Now.Ticks;
        }

        List<FmEntry> FmListRemote(string path, out string err)
        {
            err = "";
            string cmd = "if [ ! -d " + FmQ(path) + " ]; then echo __TRS_FM_NODIR__; exit 3; fi; cd -- " + FmQ(path) + " || exit 3; LC_ALL=C stat -L -c '%F\t%s\t%Y\t%a\t%n' -- * .[!.]* ..?* 2>/dev/null; exit 0";
            string so, se;
            bool ok = FmSshExec(cmd, 15000, out so, out se);
            if (!ok || so.IndexOf("__TRS_FM_NODIR__", StringComparison.Ordinal) >= 0)
            {
                err = TrimSshError(se.Length > 0 ? se : ("目录不存在或没有权限：" + path));
                return null;
            }
            List<FmEntry> list = new List<FmEntry>();
            string[] lines = so.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            foreach (string rawLine in lines)
            {
                string line = rawLine;
                if (line.Length == 0) continue;
                string[] parts = line.Split(new char[] { '\t' }, 5);
                if (parts.Length < 5) continue;
                string type = parts[0];
                long size = 0;
                long mtime = 0;
                long.TryParse(parts[1], out size);
                long.TryParse(parts[2], out mtime);
                string perm = parts[3];
                string name = parts[4];
                if (name.Length == 0 || name == "." || name == "..") continue;
                FmEntry en = new FmEntry();
                en.Name = name;
                en.FullPath = FmJoin(path, name);
                en.IsDir = type.IndexOf("directory", StringComparison.OrdinalIgnoreCase) >= 0;
                en.Size = size;
                en.Mtime = mtime;
                en.Perm = perm;
                en.TypeLabel = FmTypeLabel(name, en.IsDir);
                list.Add(en);
            }
            list = list.OrderByDescending(delegate(FmEntry e) { return e.IsDir; }).ThenBy(delegate(FmEntry e) { return e.Name; }, StringComparer.OrdinalIgnoreCase).ToList();
            return list;
        }

        // ===================== 目录浏览与列表 =====================
        void FmGoFromInput()
        {
            if (!channelReady)
            {
                FmSetFmStatus("通道未连通，等「车机隧道 2200」连通后再打开目录。", true);
                return;
            }
            string raw = (txtFmPath.Text ?? "").Trim();
            if (raw.Length == 0) return;
            if (raw == "~") raw = "/home/car";
            if (!raw.StartsWith("/")) raw = FmJoin(fmCurrentPath, raw);
            string p = FmNormalizePath(raw);
            if (p.Length == 0) { FmSetFmStatus("路径无效", true); txtFmPath.Text = fmCurrentPath; return; }
            FmNavigate(p, true);
        }

        void FmNavigatePath(string raw)
        {
            string p = FmNormalizePath(raw);
            if (p.Length == 0) { FmSetFmStatus("路径无效", true); return; }
            FmNavigate(p, true);
        }

        void FmRefreshCurrent(bool recordLog)
        {
            if (!channelReady)
            {
                FmSetFmStatus("通道未连通，暂时不能刷新目录。", true);
                return;
            }
            FmNavigate(fmCurrentPath, recordLog);
        }

        void FmNavigate(string path, bool recordLog)
        {
            if (!channelReady)
            {
                FmSetFmStatus("通道未连通，等「车机隧道 2200」连通后再打开目录。", true);
                return;
            }
            string p = FmNormalizePath(path);
            if (p.Length == 0) { FmSetFmStatus("路径无效", true); return; }
            int seq = ++fmRefreshSeq;
            FmSetListBusy(true);
            FmSetFmStatus("正在读取目录 " + p + " …", false);
            string capturePath = p;
            bool captureLog = recordLog;
            Task.Run(delegate
            {
                FmListResult res = new FmListResult();
                try { res.Entries = FmListRemote(capturePath, out res.Error); }
                catch (Exception ex) { res.Entries = null; res.Error = ex.Message; }
                if (string.IsNullOrEmpty(res.Error)) res.Error = "";
                FmUi(delegate
                {
                    if (seq != fmRefreshSeq || fmClosed) return;
                    FmSetListBusy(false);
                    if (res.Entries == null)
                    {
                        if (!fmFirstLoadTriedFallback && !fmLoaded && capturePath == "/home/car")
                        {
                            fmFirstLoadTriedFallback = true;
                            FmSetFmStatus("没有 /home/car 目录，改为打开根目录 /", false);
                            FmNavigate("/", true);
                            return;
                        }
                        FmSetFmStatus("打开失败：" + res.Error, true);
                        if (txtFmPath != null) txtFmPath.Text = fmLoaded ? fmCurrentPath : "/";
                        AppendFmLog("打开目录失败：" + capturePath + "：" + res.Error);
                        FmUpdateFmCount();
                        return;
                    }
                    if (fmLoaded && capturePath == fmCurrentPath && captureLog)
                    {
                        // 刷新，保留路径和筛选
                    }
                    else
                    {
                        fmSuppressSearch = true;
                        if (txtFmSearch != null) txtFmSearch.Text = "";
                        fmSuppressSearch = false;
                    }
                    fmCurrentPath = capturePath;
                    fmEntries = res.Entries;
                    fmLoaded = true;
                    fmFirstLoadTriedFallback = true;
                    fmPendingClickEntry = null;
                    fmCtxEntry = null;
                    if (txtFmPath != null) txtFmPath.Text = capturePath;
                    FmSetFmStatus("已载入 " + fmEntries.Count + " 项", false);
                    if (captureLog) AppendFmLog("进入目录：" + capturePath + "（" + fmEntries.Count + " 项）");
                    FmRenderFmList();
                    FmUpdateEnableStates();
                });
            });
        }

        void FmRenderFmList()
        {
            if (lvFm == null || lvFm.IsDisposed) return;
            string kw = txtFmSearch == null ? "" : (txtFmSearch.Text ?? "").Trim();
            fmUpdatingList = true;
            lvFm.BeginUpdate();
            try
            {
                lvFm.Items.Clear();
                foreach (FmEntry e in fmEntries)
                {
                    if (kw.Length > 0 && e.Name.IndexOf(kw, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    ListViewItem li = new ListViewItem(e.Name);
                    li.Tag = e;
                    li.SubItems.Add(e.IsDir ? "—" : FmFormatSize(e.Size));
                    li.SubItems.Add(FmFormatTime(e.Mtime));
                    li.SubItems.Add(string.IsNullOrEmpty(e.Perm) ? "—" : e.Perm);
                    li.SubItems.Add(e.TypeLabel);
                    li.ForeColor = e.IsDir ? Color.FromArgb(150, 205, 255) : Color.FromArgb(220, 226, 240);
                    lvFm.Items.Add(li);
                }
            }
            finally
            {
                lvFm.EndUpdate();
                fmUpdatingList = false;
            }
            FmUpdateFmCount();
        }

        void FmActivateEntry(FmEntry en)
        {
            if (en == null || !channelReady) return;
            if (en.IsDir) { FmNavigate(en.FullPath, true); return; }
            FmOpenEditorByPath(en);
        }

        List<FmEntry> FmGetTargets()
        {
            List<FmEntry> res = new List<FmEntry>();
            if (lvFm == null) return res;
            try
            {
                foreach (ListViewItem it in lvFm.CheckedItems)
                {
                    FmEntry en = it.Tag as FmEntry;
                    if (en != null) res.Add(en);
                }
            }
            catch { }
            if (res.Count == 0)
            {
                try
                {
                    foreach (ListViewItem it in lvFm.SelectedItems)
                    {
                        FmEntry en = it.Tag as FmEntry;
                        if (en != null && !res.Contains(en)) res.Add(en);
                    }
                }
                catch { }
            }
            return res;
        }

        void FmClearChecks()
        {
            if (lvFm == null) return;
            fmUpdatingList = true;
            try
            {
                foreach (ListViewItem it in lvFm.Items) it.Checked = false;
            }
            catch { }
            fmUpdatingList = false;
            FmUpdateFmCount();
        }

        // ===================== 文本编辑与备份 =====================
        void FmOpenEditorByPath(FmEntry en)
        {
            if (en == null || en.IsDir) return;
            if (!channelReady) { FmSetFmStatus("通道未连通，不能编辑文件。", true); return; }
            if (FmIsKnownBinaryExt(en.Name))
            {
                MessageBox.Show(this, "这是二进制文件，不能在软件里直接编辑。\n可以用「导出」把它保存到电脑后再改。", "不能直接编辑", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            const int maxEdit = 2 * 1024 * 1024;
            if (en.Size > maxEdit)
            {
                MessageBox.Show(this, "文件太大（超过 2 MB），不能在软件里直接编辑。\n请先点「导出」保存到电脑后再改。", "文件太大", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            FmSetFmStatus("正在读取文件 " + en.Name + " …", false);
            Application.DoEvents();
            string err;
            byte[] data = FmReadRemoteBytes(en.FullPath, maxEdit + 1024, out err);
            if (data == null)
            {
                FmSetFmStatus("读取失败：" + err, true);
                AppendFmLog("读取文件失败：" + en.FullPath + "：" + err);
                MessageBox.Show(this, "读取文件失败：\n" + err, "读取失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            if (FmLooksBinary(data))
            {
                FmSetFmStatus("这是二进制文件，不能直接编辑", false);
                MessageBox.Show(this, "这个文件里包含二进制内容，不能在软件里直接编辑。\n可以用「导出」保存到电脑后修改。", "不能直接编辑", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            bool hasBom;
            Encoding enc;
            string original = FmDecodeText(data, out hasBom, out enc);
            string normalizedOriginal = original.Replace("\r\n", "\n").Replace("\r", "\n");
            bool hadCrLf = original.IndexOf("\r\n", StringComparison.Ordinal) >= 0;
            bool saved = false;
            bool saving = false;
            string remotePath = en.FullPath;
            bool isBak = remotePath.EndsWith(".bak", StringComparison.Ordinal);
            FmSetFmStatus("正在编辑：" + en.Name, false);

            using (Form dlg = new Form())
            {
                dlg.Text = "编辑文件 - " + en.Name;
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.FormBorderStyle = FormBorderStyle.Sizable;
                dlg.MaximizeBox = true;
                dlg.MinimizeBox = false;
                dlg.ClientSize = new Size(860, 590);
                dlg.MinimumSize = new Size(620, 420);
                dlg.BackColor = Color.FromArgb(24, 26, 32);
                dlg.ForeColor = Color.FromArgb(235, 238, 245);
                dlg.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular);

                Panel body = new Panel();
                body.Dock = DockStyle.Fill;
                body.Padding = new Padding(10, 10, 10, 4);
                body.BackColor = Color.FromArgb(24, 26, 32);

                TextBox tb = new TextBox();
                tb.Multiline = true;
                tb.AcceptsReturn = true;
                tb.AcceptsTab = true;
                tb.ScrollBars = ScrollBars.Both;
                tb.WordWrap = false;
                tb.Dock = DockStyle.Fill;
                tb.BackColor = Color.FromArgb(14, 16, 20);
                tb.ForeColor = Color.FromArgb(220, 230, 242);
                tb.BorderStyle = BorderStyle.FixedSingle;
                tb.Font = new Font("Consolas", 10F, FontStyle.Regular);
                tb.Text = normalizedOriginal.Replace("\n", "\r\n");
                body.Controls.Add(tb);

                Panel bottom = new Panel();
                bottom.Dock = DockStyle.Bottom;
                bottom.Height = 56;
                bottom.BackColor = Color.FromArgb(28, 31, 39);

                Label hint = new Label();
                hint.AutoSize = false;
                hint.AutoEllipsis = true;
                hint.Location = new Point(12, 18);
                hint.Size = new Size(460, 22);
                hint.ForeColor = Color.FromArgb(150, 165, 188);
                hint.Text = isBak ? "正在编辑备份文件（保存时不再生成 .bak.bak）" : ("保存前自动备份为：" + en.Name + ".bak");
                bottom.Controls.Add(hint);

                Button saveBtn = new Button();
                StyleButton(saveBtn, "保存修改", 0, 0, 100, 30);
                saveBtn.BackColor = Color.FromArgb(36, 130, 78);
                saveBtn.Anchor = AnchorStyles.Top | AnchorStyles.Right;
                saveBtn.Location = new Point(bottom.Width - 228, 13);
                saveBtn.Click += delegate
                {
                    string edited = tb.Text.Replace("\r\n", "\n").Replace("\r", "\n");
                    if (edited == normalizedOriginal)
                    {
                        FmSetFmStatus("内容没有变化，不需要保存", false);
                        return;
                    }
                    string newText = hadCrLf ? edited.Replace("\n", "\r\n") : edited;
                    byte[] newBytes;
                    try { newBytes = enc.GetBytes(newText); }
                    catch (Exception ex) { MessageBox.Show(dlg, "编码失败：" + ex.Message, "保存失败", MessageBoxButtons.OK, MessageBoxIcon.Error); return; }
                    if (hasBom)
                    {
                        byte[] withBom = new byte[newBytes.Length + 3];
                        withBom[0] = 0xEF; withBom[1] = 0xBB; withBom[2] = 0xBF;
                        Array.Copy(newBytes, 0, withBom, 3, newBytes.Length);
                        newBytes = withBom;
                    }
                    if (newBytes.Length > 2 * 1024 * 1024 + 4)
                    {
                        MessageBox.Show(dlg, "修改后的内容超过 2 MB，不能在软件里直接保存。", "内容太大", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }
                    saveBtn.Enabled = false;
                    saving = true;
                    hint.Text = "正在保存并自动备份…";
                    string backupPath = remotePath + ".bak";
                    byte[] payload = newBytes;
                    Task.Run(delegate
                    {
                        string e1 = "";
                        try
                        {
                            if (!isBak)
                            {
                                string so, se;
                                if (!FmSshExec("cp -p -- " + FmQ(remotePath) + " " + FmQ(backupPath), 15000, out so, out se))
                                {
                                    e1 = "自动备份失败：" + TrimSshError(se);
                                }
                            }
                            if (e1.Length == 0)
                            {
                                string upErr;
                                if (!FmUploadBytes(remotePath, payload, out upErr)) e1 = "保存失败：" + upErr;
                            }
                        }
                        catch (Exception ex) { e1 = ex.Message; }
                        FmUi(delegate
                        {
                            if (e1.Length == 0)
                            {
                                saved = true;
                                saving = false;
                                dlg.Tag = "saved";
                                dlg.DialogResult = DialogResult.OK;
                                try { dlg.Close(); } catch { }
                            }
                            else
                            {
                                saving = false;
                                saveBtn.Enabled = true;
                                hint.Text = isBak ? "正在编辑备份文件（保存时不再生成 .bak.bak）" : ("保存前自动备份为：" + en.Name + ".bak");
                                FmSetFmStatus("保存失败：" + e1, true);
                                AppendFmLog("保存文件失败：" + remotePath + "：" + e1);
                                MessageBox.Show(dlg, e1, "保存失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                            }
                        });
                    });
                };
                bottom.Controls.Add(saveBtn);

                Button cancelBtn = new Button();
                StyleButton(cancelBtn, "取消", 0, 0, 90, 30);
                cancelBtn.Anchor = AnchorStyles.Top | AnchorStyles.Right;
                cancelBtn.Location = new Point(bottom.Width - 122, 13);
                cancelBtn.Click += delegate { dlg.DialogResult = DialogResult.Cancel; dlg.Close(); };
                bottom.Controls.Add(cancelBtn);

                dlg.Controls.Add(body);
                dlg.Controls.Add(bottom);
                dlg.AcceptButton = null;
                dlg.CancelButton = cancelBtn;
                dlg.Shown += delegate { tb.Focus(); tb.SelectionStart = 0; tb.SelectionLength = 0; };
                dlg.FormClosing += delegate(object s, FormClosingEventArgs ce)
                {
                    if (saving && ce.CloseReason == CloseReason.UserClosing) ce.Cancel = true;
                };
                dlg.ShowDialog(this);
            }

            if (saved)
            {
                FmSetFmStatus("已保存修改：" + en.Name + (isBak ? "" : "（已自动备份为 " + en.Name + ".bak）"), false);
                AppendFmLog("已保存修改：" + remotePath + (isBak ? "" : "（自动备份 " + en.Name + ".bak）"));
            }
            else
            {
                FmSetFmStatus(channelReady ? "已取消编辑" : "通道未连通", !channelReady);
            }
            if (channelReady && fmLoaded) FmNavigate(fmCurrentPath, false);
        }

        static bool FmLooksBinary(byte[] data)
        {
            if (data == null) return false;
            int n = data.Length;
            for (int i = 0; i < n; i++)
            {
                if (data[i] == 0) return true;
            }
            return false;
        }

        static string FmDecodeText(byte[] data, out bool hasBom, out Encoding enc)
        {
            hasBom = data != null && data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF;
            int off = hasBom ? 3 : 0;
            if (data == null) { enc = new UTF8Encoding(false); return ""; }
            try
            {
                UTF8Encoding strict = new UTF8Encoding(false, true);
                string s = strict.GetString(data, off, data.Length - off);
                enc = new UTF8Encoding(false);
                return s;
            }
            catch
            {
                try
                {
                    Encoding gb = Encoding.GetEncoding("GB18030");
                    string s = gb.GetString(data, off, data.Length - off);
                    enc = gb;
                    return s;
                }
                catch
                {
                    enc = new UTF8Encoding(false);
                    return Encoding.UTF8.GetString(data, off, data.Length - off);
                }
            }
        }

        byte[] FmReadRemoteBytes(string remote, int maxBytes, out string err)
        {
            err = "";
            Process p = null;
            try
            {
                ProcessStartInfo psi = FmSshPsi("cat -- " + FmQ(remote), false, true, true);
                p = new Process();
                p.StartInfo = psi;
                if (!p.Start()) { err = "无法启动 ssh.exe"; return null; }
                Task<string> errTask = p.StandardError.ReadToEndAsync();
                MemoryStream ms = new MemoryStream();
                byte[] buf = new byte[65536];
                Stream s = p.StandardOutput.BaseStream;
                while (true)
                {
                    int n = s.Read(buf, 0, buf.Length);
                    if (n <= 0) break;
                    if (ms.Length + n > maxBytes)
                    {
                        try { p.Kill(); } catch { }
                        err = "文件太大，不能在软件里直接编辑（超过 2 MB）";
                        return null;
                    }
                    ms.Write(buf, 0, n);
                }
                if (!p.WaitForExit(15000))
                {
                    try { p.Kill(); } catch { }
                    err = "读取超时";
                    return null;
                }
                p.WaitForExit();
                string se = errTask.Result;
                if (p.ExitCode != 0)
                {
                    err = TrimSshError(se);
                    return null;
                }
                return ms.ToArray();
            }
            catch (Exception ex)
            {
                err = ex.Message;
                return null;
            }
            finally
            {
                if (p != null) { try { p.Dispose(); } catch { } }
            }
        }

        bool FmUploadBytes(string remotePath, byte[] bytes, out string err)
        {
            err = "";
            string tmp = FmJoin(FmParentPath(remotePath), ".trs_save_" + Guid.NewGuid().ToString("N").Substring(0, 10) + ".tmp");
            Process p = null;
            try
            {
                ProcessStartInfo psi = FmSshPsi("cat > " + FmQ(tmp), true, false, true);
                p = new Process();
                p.StartInfo = psi;
                if (!p.Start()) { err = "无法启动 ssh.exe"; return false; }
                Task<string> errTask = p.StandardError.ReadToEndAsync();
                Stream s = p.StandardInput.BaseStream;
                s.Write(bytes, 0, bytes.Length);
                s.Flush();
                p.StandardInput.Close();
                if (!p.WaitForExit(20000))
                {
                    try { p.Kill(); } catch { }
                    err = "写入超时";
                    string soT, seT;
                    FmSshExec("rm -f -- " + FmQ(tmp), 8000, out soT, out seT);
                    return false;
                }
                p.WaitForExit();
                string se = errTask.Result;
                if (p.ExitCode != 0)
                {
                    err = TrimSshError(se);
                    string so2, se2;
                    FmSshExec("rm -f -- " + FmQ(tmp), 8000, out so2, out se2);
                    return false;
                }
                string soChmod, seChmod;
                FmSshExec("chmod --reference=" + FmQ(remotePath) + " " + FmQ(tmp) + " 2>/dev/null || true", 8000, out soChmod, out seChmod);
                string so, se2b;
                if (!FmSshExec("mv -f -- " + FmQ(tmp) + " " + FmQ(remotePath), 15000, out so, out se2b))
                {
                    err = TrimSshError(se2b);
                    string so3, se3;
                    FmSshExec("rm -f -- " + FmQ(tmp), 8000, out so3, out se3);
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                err = ex.Message;
                try { if (p != null) p.Kill(); } catch { }
                string so4, se4;
                try { FmSshExec("rm -f -- " + FmQ(tmp), 8000, out so4, out se4); } catch { }
                return false;
            }
            finally
            {
                if (p != null) { try { p.Dispose(); } catch { } }
            }
        }

        void FmRestoreBackup(FmEntry en)
        {
            if (en == null || !channelReady) return;
            string src, dst;
            if (en.Name.EndsWith(".bak", StringComparison.Ordinal))
            {
                src = en.FullPath;
                dst = en.FullPath.Substring(0, en.FullPath.Length - 4);
                if (dst.EndsWith("/", StringComparison.Ordinal)) { MessageBox.Show(this, "备份文件名无效。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            }
            else
            {
                src = en.FullPath + ".bak";
                dst = en.FullPath;
            }
            string msg = "确定要还原备份吗？\n\n原文件：" + dst + "\n备份文件：" + src + "\n\n还原会用备份覆盖原文件，并删除这个 .bak。";
            if (MessageBox.Show(this, msg, "从备份还原", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            FmSetFmStatus("正在还原备份…", false);
            AppendFmLog("从备份还原：" + src + " → " + dst);
            Task.Run(delegate
            {
                string so, se;
                bool ok = FmSshExec("cp -a -- " + FmQ(src) + " " + FmQ(dst) + " && rm -f -- " + FmQ(src), 20000, out so, out se);
                string err = ok ? "" : TrimSshError(se);
                FmUi(delegate
                {
                    if (!ok)
                    {
                        FmSetFmStatus("还原失败：" + err, true);
                        AppendFmLog("还原备份失败：" + err);
                        MessageBox.Show(this, "还原备份失败：\n" + err, "还原失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        return;
                    }
                    FmSetFmStatus("已从备份还原：" + FmBaseName(dst), false);
                    AppendFmLog("还原成功：" + dst);
                    FmClearChecks();
                    FmRefreshCurrent(false);
                });
            });
        }

        // ===================== 新建 / 重命名 / 复制粘贴 / 删除 =====================
        string FmPromptName(string title, string prompt, string initial)
        {
            while (true)
            {
                bool ok;
                string name = FmPromptText(title, prompt, initial, out ok);
                if (!ok) return null;
                name = (name ?? "").Trim();
                if (FmValidNewName(name)) return name;
                MessageBox.Show(this, "名称不能为空，也不能包含 / \\ 或换行。", "名称无效", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        string FmPromptText(string title, string prompt, string initial, out bool ok)
        {
            ok = false;
            using (Form d = new Form())
            {
                d.Text = title;
                d.StartPosition = FormStartPosition.CenterParent;
                d.FormBorderStyle = FormBorderStyle.FixedDialog;
                d.MaximizeBox = false;
                d.MinimizeBox = false;
                d.ClientSize = new Size(420, 168);
                d.BackColor = Color.FromArgb(24, 26, 32);
                d.ForeColor = Color.FromArgb(235, 238, 245);
                d.Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Regular);

                Label l = new Label();
                l.Text = prompt;
                l.AutoSize = false;
                l.Location = new Point(18, 16);
                l.Size = new Size(384, 24);
                l.ForeColor = Color.FromArgb(190, 202, 220);
                d.Controls.Add(l);

                TextBox t = new TextBox();
                t.Location = new Point(18, 48);
                t.Size = new Size(384, 26);
                t.BackColor = Color.FromArgb(38, 42, 52);
                t.ForeColor = Color.White;
                t.BorderStyle = BorderStyle.FixedSingle;
                t.Text = initial ?? "";
                d.Controls.Add(t);

                Button bok = new Button();
                StyleButton(bok, "确定", 210, 112, 90, 30);
                bok.BackColor = Color.FromArgb(36, 130, 78);
                bok.Click += delegate { d.DialogResult = DialogResult.OK; d.Close(); };
                d.Controls.Add(bok);

                Button bcan = new Button();
                StyleButton(bcan, "取消", 310, 112, 90, 30);
                bcan.Click += delegate { d.DialogResult = DialogResult.Cancel; d.Close(); };
                d.Controls.Add(bcan);

                d.AcceptButton = bok;
                d.CancelButton = bcan;
                d.Shown += delegate { t.Focus(); t.SelectAll(); };
                ok = d.ShowDialog(this) == DialogResult.OK;
                return ok ? (t.Text ?? "").Trim() : "";
            }
        }

        void FmNewTextFile()
        {
            if (!channelReady || !fmLoaded) { FmSetFmStatus("通道未连通或目录还没打开，不能新建文件。", true); return; }
            string name = FmPromptName("新建文本文件", "输入文件名（可带后缀，如 notes.txt / test.sh）：", "新文件.txt");
            if (name == null) return;
            string path = FmJoin(fmCurrentPath, name);
            string ext = Path.GetExtension(name).ToLowerInvariant();
            string mode = (ext == ".sh" || ext == ".py") ? "755" : "644";
            FmSetFmStatus("正在新建文件 " + name + " …", false);
            Task.Run(delegate
            {
                string err = "";
                if (FmRemoteExists(path)) err = "同名文件或文件夹已存在";
                else
                {
                    string so, se;
                    if (!FmSshExec("touch -- " + FmQ(path) + " && chmod " + mode + " -- " + FmQ(path), 10000, out so, out se)) err = TrimSshError(se);
                }
                FmUi(delegate
                {
                    if (err.Length > 0)
                    {
                        FmSetFmStatus("新建失败：" + err, true);
                        AppendFmLog("新建文件失败：" + path + "：" + err);
                        MessageBox.Show(this, "新建文件失败：\n" + err, "新建失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        return;
                    }
                    AppendFmLog("已新建文本文件：" + path);
                    FmSetFmStatus("已新建：" + name + "，可以直接编辑", false);
                    FmEntry en = new FmEntry();
                    en.Name = name;
                    en.FullPath = path;
                    en.IsDir = false;
                    en.Size = 0;
                    en.Perm = mode;
                    en.Mtime = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                    en.TypeLabel = FmTypeLabel(name, false);
                    FmOpenEditorByPath(en);
                });
            });
        }

        void FmNewFolder()
        {
            if (!channelReady || !fmLoaded) { FmSetFmStatus("通道未连通或目录还没打开，不能新建文件夹。", true); return; }
            string name = FmPromptName("新建文件夹", "输入文件夹名称：", "新建文件夹");
            if (name == null) return;
            string path = FmJoin(fmCurrentPath, name);
            FmSetFmStatus("正在新建文件夹 " + name + " …", false);
            Task.Run(delegate
            {
                string err = "";
                if (FmRemoteExists(path)) err = "同名文件或文件夹已存在";
                else
                {
                    string so, se;
                    if (!FmSshExec("mkdir -- " + FmQ(path) + " && chmod 755 -- " + FmQ(path), 10000, out so, out se)) err = TrimSshError(se);
                }
                FmUi(delegate
                {
                    if (err.Length > 0)
                    {
                        FmSetFmStatus("新建文件夹失败：" + err, true);
                        AppendFmLog("新建文件夹失败：" + path + "：" + err);
                        MessageBox.Show(this, "新建文件夹失败：\n" + err, "新建失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        return;
                    }
                    AppendFmLog("已新建文件夹：" + path + "（权限 755）");
                    FmSetFmStatus("已新建文件夹：" + name, false);
                    FmRefreshCurrent(false);
                });
            });
        }

        void FmRenameSelected()
        {
            if (!channelReady) return;
            List<FmEntry> targets = FmGetTargets();
            if (targets.Count != 1)
            {
                FmSetFmStatus("重命名需要只勾选或只选中 1 项。", true);
                return;
            }
            FmEntry en = targets[0];
            if (FmIsProtectedPath(en.FullPath))
            {
                MessageBox.Show(this, "这是系统关键目录，不能重命名。", "不允许操作", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            string newName = FmPromptName("重命名", "输入新的名称：", en.Name);
            if (newName == null || newName == en.Name) return;
            string newPath = FmJoin(FmParentPath(en.FullPath), newName);
            FmSetFmStatus("正在重命名…", false);
            Task.Run(delegate
            {
                string err = "";
                if (FmRemoteExists(newPath)) err = "目标名称已存在：" + newName;
                else
                {
                    string so, se;
                    if (!FmSshExec("mv -- " + FmQ(en.FullPath) + " " + FmQ(newPath), 15000, out so, out se)) err = TrimSshError(se);
                }
                FmUi(delegate
                {
                    if (err.Length > 0)
                    {
                        FmSetFmStatus("重命名失败：" + err, true);
                        AppendFmLog("重命名失败：" + en.Name + " → " + newName + "：" + err);
                        MessageBox.Show(this, "重命名失败：\n" + err, "重命名失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        return;
                    }
                    AppendFmLog("已重命名：" + en.Name + " → " + newName);
                    FmSetFmStatus("已重命名为：" + newName, false);
                    FmClearChecks();
                    FmRefreshCurrent(false);
                });
            });
        }

        void FmCopySelected(bool cut)
        {
            if (!channelReady) return;
            List<FmEntry> targets = FmGetTargets();
            if (targets.Count == 0)
            {
                FmSetFmStatus("请先勾选或选中要" + (cut ? "剪切" : "复制") + "的文件/文件夹。", true);
                return;
            }
            fmClipboardPaths.Clear();
            foreach (FmEntry e in targets) fmClipboardPaths.Add(e.FullPath);
            fmClipboardCut = cut;
            FmSetFmStatus("已" + (cut ? "剪切" : "复制") + " " + targets.Count + " 项，进入目标文件夹后点「粘贴」。", false);
            AppendFmLog((cut ? "已剪切 " : "已复制 ") + targets.Count + " 项：" + string.Join("；", fmClipboardPaths.ToArray()));
            FmUpdateEnableStates();
        }

        void FmPasteClipboard(string targetDir)
        {
            if (!channelReady) return;
            if (fmClipboardPaths.Count == 0) { FmSetFmStatus("剪贴板是空的，先复制或剪切文件。", true); return; }
            string destDir = FmNormalizePath(targetDir);
            if (destDir.Length == 0) { FmSetFmStatus("目标目录无效", true); return; }
            List<string> sources = new List<string>(fmClipboardPaths);
            bool isCut = fmClipboardCut;
            FmSetFmStatus("正在" + (isCut ? "移动" : "复制") + " " + sources.Count + " 项到 " + destDir + " …", false);
            Task.Run(delegate
            {
                List<string> done = new List<string>();
                List<string> errs = new List<string>();
                foreach (string src in sources)
                {
                    string baseName = FmBaseName(src);
                    if (baseName.Length == 0) { errs.Add("无效源路径：" + src); continue; }
                    if (!FmRemoteExists(src)) { errs.Add(baseName + "：源文件不存在或已被移动"); continue; }
                    bool srcIsDir = FmRemoteIsDir(src);
                    if (srcIsDir)
                    {
                        string sNorm = FmNormalizePath(src);
                        if (destDir == sNorm || destDir.StartsWith(sNorm.TrimEnd('/') + "/", StringComparison.Ordinal))
                        {
                            errs.Add(baseName + "：不能把文件夹" + (isCut ? "移动" : "复制") + "到它自己的子目录");
                            continue;
                        }
                    }
                    if (isCut && FmParentPath(src) == destDir) continue;
                    string targetName = FmUniqueRemoteName(destDir, baseName, srcIsDir);
                    string target = FmJoin(destDir, targetName);
                    string cmd = (isCut ? "mv -- " : "cp -a -- ") + FmQ(src) + " " + FmQ(target);
                    string so, se;
                    if (FmSshExec(cmd, 30000, out so, out se)) done.Add(baseName + " → " + targetName);
                    else errs.Add(baseName + "：" + TrimSshError(se));
                }
                FmUi(delegate
                {
                    if (isCut && errs.Count == 0)
                    {
                        fmClipboardPaths.Clear();
                        fmClipboardCut = false;
                    }
                    if (done.Count > 0) AppendFmLog((isCut ? "已移动 " : "已复制 ") + done.Count + " 项：" + string.Join("；", done.ToArray()));
                    if (errs.Count > 0)
                    {
                        AppendFmLog("粘贴出错：" + string.Join("；", errs.ToArray()));
                        FmSetFmStatus("粘贴完成 " + done.Count + " 项，失败 " + errs.Count + " 项", true);
                        MessageBox.Show(this, "部分项目操作失败：\n" + string.Join("\n", errs.ToArray()), "粘贴结果", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                    else
                    {
                        FmSetFmStatus("已粘贴 " + done.Count + " 项到 " + destDir, false);
                    }
                    FmClearChecks();
                    FmUpdateEnableStates();
                    FmRefreshCurrent(false);
                });
            });
        }

        void FmDeleteSelected()
        {
            if (!channelReady) return;
            List<FmEntry> targets = FmGetTargets();
            if (targets.Count == 0) { FmSetFmStatus("请先勾选或选中要删除的文件/文件夹。", true); return; }
            List<FmEntry> safe = new List<FmEntry>();
            List<string> blocked = new List<string>();
            foreach (FmEntry e in targets)
            {
                if (FmIsProtectedPath(e.FullPath)) blocked.Add(e.FullPath);
                else safe.Add(e);
            }
            if (blocked.Count > 0)
            {
                MessageBox.Show(this, "以下系统关键目录不能删除：\n" + string.Join("\n", blocked.ToArray()), "不允许操作", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            if (safe.Count == 0) return;
            StringBuilder names = new StringBuilder();
            for (int i = 0; i < safe.Count && i < 10; i++) names.AppendLine("  " + safe[i].FullPath + (safe[i].IsDir ? "（文件夹）" : ""));
            if (safe.Count > 10) names.AppendLine("  …… 共 " + safe.Count + " 项");
            string msg = "确定要删除下面这些项目吗？\n\n" + names.ToString() + "\n有内容的普通文件会先在同目录自动生成 .bak 备份；文件夹删除不会自动备份。\n删除车机文件不可恢复，请确认后再点“是”。";
            if (MessageBox.Show(this, msg, "确认删除", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            FmSetFmStatus("正在删除…", false);
            Task.Run(delegate
            {
                List<string> done = new List<string>();
                List<string> errs = new List<string>();
                foreach (FmEntry en in safe)
                {
                    try
                    {
                        if (!en.IsDir && en.Size > 0 && !en.Name.EndsWith(".bak", StringComparison.Ordinal))
                        {
                            string so, se;
                            if (!FmSshExec("cp -p -- " + FmQ(en.FullPath) + " " + FmQ(en.FullPath + ".bak"), 15000, out so, out se))
                            {
                                errs.Add(en.Name + "：自动备份失败，未删除（" + TrimSshError(se) + "）");
                                continue;
                            }
                        }
                        string so2, se2;
                        if (!FmSshExec("rm -rf -- " + FmQ(en.FullPath), 20000, out so2, out se2))
                        {
                            errs.Add(en.Name + "：" + TrimSshError(se2));
                            continue;
                        }
                        done.Add(en.FullPath);
                    }
                    catch (Exception ex) { errs.Add(en.Name + "：" + ex.Message); }
                }
                FmUi(delegate
                {
                    if (done.Count > 0) AppendFmLog("已删除 " + done.Count + " 项：" + string.Join("；", done.ToArray()));
                    if (errs.Count > 0)
                    {
                        AppendFmLog("删除出错：" + string.Join("；", errs.ToArray()));
                        FmSetFmStatus("删除完成 " + done.Count + " 项，失败 " + errs.Count + " 项", true);
                        MessageBox.Show(this, "部分项目删除失败：\n" + string.Join("\n", errs.ToArray()), "删除结果", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                    else
                    {
                        FmSetFmStatus("已删除 " + done.Count + " 项", false);
                    }
                    FmClearChecks();
                    FmRefreshCurrent(false);
                });
            });
        }

        // ===================== 权限弹窗 =====================
        void FmPermissionsSelected()
        {
            if (!channelReady) return;
            List<FmEntry> targets = FmGetTargets();
            if (targets.Count == 0) { FmSetFmStatus("请先勾选或选中要改权限的文件/文件夹。", true); return; }
            string firstPerm = string.IsNullOrEmpty(targets[0].Perm) ? "644" : targets[0].Perm;
            string title = targets.Count == 1 ? ("修改权限 - " + targets[0].Name) : ("批量修改权限（" + targets.Count + " 项）");
            string octal = "";
            using (FmPermDialog dlg = new FmPermDialog(title, firstPerm))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                octal = dlg.ResultOctal;
            }
            if (octal.Length != 3) return;
            FmSetFmStatus("正在修改权限为 " + octal + " …", false);
            Task.Run(delegate
            {
                List<string> done = new List<string>();
                List<string> errs = new List<string>();
                foreach (FmEntry en in targets)
                {
                    string so, se;
                    if (FmSshExec("chmod " + octal + " -- " + FmQ(en.FullPath), 10000, out so, out se)) done.Add(en.Name);
                    else errs.Add(en.Name + "：" + TrimSshError(se));
                }
                FmUi(delegate
                {
                    if (done.Count > 0) AppendFmLog("已修改权限为 " + octal + "：" + string.Join("；", done.ToArray()));
                    if (errs.Count > 0)
                    {
                        AppendFmLog("改权限失败：" + string.Join("；", errs.ToArray()));
                        FmSetFmStatus("改权限完成 " + done.Count + " 项，失败 " + errs.Count + " 项", true);
                        MessageBox.Show(this, "部分项目修改权限失败：\n" + string.Join("\n", errs.ToArray()), "权限修改结果", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                    else
                    {
                        FmSetFmStatus("已将 " + done.Count + " 项权限改为 " + octal, false);
                    }
                    FmRefreshCurrent(false);
                });
            });
        }

        class FmPermDialog : Form
        {
            CheckBox[] cbs = new CheckBox[9];
            Label lblOctal, lblSymbol;
            public string ResultOctal = "644";
            Button[] presetBtns = new Button[4];

            public FmPermDialog(string title, string initialPerm)
            {
                Text = title;
                StartPosition = FormStartPosition.CenterParent;
                FormBorderStyle = FormBorderStyle.FixedDialog;
                MaximizeBox = false;
                MinimizeBox = false;
                AutoScaleMode = AutoScaleMode.Dpi;
                ClientSize = new Size(484, 376);
                BackColor = Color.FromArgb(24, 26, 32);
                ForeColor = Color.FromArgb(235, 238, 245);
                Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular);

                string[] groups = new string[] { "所有者", "所属组", "其他用户" };
                for (int g = 0; g < 3; g++)
                {
                    GroupBox gb = new GroupBox();
                    gb.Text = groups[g];
                    gb.Location = new Point(16 + g * 140, 46);
                    gb.Size = new Size(132, 128);
                    gb.ForeColor = Color.FromArgb(190, 202, 220);
                    Controls.Add(gb);
                    string[] names = new string[] { "读 (r)", "写 (w)", "执行 (x)" };
                    for (int k = 0; k < 3; k++)
                    {
                        CheckBox cb = new CheckBox();
                        cb.Text = names[k];
                        cb.AutoSize = true;
                        cb.Location = new Point(12, 26 + k * 28);
                        cb.ForeColor = Color.FromArgb(220, 230, 242);
                        cb.CheckedChanged += delegate { UpdatePreview(); };
                        cbs[g * 3 + k] = cb;
                        gb.Controls.Add(cb);
                    }
                }

                Label lo = new Label();
                lo.Text = "数字权限：";
                lo.AutoSize = true;
                lo.Location = new Point(18, 190);
                lo.ForeColor = Color.FromArgb(165, 178, 200);
                Controls.Add(lo);

                lblOctal = new Label();
                lblOctal.AutoSize = true;
                lblOctal.Font = new Font("Consolas", 14F, FontStyle.Bold);
                lblOctal.ForeColor = Color.FromArgb(130, 225, 180);
                lblOctal.Location = new Point(100, 185);
                Controls.Add(lblOctal);

                Label ls = new Label();
                ls.Text = "符号权限：";
                ls.AutoSize = true;
                ls.Location = new Point(190, 190);
                ls.ForeColor = Color.FromArgb(165, 178, 200);
                Controls.Add(ls);

                lblSymbol = new Label();
                lblSymbol.AutoSize = true;
                lblSymbol.Font = new Font("Consolas", 13F, FontStyle.Bold);
                lblSymbol.ForeColor = Color.FromArgb(150, 205, 255);
                lblSymbol.Location = new Point(270, 187);
                Controls.Add(lblSymbol);

                Label lp = new Label();
                lp.Text = "常用权限：";
                lp.AutoSize = true;
                lp.Location = new Point(18, 234);
                lp.ForeColor = Color.FromArgb(165, 178, 200);
                Controls.Add(lp);

                string[] presets = new string[] { "644 常规", "600 仅本人", "755 脚本/目录", "777 全权限" };
                int[] presetVals = new int[] { 644, 600, 755, 777 };
                int px = 18;
                int[] pws = new int[] { 100, 108, 122, 100 };
                for (int i = 0; i < 4; i++)
                {
                    Button b = new Button();
                    b.Text = presets[i];
                    b.Location = new Point(px, 260);
                    b.Size = new Size(pws[i], 28);
                    b.FlatStyle = FlatStyle.Flat;
                    b.FlatAppearance.BorderColor = Color.FromArgb(70, 78, 95);
                    b.BackColor = Color.FromArgb(42, 46, 58);
                    b.ForeColor = Color.White;
                    b.Cursor = Cursors.Hand;
                    b.Font = new Font("Microsoft YaHei UI", 8.2F, FontStyle.Regular);
                    int val = presetVals[i];
                    b.Click += delegate { LoadOctal(val); };
                    presetBtns[i] = b;
                    Controls.Add(b);
                    px += pws[i] + 6;
                }

                Label tip = new Label();
                tip.Text = "勾选后点“确定”，一次应用到所有选中的项目。";
                tip.AutoSize = true;
                tip.Location = new Point(18, 300);
                tip.ForeColor = Color.FromArgb(140, 152, 172);
                tip.Font = new Font("Microsoft YaHei UI", 8F, FontStyle.Regular);
                Controls.Add(tip);

                Button okBtn = new Button();
                okBtn.Text = "确定";
                okBtn.Location = new Point(272, 328);
                okBtn.Size = new Size(92, 32);
                okBtn.FlatStyle = FlatStyle.Flat;
                okBtn.FlatAppearance.BorderColor = Color.FromArgb(36, 130, 78);
                okBtn.BackColor = Color.FromArgb(36, 130, 78);
                okBtn.ForeColor = Color.White;
                okBtn.Cursor = Cursors.Hand;
                okBtn.Click += delegate { DialogResult = DialogResult.OK; Close(); };
                Controls.Add(okBtn);

                Button canBtn = new Button();
                canBtn.Text = "取消";
                canBtn.Location = new Point(374, 328);
                canBtn.Size = new Size(92, 32);
                canBtn.FlatStyle = FlatStyle.Flat;
                canBtn.FlatAppearance.BorderColor = Color.FromArgb(70, 78, 95);
                canBtn.BackColor = Color.FromArgb(42, 46, 58);
                canBtn.ForeColor = Color.White;
                canBtn.Cursor = Cursors.Hand;
                canBtn.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
                Controls.Add(canBtn);

                AcceptButton = okBtn;
                CancelButton = canBtn;

                string p = (initialPerm ?? "").Trim();
                if (p.Length > 3) p = p.Substring(p.Length - 3);
                int initVal = 644;
                try { initVal = Convert.ToInt32(p, 8); } catch { initVal = 644; }
                LoadOctal(initVal);
            }

            void LoadOctal(int v)
            {
                v = v & 511;
                for (int i = 0; i < 9; i++)
                {
                    int bit = 1 << (8 - i);
                    cbs[i].Checked = (v & bit) != 0;
                }
                UpdatePreview();
            }

            void UpdatePreview()
            {
                int v = 0;
                for (int i = 0; i < 9; i++)
                {
                    if (cbs[i] != null && cbs[i].Checked) v |= (1 << (8 - i));
                }
                ResultOctal = Convert.ToString(v, 8).PadLeft(3, '0');
                string rwx = "rwx";
                char[] sym = new char[9];
                for (int i = 0; i < 9; i++)
                {
                    int bit = 1 << (8 - i);
                    sym[i] = (v & bit) != 0 ? rwx[i % 3] : '-';
                }
                if (lblOctal != null) lblOctal.Text = ResultOctal;
                if (lblSymbol != null) lblSymbol.Text = new string(sym);
            }
        }

        // ===================== 拖拽上传与队列 =====================
        void FmChooseUploadFiles()
        {
            if (!channelReady || !fmLoaded) { FmSetFmStatus("通道未连通或目录还没打开，不能上传。", true); return; }
            using (OpenFileDialog ofd = new OpenFileDialog())
            {
                ofd.Title = "选择要上传到当前目录的文件";
                ofd.Multiselect = true;
                ofd.Filter = "所有文件 (*.*)|*.*";
                if (ofd.ShowDialog(this) != DialogResult.OK) return;
                FmEnqueueLocalPaths(ofd.FileNames);
            }
        }

        void FmEnableDrop(Control c)
        {
            if (c == null) return;
            c.AllowDrop = true;
            c.DragEnter += FmDragEnter;
            c.DragOver += FmDragOver;
            c.DragLeave += FmDragLeave;
            c.DragDrop += FmDragDrop;
        }

        void FmDragEnter(object sender, DragEventArgs e)
        {
            if (e.Data != null && e.Data.GetDataPresent(DataFormats.FileDrop) && channelReady)
            {
                e.Effect = DragDropEffects.Copy;
                if (lblFmDrop != null)
                {
                    lblFmDrop.Visible = true;
                    lblFmDrop.BringToFront();
                }
            }
            else e.Effect = DragDropEffects.None;
        }

        void FmDragOver(object sender, DragEventArgs e)
        {
            e.Effect = (e.Data != null && e.Data.GetDataPresent(DataFormats.FileDrop) && channelReady) ? DragDropEffects.Copy : DragDropEffects.None;
        }

        void FmDragLeave(object sender, EventArgs e)
        {
            if (lblFmDrop != null) lblFmDrop.Visible = false;
        }

        void FmDragDrop(object sender, DragEventArgs e)
        {
            if (lblFmDrop != null) lblFmDrop.Visible = false;
            if (!channelReady) { FmSetFmStatus("通道未连通，不能上传。", true); return; }
            try
            {
                string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files != null && files.Length > 0) FmEnqueueLocalPaths(files);
            }
            catch (Exception ex)
            {
                AppendFmLog("拖拽上传失败：" + ex.Message);
            }
        }

        void FmEnqueueLocalPaths(string[] paths)
        {
            if (!channelReady || !fmLoaded)
            {
                FmSetFmStatus("通道未连通或目录还没打开，不能上传。", true);
                return;
            }
            List<string> files = new List<string>();
            foreach (string p in paths)
            {
                try
                {
                    if (Directory.Exists(p)) files.AddRange(Directory.GetFiles(p, "*", SearchOption.AllDirectories));
                    else if (File.Exists(p)) files.Add(p);
                }
                catch (Exception ex) { AppendFmLog("跳过无法读取的项目：" + p + "（" + ex.Message + "）"); }
            }
            if (files.Count == 0)
            {
                FmSetFmStatus("没有找到可上传的文件。", true);
                return;
            }
            if (files.Count > 300)
            {
                if (MessageBox.Show(this, "一次选择了 " + files.Count + " 个文件，确定全部上传吗？", "上传文件较多", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            }
            int added = 0;
            lock (fmQueueLock)
            {
                foreach (string file in files)
                {
                    try
                    {
                        FileInfo fi = new FileInfo(file);
                        FmUploadTask t = new FmUploadTask();
                        t.LocalPath = file;
                        t.RemoteDir = fmCurrentPath;
                        t.RemoteName = fi.Name;
                        t.Size = fi.Length;
                        t.Sent = 0;
                        t.Status = "等待上传";
                        fmTasks.Add(t);
                        added++;
                    }
                    catch (Exception ex) { AppendFmLog("跳过文件：" + file + "（" + ex.Message + "）"); }
                }
            }
            if (added == 0) return;
            AppendFmLog("已加入上传队列：" + added + " 个文件 → " + fmCurrentPath);
            FmSetFmStatus("已加入上传队列：" + added + " 个文件", false);
            FmRenderQueue();
            FmStartQueue();
        }

        void FmStartQueue()
        {
            if (fmQueueRunning || fmClosed) return;
            if (!channelReady)
            {
                FmSetFmStatus("通道未连通，上传队列已暂停。", true);
                return;
            }
            lock (fmQueueLock)
            {
                if (!fmTasks.Any(delegate(FmUploadTask t) { return t.Status == "等待上传"; })) return;
                fmQueueStop = false;
                fmCancelRemaining = false;
                fmCancelCurrent = false;
                fmQueueRunning = true;
            }
            FmSetFmStatus("开始上传队列…", false);
            FmRenderQueue();
            Task.Factory.StartNew(FmQueueWorker, TaskCreationOptions.LongRunning);
        }

        void FmQueueWorker()
        {
            bool cancelledByUser = false;
            try
            {
                while (true)
                {
                    if (!channelReady || fmQueueStop || fmClosed) break;
                    FmUploadTask task = null;
                    lock (fmQueueLock)
                    {
                        foreach (FmUploadTask t in fmTasks)
                        {
                            if (t.Status == "等待上传") { task = t; break; }
                        }
                        if (task != null)
                        {
                            task.Status = "上传中";
                            task.Sent = 0;
                            task.Speed = 0;
                            task.StartedAt = DateTime.UtcNow;
                        }
                    }
                    if (task == null) break;
                    FmUi(delegate
                    {
                        AppendFmLog("开始上传：" + task.LocalPath + " → " + task.RemoteDir);
                        FmRenderQueue();
                    });
                    string err = "";
                    bool ok = false;
                    try { ok = FmUploadTaskCore(task, out err); }
                    catch (Exception ex) { ok = false; err = ex.Message; }
                    if (ok)
                    {
                        task.Status = "已完成";
                        task.Sent = task.Size;
                        task.Speed = 0;
                    }
                    else
                    {
                        bool wasDisconnected = !channelReady;
                        task.Status = wasDisconnected ? "等待上传" : ("失败：" + (string.IsNullOrEmpty(err) ? "未知错误" : err));
                        task.Speed = 0;
                        if (wasDisconnected) task.Sent = 0;
                    }
                    FmUi(delegate
                    {
                        AppendFmLog(ok ? ("上传完成：" + task.RemoteName) : ("上传失败：" + task.RemoteName + "：" + task.Status));
                        FmRenderQueue();
                    });
                    if (fmCancelRemaining)
                    {
                        lock (fmQueueLock)
                        {
                            foreach (FmUploadTask t in fmTasks)
                                if (t.Status == "等待上传") t.Status = "失败：已取消";
                        }
                    }
                }
            }
            catch { }
            finally
            {
                cancelledByUser = fmCancelRemaining;
                fmCancelRemaining = false;
                fmQueueRunning = false;
                lock (fmQueueLock)
                {
                    fmQueueStop = false;
                    fmCancelCurrent = false;
                }
                FmUi(delegate
                {
                    FmRenderQueue();
                    FmUpdateEnableStates();
                    if (!cancelledByUser && channelReady && !fmClosed)
                    {
                        bool hasWaiting = false;
                        lock (fmQueueLock) { hasWaiting = fmTasks.Any(delegate(FmUploadTask t) { return t.Status == "等待上传"; }); }
                        if (hasWaiting) FmStartQueue();
                    }
                });
            }
        }

        bool FmUploadTaskCore(FmUploadTask task, out string err)
        {
            err = "";
            Process p = null;
            string tmp = "";
            bool moved = false;
            try
            {
                if (!File.Exists(task.LocalPath)) { err = "本地文件不存在"; return false; }
                FileInfo fi = new FileInfo(task.LocalPath);
                task.Size = fi.Length;
                string baseName = Path.GetFileName(task.RemoteName);
                if (baseName.Length == 0) baseName = fi.Name;
                string finalName = FmUniqueRemoteName(task.RemoteDir, baseName, false);
                task.RemoteName = finalName;
                string target = FmJoin(task.RemoteDir, finalName);
                tmp = FmJoin(task.RemoteDir, ".trs_upload_" + Guid.NewGuid().ToString("N").Substring(0, 10) + ".tmp");
                fmCancelCurrent = false;
                ProcessStartInfo psi = FmSshPsi("cat > " + FmQ(tmp), true, false, true);
                p = new Process();
                p.StartInfo = psi;
                if (!p.Start()) { err = "无法启动 ssh.exe"; return false; }
                lock (fmQueueLock) { fmActiveProc = p; }
                Task<string> errTask = p.StandardError.ReadToEndAsync();
                Stream stdin = p.StandardInput.BaseStream;
                byte[] buf = new byte[65536];
                long sent = 0;
                Stopwatch sw = Stopwatch.StartNew();
                long lastUi = -1000;
                using (FileStream fs = new FileStream(task.LocalPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    while (true)
                    {
                        if (fmCancelCurrent) throw new OperationCanceledException();
                        int n = fs.Read(buf, 0, buf.Length);
                        if (n <= 0) break;
                        stdin.Write(buf, 0, n);
                        sent += n;
                        task.Sent = sent;
                        if (sw.ElapsedMilliseconds - lastUi >= 150)
                        {
                            lastUi = sw.ElapsedMilliseconds;
                            double el = Math.Max(0.001, sw.Elapsed.TotalSeconds);
                            task.Speed = sent / el;
                            FmUi(delegate { FmRenderQueue(); });
                        }
                    }
                }
                task.Sent = sent;
                task.Speed = 0;
                stdin.Flush();
                p.StandardInput.Close();
                if (!p.WaitForExit(20000))
                {
                    try { p.Kill(); } catch { }
                    err = "上传超时";
                    return false;
                }
                p.WaitForExit();
                string se = errTask.Result;
                if (p.ExitCode != 0)
                {
                    err = TrimSshError(se);
                    return false;
                }
                string so, se2;
                if (!FmSshExec("mv -f -- " + FmQ(tmp) + " " + FmQ(target), 15000, out so, out se2))
                {
                    err = TrimSshError(se2);
                    return false;
                }
                moved = true;
                return true;
            }
            catch (OperationCanceledException)
            {
                err = "已取消";
                return false;
            }
            catch (Exception ex)
            {
                err = fmCancelCurrent ? "已取消" : ex.Message;
                return false;
            }
            finally
            {
                lock (fmQueueLock)
                {
                    if (p != null && ReferenceEquals(fmActiveProc, p)) fmActiveProc = null;
                }
                if (p != null)
                {
                    try { if (!p.HasExited) p.Kill(); } catch { }
                    try { p.Dispose(); } catch { }
                }
                if (!moved && tmp.Length > 0)
                {
                    try
                    {
                        string so3, se3;
                        FmSshExec("rm -f -- " + FmQ(tmp), 8000, out so3, out se3);
                    }
                    catch { }
                }
            }
        }

        void FmRenderQueue()
        {
            if (fmQueuePanel == null || fmQueuePanel.IsDisposed) return;
            bool has = fmTasks.Count > 0;
            bool visChanged = (has != fmQueueHasItems);
            fmQueueHasItems = has;
            fmQueuePanel.Visible = has;
            if (visChanged) ApplyFilesResponsiveLayout(panelFiles.Width, panelFiles.Height);

            int count = 0, done = 0, failed = 0, waiting = 0, running = 0;
            long totalSize = 0, totalSent = 0;
            double totalSpeed = 0;
            List<FmUploadTask> snapshot;
            lock (fmQueueLock) { snapshot = new List<FmUploadTask>(fmTasks); }

            lvFmQueue.BeginUpdate();
            try
            {
                lvFmQueue.Items.Clear();
                foreach (FmUploadTask t in snapshot)
                {
                    count++;
                    totalSize += Math.Max(0, t.Size);
                    if (t.Status == "已完成") { done++; totalSent += t.Size; }
                    else if (t.Status.StartsWith("失败", StringComparison.Ordinal)) { failed++; totalSent += Math.Min(t.Size, t.Sent); }
                    else if (t.Status == "上传中")
                    {
                        running++;
                        totalSent += Math.Min(t.Size, t.Sent);
                        totalSpeed += t.Speed;
                    }
                    else
                    {
                        waiting++;
                        totalSent += Math.Min(t.Size, t.Sent);
                    }
                    int pct = t.Size > 0 ? (int)Math.Min(100, t.Sent * 100 / t.Size) : (t.Status == "已完成" ? 100 : 0);
                    ListViewItem li = new ListViewItem(Path.GetFileName(t.LocalPath));
                    li.SubItems.Add(t.Status);
                    li.SubItems.Add(pct + "%");
                    string detail = "";
                    if (t.Status == "上传中")
                    {
                        detail = FmFormatSize((long)Math.Max(0, t.Speed)) + "/s";
                        if (totalSpeed > 0 && t.Size > t.Sent) detail += " · 剩 " + Math.Max(1, (int)Math.Ceiling((t.Size - t.Sent) / Math.Max(1.0, t.Speed))) + " 秒";
                    }
                    li.SubItems.Add(detail);
                    if (t.Status == "已完成") li.ForeColor = Color.FromArgb(125, 215, 165);
                    else if (t.Status.StartsWith("失败", StringComparison.Ordinal)) li.ForeColor = Color.FromArgb(255, 140, 130);
                    else if (t.Status == "上传中") li.ForeColor = Color.FromArgb(150, 210, 255);
                    else li.ForeColor = Color.FromArgb(190, 200, 215);
                    lvFmQueue.Items.Add(li);
                }
            }
            finally { lvFmQueue.EndUpdate(); }

            int overall = totalSize > 0 ? (int)Math.Min(100, totalSent * 100 / totalSize) : (count > 0 && done == count ? 100 : 0);
            int barVal = Math.Max(0, Math.Min(1000, overall * 10));
            if (pbFm != null) pbFm.Value = barVal;

            if (count == 0)
            {
                if (lblFmQueueSummary != null) lblFmQueueSummary.Text = "上传队列为空";
            }
            else
            {
                string s = "上传队列：已完成 " + done + "/" + count + " · 总进度 " + overall + "%";
                if (failed > 0) s += " · 失败 " + failed;
                if (running > 0)
                {
                    s += " · 总速度 " + FmFormatSize((long)Math.Max(0, totalSpeed)) + "/s";
                    if (totalSpeed > 0 && totalSize > totalSent)
                        s += " · 剩约 " + Math.Max(1, (int)Math.Ceiling((totalSize - totalSent) / totalSpeed)) + " 秒";
                }
                else if (waiting > 0 && !fmQueueRunning)
                {
                    s += channelReady ? " · 等待开始" : " · 等待通道连通";
                }
                if (lblFmQueueSummary != null) lblFmQueueSummary.Text = s;
            }
            FmUpdateEnableStates();
        }

        void FmRefreshQueueOnly()
        {
            if (fmTasks.Count > 0) FmRenderQueue();
        }

        void FmRetryFailedTasks()
        {
            if (!channelReady) { FmSetFmStatus("通道未连通，等连通后再重试。", true); return; }
            if (fmQueueRunning) return;
            lock (fmQueueLock)
            {
                foreach (FmUploadTask t in fmTasks)
                {
                    if (t.Status.StartsWith("失败", StringComparison.Ordinal))
                    {
                        t.Status = "等待上传";
                        t.Sent = 0;
                        t.Speed = 0;
                    }
                }
            }
            AppendFmLog("已把失败项重新放回上传队列。");
            FmRenderQueue();
            FmStartQueue();
        }

        void FmCancelQueue()
        {
            if (!fmQueueRunning) return;
            lock (fmQueueLock)
            {
                fmQueueStop = true;
                fmCancelRemaining = true;
                fmCancelCurrent = true;
                if (fmActiveProc != null)
                {
                    try { fmActiveProc.Kill(); } catch { }
                }
            }
            AppendFmLog("已取消当前上传队列。");
            FmSetFmStatus("正在取消上传队列…", false);
        }

        void FmClearQueue()
        {
            if (fmQueueRunning) return;
            lock (fmQueueLock) { fmTasks.Clear(); }
            FmRenderQueue();
            AppendFmLog("上传队列已清空。");
        }

        // ===================== 导出到电脑 =====================
        void FmExportSelected()
        {
            if (!channelReady) return;
            List<FmEntry> targets = FmGetTargets();
            if (targets.Count == 0) { FmSetFmStatus("请先勾选或选中要导出的文件/文件夹。", true); return; }
            List<FmExportJob> jobs = new List<FmExportJob>();
            if (targets.Count == 1)
            {
                FmEntry en = targets[0];
                using (SaveFileDialog sfd = new SaveFileDialog())
                {
                    sfd.Title = "导出到电脑";
                    if (en.IsDir)
                    {
                        sfd.FileName = en.Name + ".tar";
                        sfd.DefaultExt = "tar";
                        sfd.AddExtension = true;
                        sfd.Filter = "Tar 归档 (*.tar)|*.tar|所有文件 (*.*)|*.*";
                    }
                    else
                    {
                        sfd.FileName = en.Name;
                        sfd.Filter = "所有文件 (*.*)|*.*";
                    }
                    if (sfd.ShowDialog(this) != DialogResult.OK) return;
                    FmExportJob job = new FmExportJob();
                    job.Entry = en;
                    job.LocalPath = sfd.FileName;
                    jobs.Add(job);
                }
            }
            else
            {
                using (FolderBrowserDialog fbd = new FolderBrowserDialog())
                {
                    fbd.Description = "选择导出到的文件夹（文件夹会打包成 .tar）";
                    if (fbd.ShowDialog(this) != DialogResult.OK) return;
                    foreach (FmEntry en in targets)
                    {
                        string localName = en.IsDir ? (en.Name + ".tar") : en.Name;
                        string localPath = FmUniqueLocalPath(Path.Combine(fbd.SelectedPath, localName));
                        FmExportJob job = new FmExportJob();
                        job.Entry = en;
                        job.LocalPath = localPath;
                        jobs.Add(job);
                    }
                }
            }
            FmSetFmStatus("正在导出 " + jobs.Count + " 项…", false);
            AppendFmLog("开始导出 " + jobs.Count + " 项到电脑…");
            Task.Run(delegate
            {
                List<string> done = new List<string>();
                List<string> errs = new List<string>();
                foreach (FmExportJob job in jobs)
                {
                    FmEntry en = job.Entry;
                    string cmd;
                    long expected;
                    if (en.IsDir)
                    {
                        cmd = "tar -cf - -C " + FmQ(FmParentPath(en.FullPath)) + " -- " + FmQ(en.Name);
                        expected = -1;
                    }
                    else
                    {
                        cmd = "cat -- " + FmQ(en.FullPath);
                        expected = en.Size;
                    }
                    string e1 = "";
                    string label = en.Name;
                    Stopwatch uiSw = Stopwatch.StartNew();
                    bool ok = FmDownloadStreamToFile(cmd, job.LocalPath, expected, delegate(long got)
                    {
                        if (uiSw.ElapsedMilliseconds >= 180)
                        {
                            uiSw.Restart();
                            string msg = "正在导出：" + label + (expected > 0 ? (" " + Math.Min(100, got * 100 / expected) + "%") : "");
                            FmUi(delegate { FmSetFmStatus(msg, false); });
                        }
                    }, out e1);
                    if (ok) done.Add(job.LocalPath);
                    else errs.Add(label + "：" + e1);
                }
                FmUi(delegate
                {
                    if (done.Count > 0)
                    {
                        AppendFmLog("已导出 " + done.Count + " 项：" + string.Join("；", done.ToArray()));
                    }
                    if (errs.Count > 0)
                    {
                        AppendFmLog("导出失败：" + string.Join("；", errs.ToArray()));
                        FmSetFmStatus("导出完成 " + done.Count + " 项，失败 " + errs.Count + " 项", true);
                        MessageBox.Show(this, "部分项目导出失败：\n" + string.Join("\n", errs.ToArray()), "导出失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                    else
                    {
                        FmSetFmStatus("已导出 " + done.Count + " 项到电脑", false);
                        MessageBox.Show(this, "已导出到：\n" + string.Join("\n", done.ToArray()), "导出成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                });
            });
        }

        static string FmUniqueLocalPath(string path)
        {
            if (!File.Exists(path)) return path;
            string dir = Path.GetDirectoryName(path);
            string name = Path.GetFileNameWithoutExtension(path);
            string ext = Path.GetExtension(path);
            for (int i = 2; i < 1000; i++)
            {
                string cand = Path.Combine(dir, name + " (" + i + ")" + ext);
                if (!File.Exists(cand)) return cand;
            }
            return path;
        }

        bool FmDownloadStreamToFile(string remoteCommand, string localPath, long expectedSize, Action<long> progress, out string err)
        {
            err = "";
            Process p = null;
            string tmpPath = localPath + ".trs_dl_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".part";
            try
            {
                string dir = Path.GetDirectoryName(localPath);
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) { err = "本地目标文件夹不存在"; return false; }
                ProcessStartInfo psi = FmSshPsi(remoteCommand, false, true, true);
                p = new Process();
                p.StartInfo = psi;
                if (!p.Start()) { err = "无法启动 ssh.exe"; return false; }
                Task<string> errTask = p.StandardError.ReadToEndAsync();
                long got = 0;
                using (FileStream fs = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    byte[] buf = new byte[65536];
                    Stream s = p.StandardOutput.BaseStream;
                    while (true)
                    {
                        int n = s.Read(buf, 0, buf.Length);
                        if (n <= 0) break;
                        fs.Write(buf, 0, n);
                        got += n;
                        if (progress != null) { try { progress(got); } catch { } }
                    }
                    fs.Flush();
                }
                if (!p.WaitForExit(30000))
                {
                    try { p.Kill(); } catch { }
                    err = "导出超时";
                    return false;
                }
                p.WaitForExit();
                string se = errTask.Result;
                if (p.ExitCode != 0)
                {
                    err = TrimSshError(se);
                    return false;
                }
                if (File.Exists(localPath)) File.Delete(localPath);
                File.Move(tmpPath, localPath);
                return true;
            }
            catch (Exception ex)
            {
                err = ex.Message;
                return false;
            }
            finally
            {
                if (p != null) { try { p.Dispose(); } catch { } }
                if (File.Exists(tmpPath))
                {
                    try { File.Delete(tmpPath); } catch { }
                }
            }
        }

        internal void SwitchToFilesPageForTest()
        {
            SwitchPage(3);
        }

        internal string ExerciseFilesPageForTest()
        {
            SwitchToFilesPageForTest();
            Application.DoEvents();
            if (panelFiles == null || !panelFiles.Visible) throw new Exception("文件管理页未显示");
            if (btnNavFiles == null || (btnNavFiles.Text.IndexOf("传文件", StringComparison.Ordinal) < 0 && btnNavFiles.Text.IndexOf("④", StringComparison.Ordinal) < 0)) throw new Exception("④ 文件管理导航按钮未就绪");
            if (lvFm == null || lvFm.Columns.Count < 5) throw new Exception("文件列表列未初始化");
            if (btnFmUpload == null || btnFmNewFile == null || btnFmPerm == null || btnFmDelete == null) throw new Exception("文件操作按钮未初始化");
            if (fmCtxMenu == null || fmCtxMenu.Items.Count < 10) throw new Exception("右键菜单未初始化");
            if (fmQueuePanel == null || lvFmQueue == null) throw new Exception("上传队列控件未初始化");
            if (channelReady) throw new Exception("自检环境不应处于已连接状态");
            // 离线状态不应开放文件操作
            if (btnFmUpload.Enabled) throw new Exception("离线时上传按钮不应可用");
            // 权限弹窗自检：默认 644，符号权限 rw-r--r--
            using (FmPermDialog pd = new FmPermDialog("自检", "644"))
            {
                if (pd.ResultOctal != "644") throw new Exception("权限弹窗默认值不是 644：" + pd.ResultOctal);
            }
            // 权限弹窗自检：755
            using (FmPermDialog pd2 = new FmPermDialog("自检", "755"))
            {
                if (pd2.ResultOctal != "755") throw new Exception("权限弹窗 755 解析失败：" + pd2.ResultOctal);
            }
            // 路径工具自检
            if (FmParentPath("/home/car/backups/a.txt") != "/home/car/backups") throw new Exception("上一级路径计算错误");
            if (FmBaseName("/home/car/backups/a.txt") != "a.txt") throw new Exception("文件名解析错误");
            if (FmNormalizePath("/home//car/./backups/../backups") != "/home/car/backups") throw new Exception("路径规范化错误");
            if (!FmIsProtectedPath("/") || !FmIsProtectedPath("/home/car")) throw new Exception("关键目录保护未生效");
            if (FmFormatSize(1536) != "1.5 KB") throw new Exception("大小格式化错误");
            if (!FmLooksBinary(new byte[] { 1, 0, 2 })) throw new Exception("二进制识别未生效");
            if (FmLooksBinary(Encoding.UTF8.GetBytes("abc\n中文\n"))) throw new Exception("文本误判为二进制");
            bool bomFlag; Encoding encOut;
            string dec = FmDecodeText(new byte[] { 0xEF, 0xBB, 0xBF, 0x61, 0x62 }, out bomFlag, out encOut);
            if (!bomFlag || dec != "ab") throw new Exception("UTF-8 BOM 解码错误");
            string lf = "a\r\nb\rc\n".Replace("\r\n", "\n").Replace("\r", "\n");
            if (lf != "a\nb\nc\n") throw new Exception("换行规范化错误");
            // 离线切换页面应显示文件管理页
            if (!panelFiles.Visible || (panelAi != null && panelAi.Visible)) throw new Exception("文件管理页与 AI 页切换异常");

            // 自检专用：填充几条样本用于界面截图和布局检查（不联网、只在 --uitest 进程中存在）
            fmEntries = new List<FmEntry>();
            fmEntries.Add(FmMakeTestEntry("backups", true, 0, 755, "/home/car/backups"));
            fmEntries.Add(FmMakeTestEntry("logs", true, 0, 755, "/home/car/logs"));
            fmEntries.Add(FmMakeTestEntry("notes.txt", false, 1843, 644, "/home/car/notes.txt"));
            fmEntries.Add(FmMakeTestEntry("config.json", false, 2841600, 644, "/home/car/config.json"));
            fmEntries.Add(FmMakeTestEntry("install.sh", false, 5420, 755, "/home/car/install.sh"));
            fmEntries.Add(FmMakeTestEntry("notes.txt.bak", false, 1760, 644, "/home/car/notes.txt.bak"));
            fmCurrentPath = "/home/car";
            if (txtFmPath != null) txtFmPath.Text = fmCurrentPath;
            FmRenderFmList();
            lock (fmQueueLock)
            {
                fmTasks.Clear();
                FmUploadTask t1 = new FmUploadTask();
                t1.LocalPath = "D:\\示例\\photo_001.jpg"; t1.RemoteDir = "/home/car"; t1.RemoteName = "photo_001.jpg"; t1.Size = 2359296; t1.Sent = 2359296; t1.Status = "已完成";
                FmUploadTask t2 = new FmUploadTask();
                t2.LocalPath = "D:\\示例\\config_backup.tar"; t2.RemoteDir = "/home/car"; t2.RemoteName = "config_backup.tar"; t2.Size = 4718592; t2.Sent = 1887436; t2.Status = "上传中"; t2.Speed = 1258291.2;
                FmUploadTask t3 = new FmUploadTask();
                t3.LocalPath = "D:\\示例\\large_video.mp4"; t3.RemoteDir = "/home/car"; t3.RemoteName = "large_video.mp4"; t3.Size = 104857600; t3.Sent = 0; t3.Status = "失败：磁盘空间不足";
                fmTasks.Add(t1); fmTasks.Add(t2); fmTasks.Add(t3);
            }
            FmRenderQueue();
            FmUpdateFmCount();
            return "FILES_OK nav=④ file_cols=5 ctx_items=" + fmCtxMenu.Items.Count + " offline_guard=1 perm_644=1 perm_755=1";
        }

        FmEntry FmMakeTestEntry(string name, bool dir, long size, int perm, string full)
        {
            FmEntry en = new FmEntry();
            en.Name = name;
            en.IsDir = dir;
            en.Size = size;
            en.Mtime = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            en.Perm = perm.ToString(CultureInfo.InvariantCulture);
            en.FullPath = full;
            en.TypeLabel = FmTypeLabel(name, dir);
            return en;
        }
    }
}