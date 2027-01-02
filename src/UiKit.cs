using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace RootSSHCarPlay
{
    // 新版界面统一的配色与小控件（全部自绘，不依赖外部库）
    static class UiTheme
    {
        public static float DpiScale = 1f;
        public static readonly Color Bg = Color.FromArgb(7, 16, 22);
        public static readonly Color BgDeep = Color.FromArgb(5, 12, 17);
        public static readonly Color SideBg = Color.FromArgb(6, 14, 19);
        public static readonly Color Panel = Color.FromArgb(12, 24, 32);
        public static readonly Color Panel2 = Color.FromArgb(10, 20, 27);
        public static readonly Color Panel3 = Color.FromArgb(7, 18, 24);
        public static readonly Color Line = Color.FromArgb(28, 49, 61);
        public static readonly Color LineSoft = Color.FromArgb(19, 36, 46);
        public static readonly Color Text = Color.FromArgb(233, 242, 245);
        public static readonly Color Muted = Color.FromArgb(145, 169, 182);
        public static readonly Color Dim = Color.FromArgb(95, 122, 136);
        public static readonly Color Green = Color.FromArgb(62, 224, 143);
        public static readonly Color GreenDeep = Color.FromArgb(23, 179, 108);
        public static readonly Color GreenText = Color.FromArgb(4, 25, 15);
        public static readonly Color Yellow = Color.FromArgb(242, 193, 78);
        public static readonly Color YellowText = Color.FromArgb(30, 20, 2);
        public static readonly Color Blue = Color.FromArgb(91, 182, 255);
        public static readonly Color BlueText = Color.FromArgb(3, 18, 32);
        public static readonly Color Purple = Color.FromArgb(180, 154, 255);
        public static readonly Color Red = Color.FromArgb(255, 107, 120);
        public static readonly Color Orange = Color.FromArgb(255, 190, 110);

        public static int Px(float v) { return (int)Math.Round(v * DpiScale); }

        public static Font Font(float size, FontStyle style)
        {
            return new Font("Microsoft YaHei UI", size, style, GraphicsUnit.Point);
        }

        public static Font Mono(float size, FontStyle style)
        {
            return new Font("Consolas", size, style, GraphicsUnit.Point);
        }

        public static Color Mix(Color a, Color b, float t)
        {
            if (t < 0f) t = 0f;
            if (t > 1f) t = 1f;
            return Color.FromArgb(
                (int)Math.Round(a.R + (b.R - a.R) * t),
                (int)Math.Round(a.G + (b.G - a.G) * t),
                (int)Math.Round(a.B + (b.B - a.B) * t));
        }

        public static Color Lighten(Color c, int amount)
        {
            return Color.FromArgb(
                Math.Min(255, c.R + amount),
                Math.Min(255, c.G + amount),
                Math.Min(255, c.B + amount));
        }
    }

    static class UiDraw
    {
        public static GraphicsPath RoundRect(Rectangle r, int radius)
        {
            GraphicsPath p = new GraphicsPath();
            int d = Math.Max(1, radius * 2);
            if (d > r.Width) d = Math.Max(1, r.Width);
            if (d > r.Height) d = Math.Max(1, r.Height);
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }

    // 圆角卡片容器
    class UiCard : Panel
    {
        public int Radius = 16;
        public Color FillColor = UiTheme.Panel;
        public Color BorderColor = UiTheme.Line;
        public bool DrawBorder = true;

        public UiCard()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = UiTheme.Bg;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            using (SolidBrush b = new SolidBrush(BackColor)) e.Graphics.FillRectangle(b, ClientRectangle);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (SolidBrush clear = new SolidBrush(Parent != null ? Parent.BackColor : UiTheme.Bg))
                g.FillRectangle(clear, ClientRectangle);
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            int rad = Math.Max(2, UiTheme.Px(Radius));
            using (GraphicsPath path = UiDraw.RoundRect(r, rad))
            {
                using (SolidBrush fill = new SolidBrush(FillColor)) g.FillPath(fill, path);
                if (DrawBorder)
                {
                    using (Pen pen = new Pen(BorderColor, Math.Max(1f, UiTheme.DpiScale)))
                        g.DrawPath(pen, path);
                }
            }
        }
    }

    // 圆角按钮（自绘，支持左侧图标/数字、多行文本）
    class UiButton : Button
    {
        public int Radius = 10;
        public bool LeftAlign = false;
        public bool DrawBorder = true;
        public string IconGlyph = "";
        public string RightNum = "";
        public bool Active = false;
        public Color HoverBackColor = Color.Empty;
        public Color ActiveBackColor = Color.Empty;
        public Color ActiveBorderColor = Color.Empty;
        bool hovered = false;

        public UiButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 1;
            UseVisualStyleBackColor = false;
            Cursor = Cursors.Hand;
            BackColor = UiTheme.Panel2;
            ForeColor = UiTheme.Text;
            FlatAppearance.BorderColor = UiTheme.Line;
            Font = UiTheme.Font(9f, FontStyle.Regular);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            hovered = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            hovered = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnPaintBackground(PaintEventArgs pevent)
        {
            // 全权由 OnPaint 绘制
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (SolidBrush clear = new SolidBrush(Parent != null ? Parent.BackColor : UiTheme.Bg))
                g.FillRectangle(clear, ClientRectangle);
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            int rad = Math.Max(2, UiTheme.Px(Radius));
            Color bg = Enabled ? (Active && ActiveBackColor != Color.Empty ? ActiveBackColor : BackColor) : Color.FromArgb(16, 28, 36);
            Color fg = Enabled ? ForeColor : Color.FromArgb(95, 112, 124);
            Color border = Enabled ? (Active && ActiveBorderColor != Color.Empty ? ActiveBorderColor : FlatAppearance.BorderColor) : UiTheme.LineSoft;
            if (Enabled && hovered)
            {
                if (HoverBackColor != Color.Empty) bg = HoverBackColor;
                else bg = UiTheme.Lighten(bg, Math.Max(10, Math.Min(26, (255 - bg.R + 255 - bg.G + 255 - bg.B) / 12)));
            }
            using (GraphicsPath path = UiDraw.RoundRect(r, rad))
            {
                using (SolidBrush b = new SolidBrush(bg)) g.FillPath(b, path);
            }
            if (DrawBorder)
            {
                int bw = Math.Max(1, FlatAppearance.BorderSize);
                if (Active && ActiveBorderColor != Color.Empty) bw = Math.Max(2, bw);
                float pw = Math.Max(1f, bw * UiTheme.DpiScale);
                int inset = (int)Math.Ceiling(pw / 2f) + 1;
                Rectangle br = new Rectangle(inset, inset, Math.Max(2, Width - 1 - inset * 2), Math.Max(2, Height - 1 - inset * 2));
                using (GraphicsPath bp = UiDraw.RoundRect(br, Math.Max(2, rad - inset)))
                using (Pen p = new Pen(border, pw))
                    g.DrawPath(p, bp);
            }
            if (Focused && ShowFocusCues)
            {
                Rectangle fr = new Rectangle(2, 2, Width - 5, Height - 5);
                using (Pen fp = new Pen(Color.FromArgb(110, 255, 255, 255), 1f)) g.DrawRectangle(fp, fr);
            }
            string txt = Text ?? "";
            int leftPad = UiTheme.Px(LeftAlign ? 12 : 4);
            int iconW = 0;
            if (LeftAlign && IconGlyph.Length > 0)
            {
                iconW = UiTheme.Px(26);
                Rectangle ir = new Rectangle(UiTheme.Px(10), (Height - UiTheme.Px(24)) / 2, UiTheme.Px(24), UiTheme.Px(24));
                using (GraphicsPath ip = UiDraw.RoundRect(ir, UiTheme.Px(7)))
                {
                    Color iconBg = Active ? Color.FromArgb(20, 78, 58) : Color.FromArgb(14, 31, 40);
                    using (SolidBrush ib = new SolidBrush(iconBg)) g.FillPath(ib, ip);
                }
                using (Font iconFont = new Font("Segoe MDL2 Assets", 9.5f, FontStyle.Regular, GraphicsUnit.Point))
                {
                    Color ic = Enabled ? (Active ? UiTheme.Green : UiTheme.Muted) : Color.FromArgb(80, 98, 110);
                    TextRenderer.DrawText(g, IconGlyph, iconFont, ir, ic,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
                }
            }
            int textLeft = leftPad + iconW;
            int rightPad = UiTheme.Px(10);
            int numW = 0;
            if (LeftAlign && RightNum.Length > 0)
            {
                numW = UiTheme.Px(24);
                Rectangle nr = new Rectangle(Width - rightPad - numW, 0, numW, Height);
                TextRenderer.DrawText(g, RightNum, UiTheme.Mono(7.5f, FontStyle.Regular), nr,
                    Enabled ? (Active ? UiTheme.Green : UiTheme.Dim) : Color.FromArgb(70, 86, 96),
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            }
            Rectangle tr = new Rectangle(textLeft, 0, Math.Max(4, Width - textLeft - rightPad - numW), Height);
            TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
            if (txt.IndexOf('\n') >= 0) flags |= TextFormatFlags.WordBreak;
            else flags |= TextFormatFlags.SingleLine;
            if (!LeftAlign) flags |= TextFormatFlags.HorizontalCenter;
            else flags |= TextFormatFlags.Left;
            TextRenderer.DrawText(g, txt, Font, tr, fg, flags);
        }
    }

    // 小胶囊标签
    class UiBadge : Control
    {
        public Color FillColor = Color.FromArgb(17, 46, 36);
        public Color BorderColor = Color.FromArgb(32, 92, 69);
        public Color TextColor = UiTheme.Green;
        public int Radius = 9;
        public bool Dot = false;

        public UiBadge()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Font = UiTheme.Font(7.5f, FontStyle.Bold);
            BackColor = UiTheme.Panel;
        }
        public void SetColors(Color text, Color fill, Color border)
        {
            TextColor = text; FillColor = fill; BorderColor = border; Invalidate();
        }
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            using (SolidBrush b = new SolidBrush(BackColor)) e.Graphics.FillRectangle(b, ClientRectangle);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath p = UiDraw.RoundRect(r, UiTheme.Px(Radius)))
            {
                using (SolidBrush b = new SolidBrush(FillColor)) g.FillPath(b, p);
                using (Pen pen = new Pen(BorderColor, Math.Max(1f, UiTheme.DpiScale))) g.DrawPath(pen, p);
            }
            Rectangle tr = new Rectangle(UiTheme.Px(Dot ? 16 : 4), 0, Math.Max(4, Width - UiTheme.Px(Dot ? 20 : 8)), Height);
            if (Dot)
            {
                int d = UiTheme.Px(5);
                using (SolidBrush db = new SolidBrush(TextColor)) g.FillEllipse(db, UiTheme.Px(7), (Height - d) / 2, d, d);
            }
            TextRenderer.DrawText(g, Text, Font, tr, TextColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        }
    }

    // 左边绿色 Logo 方块
    class UiLogoBox : Control
    {
        public UiLogoBox()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            BackColor = UiTheme.SideBg;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath p = UiDraw.RoundRect(r, UiTheme.Px(9)))
            {
                using (LinearGradientBrush b = new LinearGradientBrush(r, Color.FromArgb(80, 240, 163), Color.FromArgb(20, 172, 103), 45f))
                    g.FillPath(b, p);
            }
            PointF[] pts = new PointF[] {
                new PointF(Width * 0.57f, Height * 0.17f),
                new PointF(Width * 0.30f, Height * 0.54f),
                new PointF(Width * 0.48f, Height * 0.54f),
                new PointF(Width * 0.42f, Height * 0.83f),
                new PointF(Width * 0.72f, Height * 0.44f),
                new PointF(Width * 0.53f, Height * 0.44f)
            };
            using (SolidBrush b = new SolidBrush(Color.FromArgb(4, 28, 17))) g.FillPolygon(b, pts);
        }
    }
}
