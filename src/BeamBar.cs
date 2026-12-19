using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace OnyxBeam
{
    internal sealed class Acct
    {
        public string Id = "";
        public string Name = "";
        public string User = "";
    }

    /// الشريط الزجاجي الأسود: بحث + نتائج + طلب الكود من الموبايل ثم كتابته.
    internal sealed class BeamBar : Form
    {
        readonly TextBox tb = new TextBox();
        readonly System.Windows.Forms.Timer debounce = new System.Windows.Forms.Timer();
        readonly System.Windows.Forms.Timer msgTimer = new System.Windows.Forms.Timer();
        readonly Font fName = new Font("Segoe UI Semibold", 11.5f);
        readonly Font fSmall = new Font("Segoe UI", 9.5f);
        readonly Font fMsg = new Font("Segoe UI", 11f);
        readonly Font fChip = new Font("Segoe UI Semibold", 11f);

        List<Acct> items = new List<Acct>();
        int sel = -1;
        string message = null;
        Color messageColor = Ui.Dim;
        bool waiting;
        bool suppress;
        bool cueSet;
        bool researchAfter;
        int searchSeq;
        int kind; // 0 جارٍ الاتصال، 1 متصل، 2 غير متصل
        IntPtr prev = IntPtr.Zero;
        DateTime shownAt = DateTime.MinValue;
        readonly float sc;

        int S(int v) { return (int)Math.Round(v * sc); }

        public BeamBar()
        {
            sc = Ui.Scale(this);
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Ui.Bg;
            KeyPreview = true;
            RightToLeft = RightToLeft.Yes;
            Text = "Onyx Beam";

            tb.BorderStyle = BorderStyle.None;
            tb.BackColor = Ui.Bg;
            tb.ForeColor = Ui.Text;
            tb.Font = new Font("Segoe UI", 13.5f);
            tb.RightToLeft = RightToLeft.Yes;
            tb.TextChanged += OnQueryChanged;
            Controls.Add(tb);

            debounce.Interval = 120;
            debounce.Tick += delegate { debounce.Stop(); DoSearch(); };
            msgTimer.Interval = 2600;
            msgTimer.Tick += delegate
            {
                msgTimer.Stop();
                if (!waiting)
                {
                    message = null;
                    Relayout();
                    if (researchAfter) { researchAfter = false; DoSearch(); }
                }
            };

            ClientSize = new Size(S(620), S(60));
            tb.Left = S(188);
            tb.Width = S(620) - S(188) - S(60);
            tb.Top = (S(60) - tb.Height) / 2;
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ClassStyle |= 0x20000; // CS_DROPSHADOW
                cp.ExStyle |= 0x80;       // WS_EX_TOOLWINDOW: لا يظهر في Alt+Tab
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.HideFromCapture(Handle);
            ApplyRegion();
        }

        void ApplyRegion()
        {
            if (!IsHandleCreated) return;
            IntPtr rgn = Native.CreateRoundRectRgn(0, 0, Width + 1, Height + 1, S(36), S(36));
            Native.SetWindowRgn(Handle, rgn, true);
        }

        void UI(MethodInvoker a)
        {
            try
            {
                if (IsHandleCreated && !IsDisposed) BeginInvoke(a);
            }
            catch (Exception) { }
        }

        // ---------------- الإظهار والإخفاء ----------------
        public void Toggle()
        {
            if (Visible) { CancelAndHide(); return; }
            IntPtr fg = Native.GetForegroundWindow();
            prev = Native.IsOwnWindow(fg) ? IntPtr.Zero : fg;
            suppress = true;
            tb.Text = "";
            suppress = false;
            tb.ReadOnly = false;
            items.Clear();
            sel = -1;
            message = null;
            waiting = false;
            searchSeq++;
            kind = Beam.Connected ? 1 : 0;
            Relayout();
            Screen scr = Screen.FromPoint(Cursor.Position);
            Rectangle wa = scr.WorkingArea;
            Location = new Point(wa.Left + (wa.Width - Width) / 2, wa.Top + wa.Height / 5);
            shownAt = DateTime.UtcNow;
            Show();
            Native.ForceForeground(Handle);
            Activate();
            if (!cueSet)
            {
                try { Native.SendMessage(tb.Handle, 0x1501, (IntPtr)1, "ابحث عن حساب…"); } catch (Exception) { }
                cueSet = true;
            }
            tb.Focus();
            System.Threading.ThreadPool.QueueUserWorkItem(delegate { Bootstrap(); });
        }

        void CancelAndHide()
        {
            bool wasWaiting = waiting;
            waiting = false;
            searchSeq++;
            debounce.Stop();
            msgTimer.Stop();
            if (wasWaiting) Beam.Abort();
            Hide();
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            if (Visible && (DateTime.UtcNow - shownAt).TotalMilliseconds > 500) CancelAndHide();
        }

        void Bootstrap()
        {
            string err = "";
            bool ok = Beam.Connected;
            if (!ok) ok = Beam.EnsureConnected(out err);
            UI(delegate
            {
                if (!Visible) return;
                if (ok)
                {
                    kind = 1;
                    message = null;
                    Relayout();
                    DoSearch();
                }
                else
                {
                    kind = 2;
                    items.Clear();
                    sel = -1;
                    SetMessage(Texts.Err(err), Ui.Red, false);
                }
            });
        }

        // ---------------- البحث ----------------
        void OnQueryChanged(object sender, EventArgs e)
        {
            if (suppress) return;
            debounce.Stop();
            debounce.Start();
        }

        void DoSearch()
        {
            if (!Beam.Connected || waiting) return;
            int my = ++searchSeq;
            string q = tb.Text.Trim();
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                List<Acct> list = new List<Acct>();
                string failure = null;
                try
                {
                    Dictionary<string, object> m = new Dictionary<string, object>();
                    m["t"] = "search";
                    m["q"] = q;
                    Dictionary<string, object> r = Beam.Call(m, 5000, null);
                    foreach (Dictionary<string, object> d in Json.Items(r, "items"))
                    {
                        Acct a = new Acct();
                        a.Id = Json.Str(d, "a");
                        a.Name = Json.Str(d, "n");
                        a.User = Json.Str(d, "u");
                        if (a.Id.Length > 0 && list.Count < 5) list.Add(a);
                    }
                }
                catch (Exception) { failure = "net"; }
                UI(delegate
                {
                    if (my != searchSeq || waiting || !Visible) return;
                    if (failure != null)
                    {
                        kind = 2;
                        items.Clear();
                        sel = -1;
                        SetMessage(Texts.Err(failure), Ui.Red, false);
                        return;
                    }
                    kind = 1;
                    items = list;
                    sel = list.Count > 0 ? 0 : -1;
                    if (list.Count == 0)
                        SetMessage(q.Length > 0 ? "لا توجد حسابات مطابقة" : "لا توجد حسابات في Onyx", Ui.Dim, false);
                    else
                    {
                        message = null;
                        Relayout();
                    }
                });
            });
        }

        // ---------------- طلب الكود ----------------
        void Commit(int i)
        {
            if (waiting || i < 0 || i >= items.Count) return;
            Acct a = items[i];
            waiting = true;
            tb.ReadOnly = true;
            items.Clear();
            sel = -1;
            SetMessage("جارٍ طلب الكود من موبايلك…", Ui.Text, true);
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                string code = null;
                string err = "net";
                try
                {
                    Dictionary<string, object> m = new Dictionary<string, object>();
                    m["t"] = "code";
                    m["a"] = a.Id;
                    Dictionary<string, object> r = Beam.Call(m, 45000, delegate(string st)
                    {
                        UI(delegate
                        {
                            if (waiting) SetMessage("أكّد الطلب على موبايلك (البصمة)…", Ui.Amber, true);
                        });
                    });
                    if (Json.Bool(r, "ok")) code = Json.Str(r, "code");
                    else err = Json.Str(r, "err");
                }
                catch (TimeoutException) { err = "timeout"; }
                catch (Exception) { err = "net"; }
                UI(delegate
                {
                    if (!waiting) return; // أُلغي الطلب
                    waiting = false;
                    tb.ReadOnly = false;
                    if (code != null && code.Length > 0)
                    {
                        Hide();
                        Typer.Deliver(code, prev);
                    }
                    else
                    {
                        SetMessage(Texts.Err(err), Ui.Red, false);
                        researchAfter = true;
                    }
                });
            });
        }

        void SetMessage(string text, Color c, bool sticky)
        {
            message = text;
            messageColor = c;
            items.Clear();
            msgTimer.Stop();
            if (!sticky && kind != 2) msgTimer.Start();
            Relayout();
        }

        // ---------------- التخطيط والرسم ----------------
        void Relayout()
        {
            int h = S(60);
            if (items.Count > 0) h += S(8) + items.Count * S(46) + S(6);
            else if (message != null) h += S(64);
            if (ClientSize.Height != h)
            {
                ClientSize = new Size(S(620), h);
                ApplyRegion();
            }
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(Ui.Bg);
            int w = ClientSize.Width;
            int h = ClientSize.Height;
            using (GraphicsPath p = Ui.Rounded(new RectangleF(0.5f, 0.5f, w - 1, h - 1), S(18)))
            using (Pen pen = new Pen(Ui.Border, 1f))
            {
                g.DrawPath(pen, p);
            }
            // أيقونة البحث (يمين)
            using (Pen ip = new Pen(Ui.Dim, 2f))
            {
                float cx = w - S(34);
                float cy = S(28);
                float r = S(7);
                g.DrawEllipse(ip, cx - r, cy - r, r * 2, r * 2);
                g.DrawLine(ip, cx + r * 0.72f, cy + r * 0.72f, cx + r + S(5), cy + r + S(5));
            }
            // حالة الاتصال (يسار)
            Color dot = kind == 1 ? Ui.Green : (kind == 0 ? Ui.Amber : Ui.Grey);
            string st = kind == 1 ? "متصل بموبايلك" : (kind == 0 ? "جارٍ الاتصال…" : "غير متصل");
            using (SolidBrush db = new SolidBrush(dot))
            {
                g.FillEllipse(db, S(168), S(30) - S(4), S(8), S(8));
            }
            TextRenderer.DrawText(g, st, fSmall, new Rectangle(S(14), 0, S(148), S(60)), Ui.Dim,
                TextFormatFlags.Right | TextFormatFlags.RightToLeft | TextFormatFlags.VerticalCenter |
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);

            int y0 = S(60);
            if (items.Count > 0 || message != null)
            {
                using (Pen dv = new Pen(Ui.Border, 1f))
                {
                    g.DrawLine(dv, S(16), y0, w - S(16), y0);
                }
            }
            for (int i = 0; i < items.Count; i++)
            {
                Acct a = items[i];
                Rectangle r = new Rectangle(S(10), y0 + S(8) + i * S(46), w - S(20), S(42));
                if (i == sel)
                {
                    using (GraphicsPath rp = Ui.Rounded(r, S(12)))
                    using (SolidBrush rb = new SolidBrush(Ui.Row))
                    {
                        g.FillPath(rb, rp);
                    }
                }
                int cd = S(30);
                Rectangle chip = new Rectangle(r.Right - S(12) - cd, r.Y + (r.Height - cd) / 2, cd, cd);
                using (SolidBrush cb = new SolidBrush(Ui.Chip))
                {
                    g.FillEllipse(cb, chip);
                }
                string letter = a.Name.Length > 0 ? a.Name.Substring(0, 1).ToUpperInvariant() : "?";
                TextRenderer.DrawText(g, letter, fChip, chip, Ui.Text,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                int nx = r.X + S(150);
                Rectangle nr = new Rectangle(nx, r.Y, chip.Left - S(10) - nx, r.Height);
                TextRenderer.DrawText(g, a.Name, fName, nr, Ui.Text,
                    TextFormatFlags.Right | TextFormatFlags.RightToLeft | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
                Rectangle ur = new Rectangle(r.X + S(14), r.Y, S(132), r.Height);
                TextRenderer.DrawText(g, a.User, fSmall, ur, Ui.Dim,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
            }
            if (items.Count == 0 && message != null)
            {
                Rectangle mr = new Rectangle(S(20), y0 + S(4), w - S(40), S(56));
                TextRenderer.DrawText(g, message, fMsg, mr, messageColor,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.RightToLeft | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            }
        }

        // ---------------- الفأرة والكيبورد ----------------
        int HitItem(Point p)
        {
            if (items.Count == 0) return -1;
            int y0 = S(60) + S(8);
            if (p.Y < y0) return -1;
            int i = (p.Y - y0) / S(46);
            return i < items.Count ? i : -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int i = HitItem(e.Location);
            if (i >= 0 && i != sel) { sel = i; Invalidate(); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            int i = HitItem(e.Location);
            if (i >= 0) Commit(i);
        }

        void Move(int d)
        {
            if (items.Count == 0) return;
            sel = (sel + d + items.Count) % items.Count;
            Invalidate();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape)
            {
                CancelAndHide();
                e.Handled = true;
                e.SuppressKeyPress = true;
                return;
            }
            if (e.KeyCode == Keys.Down || (e.KeyCode == Keys.Tab && !e.Shift))
            {
                Move(1);
                e.Handled = true;
                e.SuppressKeyPress = true;
                return;
            }
            if (e.KeyCode == Keys.Up || (e.KeyCode == Keys.Tab && e.Shift))
            {
                Move(-1);
                e.Handled = true;
                e.SuppressKeyPress = true;
                return;
            }
            if (e.KeyCode == Keys.Enter)
            {
                Commit(sel);
                e.Handled = true;
                e.SuppressKeyPress = true;
                return;
            }
            base.OnKeyDown(e);
        }
    }
}
