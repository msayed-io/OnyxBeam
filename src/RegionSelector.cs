using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace OnyxBeam
{
    /// تحديد منطقة من الشاشة (لقطة مجمّدة) لإرسالها للموبايل ليقرأ منها الـ QR.
    internal sealed class RegionSelector : Form
    {
        readonly Bitmap shot;
        readonly Rectangle vs;
        Point start;
        Rectangle sel;
        bool dragging;
        public Bitmap Result;

        public static Bitmap Pick()
        {
            Rectangle vs = SystemInformation.VirtualScreen;
            Bitmap bmp = new Bitmap(vs.Width, vs.Height, PixelFormat.Format24bppRgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.CopyFromScreen(vs.Left, vs.Top, 0, 0, vs.Size);
            }
            Bitmap res;
            using (RegionSelector f = new RegionSelector(bmp, vs))
            {
                f.ShowDialog();
                res = f.Result;
            }
            bmp.Dispose();
            return res;
        }

        RegionSelector(Bitmap shot, Rectangle vs)
        {
            this.shot = shot;
            this.vs = vs;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            Cursor = Cursors.Cross;
            KeyPreview = true;
            Location = vs.Location;
            ClientSize = vs.Size;
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Location = vs.Location;
            Native.ForceForeground(Handle);
            Activate();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape)
            {
                Result = null;
                Close();
            }
            base.OnKeyDown(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            dragging = true;
            start = e.Location;
            sel = new Rectangle(e.Location, Size.Empty);
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (!dragging) return;
            int x = Math.Min(start.X, e.X);
            int y = Math.Min(start.Y, e.Y);
            sel = new Rectangle(x, y, Math.Abs(e.X - start.X), Math.Abs(e.Y - start.Y));
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (!dragging) return;
            dragging = false;
            Rectangle r = Rectangle.Intersect(sel, new Rectangle(0, 0, shot.Width, shot.Height));
            if (r.Width >= 12 && r.Height >= 12)
            {
                Result = shot.Clone(r, shot.PixelFormat);
                Close();
            }
            else
            {
                sel = Rectangle.Empty;
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.DrawImage(shot, 0, 0, shot.Width, shot.Height);
            using (SolidBrush dim = new SolidBrush(Color.FromArgb(130, 0, 0, 0)))
            {
                if (sel.Width > 0 && sel.Height > 0)
                {
                    using (Region r = new Region(new Rectangle(0, 0, Width, Height)))
                    {
                        r.Exclude(sel);
                        g.FillRegion(dim, r);
                    }
                    using (Pen p = new Pen(Color.FromArgb(236, 114, 43), 2f))
                    {
                        g.DrawRectangle(p, sel);
                    }
                }
                else
                {
                    g.FillRectangle(dim, ClientRectangle);
                }
            }
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle sb = Screen.FromPoint(Cursor.Position).Bounds;
            Rectangle pill = new Rectangle(sb.Left - vs.Left + sb.Width / 2 - 190, sb.Top - vs.Top + 28, 380, 40);
            using (GraphicsPath gp = Ui.Rounded(pill, 20))
            using (SolidBrush pb = new SolidBrush(Color.FromArgb(235, 16, 11, 9)))
            {
                g.FillPath(pb, gp);
            }
            TextRenderer.DrawText(g, "اسحب لتحديد كود الـ QR — Esc للإلغاء", new Font("Segoe UI", 10.5f), pill, Ui.Text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.RightToLeft | TextFormatFlags.NoPrefix);
        }
    }
}
