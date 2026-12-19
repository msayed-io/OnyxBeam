using System;
using System.Drawing;
using System.Net;
using System.Text;
using System.Windows.Forms;

namespace OnyxBeam
{
    /// نافذة الربط: تعرض QR فيه مفتاح الربط، وتبحث عن الموبايل على الشبكة.
    internal sealed class PairForm : Form
    {
        readonly byte[] key = Crypto.Random(32);
        readonly byte[] pcId;
        readonly Label status = new Label();
        readonly TextBox manual = new TextBox();
        readonly System.Windows.Forms.Timer tick = new System.Windows.Forms.Timer();
        readonly float sc;
        DateTime end;
        volatile bool cancel;
        volatile bool done;
        volatile string manualIp = "";
        Bitmap qr;

        int S(int v) { return (int)Math.Round(v * sc); }

        public PairForm()
        {
            sc = Ui.Scale(this);
            pcId = Cfg.PcId;
            Text = "Onyx Beam — ربط الموبايل";
            BackColor = Ui.Bg;
            ForeColor = Ui.Text;
            RightToLeft = RightToLeft.Yes;
            RightToLeftLayout = false;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(S(460), S(700));
            try { Icon = Ui.MakeIcon(32); } catch (Exception) { }

            Label title = new Label();
            title.Text = "ربط موبايلك بـ Onyx Beam";
            title.Font = new Font("Segoe UI Semibold", 17f);
            title.ForeColor = Ui.Text;
            title.TextAlign = ContentAlignment.MiddleCenter;
            title.SetBounds(S(20), S(22), S(420), S(44));
            Controls.Add(title);

            Label steps = new Label();
            steps.Text = "١. افتح تطبيق Onyx على موبايلك\n٢. اختر «الجسر المحلي للكمبيوتر» ثم «ربط كمبيوتر»\n٣. وجّه الكاميرا على هذا الكود";
            steps.Font = new Font("Segoe UI", 10.5f);
            steps.ForeColor = Ui.Dim;
            steps.TextAlign = ContentAlignment.MiddleCenter;
            steps.SetBounds(S(20), S(72), S(420), S(78));
            Controls.Add(steps);

            string uri = "onyxbeam://pair?v=1&i=" + Crypto.ToHex(pcId) + "&k=" + Crypto.B64Url(key) +
                "&n=" + Uri.EscapeDataString(Cfg.PcName);
            qr = QrCode.Render(QrCode.Encode(uri), S(300));
            Panel card = new Panel();
            card.BackColor = Color.White;
            int cs = qr.Width + S(24);
            card.SetBounds((S(460) - cs) / 2, S(160), cs, cs);
            try
            {
                using (System.Drawing.Drawing2D.GraphicsPath gp = Ui.Rounded(new RectangleF(0, 0, cs, cs), S(16)))
                {
                    card.Region = new Region(gp);
                }
            }
            catch (Exception) { }
            PictureBox pic = new PictureBox();
            pic.Image = qr;
            pic.SizeMode = PictureBoxSizeMode.CenterImage;
            pic.BackColor = Color.White;
            pic.Dock = DockStyle.Fill;
            card.Controls.Add(pic);
            Controls.Add(card);

            int y = 160 + (int)Math.Round(cs / sc) + 16;
            status.Text = "بانتظار الموبايل…";
            status.Font = new Font("Segoe UI Semibold", 11.5f);
            status.ForeColor = Ui.Amber;
            status.TextAlign = ContentAlignment.MiddleCenter;
            status.SetBounds(S(20), S(y), S(420), S(32));
            Controls.Add(status);

            manual.Font = new Font("Segoe UI", 10.5f);
            manual.BackColor = Ui.Row;
            manual.ForeColor = Ui.Text;
            manual.BorderStyle = BorderStyle.FixedSingle;
            manual.TextAlign = HorizontalAlignment.Center;
            manual.RightToLeft = RightToLeft.No;
            manual.SetBounds(S(100), S(y + 44), S(260), S(30));
            manual.TextChanged += delegate { manualIp = manual.Text.Trim(); };
            Controls.Add(manual);

            Label hint = new Label();
            hint.Text = "إن لم يتصل تلقائيا اكتب عنوان IP الموبايل (يظهر في شاشة الجسر بالتطبيق)";
            hint.Font = new Font("Segoe UI", 9f);
            hint.ForeColor = Ui.Dim;
            hint.TextAlign = ContentAlignment.MiddleCenter;
            hint.SetBounds(S(20), S(y + 80), S(420), S(40));
            Controls.Add(hint);

            Button cancelBtn = new Button();
            cancelBtn.Text = "إلغاء";
            cancelBtn.FlatStyle = FlatStyle.Flat;
            cancelBtn.FlatAppearance.BorderColor = Ui.Border;
            cancelBtn.BackColor = Ui.Row;
            cancelBtn.ForeColor = Ui.Text;
            cancelBtn.Font = new Font("Segoe UI", 10.5f);
            cancelBtn.SetBounds(S(165), S(y + 126), S(130), S(36));
            cancelBtn.Click += delegate { Close(); };
            Controls.Add(cancelBtn);

            tick.Interval = 1000;
            tick.Tick += OnTick;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.HideFromCapture(Handle);
            try
            {
                int on = 1;
                Native.DwmSetWindowAttribute(Handle, 20, ref on, 4); // شريط عنوان داكن
            }
            catch (Exception) { }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            try { Native.SendMessage(manual.Handle, 0x1501, (IntPtr)1, "عنوان IP للموبايل (اختياري)"); } catch (Exception) { }
            end = DateTime.UtcNow.AddSeconds(120);
            tick.Start();
            System.Threading.Thread t = new System.Threading.Thread(PairLoop);
            t.IsBackground = true;
            t.Start();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            cancel = true;
            tick.Stop();
            base.OnFormClosed(e);
            if (qr != null) qr.Dispose();
        }

        void OnTick(object sender, EventArgs e)
        {
            if (done) return;
            int left = (int)(end - DateTime.UtcNow).TotalSeconds;
            if (left <= 0)
            {
                cancel = true;
                status.ForeColor = Ui.Red;
                status.Text = "انتهت المهلة — أغلق النافذة وأعد المحاولة";
                tick.Stop();
                return;
            }
            status.Text = "بانتظار الموبايل…  " + (left / 60) + ":" + (left % 60).ToString("00");
        }

        void PairLoop()
        {
            while (!cancel && DateTime.UtcNow < end)
            {
                IPEndPoint ep = null;
                string mip = manualIp;
                if (!string.IsNullOrEmpty(mip))
                {
                    IPAddress ip;
                    if (IPAddress.TryParse(mip, out ip)) ep = new IPEndPoint(ip, Cfg.Port);
                }
                if (ep == null) ep = PhoneLink.Discover(key, pcId, 1500);
                if (ep != null && !cancel)
                {
                    PhoneLink l = new PhoneLink(key, pcId);
                    string err;
                    if (l.ConnectTo(ep.Address.ToString(), ep.Port, out err))
                    {
                        string name = l.PhoneName;
                        l.Close();
                        Cfg.SetPaired(key, name, ep.Address.ToString(), ep.Port);
                        done = true;
                        try
                        {
                            BeginInvoke((MethodInvoker)delegate { OnPaired(name); });
                        }
                        catch (Exception) { }
                        return;
                    }
                }
                System.Threading.Thread.Sleep(700);
            }
        }

        void OnPaired(string name)
        {
            Beam.Reset();
            tick.Stop();
            status.ForeColor = Ui.Green;
            status.Text = "تم الربط بنجاح" + (string.IsNullOrEmpty(name) ? "" : " مع " + name) + " ✓";
            System.Windows.Forms.Timer closer = new System.Windows.Forms.Timer();
            closer.Interval = 1600;
            closer.Tick += delegate { closer.Stop(); Close(); };
            closer.Start();
        }
    }
}
