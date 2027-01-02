using System;
using System.Drawing;
using System.Windows.Forms;

namespace RootSSHCarPlay
{
    public partial class MainForm
    {
        void ApplyConfigResponsiveLayout(int pw, int ph)
        {
            if (panelConfig == null) return;
            // 顶部筛选条
            txtCfgSearch.Bounds = new Rectangle(0, Sc(2), Math.Max(Sc(150), pw / 4), Sc(28));
            cmbCfgCategory.Bounds = new Rectangle(txtCfgSearch.Right + Sc(8), Sc(2), Sc(118), Sc(26));
            cmbCfgModule.Bounds = new Rectangle(cmbCfgCategory.Right + Sc(8), Sc(2), Sc(118), Sc(26));
            chkCfgOnlyWritable.Location = new Point(cmbCfgModule.Right + Sc(12), Sc(7));
            chkCfgLive.Location = new Point(chkCfgOnlyWritable.Right + Sc(12), Sc(7));
            btnCfgRefresh.Bounds = new Rectangle(pw - Sc(86), Sc(1), Sc(86), Sc(28));
            lblCfgStatus.Bounds = new Rectangle(0, Sc(34), Math.Max(Sc(120), pw - Sc(260)), Sc(18));
            lblCfgCount.Bounds = new Rectangle(pw - Sc(250), Sc(34), Sc(250), Sc(18));

            int top = Sc(58);
            int rightW = Math.Max(Sc(300), Math.Min(Sc(360), (int)(pw * 0.36)));
            int leftW = Math.Max(Sc(300), pw - rightW - Sc(10));
            lvCfg.Bounds = new Rectangle(0, top, leftW, Math.Max(Sc(160), ph - top));
            grpCfgDetail.Bounds = new Rectangle(leftW + Sc(10), top, rightW, Math.Max(160, ph - top));

            // 详情控件都是 grpCfgDetail 的子控件，坐标必须相对于卡片内部
            int innerW = rightW - Sc(28);
            int bx = Sc(14);
            int by = Sc(12);
            lblCfgKey.Bounds = new Rectangle(bx, by, innerW, Sc(22));
            lblCfgDesc.Bounds = new Rectangle(bx, by + Sc(26), innerW, Sc(42));
            lblCfgCurrent.Bounds = new Rectangle(bx, by + Sc(72), innerW, Sc(18));
            lblCfgBaseline.Bounds = new Rectangle(bx, by + Sc(92), innerW, Sc(18));
            int boolY = by + Sc(118);
            int bw = Math.Max(Sc(80), (innerW - Sc(8)) / 2);
            btnCfgTrue.Bounds = new Rectangle(bx, boolY, bw, Sc(32));
            btnCfgFalse.Bounds = new Rectangle(bx + bw + Sc(8), boolY, bw, Sc(32));
            lblCfgReadOnly.Bounds = new Rectangle(bx, boolY, innerW, Sc(40));
            int valY = boolY + Sc(42);
            btnCfgSetValue.Bounds = new Rectangle(bx + innerW - Sc(82), valY, Sc(82), Sc(28));
            txtCfgValue.Bounds = new Rectangle(bx, valY, innerW - Sc(90), Sc(28));

            int bottomY = valY + Sc(42);
            int half = (innerW - Sc(8)) / 2;
            btnCfgRestoreOne.Bounds = new Rectangle(bx, bottomY, half, Sc(28));
            btnCfgRestoreAll.Bounds = new Rectangle(bx + half + Sc(8), bottomY, half, Sc(28));
            btnCfgExport.Bounds = new Rectangle(bx, bottomY + Sc(34), half, Sc(28));
            btnCfgAuto.Bounds = new Rectangle(bx + half + Sc(8), bottomY + Sc(34), half, Sc(28));
            btnCfgAutoManage.Bounds = new Rectangle(bx, bottomY + Sc(68), innerW, Sc(28));
            lblCfgNote.Bounds = new Rectangle(bx, bottomY + Sc(102), innerW, Sc(32));

            try
            {
                // 模块列隐藏，列宽自适应列表宽度，避免出现横向滚动条
                int w0 = Sc(44), w2 = Sc(76), w4 = 0;
                int rest = Math.Max(Sc(180), leftW - w0 - w2 - Sc(34));
                int w1 = (int)(rest * 0.44);
                int w3 = rest - w1;
                lvCfg.Columns[0].Width = w0;
                lvCfg.Columns[1].Width = w1;
                lvCfg.Columns[2].Width = w2;
                lvCfg.Columns[3].Width = w3;
                if (lvCfg.Columns.Count > 4) lvCfg.Columns[4].Width = w4;
            }
            catch { }
        }

        // 对旧页面控件统一换成新版深色配色（功能布局保持不变）
        void ApplyNewPageTheme()
        {
            // 配置页
            if (panelConfig != null)
            {
                panelConfig.BackColor = UiTheme.Bg;
                foreach (Control c in panelConfig.Controls)
                {
                    if (c is Label && (c.Text == "搜索" || c.Text == "大类" || c.Text == "模块"))
                        c.Visible = false;
                }
                StyleLegacyInput(txtCfgSearch);
                StyleLegacyCombo(cmbCfgCategory);
                StyleLegacyCombo(cmbCfgModule);
                StyleLegacyCombo(cmbNet);
                StyleLegacyCombo(cmbDisk);
                chkCfgOnlyWritable.ForeColor = UiTheme.Muted;
                chkCfgOnlyWritable.BackColor = UiTheme.Bg;
                chkCfgLive.ForeColor = UiTheme.Green;
                chkCfgLive.BackColor = UiTheme.Bg;
                lblCfgStatus.ForeColor = UiTheme.Orange;
                lblCfgStatus.BackColor = UiTheme.Bg;
                lblCfgCount.ForeColor = UiTheme.Dim;
                lblCfgCount.BackColor = UiTheme.Bg;
                lvCfg.BackColor = UiTheme.Panel2;
                lvCfg.ForeColor = Color.FromArgb(205, 220, 230);
                lvCfg.BorderStyle = BorderStyle.None;
                UiStyleListView(lvCfg);
                grpCfgDetail.Text = "";
                grpCfgDetail.BackColor = UiTheme.Bg;
                grpCfgDetail.FillColor = UiTheme.Panel;
                grpCfgDetail.BorderColor = UiTheme.Line;
                grpCfgDetail.ForeColor = UiTheme.Text;
                StyleCardButtons(grpCfgDetail);
                StyleLegacyInput(txtCfgValue);
                lblCfgKey.ForeColor = UiTheme.Text;
                lblCfgKey.BackColor = UiTheme.Panel;
                lblCfgDesc.ForeColor = UiTheme.Muted;
                lblCfgDesc.BackColor = UiTheme.Panel;
                lblCfgCurrent.ForeColor = Color.FromArgb(150, 210, 235);
                lblCfgCurrent.BackColor = UiTheme.Panel;
                lblCfgBaseline.ForeColor = UiTheme.Dim;
                lblCfgBaseline.BackColor = UiTheme.Panel;
                lblCfgReadOnly.ForeColor = UiTheme.Muted;
                lblCfgReadOnly.BackColor = UiTheme.Panel;
                lblCfgNote.ForeColor = UiTheme.Dim;
                lblCfgNote.BackColor = UiTheme.Panel;
                btnCfgTrue.BackColor = Color.FromArgb(24, 92, 62);
                btnCfgTrue.ForeColor = Color.FromArgb(190, 255, 220);
                btnCfgFalse.BackColor = Color.FromArgb(86, 42, 46);
                btnCfgFalse.ForeColor = Color.FromArgb(255, 205, 208);
                if (btnCfgRefresh != null && !(btnCfgRefresh is UiButton))
                {
                    btnCfgRefresh.FlatStyle = FlatStyle.Flat;
                    btnCfgRefresh.BackColor = Color.FromArgb(16, 32, 41);
                    btnCfgRefresh.ForeColor = UiTheme.Text;
                    btnCfgRefresh.FlatAppearance.BorderColor = UiTheme.Line;
                }
            }
            // 命令页（新布局里已单独设置，这里只兜底旧控件颜色）
            if (panelCmd != null) panelCmd.BackColor = UiTheme.Bg;
            // 文件页与 AI 页：统一深色底，并把旧按钮、下拉框、列表改成新风格
            if (panelFiles != null) ApplyDarkThemeRecursive(panelFiles);
            if (panelAi != null) ApplyDarkThemeRecursive(panelAi);
            if (panelCarPlay != null) panelCarPlay.BackColor = UiTheme.Bg;
        }

        void StyleLegacyInput(TextBox t)
        {
            if (t == null) return;
            t.BackColor = Color.FromArgb(8, 22, 29);
            t.ForeColor = UiTheme.Text;
            t.BorderStyle = BorderStyle.FixedSingle;
            t.Font = UiTheme.Font(8.8f, FontStyle.Regular);
        }

        void StyleLegacyCombo(ComboBox c)
        {
            if (c == null) return;
            c.BackColor = Color.FromArgb(8, 22, 29);
            c.ForeColor = UiTheme.Text;
            c.FlatStyle = FlatStyle.Flat;
            c.DrawMode = DrawMode.OwnerDrawFixed;
            c.IntegralHeight = false;
            c.MaxDropDownItems = 10;
            c.ItemHeight = Math.Max(Sc(17), 18);
            c.Font = UiTheme.Font(8.3f, FontStyle.Regular);
            c.DrawItem -= UiComboDrawItem;
            c.DrawItem += UiComboDrawItem;
        }

        void UiComboDrawItem(object sender, DrawItemEventArgs e)
        {
            ComboBox cb = sender as ComboBox;
            if (cb == null) return;
            bool selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
            bool edit = (e.State & DrawItemState.ComboBoxEdit) == DrawItemState.ComboBoxEdit;
            Color bg = (selected && !edit) ? Color.FromArgb(18, 52, 43) : Color.FromArgb(8, 22, 29);
            using (SolidBrush b = new SolidBrush(bg)) e.Graphics.FillRectangle(b, e.Bounds);
            if (e.Index >= 0 && e.Index < cb.Items.Count)
            {
                string txt = cb.GetItemText(cb.Items[e.Index]);
                Rectangle tr = new Rectangle(e.Bounds.X + Sc(4), e.Bounds.Y, e.Bounds.Width - Sc(8), e.Bounds.Height);
                TextRenderer.DrawText(e.Graphics, txt, cb.Font, tr,
                    selected && !edit ? UiTheme.Text : Color.FromArgb(210, 224, 232),
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix |
                    TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
            }
            if ((e.State & DrawItemState.Focus) != 0 && !edit) e.DrawFocusRectangle();
        }

        void UiStyleListView(ListView lv)
        {
            if (lv == null) return;
            lv.OwnerDraw = true;
            lv.BorderStyle = BorderStyle.None;
            lv.BackColor = UiTheme.Panel2;
            lv.ForeColor = Color.FromArgb(215, 228, 235);
            lv.DrawColumnHeader -= UiLvDrawColumnHeader;
            lv.DrawColumnHeader += UiLvDrawColumnHeader;
            lv.DrawItem -= UiLvDrawItem;
            lv.DrawItem += UiLvDrawItem;
            lv.DrawSubItem -= UiLvDrawSubItem;
            lv.DrawSubItem += UiLvDrawSubItem;
        }

        void UiLvDrawColumnHeader(object sender, DrawListViewColumnHeaderEventArgs e)
        {
            using (SolidBrush b = new SolidBrush(Color.FromArgb(9, 20, 27))) e.Graphics.FillRectangle(b, e.Bounds);
            Rectangle tr = new Rectangle(e.Bounds.X + Sc(9), e.Bounds.Y, e.Bounds.Width - Sc(12), e.Bounds.Height);
            using (Font f = UiTheme.Font(7.9f, FontStyle.Bold))
                TextRenderer.DrawText(e.Graphics, e.Header.Text, f, tr, UiTheme.Dim,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix |
                    TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
            using (Pen p = new Pen(UiTheme.Line)) e.Graphics.DrawLine(p, e.Bounds.X, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
        }

        void UiLvDrawItem(object sender, DrawListViewItemEventArgs e)
        {
            Color bg = (e.State & ListViewItemStates.Selected) != 0
                ? Color.FromArgb(14, 48, 39)
                : (e.ItemIndex % 2 == 0 ? UiTheme.Panel2 : Color.FromArgb(11, 22, 29));
            using (SolidBrush b = new SolidBrush(bg)) e.Graphics.FillRectangle(b, e.Bounds);
            e.DrawDefault = false;
        }

        void UiLvDrawSubItem(object sender, DrawListViewSubItemEventArgs e)
        {
            ListView lv = sender as ListView;
            if (lv == null || e.Item == null) return;
            bool sel = (lv.SelectedIndices.Count > 0 && e.ItemIndex == lv.SelectedIndices[0]);
            Color bg = sel ? Color.FromArgb(14, 48, 39)
                : (e.ItemIndex % 2 == 0 ? UiTheme.Panel2 : Color.FromArgb(11, 22, 29));
            if (e.ColumnIndex == 0 && sel)
            {
                // 选中行左侧绿色强调条
                using (SolidBrush accent = new SolidBrush(UiTheme.Green))
                    e.Graphics.FillRectangle(accent, e.Bounds.X, e.Bounds.Y, Math.Max(2, Sc(2)), e.Bounds.Height);
            }
            using (SolidBrush b = new SolidBrush(bg))
                e.Graphics.FillRectangle(b, new Rectangle(e.Bounds.X + (e.ColumnIndex == 0 ? Math.Max(2, Sc(2)) : 0), e.Bounds.Y,
                    e.Bounds.Width - (e.ColumnIndex == 0 ? Math.Max(2, Sc(2)) : 0), e.Bounds.Height));
            string txt = e.SubItem == null ? "" : e.SubItem.Text;
            Color fg = UiTheme.Text;
            if (e.ColumnIndex == 0)
            {
                fg = e.Item.ForeColor;
                if (fg == ListView.DefaultForeColor || fg == Color.Black || fg == SystemColors.WindowText) fg = UiTheme.Green;
            }
            else if (e.ColumnIndex == 2) fg = (sel || e.Item.ForeColor != ListView.DefaultForeColor) && e.Item.ForeColor.G > e.Item.ForeColor.R ? e.Item.ForeColor : Color.FromArgb(150, 210, 235);
            else if (e.ColumnIndex >= 3) fg = UiTheme.Muted;
            Rectangle tr = new Rectangle(e.Bounds.X + Sc(8), e.Bounds.Y, e.Bounds.Width - Sc(12), e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, txt, lv.Font, tr, fg,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix |
                TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        }

        void StyleCardButtons(Control parent)
        {
            foreach (Control c in parent.Controls)
            {
                Button b = c as Button;
                if (b != null)
                {
                    b.FlatStyle = FlatStyle.Flat;
                    b.FlatAppearance.BorderColor = UiTheme.Line;
                    if (b.BackColor == Color.FromArgb(42, 46, 58))
                    {
                        b.BackColor = Color.FromArgb(16, 32, 41);
                        b.ForeColor = Color.FromArgb(205, 225, 235);
                    }
                    UiButton ub = b as UiButton;
                    if (ub != null) { ub.Radius = 8; ub.Invalidate(); }
                }
            }
        }

        void ApplyDarkThemeRecursive(Control root)
        {
            if (root == null) return;
            if (root is Panel || root is GroupBox)
            {
                root.BackColor = root is GroupBox ? UiTheme.Panel : UiTheme.Bg;
                root.ForeColor = UiTheme.Muted;
            }
            foreach (Control c in root.Controls)
            {
                if (c is GroupBox)
                {
                    c.BackColor = UiTheme.Panel;
                    c.ForeColor = UiTheme.Muted;
                }
                else if (c is ListView)
                {
                    c.BackColor = UiTheme.Panel2;
                    c.ForeColor = Color.FromArgb(205, 220, 230);
                    UiStyleListView((ListView)c);
                }
                else if (c is RichTextBox)
                {
                    RichTextBox rb = (RichTextBox)c;
                    rb.BackColor = UiTheme.Panel2;
                    rb.ForeColor = UiTheme.Text;
                    rb.BorderStyle = BorderStyle.None;
                }
                else if (c is CheckedListBox)
                {
                    CheckedListBox clb = (CheckedListBox)c;
                    clb.BackColor = UiTheme.Panel2;
                    clb.ForeColor = Color.FromArgb(220, 232, 240);
                    clb.BorderStyle = BorderStyle.None;
                }
                else if (c is TextBox)
                {
                    TextBox tb = (TextBox)c;
                    if (tb.BackColor == Color.FromArgb(38, 42, 52) || tb.BackColor == Color.FromArgb(24, 26, 32) || tb.BackColor == Color.FromArgb(14, 16, 20))
                    {
                        tb.BackColor = Color.FromArgb(8, 22, 29);
                        tb.ForeColor = UiTheme.Text;
                    }
                    tb.BorderStyle = BorderStyle.None;
                    if (tb.BackColor == UiTheme.Bg) tb.BackColor = Color.FromArgb(8, 22, 29);
                }
                else if (c is ComboBox)
                {
                    StyleLegacyCombo((ComboBox)c);
                }
                else if (c is Label)
                {
                    if (c.BackColor != Color.Transparent) c.BackColor = Color.Transparent;
                }
                else if (c is Button)
                {
                    Button b = (Button)c;
                    b.FlatStyle = FlatStyle.Flat;
                    b.FlatAppearance.BorderColor = UiTheme.Line;
                    if (b.BackColor == Color.FromArgb(42, 46, 58) || b.BackColor == Color.FromArgb(24, 26, 32))
                    {
                        b.BackColor = Color.FromArgb(16, 32, 41);
                        b.ForeColor = Color.FromArgb(205, 225, 235);
                    }
                    UiButton ub = b as UiButton;
                    if (ub != null) { ub.Radius = 8; ub.Invalidate(); }
                }
                if (c.HasChildren) ApplyDarkThemeRecursive(c);
            }
        }
    }
}
