using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RootSSHCarPlay
{
public class ConfigItem
{
    public int Seq;
    public string Key;
    public string Category;
    public string Module;
    public string Description;
    public string SnapshotVal;
    public int Kind;          // 0=只读, 1=布尔开关, 2=文本/数字改值
    public bool Locked;
    public string CurrentVal;
    public string BaselineVal;
}

public class ConfigCatalogTestInfo
{
    public bool Ok;
    public int Total;
    public int BoolCount;
    public int TextCount;
    public int ReadOnlyCount;
}

public static class ConfigCatalog
{
    public const string ResourceName = "config_catalog.tsv";

    public static List<ConfigItem> LoadDefault()
    {
        Assembly asm = Assembly.GetExecutingAssembly();
        Stream st = asm.GetManifestResourceStream(ResourceName);
        if (st == null)
        {
            foreach (string n in asm.GetManifestResourceNames())
            {
                if (n.EndsWith("config_catalog.tsv", StringComparison.OrdinalIgnoreCase))
                {
                    st = asm.GetManifestResourceStream(n);
                    break;
                }
            }
        }
        if (st == null) throw new Exception("EXE 缺少内置配置表资源 config_catalog.tsv");
        List<ConfigItem> items = new List<ConfigItem>();
        using (StreamReader sr = new StreamReader(st, Encoding.UTF8, true))
        {
            string header = sr.ReadLine();
            string line;
            int seq = 0;
            while ((line = sr.ReadLine()) != null)
            {
                if (line.Length == 0) continue;
                string[] p = line.Split('\t');
                if (p.Length < 7) continue;
                ConfigItem it = new ConfigItem();
                it.Seq = ++seq;
                it.Key = p[0].Trim();
                it.Category = p[1].Trim();
                it.Module = p[2].Trim();
                it.Description = p[3].Trim();
                it.SnapshotVal = p[4];
                int kind = 0;
                int.TryParse(p[5], out kind);
                it.Kind = kind;
                it.Locked = p[6].Trim() == "1";
                it.CurrentVal = it.SnapshotVal;
                it.BaselineVal = it.SnapshotVal;
                if (it.Key.Length > 0) items.Add(it);
            }
        }
        items.Sort(delegate(ConfigItem a, ConfigItem b)
        {
            int aw = (a.Kind > 0 && !a.Locked) ? 0 : 1;
            int bw = (b.Kind > 0 && !b.Locked) ? 0 : 1;
            if (aw != bw) return aw.CompareTo(bw);
            return a.Seq.CompareTo(b.Seq);
        });
        return items;
    }

    public static ConfigCatalogTestInfo SelfTest()
    {
        ConfigCatalogTestInfo info = new ConfigCatalogTestInfo();
        try
        {
            List<ConfigItem> items = LoadDefault();
            info.Total = items.Count;
            foreach (ConfigItem it in items)
            {
                if (it.Kind == 1 && !it.Locked) info.BoolCount++;
                else if (it.Kind == 2 && !it.Locked) info.TextCount++;
                else info.ReadOnlyCount++;
            }
            info.Ok = info.Total >= 6000 && info.BoolCount >= 250 && info.TextCount >= 20;
        }
        catch { info.Ok = false; }
        return info;
    }
}

public partial class MainForm
{
    Panel panelLink = new Panel();
    Panel panelConfig = new Panel();
    UiButton btnNavLink = new UiButton();
    UiButton btnNavCfg = new UiButton();

    TextBox txtCfgSearch = new TextBox();
    ComboBox cmbCfgCategory = new ComboBox();
    ComboBox cmbCfgModule = new ComboBox();
    CheckBox chkCfgOnlyWritable = new CheckBox();
    UiButton btnCfgRefresh = new UiButton();
    CheckBox chkCfgLive = new CheckBox();
    Label lblCfgStatus = new Label();
    Label lblCfgCount = new Label();
    ListView lvCfg = new ListView();

    UiCard grpCfgDetail = new UiCard();
    Label lblCfgKey = new Label();
    Label lblCfgDesc = new Label();
    Label lblCfgCurrent = new Label();
    Label lblCfgBaseline = new Label();
    UiButton btnCfgTrue = new UiButton();
    UiButton btnCfgFalse = new UiButton();
    TextBox txtCfgValue = new TextBox();
    UiButton btnCfgSetValue = new UiButton();
    Label lblCfgReadOnly = new Label();
    UiButton btnCfgRestoreOne = new UiButton();
    UiButton btnCfgRestoreAll = new UiButton();
    UiButton btnCfgExport = new UiButton();
    UiButton btnCfgAuto = new UiButton();
    UiButton btnCfgAutoManage = new UiButton();
    Label lblCfgNote = new Label();

    List<ConfigItem> cfgItems = new List<ConfigItem>();
    Dictionary<string, ConfigItem> cfgByKey = new Dictionary<string, ConfigItem>(StringComparer.Ordinal);
    List<int> cfgFiltered = new List<int>();
    Dictionary<string, string> cfgLive = new Dictionary<string, string>(StringComparer.Ordinal);
    Dictionary<string, string> cfgBaseline = new Dictionary<string, string>(StringComparer.Ordinal);
    bool cfgInitialized = false;
    bool cfgLoaded = false;
    volatile bool cfgFetching = false;
    volatile bool cfgLiveFetching = false;
    bool cfgLiveHadError = false;
    System.Windows.Forms.Timer cfgLiveTimer = null;
    readonly object cfgSshGate = new object();
    bool cfgBusy = false;
    bool cfgSuppressFilter = false;
    bool cfgUpdatingList = false;
    string cfgSelectedKey = "";
    string cfgBaselinePath = "";

    void InitializeConfigPage()
    {
        Label lblSearch = new Label();
        lblSearch.Text = "搜索";
        lblSearch.Location = new Point(8, 8);
        lblSearch.Size = new Size(40, 20);
        lblSearch.ForeColor = Color.FromArgb(180, 190, 208);
        panelConfig.Controls.Add(lblSearch);

        txtCfgSearch.Location = new Point(48, 4);
        txtCfgSearch.Size = new Size(140, 26);
        txtCfgSearch.BackColor = Color.FromArgb(38, 42, 52);
        txtCfgSearch.ForeColor = Color.White;
        txtCfgSearch.BorderStyle = BorderStyle.FixedSingle;
        txtCfgSearch.TextChanged += (s, e) => { if (!cfgSuppressFilter) RebuildConfigFilter(); };
        panelConfig.Controls.Add(txtCfgSearch);

        Label lblCat = new Label();
        lblCat.Text = "大类";
        lblCat.Location = new Point(196, 8);
        lblCat.Size = new Size(40, 20);
        lblCat.ForeColor = Color.FromArgb(180, 190, 208);
        panelConfig.Controls.Add(lblCat);

        cmbCfgCategory.DropDownStyle = ComboBoxStyle.DropDownList;
        cmbCfgCategory.Location = new Point(236, 4);
        cmbCfgCategory.Width = 105;
        cmbCfgCategory.BackColor = Color.FromArgb(38, 42, 52);
        cmbCfgCategory.ForeColor = Color.White;
        cmbCfgCategory.SelectedIndexChanged += (s, e) =>
        {
            if (cfgSuppressFilter) return;
            PopulateConfigModules();
            RebuildConfigFilter();
        };
        panelConfig.Controls.Add(cmbCfgCategory);

        Label lblMod = new Label();
        lblMod.Text = "模块";
        lblMod.Location = new Point(349, 8);
        lblMod.Size = new Size(40, 20);
        lblMod.ForeColor = Color.FromArgb(180, 190, 208);
        panelConfig.Controls.Add(lblMod);

        cmbCfgModule.DropDownStyle = ComboBoxStyle.DropDownList;
        cmbCfgModule.Location = new Point(389, 4);
        cmbCfgModule.Width = 105;
        cmbCfgModule.BackColor = Color.FromArgb(38, 42, 52);
        cmbCfgModule.ForeColor = Color.White;
        cmbCfgModule.SelectedIndexChanged += (s, e) => { if (!cfgSuppressFilter) RebuildConfigFilter(); };
        panelConfig.Controls.Add(cmbCfgModule);

        chkCfgOnlyWritable.Text = "只看可改";
        chkCfgOnlyWritable.AutoSize = true;
        chkCfgOnlyWritable.Location = new Point(502, 7);
        chkCfgOnlyWritable.ForeColor = Color.FromArgb(180, 190, 208);
        chkCfgOnlyWritable.Checked = true;
        chkCfgOnlyWritable.CheckedChanged += (s, e) => { if (!cfgSuppressFilter) RebuildConfigFilter(); };
        panelConfig.Controls.Add(chkCfgOnlyWritable);

        chkCfgLive.Text = "实时监听";
        chkCfgLive.AutoSize = true;
        chkCfgLive.Location = new Point(584, 7);
        chkCfgLive.ForeColor = Color.FromArgb(130, 215, 160);
        chkCfgLive.Checked = true;
        chkCfgLive.CheckedChanged += (s, e) =>
        {
            if (chkCfgLive.Checked)
            {
                if (channelReady && cfgLoaded) SetCfgStatus("实时监听已开启，等待读取变化…");
                CfgLiveTick();
            }
            else if (channelReady)
            {
                SetCfgStatus("实时监听已关闭");
            }
        };
        panelConfig.Controls.Add(chkCfgLive);

        StyleButton(btnCfgRefresh, "重新读取", 682, 2, 84, 28);
        btnCfgRefresh.Click += (s, e) => StartConfigFetch();
        panelConfig.Controls.Add(btnCfgRefresh);

        lblCfgStatus.Location = new Point(8, 36);
        lblCfgStatus.Size = new Size(476, 20);
        lblCfgStatus.ForeColor = Color.FromArgb(255, 190, 90);
        lblCfgStatus.AutoEllipsis = true;
        lblCfgStatus.Text = "正在加载内置配置表...";
        panelConfig.Controls.Add(lblCfgStatus);

        lblCfgCount.Location = new Point(488, 36);
        lblCfgCount.Size = new Size(280, 20);
        lblCfgCount.TextAlign = ContentAlignment.MiddleRight;
        lblCfgCount.ForeColor = Color.FromArgb(150, 160, 178);
        lblCfgCount.Text = "";
        panelConfig.Controls.Add(lblCfgCount);

        lvCfg.Name = "lvCfg";
        lvCfg.Location = new Point(8, 60);
        lvCfg.Size = new Size(760, 332);
        lvCfg.View = View.Details;
        lvCfg.VirtualMode = true;
        lvCfg.FullRowSelect = true;
        lvCfg.MultiSelect = false;
        lvCfg.HideSelection = false;
        lvCfg.HeaderStyle = ColumnHeaderStyle.Nonclickable;
        lvCfg.BackColor = Color.FromArgb(30, 33, 41);
        lvCfg.ForeColor = Color.FromArgb(220, 226, 240);
        lvCfg.BorderStyle = BorderStyle.FixedSingle;
        lvCfg.Columns.Add("可改", 50);
        lvCfg.Columns.Add("原始键名", 236);
        lvCfg.Columns.Add("当前值", 108);
        lvCfg.Columns.Add("中文说明", 238);
        lvCfg.Columns.Add("模块", 108);
        lvCfg.RetrieveVirtualItem += LvCfg_RetrieveVirtualItem;
        lvCfg.SelectedIndexChanged += (s, e) =>
        {
            if (cfgUpdatingList) return;
            ConfigItem it = GetSelectedItemFromList();
            if (it != null)
            {
                cfgSelectedKey = it.Key;
                UpdateConfigDetail();
            }
        };
        try
        {
            PropertyInfo dbl = typeof(Control).GetProperty("DoubleBuffered", BindingFlags.Instance | BindingFlags.NonPublic);
            if (dbl != null) dbl.SetValue(lvCfg, true, null);
        }
        catch { }
        panelConfig.Controls.Add(lvCfg);

        grpCfgDetail = new UiCard();
        grpCfgDetail.Radius = 14;
        grpCfgDetail.BackColor = UiTheme.Bg;
        grpCfgDetail.FillColor = UiTheme.Panel;
        grpCfgDetail.BorderColor = UiTheme.Line;
        panelConfig.Controls.Add(grpCfgDetail);

        lblCfgKey.Location = new Point(12, 24);
        lblCfgKey.Size = new Size(470, 20);
        lblCfgKey.Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Bold);
        lblCfgKey.ForeColor = Color.FromArgb(235, 240, 250);
        lblCfgKey.AutoEllipsis = true;
        lblCfgKey.Text = "请选择配置项";
        grpCfgDetail.Controls.Add(lblCfgKey);

        lblCfgDesc.Location = new Point(12, 46);
        lblCfgDesc.Size = new Size(470, 34);
        lblCfgDesc.ForeColor = Color.FromArgb(180, 192, 212);
        lblCfgDesc.AutoEllipsis = true;
        grpCfgDetail.Controls.Add(lblCfgDesc);

        lblCfgCurrent.Location = new Point(12, 82);
        lblCfgCurrent.Size = new Size(470, 20);
        lblCfgCurrent.ForeColor = Color.FromArgb(150, 200, 235);
        lblCfgCurrent.AutoEllipsis = true;
        grpCfgDetail.Controls.Add(lblCfgCurrent);

        lblCfgBaseline.Location = new Point(12, 102);
        lblCfgBaseline.Size = new Size(470, 20);
        lblCfgBaseline.ForeColor = Color.FromArgb(150, 165, 188);
        lblCfgBaseline.AutoEllipsis = true;
        grpCfgDetail.Controls.Add(lblCfgBaseline);

        StyleButton(btnCfgTrue, "打开 (true)", 498, 24, 114, 38);
        btnCfgTrue.UseVisualStyleBackColor = false;
        btnCfgTrue.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold);
        btnCfgTrue.Click += (s, e) => ApplySelectedBool("true");
        grpCfgDetail.Controls.Add(btnCfgTrue);

        StyleButton(btnCfgFalse, "关闭 (false)", 620, 24, 114, 38);
        btnCfgFalse.UseVisualStyleBackColor = false;
        btnCfgFalse.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold);
        btnCfgFalse.Click += (s, e) => ApplySelectedBool("false");
        grpCfgDetail.Controls.Add(btnCfgFalse);

        txtCfgValue.Location = new Point(498, 52);
        txtCfgValue.Size = new Size(140, 26);
        txtCfgValue.BackColor = Color.FromArgb(38, 42, 52);
        txtCfgValue.ForeColor = Color.White;
        txtCfgValue.BorderStyle = BorderStyle.FixedSingle;
        txtCfgValue.Font = new Font("Consolas", 9.5F, FontStyle.Regular);
        txtCfgValue.KeyDown += (s, e) =>
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; ApplySelectedText(); }
        };
        grpCfgDetail.Controls.Add(txtCfgValue);

        StyleButton(btnCfgSetValue, "应用改值", 644, 52, 90, 26);
        btnCfgSetValue.Click += (s, e) => ApplySelectedText();
        grpCfgDetail.Controls.Add(btnCfgSetValue);

        lblCfgReadOnly.Location = new Point(498, 28);
        lblCfgReadOnly.Size = new Size(236, 44);
        lblCfgReadOnly.ForeColor = Color.FromArgb(160, 170, 188);
        lblCfgReadOnly.Text = "只读项，仅查看，不开放修改";
        lblCfgReadOnly.TextAlign = ContentAlignment.MiddleCenter;
        grpCfgDetail.Controls.Add(lblCfgReadOnly);

        StyleButton(btnCfgRestoreOne, "还原此项初读值", 8, 122, 116, 26);
        btnCfgRestoreOne.Click += (s, e) => RestoreSelectedConfig();
        grpCfgDetail.Controls.Add(btnCfgRestoreOne);

        StyleButton(btnCfgRestoreAll, "一键还原初读值", 128, 122, 126, 26);
        btnCfgRestoreAll.Click += (s, e) => RestoreAllConfig();
        grpCfgDetail.Controls.Add(btnCfgRestoreAll);

        StyleButton(btnCfgExport, "导出当前表", 258, 122, 84, 26);
        btnCfgExport.Click += (s, e) => ExportConfigTable();
        grpCfgDetail.Controls.Add(btnCfgExport);

        StyleButton(btnCfgAuto, "加入自动补写", 346, 122, 114, 26);
        btnCfgAuto.Click += (s, e) => ToggleAutoReapplyForSelected();
        grpCfgDetail.Controls.Add(btnCfgAuto);

        StyleButton(btnCfgAutoManage, "自动补写清单", 464, 122, 112, 26);
        btnCfgAutoManage.Click += (s, e) => OpenAutoReapplyDialog();
        grpCfgDetail.Controls.Add(btnCfgAutoManage);

        lblCfgNote.Location = new Point(580, 120);
        lblCfgNote.Size = new Size(184, 30);
        lblCfgNote.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular);
        lblCfgNote.ForeColor = Color.FromArgb(140, 152, 172);
        lblCfgNote.Text = "初读值存于 backups";
        grpCfgDetail.Controls.Add(lblCfgNote);

        cfgLiveTimer = new System.Windows.Forms.Timer();
        cfgLiveTimer.Interval = 2000;
        cfgLiveTimer.Tick += (s, e) => CfgLiveTick();
        cfgLiveTimer.Start();
    }

    void PostScaleConfigPage()
    {
        try
        {
            int[] baseWidths = new int[] { 50, 236, 108, 238, 108 };
            for (int i = 0; i < lvCfg.Columns.Count && i < baseWidths.Length; i++)
                lvCfg.Columns[i].Width = (int)Math.Round(baseWidths[i] * _scale);
        }
        catch { }
    }

    void SwitchPage(bool showConfig)
    {
        SwitchPage(showConfig ? 1 : 0);
    }

    void SwitchPage(int page)
    {
        if (panelLink == null || panelConfig == null || panelCmd == null) return;
        panelLink.Visible = page == 0;
        panelConfig.Visible = page == 1;
        panelCmd.Visible = page == 2;
        if (panelFiles != null) panelFiles.Visible = page == 3;
        if (panelAi != null) panelAi.Visible = page == 4;
        if (panelCarPlay != null) panelCarPlay.Visible = page == 5;
        UpdateShellHeader(page);
        SetNavButtonState(btnNavLink, page == 0);
        SetNavButtonState(btnNavCfg, page == 1);
        SetNavButtonState(btnNavCmd, page == 2);
        if (btnNavFiles != null) SetNavButtonState(btnNavFiles, page == 3);
        if (btnNavAi != null) SetNavButtonState(btnNavAi, page == 4);
        if (btnNavCarPlay != null) SetNavButtonState(btnNavCarPlay, page == 5);
        if (page == 1) UpdateConfigDetail();
        if (page == 2) OnCmdPageShown();
        if (page == 3) OnFilesPageShown();
        if (page == 4) OnAiPageShown();
        if (page == 5) OnCarPlayPageShown();
    }

    void SetNavButtonState(Button b, bool active)
    {
        if (b == null) return;
        UiButton ub = b as UiButton;
        if (ub != null)
        {
            ub.Active = active;
            ub.BackColor = active ? Color.FromArgb(13, 46, 36) : UiTheme.SideBg;
            ub.ActiveBackColor = Color.FromArgb(13, 46, 36);
            ub.ActiveBorderColor = Color.FromArgb(31, 128, 90);
            ub.ForeColor = active ? UiTheme.Text : Color.FromArgb(178, 198, 208);
            ub.FlatAppearance.BorderColor = active ? Color.FromArgb(31, 128, 90) : UiTheme.SideBg;
            ub.Invalidate();
            return;
        }
        b.BackColor = active ? Color.FromArgb(36, 110, 78) : Color.FromArgb(42, 46, 58);
        b.ForeColor = active ? Color.White : Color.FromArgb(190, 200, 218);
    }

    internal void SwitchToConfigPageForTest()
    {
        SwitchPage(true);
    }

    internal void SwitchToLinkPageForTest()
    {
        SwitchPage(false);
    }

    internal int GetConfigListCountForTest()
    {
        return cfgFiltered == null ? 0 : cfgFiltered.Count;
    }

    void InitConfigCatalog()
    {
        if (cfgInitialized) return;
        cfgInitialized = true;
        try
        {
            cfgItems = ConfigCatalog.LoadDefault();
            cfgByKey.Clear();
            foreach (ConfigItem it in cfgItems)
            {
                it.CurrentVal = it.SnapshotVal;
                it.BaselineVal = it.SnapshotVal;
                cfgByKey[it.Key] = it;
            }
            PopulateConfigCategories();
            RebuildConfigFilter();
            LoadAutoReapplyStore();
            if (autoReapplyEntries.Count > 0)
                AppendLog("自动补写清单已载入：" + autoReapplyEntries.Count + " 项（" + (autoReapplyEnabled ? "已启用" : "已暂停") + "）");
            SetCfgStatus("离线：仅载入配置项名称，SSH 通道连通后实时读取车机当前配置（不预置任何原车值）");
        }
        catch (Exception ex)
        {
            SetCfgStatus("加载内置配置表失败：" + ex.Message, true);
            AppendLog("加载内置配置表失败：" + ex.Message);
        }
        UpdateConfigDetail();
    }

    void PopulateConfigCategories()
    {
        cfgSuppressFilter = true;
        try
        {
            List<string> cats = new List<string>();
            foreach (ConfigItem it in cfgItems)
                if (!cats.Contains(it.Category)) cats.Add(it.Category);
            cats.Sort(StringComparer.Ordinal);
            cmbCfgCategory.Items.Clear();
            cmbCfgCategory.Items.Add("全部大类");
            foreach (string c in cats) cmbCfgCategory.Items.Add(c);
            cmbCfgCategory.SelectedIndex = 0;
            PopulateConfigModules();
        }
        finally { cfgSuppressFilter = false; }
    }

    void PopulateConfigModules()
    {
        string cat = cmbCfgCategory.SelectedIndex > 0 ? Convert.ToString(cmbCfgCategory.SelectedItem) : "";
        string oldMod = cmbCfgModule.SelectedIndex >= 0 ? Convert.ToString(cmbCfgModule.SelectedItem) : "";
        bool prev = cfgSuppressFilter;
        cfgSuppressFilter = true;
        try
        {
            List<string> mods = new List<string>();
            foreach (ConfigItem it in cfgItems)
            {
                if (cat.Length > 0 && it.Category != cat) continue;
                if (!mods.Contains(it.Module)) mods.Add(it.Module);
            }
            mods.Sort(StringComparer.Ordinal);
            cmbCfgModule.Items.Clear();
            cmbCfgModule.Items.Add("全部模块");
            foreach (string m in mods) cmbCfgModule.Items.Add(m);
            int idx = 0;
            if (oldMod.Length > 0)
            {
                int f = cmbCfgModule.Items.IndexOf(oldMod);
                if (f > 0) idx = f;
            }
            cmbCfgModule.SelectedIndex = idx;
        }
        finally { cfgSuppressFilter = prev; }
    }

    void AddComboOption(ComboBox cmb, string text)
    {
        if (cmb.Items.IndexOf(text) < 0) cmb.Items.Add(text);
    }

    void RebuildConfigFilter()
    {
        if (cfgSuppressFilter || lvCfg == null) return;
        string kw = txtCfgSearch.Text == null ? "" : txtCfgSearch.Text.Trim();
        string cat = cmbCfgCategory.SelectedIndex > 0 ? Convert.ToString(cmbCfgCategory.SelectedItem) : "";
        string mod = cmbCfgModule.SelectedIndex > 0 ? Convert.ToString(cmbCfgModule.SelectedItem) : "";
        bool onlyW = chkCfgOnlyWritable.Checked;
        List<int> list = new List<int>();
        for (int i = 0; i < cfgItems.Count; i++)
        {
            ConfigItem it = cfgItems[i];
            if (onlyW && (it.Kind == 0 || it.Locked)) continue;
            if (cat.Length > 0 && it.Category != cat) continue;
            if (mod.Length > 0 && it.Module != mod) continue;
            if (kw.Length > 0)
            {
                bool hit = it.Key.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0
                    || it.Description.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0
                    || it.Module.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0
                    || it.Category.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0
                    || (it.CurrentVal != null && it.CurrentVal.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0);
                if (!hit) continue;
            }
            list.Add(i);
        }
        cfgFiltered = list;
        cfgUpdatingList = true;
        try
        {
            lvCfg.BeginUpdate();
            lvCfg.SelectedIndices.Clear();
            lvCfg.VirtualListSize = 0;
            lvCfg.VirtualListSize = cfgFiltered.Count;
            int sel = -1;
            for (int i = 0; i < cfgFiltered.Count; i++)
            {
                if (cfgItems[cfgFiltered[i]].Key == cfgSelectedKey) { sel = i; break; }
            }
            if (sel < 0 && cfgFiltered.Count > 0)
            {
                sel = 0;
                cfgSelectedKey = cfgItems[cfgFiltered[0]].Key;
            }
            if (sel >= 0)
            {
                lvCfg.SelectedIndices.Add(sel);
                lvCfg.EnsureVisible(sel);
            }
            lvCfg.EndUpdate();
            lvCfg.Invalidate();
        }
        catch { try { lvCfg.EndUpdate(); } catch { } }
        finally { cfgUpdatingList = false; }

        int editable = CountEditableConfigItems();
        int modified = CountModifiedConfigItems();
        lblCfgCount.Text = string.Format("显示 {0}/{1} ｜ 可改 {2} ｜ 已改 {3}",
            cfgFiltered.Count, cfgItems.Count, editable, modified);
        UpdateConfigDetail();
    }

    void LvCfg_RetrieveVirtualItem(object sender, RetrieveVirtualItemEventArgs e)
    {
        if (e.ItemIndex < 0 || e.ItemIndex >= cfgFiltered.Count)
        {
            e.Item = new ListViewItem("");
            return;
        }
        ConfigItem it = cfgItems[cfgFiltered[e.ItemIndex]];
        string type = it.Locked ? "锁定" : (it.Kind == 1 ? "开关" : (it.Kind == 2 ? "改值" : "只读"));
        ListViewItem li = new ListViewItem(type);
        li.SubItems.Add(it.Key);
        li.SubItems.Add(FormatConfigValue(it.CurrentVal, 48));
        li.SubItems.Add(it.Description);
        li.SubItems.Add(it.Module);
        bool mod = IsConfigModified(it);
        if (it.Kind > 0 && !it.Locked)
            li.ForeColor = mod ? Color.FromArgb(255, 196, 98) : Color.FromArgb(155, 230, 170);
        else
            li.ForeColor = Color.FromArgb(155, 165, 184);
        e.Item = li;
    }

    ConfigItem GetSelectedItemFromList()
    {
        if (cfgUpdatingList || lvCfg == null) return null;
        if (lvCfg.SelectedIndices.Count <= 0) return null;
        int idx = lvCfg.SelectedIndices[0];
        if (idx < 0 || idx >= cfgFiltered.Count) return null;
        return cfgItems[cfgFiltered[idx]];
    }

    ConfigItem GetSelectedConfigItem()
    {
        if (string.IsNullOrEmpty(cfgSelectedKey)) return null;
        ConfigItem it;
        if (cfgByKey.TryGetValue(cfgSelectedKey, out it)) return it;
        return null;
    }

    void ApplySelectedBool(string val)
    {
        ConfigItem it = GetSelectedConfigItem();
        if (it == null) return;
        WriteConfigValue(it, val);
    }

    void ApplySelectedText()
    {
        ConfigItem it = GetSelectedConfigItem();
        if (it == null) return;
        WriteConfigValue(it, txtCfgValue.Text ?? "");
    }

    void RestoreSelectedConfig()
    {
        ConfigItem it = GetSelectedConfigItem();
        if (it == null) return;
        string bv;
        if (!cfgBaseline.TryGetValue(it.Key, out bv)) return;
        WriteConfigValue(it, bv);
    }

    int CountEditableConfigItems()
    {
        int n = 0;
        foreach (ConfigItem it in cfgItems) if (it.Kind > 0 && !it.Locked) n++;
        return n;
    }

    bool IsConfigModified(ConfigItem it)
    {
        if (it == null || it.Kind == 0 || it.Locked) return false;
        string bv;
        if (!cfgBaseline.TryGetValue(it.Key, out bv)) return false;
        return !string.Equals(it.CurrentVal ?? "", bv ?? "", StringComparison.Ordinal);
    }

    int CountModifiedConfigItems()
    {
        int n = 0;
        foreach (ConfigItem it in cfgItems) if (IsConfigModified(it)) n++;
        return n;
    }

    void UpdateConfigDetail()
    {
        if (lvCfg == null) return;
        ConfigItem it = GetSelectedConfigItem();
        bool canEdit = cfgLoaded && channelReady && !cfgBusy && !cfgFetching;
        btnCfgRefresh.Enabled = !cfgBusy && !cfgFetching;
        btnCfgExport.Enabled = cfgItems.Count > 0;
        if (it == null)
        {
            lblCfgKey.Text = "请选择配置项";
            lblCfgDesc.Text = "";
            lblCfgCurrent.Text = "";
            lblCfgBaseline.Text = "";
            btnCfgTrue.Visible = false;
            btnCfgFalse.Visible = false;
            txtCfgValue.Visible = false;
            btnCfgSetValue.Visible = false;
            lblCfgReadOnly.Visible = true;
            lblCfgReadOnly.Text = "请在上方列表选择一项";
            btnCfgRestoreOne.Enabled = false;
            btnCfgRestoreAll.Enabled = false;
            UpdateAutoReapplyDetailUi(null);
            return;
        }

        lblCfgKey.Text = it.Key;
        lblCfgDesc.Text = "[" + it.Category + " / " + it.Module + "] " + it.Description;
        lblCfgCurrent.Text = "车机当前值：" + FormatConfigValue(it.CurrentVal, 180);
        string bv;
        bool hasBase = cfgBaseline.TryGetValue(it.Key, out bv);
        bool modified = IsConfigModified(it);
        lblCfgBaseline.Text = "初读值：" + (hasBase ? FormatConfigValue(bv, 160) : "尚未读取车机") + (modified ? "    ← 已修改" : "");

        bool isBool = it.Kind == 1 && !it.Locked;
        bool isText = it.Kind == 2 && !it.Locked;
        btnCfgTrue.Visible = isBool;
        btnCfgFalse.Visible = isBool;
        txtCfgValue.Visible = isText;
        btnCfgSetValue.Visible = isText;
        lblCfgReadOnly.Visible = !isBool && !isText;

        if (isBool)
        {
            string cur = (it.CurrentVal ?? "").Trim().ToLowerInvariant();
            bool isTrue = cur == "true";
            bool isFalse = cur == "false";
            btnCfgTrue.Text = isTrue ? "✓ 已打开 (true)" : "打开 (true)";
            btnCfgFalse.Text = isFalse ? "✓ 已关闭 (false)" : "关闭 (false)";
            btnCfgTrue.BackColor = isTrue ? Color.FromArgb(36, 110, 78) : Color.FromArgb(46, 86, 150);
            btnCfgFalse.BackColor = isFalse ? Color.FromArgb(82, 88, 102) : Color.FromArgb(112, 72, 72);
            btnCfgTrue.Enabled = canEdit && !isTrue;
            btnCfgFalse.Enabled = canEdit && !isFalse;
        }
        else if (isText)
        {
            bool wasFocused = txtCfgValue.Focused;
            if (!wasFocused) txtCfgValue.Text = it.CurrentVal ?? "";
            txtCfgValue.ReadOnly = !canEdit;
            btnCfgSetValue.Enabled = canEdit;
            lblCfgReadOnly.Visible = false;
        }
        else
        {
            lblCfgReadOnly.Text = it.Locked ? "该项被系统锁住，改不了（只读）" : "只读项，仅查看，不开放修改";
        }

        btnCfgRestoreOne.Enabled = canEdit && hasBase && modified && it.Kind > 0 && !it.Locked;
        btnCfgRestoreAll.Enabled = canEdit && CountModifiedConfigItems() > 0;
        UpdateAutoReapplyDetailUi(it);
    }

    void SetCfgStatus(string text, bool error = false)
    {
        if (IsDisposed) return;
        if (InvokeRequired)
        {
            try { BeginInvoke(new Action<string, bool>(SetCfgStatus), text, error); } catch { }
            return;
        }
        lblCfgStatus.Text = text ?? "";
        lblCfgStatus.ForeColor = error ? Color.FromArgb(255, 140, 120) : Color.FromArgb(170, 190, 215);
    }

    void PostUi(Action action)
    {
        if (IsDisposed) return;
        try
        {
            if (InvokeRequired) BeginInvoke(action);
            else action();
        }
        catch { }
    }

    void RequestConfigChannelChanged(bool connected)
    {
        if (IsDisposed) return;
        try
        {
            if (InvokeRequired) BeginInvoke(new Action<bool>(OnConfigChannelChanged), connected);
            else OnConfigChannelChanged(connected);
        }
        catch { }
    }

    void OnConfigChannelChanged(bool connected)
    {
        UpdateCmdChannelState(connected);
        UpdateFilesChannelState(connected);
        UpdateAiChannelState(connected);
        UpdateCarPlayChannelState(connected);
        if (!connected)
        {
            cfgFetching = false;
            autoReapplyPendingOnConnect = false;
            SetCfgStatus(cfgLoaded ? "SSH 通道已断开：显示上次读取值（只读）" : "离线：仅载入配置项名称，等待 SSH 通道实时读取…");
            UpdateConfigDetail();
            return;
        }
        if (!cfgInitialized) InitConfigCatalog();
        autoReapplyPendingOnConnect = true;
        SetCfgStatus("SSH 通道已连通，正在自动读取车机配置表…");
        UpdateConfigDetail();
        StartAutoConfigSync();
    }

    void StartAutoConfigSync()
    {
        if (cfgFetching || cfgBusy || !channelReady) return;
        if (!cfgInitialized) InitConfigCatalog();
        cfgFetching = true;
        SetCfgStatus("SSH 通道已连通，正在自动读取车机配置表…");
        AppendLog("SSH 通道已连通，开始自动读取车机配置表（ldvs）…");
        UpdateConfigDetail();
        Task.Run(delegate { FetchConfigCore(true); });
    }

    void StartConfigFetch()
    {
        if (cfgFetching || cfgBusy) return;
        if (!channelReady)
        {
            MessageBox.Show("车机 SSH 通道还没连通，等界面显示「车机隧道 2200：已连通」后再重新读取。", "未连接", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        cfgFetching = true;
        SetCfgStatus("正在重新读取车机配置表…");
        AppendLog("手动重新读取车机配置表…");
        UpdateConfigDetail();
        Task.Run(delegate { FetchConfigCore(false); });
    }

    void FetchConfigCore(bool automatic)
    {
        string stdout = "";
        string stderr = "";
        Dictionary<string, string> vals = null;
        bool ok = false;
        try
        {
            ok = SshExec("printf '__TRS_BEGIN__\\n'; /usr/local/bin/ldvs; printf '\\n__TRS_END__\\n'", 30000, out stdout, out stderr)
                && ParseLdvs(stdout, out vals);
        }
        catch (Exception ex) { stderr = ex.Message; ok = false; }
        if (!ok || vals == null || vals.Count < 200)
        {
            string err = TrimSshError(stderr.Length > 0 ? stderr : stdout);
            PostUi(delegate
            {
                cfgFetching = false;
                SetCfgStatus("读取车机配置表失败：" + err, true);
                AppendLog("车机配置表读取失败：" + err);
                UpdateConfigDetail();
            });
            return;
        }

        string carId = GetConfigCarId(vals);
        string bpath = Path.Combine(Path.Combine(BaseDir, "backups"), "config_baseline_" + carId + ".tsv");
        Dictionary<string, string> baseline = null;
        bool created = false;
        try
        {
            if (File.Exists(bpath)) baseline = ReadBaselineFile(bpath);
        }
        catch { baseline = null; }
        if (baseline == null || baseline.Count < 200)
        {
            baseline = new Dictionary<string, string>(vals, StringComparer.Ordinal);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(bpath));
                WriteBaselineFile(bpath, baseline);
                created = true;
            }
            catch { }
        }
        else
        {
            // 旧存档若和本次读到的真实键没有交集（解析失败/换车机/存档脏了），自动重建初读值。
            bool overlap = false;
            foreach (KeyValuePair<string, string> kv in vals)
            {
                if (baseline.ContainsKey(kv.Key)) { overlap = true; break; }
            }
            if (!overlap)
            {
                baseline = new Dictionary<string, string>(vals, StringComparer.Ordinal);
                try { WriteBaselineFile(bpath, baseline); created = true; } catch { }
            }
        }
        string finalBpath = bpath;
        Dictionary<string, string> finalBase = baseline;
        bool finalCreated = created;
        Dictionary<string, string> finalVals = vals;
        PostUi(delegate { ApplyLiveConfig(finalVals, finalBase, finalBpath, finalCreated, automatic); });
    }

    void ApplyLiveConfig(Dictionary<string, string> vals, Dictionary<string, string> baseline, string bpath, bool created, bool automatic)
    {
        cfgFetching = false;
        cfgLoaded = true;
        cfgLive = vals;
        cfgBaseline = baseline;
        cfgBaselinePath = bpath;
        int added = 0;
        foreach (ConfigItem it in cfgItems)
        {
            string v;
            if (vals.TryGetValue(it.Key, out v)) it.CurrentVal = v;
            else it.CurrentVal = "<车机无此项>";
            string bv;
            if (baseline.TryGetValue(it.Key, out bv)) it.BaselineVal = bv;
            else it.BaselineVal = it.CurrentVal;
        }
        foreach (KeyValuePair<string, string> kv in vals)
        {
            if (cfgByKey.ContainsKey(kv.Key)) continue;
            ConfigItem it = new ConfigItem();
            it.Seq = cfgItems.Count + 1;
            it.Key = kv.Key;
            it.Category = "其他/车机新增";
            it.Module = "未分类";
            it.Description = "车机当前新增项（内置表没有，只读）";
            it.SnapshotVal = kv.Value;
            it.Kind = 0;
            it.Locked = false;
            it.CurrentVal = kv.Value;
            string bv;
            it.BaselineVal = baseline.TryGetValue(kv.Key, out bv) ? bv : kv.Value;
            cfgItems.Add(it);
            cfgByKey[it.Key] = it;
            added++;
        }
        if (added > 0)
        {
            AddComboOption(cmbCfgCategory, "其他/车机新增");
            AddComboOption(cmbCfgModule, "未分类");
        }
        RebuildConfigFilter();
        int editable = CountEditableConfigItems();
        string msg = string.Format("已连接：读取 {0} 条配置，可改 {1} 项{2}", cfgItems.Count, editable, created ? "；初读值已备份" : "");
        SetCfgStatus(msg);
        btnNavCfg.Text = "改车机设置 ●";
        if (!automatic) AppendLog("车机配置表读取完成：" + msg);
        else AppendLog("车机配置表自动读取完成：" + msg);
        UpdateConfigDetail();
        UpdateAiProposalButtonsSafe();
        TriggerAutoReapplyAfterReconnect(automatic);
    }

    void ApplyLiveValuesOnly(Dictionary<string, string> vals)
    {
        if (vals == null) return;
        cfgLoaded = true;
        cfgLive = vals;
        foreach (ConfigItem it in cfgItems)
        {
            string v;
            if (vals.TryGetValue(it.Key, out v)) it.CurrentVal = v;
            else it.CurrentVal = "<车机无此项>";
        }
        RebuildConfigFilter();
        RefreshAutoReapplyDialogIfOpen();
    }

    void CfgLiveTick()
    {
        if (IsDisposed) return;
        if (!chkCfgLive.Checked || !channelReady || !cfgLoaded) return;
        if (cfgFetching || cfgBusy || cfgLiveFetching) return;
        StartCfgLivePoll();
    }

    void StartCfgLivePoll()
    {
        if (cfgLiveFetching) return;
        cfgLiveFetching = true;
        Task.Run(delegate
        {
            string stdout = "", stderr = "";
            Dictionary<string, string> vals = null;
            bool ok = false;
            try
            {
                ok = SshExec("printf '__TRS_BEGIN__\\n'; /usr/local/bin/ldvs; printf '\\n__TRS_END__\\n'", 15000, out stdout, out stderr)
                    && ParseLdvs(stdout, out vals);
            }
            catch (Exception ex) { stderr = ex.Message; ok = false; }
            if (!ok || vals == null || vals.Count < 200)
            {
                string err = TrimSshError(stderr.Length > 0 ? stderr : stdout);
                if (err.Length == 0) err = "无返回数据";
                PostUi(delegate
                {
                    cfgLiveFetching = false;
                    bool first = !cfgLiveHadError;
                    cfgLiveHadError = true;
                    SetCfgStatus("实时监听读取失败：" + err + "（2 秒后重试）", true);
                    if (first) AppendLog("实时监听读取失败：" + err);
                });
                return;
            }
            PostUi(delegate
            {
                try
                {
                    cfgLiveHadError = false;
                    ApplyLivePollValues(vals);
                }
                finally { cfgLiveFetching = false; }
            });
        });
    }

    int ApplyLivePollValues(Dictionary<string, string> vals)
    {
        if (vals == null) return 0;
        cfgLive = vals;
        int changed = 0;
        int writableChanged = 0;
        StringBuilder preview = new StringBuilder();
        foreach (ConfigItem it in cfgItems)
        {
            string nv;
            if (!vals.TryGetValue(it.Key, out nv)) nv = "<车机无此项>";
            string ov = it.CurrentVal ?? "";
            if (!string.Equals(ov, nv, StringComparison.Ordinal))
            {
                changed++;
                it.CurrentVal = nv;
                if (it.Kind > 0 && !it.Locked)
                {
                    writableChanged++;
                    if (preview.Length < 180)
                    {
                        if (preview.Length > 0) preview.Append("；");
                        preview.Append(it.Key).Append(": ").Append(FormatConfigValue(ov, 32)).Append(" → ").Append(FormatConfigValue(nv, 32));
                    }
                }
            }
        }
        string now = DateTime.Now.ToString("HH:mm:ss");
        if (changed > 0)
        {
            try
            {
                lvCfg.BeginUpdate();
                lvCfg.Invalidate();
                lvCfg.EndUpdate();
            }
            catch { }
            int editable = CountEditableConfigItems();
            int modified = CountModifiedConfigItems();
            lblCfgCount.Text = string.Format("显示 {0}/{1} ｜ 可改 {2} ｜ 已改 {3}",
                cfgFiltered.Count, cfgItems.Count, editable, modified);
            UpdateConfigDetail();
            RefreshAutoReapplyDialogIfOpen();
            string summary = "实时监听：检测到 " + changed + " 项变化（" + now + "）";
            if (writableChanged > 0) summary += "，其中可改项 " + writableChanged + " 项";
            SetCfgStatus(summary, false);
            AppendLog("实时监听：" + summary + (preview.Length > 0 ? " ｜ " + preview.ToString() : ""));
        }
        else
        {
            SetCfgStatus("实时监听中（每 2 秒）｜ 上次检查 " + now + "，未发现变化", false);
        }
        return changed;
    }

    void WriteConfigValue(ConfigItem item, string newVal)
    {
        if (cfgBusy || cfgFetching) return;
        if (!cfgLoaded || !channelReady)
        {
            MessageBox.Show("车机 SSH 通道未连通或配置表还没读取完成，暂时不能改值。", "未连接", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (item == null || item.Kind == 0 || item.Locked) return;
        newVal = newVal ?? "";
        if (item.Kind == 1)
        {
            newVal = newVal.Trim().ToLowerInvariant();
            if (newVal != "true" && newVal != "false")
            {
                MessageBox.Show("开关值只能是 true 或 false。", "值无效", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (string.Equals((item.CurrentVal ?? "").Trim(), newVal, StringComparison.OrdinalIgnoreCase))
            {
                UpdateConfigDetail();
                return;
            }
        }
        if (newVal.Length == 0)
        {
            MessageBox.Show("车机的 sdv 不支持写入空值。", "值无效", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (newVal.Length > 4096 || newVal.IndexOf('\n') >= 0 || newVal.IndexOf('\r') >= 0 || newVal.IndexOf('\0') >= 0)
        {
            MessageBox.Show("值不能包含换行或控制字符，且长度不能超过 4096。", "值无效", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (!IsSafeConfigKey(item.Key))
        {
            MessageBox.Show("配置键名包含不支持的字符。", "键名无效", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        string key = item.Key;
        string oldVal = item.CurrentVal ?? "";
        string targetVal = newVal;
        SetCfgBusy(true);
        SetCfgStatus("正在写入 " + key + " = " + FormatConfigValue(targetVal, 80) + " …");
        AppendLog("准备配置改值：" + key + "：" + oldVal + " → " + targetVal);

        Task.Run(delegate
        {
            bool cmdOk = false;
            bool readOk = false;
            bool isBoolItem = item.Kind == 1;
            string readVal = null;
            Dictionary<string, string> fresh = null;
            string errText = "";
            string resultText = "";
            try
            {
                AppendConfigChangeLog(key, oldVal, targetVal, "start");
                string script = "printf '__TRS_SDV_BEGIN__\\n'; /usr/local/bin/sdv " + ShQuoteConfig(key) + " " + ShQuoteConfig(targetVal)
                    + "; echo \"__TRS_RC=$?\"; printf '__TRS_SDV_END__\\n'";
                string so = "", se = "";
                SshExec(script, 20000, out so, out se);
                cmdOk = so.IndexOf("__TRS_RC=0", StringComparison.Ordinal) >= 0;
                if (!cmdOk) errText = se.Trim().Length > 0 ? se : (so.Length > 0 ? so : "SSH 通道未返回结果");
                if (cmdOk)
                {
                    string lso = "", lse = "";
                    readOk = SshExec("printf '__TRS_BEGIN__\\n'; /usr/local/bin/ldvs; printf '\\n__TRS_END__\\n'", 30000, out lso, out lse)
                        && ParseLdvs(lso, out fresh);
                    if (readOk && fresh != null && fresh.ContainsKey(key)) readVal = fresh[key];
                    if (!readOk) errText = lse.Trim().Length > 0 ? lse : "回读配置表失败";
                }
                bool match = cmdOk && readOk && readVal != null && ConfigValueSame(readVal, targetVal, isBoolItem);
                if (match)
                    resultText = "已写入并回读确认：" + key + " = " + FormatConfigValue(targetVal, 90);
                else if (cmdOk && readOk)
                    resultText = "命令已执行，但车机回读值是 " + FormatConfigValue(readVal == null ? "<无此项>" : readVal, 90) + "（可能被车机自动还原）";
                else if (cmdOk)
                    resultText = "命令已执行，但回读失败：" + TrimSshError(errText);
                else
                    resultText = "写入失败：" + TrimSshError(errText);
                AppendConfigChangeLog(key, oldVal, readVal ?? targetVal, cmdOk ? (match ? "ok" : "readback_diff") : "failed");
            }
            catch (Exception ex)
            {
                resultText = "写入异常：" + ex.Message;
                AppendConfigChangeLog(key, oldVal, targetVal, "exception");
            }

            bool finalOk = cmdOk && readOk && readVal != null && ConfigValueSame(readVal, targetVal, isBoolItem);
            bool fReadOk = readOk;
            Dictionary<string, string> fFresh = fresh;
            string fResult = resultText;
            PostUi(delegate
            {
                if (fReadOk && fFresh != null) ApplyLiveValuesOnly(fFresh);
                if (finalOk) UpdateAutoReapplyTargetIfTracked(key, targetVal);
                SetCfgBusy(false);
                SetCfgStatus(fResult, !finalOk);
                AppendLog("配置改值：" + fResult);
                UpdateConfigDetail();
                RefreshAutoReapplyDialogIfOpen();
                if (!finalOk) MessageBox.Show(fResult, "改值结果", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            });
        });
    }

    void RestoreAllConfig()
    {
        if (cfgBusy || cfgFetching) return;
        if (!cfgLoaded || !channelReady)
        {
            MessageBox.Show("车机 SSH 通道未连通或配置表还没读取完成。", "未连接", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        List<ConfigItem> todo = new List<ConfigItem>();
        foreach (ConfigItem it in cfgItems)
        {
            if (it.Kind == 0 || it.Locked) continue;
            string bv;
            if (!cfgBaseline.TryGetValue(it.Key, out bv)) continue;
            if (!ConfigValueSame(it.CurrentVal ?? "", bv ?? "", it.Kind == 1)) todo.Add(it);
        }
        if (todo.Count == 0)
        {
            MessageBox.Show("当前所有可改项都和初读值一致，不需要还原。", "还原初读值", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        string confirm = "将把 " + todo.Count + " 个可改项写回初读值（包括你手动改过的项），确认还原？";
        if (MessageBox.Show(confirm, "一键还原初读值", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return;
        List<ConfigItem> targets = new List<ConfigItem>();
        Dictionary<string, string> baseCopy = new Dictionary<string, string>(cfgBaseline, StringComparer.Ordinal);
        Dictionary<string, string> oldCopy = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (ConfigItem it in todo)
        {
            ConfigItem c = new ConfigItem();
            c.Key = it.Key;
            c.Kind = it.Kind;
            c.Locked = it.Locked;
            c.CurrentVal = it.CurrentVal;
            targets.Add(c);
            oldCopy[it.Key] = it.CurrentVal ?? "";
        }
        SetCfgBusy(true);
        SetCfgStatus("正在还原 " + targets.Count + " 项初读值…");
        AppendLog("开始一键还原初读值，共 " + targets.Count + " 项…");

        Task.Run(delegate
        {
            int sent = 0;
            int fail = 0;
            StringBuilder failKeys = new StringBuilder();
            foreach (ConfigItem it in targets)
            {
                string target = baseCopy.ContainsKey(it.Key) ? baseCopy[it.Key] : "";
                if (target.Length == 0)
                {
                    fail++;
                    continue;
                }
                try
                {
                    string script = "printf '__TRS_SDV_BEGIN__\\n'; /usr/local/bin/sdv " + ShQuoteConfig(it.Key) + " " + ShQuoteConfig(target)
                        + "; echo \"__TRS_RC=$?\"; printf '__TRS_SDV_END__\\n'";
                    string so = "", se = "";
                    SshExec(script, 20000, out so, out se);
                    bool ok = so.IndexOf("__TRS_RC=0", StringComparison.Ordinal) >= 0;
                    if (ok) sent++;
                    else
                    {
                        fail++;
                        if (failKeys.Length < 220) failKeys.Append(it.Key).Append(" ");
                    }
                    AppendConfigChangeLog(it.Key, oldCopy.ContainsKey(it.Key) ? oldCopy[it.Key] : "", target, ok ? "restore_sent" : "restore_fail");
                }
                catch
                {
                    fail++;
                }
            }
            bool readOk = false;
            string lso = "", lse = "";
            Dictionary<string, string> fresh = null;
            try
            {
                readOk = SshExec("printf '__TRS_BEGIN__\\n'; /usr/local/bin/ldvs; printf '\\n__TRS_END__\\n'", 30000, out lso, out lse)
                    && ParseLdvs(lso, out fresh);
            }
            catch { readOk = false; }
            bool fReadOk = readOk;
            Dictionary<string, string> fFresh = fresh;
            int fSent = sent;
            int fFail = fail;
            string fFailKeys = failKeys.ToString();
            PostUi(delegate
            {
                if (fReadOk && fFresh != null)
                {
                    foreach (ConfigItem it in targets)
                    {
                        string bv;
                        string fv;
                        if (baseCopy.TryGetValue(it.Key, out bv) && fFresh.TryGetValue(it.Key, out fv)
                            && ConfigValueSame(fv, bv, it.Kind == 1))
                            UpdateAutoReapplyTargetIfTracked(it.Key, bv);
                    }
                    ApplyLiveValuesOnly(fFresh);
                }
                SetCfgBusy(false);
                int remain = CountModifiedConfigItems();
                string msg = "还原完成：已发送 " + fSent + " 项，失败 " + fFail + " 项；仍与初读值不同 " + remain + " 项";
                if (!fReadOk) msg += "（回读配置表失败）";
                if (fFailKeys.Length > 0) msg += "；失败项：" + fFailKeys.Trim();
                SetCfgStatus(msg, fFail > 0 || !fReadOk || remain > 0);
                AppendLog("一键还原初读值：" + msg);
                UpdateConfigDetail();
                RefreshAutoReapplyDialogIfOpen();
                MessageBox.Show(msg, "还原结果", MessageBoxButtons.OK, MessageBoxIcon.Information);
            });
        });
    }

    void SetCfgBusy(bool b)
    {
        cfgBusy = b;
        btnCfgRefresh.Enabled = !b && !cfgFetching;
        txtCfgSearch.Enabled = !b;
        cmbCfgCategory.Enabled = !b;
        cmbCfgModule.Enabled = !b;
        chkCfgOnlyWritable.Enabled = !b;
        lvCfg.Enabled = !b;
        UpdateConfigDetail();
        UpdateAiProposalButtonsSafe();
        if (!b && autoReapplyPendingOnConnect && channelReady && !cfgFetching)
            StartAutoConfigSync();
    }

    void ExportConfigTable()
    {
        try
        {
            string exportDir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (string.IsNullOrEmpty(exportDir) || !Directory.Exists(exportDir)) exportDir = BaseDir;
            string path = Path.Combine(exportDir, "车机配置当前值_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".csv");
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("原始键名,当前值,初读值,可改方式,大类,模块,中文说明");
            foreach (ConfigItem it in cfgItems)
            {
                string type = it.Locked ? "锁定" : (it.Kind == 1 ? "开关" : (it.Kind == 2 ? "改值" : "只读"));
                string bv;
                if (!cfgBaseline.TryGetValue(it.Key, out bv)) bv = "";
                sb.AppendLine(CsvField(it.Key) + "," + CsvField(it.CurrentVal) + "," + CsvField(bv) + "," + CsvField(type) + ","
                    + CsvField(it.Category) + "," + CsvField(it.Module) + "," + CsvField(it.Description));
            }
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
            SetCfgStatus("已导出：" + Path.GetFileName(path));
            AppendLog("配置表已导出：" + path);
            MessageBox.Show("已导出到：\n" + path, "导出成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show("导出失败：" + ex.Message, "导出失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    bool SshExec(string remoteCommand, int timeoutMs, out string stdout, out string stderr)
    {
        lock (cfgSshGate)
        {
            return SshExecCore(remoteCommand, timeoutMs, out stdout, out stderr);
        }
    }

    bool SshExecCore(string remoteCommand, int timeoutMs, out string stdout, out string stderr)
    {
        stdout = "";
        stderr = "";
        string ssh = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"System32\OpenSSH\ssh.exe");
        if (!File.Exists(ssh)) { stderr = "系统缺少 OpenSSH 客户端 ssh.exe"; return false; }
        string key = Path.Combine(BaseDir, @"ssh\id_car");
        if (!File.Exists(key)) { stderr = "缺少 ssh\\id_car"; return false; }
        string args = string.Format("-T -o BatchMode=yes -o StrictHostKeyChecking=no -o UserKnownHostsFile=NUL -o ConnectTimeout=4 -o ServerAliveInterval=10 -i \"{0}\" -p {1} root@127.0.0.1", key, PORT_TUNNEL);
        Process p = null;
        StringBuilder so = new StringBuilder();
        StringBuilder se = new StringBuilder();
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
            p.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e) { if (e.Data != null) so.AppendLine(e.Data); };
            p.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e) { if (e.Data != null) se.AppendLine(e.Data); };
            if (!p.Start()) { stderr = "无法启动 ssh.exe"; return false; }
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            try
            {
                string oneLine = (remoteCommand ?? "").Replace("\r", "").Replace("\n", "; ");
                p.StandardInput.Write(oneLine);
                p.StandardInput.Write("\n");
                p.StandardInput.Close();
            }
            catch { }
            if (!p.WaitForExit(timeoutMs))
            {
                try { p.Kill(); } catch { }
                stderr = "SSH 执行超时";
                return false;
            }
            p.WaitForExit();
            stdout = so.ToString();
            stderr = se.ToString();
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

    static bool TryBoolNorm(string s, out bool val)
    {
        string t = (s ?? "").Trim().ToLowerInvariant();
        if (t == "true" || t == "1" || t == "on" || t == "yes" || t == "开") { val = true; return true; }
        if (t == "false" || t == "0" || t == "off" || t == "no" || t == "关" || t == "") { val = false; return true; }
        val = false;
        return false;
    }

    static bool ConfigValueSame(string a, string b, bool isBool)
    {
        string sa = (a ?? "").Trim();
        string sb = (b ?? "").Trim();
        if (string.Equals(sa, sb, StringComparison.OrdinalIgnoreCase)) return true;
        if (!isBool) return false;
        bool va, vb;
        return TryBoolNorm(sa, out va) && TryBoolNorm(sb, out vb) && va == vb;
    }

    static bool ParseLdvs(string raw, out Dictionary<string, string> vals)
    {
        vals = new Dictionary<string, string>(StringComparer.Ordinal);
        if (raw == null) return false;
        string text = raw;
        int b = raw.IndexOf("__TRS_BEGIN__", StringComparison.Ordinal);
        int e = raw.IndexOf("__TRS_END__", StringComparison.Ordinal);
        if (b >= 0 && e > b)
        {
            string beginMarker = "__TRS_BEGIN__";
            text = raw.Substring(b + beginMarker.Length, e - (b + beginMarker.Length));
        }
        string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        foreach (string rawLine in lines)
        {
            string line = rawLine.Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith("__TRS", StringComparison.Ordinal)) continue;
            // 新版车机 ldvs 输出 CSV（Name,Value），旧版/部分版本输出 key=value；两种都兼容，值里的逗号保留。
            int comma = line.IndexOf(',');
            int equal = line.IndexOf('=');
            int sep = (comma < 0) ? equal : (equal < 0 ? comma : Math.Min(comma, equal));
            if (sep <= 0) continue;
            string key = line.Substring(0, sep).Trim();
            if (key.Length == 0 || key.Length > 128) continue;
            if (key.Equals("Name", StringComparison.OrdinalIgnoreCase)) continue;
            bool keyOk = true;
            for (int i = 0; i < key.Length; i++)
            {
                char c = key[i];
                if (char.IsWhiteSpace(c) || char.IsControl(c)) { keyOk = false; break; }
            }
            if (!keyOk) continue;
            string val = line.Substring(sep + 1).Trim();
            vals[key] = val;
        }
        return vals.Count >= 200;
    }

    static Dictionary<string, string> ReadBaselineFile(string path)
    {
        Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.Ordinal);
        string[] lines = File.ReadAllLines(path, Encoding.UTF8);
        bool first = true;
        foreach (string line in lines)
        {
            if (first) { first = false; if (line.StartsWith("Name\t", StringComparison.OrdinalIgnoreCase)) continue; }
            if (line.Length == 0) continue;
            int tab = line.IndexOf('\t');
            if (tab <= 0) continue;
            string key = line.Substring(0, tab);
            string val = line.Substring(tab + 1);
            if (key.Length > 0) d[key] = val;
        }
        return d;
    }

    static void WriteBaselineFile(string path, Dictionary<string, string> vals)
    {
        StringBuilder sb = new StringBuilder();
        sb.AppendLine("Name\tValue");
        foreach (KeyValuePair<string, string> kv in vals)
        {
            string v = (kv.Value ?? "").Replace("\r", " ").Replace("\n", " ");
            sb.AppendLine(kv.Key + "\t" + v);
        }
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
    }

    static string GetConfigCarId(Dictionary<string, string> vals)
    {
        string vin = "";
        if (vals != null && vals.ContainsKey("VAPI_apeSettingsVIN")) vin = vals["VAPI_apeSettingsVIN"];
        if (string.IsNullOrEmpty(vin) && vals != null && vals.ContainsKey("VAPI_apeBackupSettingsVIN")) vin = vals["VAPI_apeBackupSettingsVIN"];
        if (string.IsNullOrEmpty(vin)) return "default";
        StringBuilder sb = new StringBuilder();
        foreach (char c in vin.Trim())
        {
            if (char.IsLetterOrDigit(c) || c == '_' || c == '-') sb.Append(c);
        }
        if (sb.Length < 4 || sb.Length > 40) return "default";
        return sb.ToString();
    }

    static bool IsSafeConfigKey(string key)
    {
        if (string.IsNullOrEmpty(key) || key.Length > 128) return false;
        for (int i = 0; i < key.Length; i++)
        {
            char c = key[i];
            bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_' || c == '/' || c == '.' || c == '-';
            if (!ok) return false;
        }
        return true;
    }

    static string ShQuoteConfig(string s)
    {
        return "'" + (s ?? "").Replace("'", "'\\''") + "'";
    }

    static string FormatConfigValue(string v, int maxLen)
    {
        if (v == null) return "";
        if (v == "<车机无此项>") return "车机无此项";
        if (v == "true") return "开 (true)";
        if (v == "false") return "关 (false)";
        string t = v.Replace("\r", " ").Replace("\n", " ");
        if (t.Length > maxLen && maxLen > 1) return t.Substring(0, maxLen - 1) + "…";
        return t;
    }

    static string TrimSshError(string s)
    {
        if (string.IsNullOrEmpty(s)) return "未知错误";
        string t = s.Replace("\r", " ").Replace("\n", " ").Trim();
        while (t.IndexOf("  ", StringComparison.Ordinal) >= 0) t = t.Replace("  ", " ");
        if (t.Length > 220) t = t.Substring(0, 219) + "…";
        return t.Length == 0 ? "未知错误" : t;
    }

    static string CsvField(string s)
    {
        if (s == null) s = "";
        if (s.IndexOf(',') >= 0 || s.IndexOf('"') >= 0 || s.IndexOf('\n') >= 0 || s.IndexOf('\r') >= 0)
            return "\"" + s.Replace("\"", "\"\"") + "\"";
        return s;
    }

    static void AppendConfigChangeLog(string key, string oldVal, string newVal, string result)
    {
        try
        {
            string baseDir = RuntimePack.RuntimeDir;
            string dir = Path.Combine(baseDir, "backups");
            Directory.CreateDirectory(dir);
            string log = Path.Combine(dir, "config_changes.csv");
            if (!File.Exists(log))
                File.WriteAllText(log, "time,key,old,new,result\r\n", new UTF8Encoding(true));
            string line = CsvField(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")) + "," + CsvField(key) + ","
                + CsvField(oldVal) + "," + CsvField(newVal) + "," + CsvField(result) + "\r\n";
            File.AppendAllText(log, line, new UTF8Encoding(false));
        }
        catch { }
    }

    internal string ExerciseConfigPageForTest()
    {
        chkCfgOnlyWritable.Checked = false;
        txtCfgSearch.Text = "assistantLanguages";
        Application.DoEvents();
        int textIdx = -1;
        for (int i = 0; i < cfgFiltered.Count; i++)
        {
            if (cfgItems[cfgFiltered[i]].Key == "FEATURE_assistantLanguages") { textIdx = i; break; }
        }
        if (textIdx < 0) throw new Exception("找不到文本改值项 FEATURE_assistantLanguages");
        lvCfg.SelectedIndices.Clear();
        lvCfg.SelectedIndices.Add(textIdx);
        Application.DoEvents();
        if (!txtCfgValue.Visible) throw new Exception("文本改值输入框未显示");
        string textVal = txtCfgValue.Text;
        txtCfgSearch.Text = "CamViewerServiceEnabled";
        Application.DoEvents();
        int boolIdx = -1;
        for (int i = 0; i < cfgFiltered.Count; i++)
        {
            if (cfgItems[cfgFiltered[i]].Key == "FEATURE_CamViewerServiceEnabled") { boolIdx = i; break; }
        }
        if (boolIdx < 0) throw new Exception("找不到布尔开关 FEATURE_CamViewerServiceEnabled");
        lvCfg.SelectedIndices.Clear();
        lvCfg.SelectedIndices.Add(boolIdx);
        Application.DoEvents();
        if (!btnCfgTrue.Visible || !btnCfgFalse.Visible) throw new Exception("布尔开关按钮未显示");
        if (cfgItems[cfgFiltered[boolIdx]].Kind != 1) throw new Exception("布尔项类型错误");
        string textSample = textVal;
        txtCfgSearch.Text = "";
        chkCfgOnlyWritable.Checked = true;
        Application.DoEvents();
        return "OK text_visible=1 bool_visible=1 sample_text=" + textSample;
    }

    internal string ExerciseLiveMonitorForTest()
    {
        string key = "FEATURE_CamViewerServiceEnabled";
        ConfigItem it;
        if (!cfgByKey.TryGetValue(key, out it)) throw new Exception("找不到测试开关 FEATURE_CamViewerServiceEnabled");
        string orig = it.CurrentVal ?? "";
        if (orig != "true" && orig != "false") throw new Exception("测试开关当前值异常：" + orig);
        Dictionary<string, string> vals = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (ConfigItem x in cfgItems)
        {
            if ((x.CurrentVal ?? "") != "<车机无此项>") vals[x.Key] = x.CurrentVal ?? "";
        }
        string flipped = orig == "true" ? "false" : "true";
        vals[key] = flipped;
        int changed = ApplyLivePollValues(vals);
        if (changed <= 0) throw new Exception("实时监听未识别到变化");
        if (it.CurrentVal != flipped) throw new Exception("实时监听未更新开关值");
        if (lblCfgStatus.Text.IndexOf("检测到", StringComparison.Ordinal) < 0) throw new Exception("实时监听未显示变化提示");
        vals[key] = orig;
        ApplyLivePollValues(vals);
        if (it.CurrentVal != orig) throw new Exception("实时监听测试还原失败");
        return "OK live_changed=" + changed;
    }

    public static string ParseLdvsCompatSelfTest()
    {
        StringBuilder csv = new StringBuilder("Name,Value\r\n");
        StringBuilder legacy = new StringBuilder();
        for (int i = 0; i < 205; i++)
        {
            csv.Append("FEATURE_T").Append(i).Append(",true\r\n");
            legacy.Append("FEATURE_T").Append(i).Append("=true\n");
        }
        csv.Append("FEATURE_Comma,a,b,c\r\n");
        legacy.Append("FEATURE_Comma=a,b,c\n");
        Dictionary<string, string> a, b;
        bool ok1 = ParseLdvs(csv.ToString(), out a);
        bool ok2 = ParseLdvs(legacy.ToString(), out b);
        string va, vb;
        bool ok = ok1 && ok2 && a.Count == 206 && b.Count == 206
            && a.TryGetValue("FEATURE_Comma", out va) && b.TryGetValue("FEATURE_Comma", out vb)
            && va == "a,b,c" && vb == "a,b,c"
            && ConfigValueSame("true", "1", true) && ConfigValueSame("false", "0", true)
            && !ConfigValueSame("abc", "def", true) && !ConfigValueSame("true", "false", true);
        return "ok=" + ok + " csv=" + a.Count + " legacy=" + b.Count + " bool_equiv=" + (ConfigValueSame("true", "on", true) && ConfigValueSame("false", "0", true));
    }

    public static int ParseLdvsFileForTest(string path)
    {
        Dictionary<string, string> vals;
        string txt = File.ReadAllText(path, Encoding.UTF8);
        if (!ParseLdvs(txt, out vals)) return 0;
        return vals.Count;
    }
}
}
