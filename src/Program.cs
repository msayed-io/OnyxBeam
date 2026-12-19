using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace OnyxBeam
{
    /// كل نصوص الأخطاء بالعربية.
    internal static class Texts
    {
        public static string Err(string e)
        {
            switch (e)
            {
                case "not-paired": return "الأداة غير مربوطة بموبايل. اربطها من أيقونة الشريط جنب الساعة.";
                case "not-found":
                case "unreachable": return "تعذّر الوصول لموبايلك. فعّل «وضع المكتب» في Onyx وتأكد أن الجهازين على نفس شبكة الواي فاي.";
                case "rejected":
                case "phone auth failed": return "الموبايل لا يتعرّف على هذا الكمبيوتر. أعد الربط من أيقونة الشريط.";
                case "denied": return "تم رفض الطلب على الموبايل.";
                case "timeout": return "انتهت المهلة دون تأكيد على الموبايل.";
                case "locked": return "تطبيق Onyx مقفول على الموبايل. افتحه ثم أعد المحاولة.";
                case "notfound": return "هذا الحساب غير موجود على الموبايل.";
                default: return "انقطع الاتصال بالموبايل. حاول مرة أخرى.";
            }
        }

        public static string Qr(string e)
        {
            switch (e)
            {
                case "noqr": return "لم يتم العثور على QR في المنطقة المحددة.";
                case "denied": return "تم رفض إضافة الحساب على الموبايل.";
                case "invalid": return "هذا الـ QR ليس كود مصادقة صالحا.";
                case "duplicate": return "هذا الحساب موجود بالفعل في Onyx.";
                case "timeout": return "انتهت المهلة دون تأكيد على الموبايل.";
                default: return "تعذّرت إضافة الحساب.";
            }
        }
    }

    internal static class Program
    {
        static Mutex mutex;

        public static void Info(string text, MessageBoxIcon icon)
        {
            MessageBox.Show(text, "Onyx Beam", MessageBoxButtons.OK, icon, MessageBoxDefaultButton.Button1,
                MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign);
        }

        [STAThread]
        static int Main(string[] args)
        {
            try { Native.SetProcessDPIAware(); } catch (Exception) { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool demo = false;
            bool selftest = false;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--demo") demo = true;
                if (args[i] == "--selftest") selftest = true;
            }
            if (selftest)
            {
                SelfTest.Run();
                return 0;
            }
            bool created;
            mutex = new Mutex(true, "Local\\OnyxBeam.SingleInstance" + (demo ? ".demo" : ""), out created);
            if (!created)
            {
                Info("Onyx Beam يعمل بالفعل — ابحث عن أيقونته جنب الساعة (قد تكون داخل السهم ^).", MessageBoxIcon.Information);
                return 0;
            }
            Cfg.Load(demo);
            if (demo)
            {
                try { DemoPhone.Start(); }
                catch (Exception ex)
                {
                    Info("تعذّر تشغيل الموبايل التجريبي (المنفذ 47654 مشغول؟)\n" + ex.Message, MessageBoxIcon.Warning);
                }
            }
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e)
            {
                try
                {
                    Directory.CreateDirectory(Cfg.Dir);
                    File.AppendAllText(Path.Combine(Cfg.Dir, "error.log"), DateTime.Now + "  " + e.Exception + "\r\n\r\n");
                }
                catch (Exception) { }
            };
            Application.Run(new MainForm(demo));
            GC.KeepAlive(mutex);
            return 0;
        }
    }

    /// نافذة مخفية: تستقبل الاختصارات العامة وتملك أيقونة الشريط.
    internal sealed class MainForm : Form
    {
        const int IdBar = 1;
        const int IdQr = 2;
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        readonly bool demo;
        readonly NotifyIcon tray = new NotifyIcon();
        readonly ContextMenuStrip menu = new ContextMenuStrip();
        readonly System.Windows.Forms.Timer idle = new System.Windows.Forms.Timer();
        readonly Icon icon;
        BeamBar bar;
        PairForm pairForm;
        ToolStripMenuItem miBar, miQr, miPair, miUnpair, miStartup, miEnter, miCopy;

        public MainForm(bool demo)
        {
            this.demo = demo;
            ShowInTaskbar = false;
            FormBorderStyle = FormBorderStyle.FixedToolWindow;
            Opacity = 0;
            icon = Ui.MakeIcon(32);

            menu.RightToLeft = RightToLeft.Yes;
            menu.Font = new Font("Segoe UI", 10f);
            miBar = new ToolStripMenuItem();
            miBar.Click += delegate { OpenBar(); };
            miQr = new ToolStripMenuItem();
            miQr.Click += delegate { SendQr(); };
            miPair = new ToolStripMenuItem();
            miPair.Click += delegate { ShowPair(); };
            miUnpair = new ToolStripMenuItem();
            miUnpair.Click += delegate { Unpair(); };
            miStartup = new ToolStripMenuItem("التشغيل مع ويندوز");
            miStartup.Click += delegate { ToggleStartup(); };
            miEnter = new ToolStripMenuItem("الضغط على Enter تلقائيا بعد كتابة الكود");
            miEnter.Click += delegate { Cfg.AutoEnter = !Cfg.AutoEnter; Cfg.Save(); };
            miCopy = new ToolStripMenuItem("نسخ الكود للحافظة بدل كتابته (يُمسح بعد 20 ثانية)");
            miCopy.Click += delegate { Cfg.CopyMode = !Cfg.CopyMode; Cfg.Save(); };
            ToolStripMenuItem miCfg = new ToolStripMenuItem("فتح ملف الإعدادات (الاختصارات)");
            miCfg.Click += delegate { OpenConfig(); };
            ToolStripMenuItem miAbout = new ToolStripMenuItem("عن Onyx Beam");
            miAbout.Click += delegate { About(); };
            ToolStripMenuItem miExit = new ToolStripMenuItem("خروج");
            miExit.Click += delegate { ExitApp(); };
            menu.Items.Add(miBar);
            menu.Items.Add(miQr);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(miPair);
            menu.Items.Add(miUnpair);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(miEnter);
            menu.Items.Add(miCopy);
            menu.Items.Add(miStartup);
            menu.Items.Add(miCfg);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(miAbout);
            menu.Items.Add(miExit);
            menu.Opening += delegate { RefreshMenu(); };

            tray.Icon = icon;
            tray.Text = demo ? "Onyx Beam (تجريبي)" : "Onyx Beam";
            tray.ContextMenuStrip = menu;
            tray.Visible = true;
            tray.MouseDoubleClick += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) OpenBar();
            };

            idle.Interval = 30000;
            idle.Tick += delegate { Beam.CloseIfIdle(120); };
            idle.Start();

            bar = new BeamBar();
            IntPtr h = Handle; // إنشاء المقبض الآن لتسجيل الاختصارات
        }

        protected override void SetVisibleCore(bool value)
        {
            base.SetVisibleCore(false);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            RegisterHotkeys();
            BeginInvoke((MethodInvoker)delegate
            {
                if (!Cfg.IsPaired && !demo) ShowPair();
                else Toast("Onyx Beam جاهز — اضغط " + Cfg.HotkeyBar + " لطلب كود", ToolTipIcon.Info);
            });
        }

        // ---------------- الاختصارات ----------------
        static bool ParseHotkey(string s, out uint mods, out uint vk)
        {
            mods = 0;
            vk = 0;
            string[] parts = s.Split('+');
            for (int i = 0; i < parts.Length; i++)
            {
                string raw = parts[i].Trim();
                string t = raw.ToLowerInvariant();
                if (t == "ctrl" || t == "control") mods |= Native.MOD_CONTROL;
                else if (t == "alt") mods |= Native.MOD_ALT;
                else if (t == "shift") mods |= Native.MOD_SHIFT;
                else if (t == "win") mods |= Native.MOD_WIN;
                else if (t.Length == 1 && t[0] >= '0' && t[0] <= '9') vk = (uint)(0x30 + (t[0] - '0'));
                else if (t.Length == 1 && t[0] >= 'a' && t[0] <= 'z') vk = (uint)(0x41 + (t[0] - 'a'));
                else
                {
                    try { vk = (uint)(Keys)Enum.Parse(typeof(Keys), raw, true); }
                    catch (Exception) { return false; }
                }
            }
            return mods != 0 && vk != 0;
        }

        void RegisterHotkeys()
        {
            List<string> failed = new List<string>();
            uint m;
            uint k;
            if (ParseHotkey(Cfg.HotkeyBar, out m, out k) && Native.RegisterHotKey(Handle, IdBar, m | Native.MOD_NOREPEAT, k)) { }
            else failed.Add(Cfg.HotkeyBar);
            if (ParseHotkey(Cfg.HotkeyQr, out m, out k) && Native.RegisterHotKey(Handle, IdQr, m | Native.MOD_NOREPEAT, k)) { }
            else failed.Add(Cfg.HotkeyQr);
            if (failed.Count > 0)
                Toast("تعذّر تسجيل الاختصار: " + string.Join("، ", failed.ToArray()) + " (مستخدم في برنامج آخر). غيّره من ملف الإعدادات.", ToolTipIcon.Warning);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_HOTKEY)
            {
                int id = m.WParam.ToInt32();
                if (id == IdBar) OpenBar();
                else if (id == IdQr) SendQr();
                return;
            }
            base.WndProc(ref m);
        }

        // ---------------- الأوامر ----------------
        void OpenBar()
        {
            if (!Cfg.IsPaired) { ShowPair(); return; }
            bar.Toggle();
        }

        void ShowPair()
        {
            if (demo) { Toast("وضع التجربة: الربط غير مطلوب.", ToolTipIcon.Info); return; }
            if (pairForm != null && !pairForm.IsDisposed)
            {
                pairForm.Activate();
                return;
            }
            pairForm = new PairForm();
            pairForm.Show();
            Native.ForceForeground(pairForm.Handle);
        }

        void Unpair()
        {
            DialogResult r = MessageBox.Show("إلغاء الربط مع «" + Cfg.PhoneName + "»؟\nلن تتمكن من طلب الأكواد حتى تربط موبايلا من جديد.",
                "Onyx Beam", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2,
                MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign);
            if (r != DialogResult.Yes) return;
            Beam.Reset();
            Cfg.Unpair();
            Toast("تم إلغاء الربط.", ToolTipIcon.Info);
        }

        void SendQr()
        {
            if (!Cfg.IsPaired) { ShowPair(); return; }
            Bitmap bmp = RegionSelector.Pick();
            if (bmp == null) return;
            Toast("جارٍ إرسال الصورة لموبايلك…", ToolTipIcon.Info);
            ThreadPool.QueueUserWorkItem(delegate
            {
                string msg;
                ToolTipIcon ic = ToolTipIcon.Info;
                try
                {
                    string err;
                    if (!Beam.EnsureConnected(out err))
                    {
                        msg = Texts.Err(err);
                        ic = ToolTipIcon.Warning;
                    }
                    else
                    {
                        byte[] png = ToPng(bmp);
                        Dictionary<string, object> m = new Dictionary<string, object>();
                        m["t"] = "qr";
                        m["png"] = Convert.ToBase64String(png);
                        Dictionary<string, object> r = Beam.Call(m, 60000, null);
                        if (Json.Bool(r, "ok"))
                        {
                            string nm = Json.Str(r, "name");
                            msg = "تمت إضافة الحساب" + (nm.Length > 0 ? ": " + nm : "") + " ✓";
                        }
                        else
                        {
                            msg = Texts.Qr(Json.Str(r, "err"));
                            ic = ToolTipIcon.Warning;
                        }
                    }
                }
                catch (TimeoutException) { msg = Texts.Qr("timeout"); ic = ToolTipIcon.Warning; }
                catch (Exception) { msg = Texts.Err("net"); ic = ToolTipIcon.Warning; }
                bmp.Dispose();
                Toast(msg, ic);
            });
        }

        static byte[] ToPng(Bitmap bmp)
        {
            Bitmap cur = bmp;
            while (true)
            {
                byte[] data = null;
                using (MemoryStream ms = new MemoryStream())
                {
                    cur.Save(ms, ImageFormat.Png);
                    if (ms.Length <= 2000000 || cur.Width < 200) data = ms.ToArray();
                }
                if (data != null)
                {
                    if (cur != bmp) cur.Dispose();
                    return data;
                }
                Bitmap smaller = new Bitmap(cur, (int)(cur.Width * 0.7), (int)(cur.Height * 0.7));
                if (cur != bmp) cur.Dispose();
                cur = smaller;
            }
        }

        void Toast(string text, ToolTipIcon ic)
        {
            try
            {
                if (IsHandleCreated && !IsDisposed)
                    BeginInvoke((MethodInvoker)delegate { tray.ShowBalloonTip(4000, "Onyx Beam", text, ic); });
            }
            catch (Exception) { }
        }

        // ---------------- القائمة ----------------
        void RefreshMenu()
        {
            miBar.Text = "فتح شريط الأكواد   (" + Cfg.HotkeyBar + ")";
            miQr.Text = "إرسال QR من الشاشة   (" + Cfg.HotkeyQr + ")";
            miPair.Text = Cfg.IsPaired ? "ربط موبايل جديد…" : "ربط موبايل…";
            miPair.Enabled = !demo;
            miUnpair.Visible = Cfg.IsPaired && !demo;
            miUnpair.Text = "إلغاء الربط مع «" + Cfg.PhoneName + "»";
            miEnter.Checked = Cfg.AutoEnter;
            miCopy.Checked = Cfg.CopyMode;
            miStartup.Enabled = !demo;
            miStartup.Checked = GetStartup();
        }

        static bool GetStartup()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey))
                {
                    return k != null && k.GetValue("OnyxBeam") != null;
                }
            }
            catch (Exception) { return false; }
        }

        void ToggleStartup()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey, true))
                {
                    if (k == null) return;
                    if (GetStartup()) k.DeleteValue("OnyxBeam", false);
                    else k.SetValue("OnyxBeam", "\"" + Application.ExecutablePath + "\"");
                }
            }
            catch (Exception) { }
        }

        void OpenConfig()
        {
            try
            {
                Cfg.Save();
                Process.Start("notepad.exe", "\"" + Cfg.FilePath + "\"");
                Toast("بعد التعديل: اختر «خروج» من الأيقونة ثم شغّل الأداة مرة أخرى.", ToolTipIcon.Info);
            }
            catch (Exception) { }
        }

        void About()
        {
            Program.Info("Onyx Beam — جسر Onyx الفوري\n\n" +
                "• " + Cfg.HotkeyBar + " : شريط البحث، اختر الحساب فيصلك الكود من موبايلك ويُكتب تلقائيا.\n" +
                "• " + Cfg.HotkeyQr + " : حدّد QR على الشاشة ليضيفه تطبيق Onyx على موبايلك.\n\n" +
                "الكمبيوتر لا يخزّن أي أسرار حسابات؛ كل الأكواد تُولَّد على الموبايل وتنتقل مشفّرة داخل شبكتك المحلية فقط.",
                MessageBoxIcon.Information);
        }

        void ExitApp()
        {
            try { Native.UnregisterHotKey(Handle, IdBar); Native.UnregisterHotKey(Handle, IdQr); } catch (Exception) { }
            tray.Visible = false;
            tray.Dispose();
            Beam.Reset();
            Application.Exit();
        }
    }
}
