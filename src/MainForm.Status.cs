using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace RootSSHCarPlay
{
    public partial class MainForm
    {
        Panel panelCarStatus;
        Label lblCarDot;
        Label lblCarStatusTitle;
        Label lblCarStatusState;
        Label lblCarStatusLatency;
        Label lblCarStatusNote;
        volatile int lastLatencyMs = -1;
        Color carStatusAccent = Color.FromArgb(120, 130, 150);

        void InitializeCarStatusCard()
        {
            panelCarStatus = new Panel();
            panelCarStatus.Name = "panelCarStatus";
            panelCarStatus.BackColor = Color.FromArgb(28, 33, 43);
            panelCarStatus.Location = new Point(536, 6);
            panelCarStatus.Size = new Size(252, 68);
            panelCarStatus.Paint += PaintCarStatusCard;

            lblCarDot = new Label();
            lblCarDot.Text = "●";
            lblCarDot.AutoSize = false;
            lblCarDot.TextAlign = ContentAlignment.MiddleLeft;
            lblCarDot.Location = new Point(10, 19);
            lblCarDot.Size = new Size(18, 24);
            lblCarDot.Font = new Font("Microsoft YaHei UI", 11F, FontStyle.Regular);
            lblCarDot.ForeColor = carStatusAccent;
            lblCarDot.BackColor = Color.Transparent;
            panelCarStatus.Controls.Add(lblCarDot);

            lblCarStatusTitle = new Label();
            lblCarStatusTitle.Text = "车机状态";
            lblCarStatusTitle.AutoSize = false;
            lblCarStatusTitle.Location = new Point(30, 6);
            lblCarStatusTitle.Size = new Size(86, 15);
            lblCarStatusTitle.Font = new Font("Microsoft YaHei UI", 7.5F, FontStyle.Regular);
            lblCarStatusTitle.ForeColor = Color.FromArgb(150, 160, 178);
            lblCarStatusTitle.BackColor = Color.Transparent;
            panelCarStatus.Controls.Add(lblCarStatusTitle);

            lblCarStatusState = new Label();
            lblCarStatusState.Text = "离线";
            lblCarStatusState.AutoSize = false;
            lblCarStatusState.Location = new Point(28, 20);
            lblCarStatusState.Size = new Size(92, 25);
            lblCarStatusState.Font = new Font("Microsoft YaHei UI", 12.5F, FontStyle.Bold);
            lblCarStatusState.ForeColor = carStatusAccent;
            lblCarStatusState.BackColor = Color.Transparent;
            panelCarStatus.Controls.Add(lblCarStatusState);

            Label latencyTitle = new Label();
            latencyTitle.Text = "实时延迟";
            latencyTitle.AutoSize = false;
            latencyTitle.Location = new Point(136, 6);
            latencyTitle.Size = new Size(100, 15);
            latencyTitle.Font = new Font("Microsoft YaHei UI", 7.5F, FontStyle.Regular);
            latencyTitle.ForeColor = Color.FromArgb(150, 160, 178);
            latencyTitle.BackColor = Color.Transparent;
            panelCarStatus.Controls.Add(latencyTitle);

            lblCarStatusLatency = new Label();
            lblCarStatusLatency.Text = "-- ms";
            lblCarStatusLatency.AutoSize = false;
            lblCarStatusLatency.Location = new Point(135, 19);
            lblCarStatusLatency.Size = new Size(110, 26);
            lblCarStatusLatency.Font = new Font("Consolas", 14F, FontStyle.Bold);
            lblCarStatusLatency.ForeColor = carStatusAccent;
            lblCarStatusLatency.BackColor = Color.Transparent;
            panelCarStatus.Controls.Add(lblCarStatusLatency);

            lblCarStatusNote = new Label();
            lblCarStatusNote.Text = "SSH 隧道 2200 · 未连接";
            lblCarStatusNote.AutoSize = false;
            lblCarStatusNote.AutoEllipsis = true;
            lblCarStatusNote.Location = new Point(12, 49);
            lblCarStatusNote.Size = new Size(230, 14);
            lblCarStatusNote.Font = new Font("Microsoft YaHei UI", 7.2F, FontStyle.Regular);
            lblCarStatusNote.ForeColor = Color.FromArgb(140, 150, 168);
            lblCarStatusNote.BackColor = Color.Transparent;
            panelCarStatus.Controls.Add(lblCarStatusNote);

            Controls.Add(panelCarStatus);
            UpdateCarStatusCard();
        }

        void LayoutCarStatusCard(int w, int margin)
        {
            if (panelCarStatus == null) return;
            int cw = Sc(252);
            int ch = Sc(68);
            panelCarStatus.Bounds = new Rectangle(Math.Max(margin, w - margin - cw), Sc(6), cw, ch);
        }

        void PaintCarStatusCard(object sender, PaintEventArgs e)
        {
            if (panelCarStatus == null) return;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, panelCarStatus.Width - 1, panelCarStatus.Height - 1);
            int radius = Math.Max(2, Sc(10));
            using (GraphicsPath path = RoundedRectPath(r, radius))
            {
                using (SolidBrush fill = new SolidBrush(Color.FromArgb(28, 33, 43)))
                    g.FillPath(fill, path);
                using (Pen pen = new Pen(Color.FromArgb(165, carStatusAccent), Math.Max(1f, _scale)))
                    g.DrawPath(pen, path);
            }
            int sepX = Sc(122);
            using (Pen sep = new Pen(Color.FromArgb(58, 66, 82), Math.Max(1f, _scale)))
                g.DrawLine(sep, sepX, Sc(12), sepX, panelCarStatus.Height - Sc(12));
        }

        static GraphicsPath RoundedRectPath(Rectangle r, int radius)
        {
            GraphicsPath p = new GraphicsPath();
            int d = Math.Max(1, radius * 2);
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        void UpdateCarStatusCard()
        {
            if (IsDisposed || panelCarStatus == null || lblCarStatusState == null) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action(UpdateCarStatusCard)); } catch { }
                return;
            }
            bool online = channelReady;
            int ms = lastLatencyMs;
            Color c;
            string state;
            string latency;
            string note;
            if (online)
            {
                state = "在线";
                if (ms < 0)
                {
                    c = Color.FromArgb(255, 190, 90);
                    latency = "-- ms";
                    note = "SSH 隧道 2200 · 已连通，测速中";
                }
                else if (ms < 50)
                {
                    c = Color.FromArgb(90, 215, 130);
                    latency = ms + " ms";
                    note = "SSH 隧道 2200 · 连接顺畅";
                }
                else if (ms < 150)
                {
                    c = Color.FromArgb(255, 190, 90);
                    latency = ms + " ms";
                    note = "SSH 隧道 2200 · 延迟偏高";
                }
                else
                {
                    c = Color.FromArgb(255, 110, 110);
                    latency = ms + " ms";
                    note = "SSH 隧道 2200 · 延迟很高";
                }
            }
            else
            {
                state = "离线";
                latency = "-- ms";
                note = "SSH 隧道 2200 · 未连接";
                c = Color.FromArgb(255, 110, 110);
            }
            carStatusAccent = c;
            lblCarStatusState.Text = state;
            lblCarStatusState.ForeColor = c;
            lblCarStatusLatency.Text = latency;
            lblCarStatusLatency.ForeColor = c;
            lblCarDot.ForeColor = c;
            lblCarStatusNote.Text = note;
            if (panelCarStatus != null) panelCarStatus.Invalidate();
            UpdateShellStatusCard(online, c, state, latency, note);
        }
    }
}