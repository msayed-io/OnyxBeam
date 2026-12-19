using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace OnyxBeam
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Explicit)]
    internal struct INPUTUNION
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct INPUT
    {
        public uint type;
        public INPUTUNION U;
    }

    internal static class Native
    {
        public const int WM_HOTKEY = 0x0312;
        public const uint MOD_ALT = 0x0001;
        public const uint MOD_CONTROL = 0x0002;
        public const uint MOD_SHIFT = 0x0004;
        public const uint MOD_WIN = 0x0008;
        public const uint MOD_NOREPEAT = 0x4000;

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]
        public static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")]
        public static extern bool BringWindowToTop(IntPtr hWnd);
        [DllImport("user32.dll")]
        public static extern bool IsWindow(IntPtr hWnd);
        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
        [DllImport("kernel32.dll")]
        public static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")]
        public static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);
        [DllImport("user32.dll")]
        public static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint dwAffinity);
        [DllImport("dwmapi.dll")]
        public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")]
        public static extern short GetAsyncKeyState(int vKey);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);
        [DllImport("gdi32.dll")]
        public static extern IntPtr CreateRoundRectRgn(int l, int t, int r, int b, int w, int h);
        [DllImport("user32.dll")]
        public static extern int SetWindowRgn(IntPtr hWnd, IntPtr hRgn, bool redraw);
        [DllImport("user32.dll")]
        public static extern bool DestroyIcon(IntPtr handle);
        [DllImport("user32.dll", SetLastError = true)]
        public static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        /// يخفي النافذة من لقطات الشاشة ومشاركة الشاشة (ويندوز 10 نسخة 2004 فما فوق).
        public static void HideFromCapture(IntPtr hwnd)
        {
            try
            {
                if (!SetWindowDisplayAffinity(hwnd, 0x11)) // WDA_EXCLUDEFROMCAPTURE
                    SetWindowDisplayAffinity(hwnd, 0x01);  // WDA_MONITOR (تظهر سوداء في التصوير)
            }
            catch (Exception) { }
        }

        /// يجبر ويندوز على إعطاء التركيز للنافذة.
        public static void ForceForeground(IntPtr hwnd)
        {
            try
            {
                IntPtr fg = GetForegroundWindow();
                uint pid;
                uint fgThread = fg == IntPtr.Zero ? 0 : GetWindowThreadProcessId(fg, out pid);
                uint cur = GetCurrentThreadId();
                bool attached = false;
                if (fgThread != 0 && fgThread != cur)
                    attached = AttachThreadInput(cur, fgThread, true);
                BringWindowToTop(hwnd);
                SetForegroundWindow(hwnd);
                if (attached) AttachThreadInput(cur, fgThread, false);
            }
            catch (Exception) { }
        }

        public static bool IsOwnWindow(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return false;
            uint pid;
            GetWindowThreadProcessId(hwnd, out pid);
            return pid == (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
        }
    }

    internal static class Ui
    {
        public static readonly Color Bg = Color.FromArgb(16, 11, 9);          // #100B09
        public static readonly Color Border = Color.FromArgb(74, 42, 28);     // #4A2A1C
        public static readonly Color Row = Color.FromArgb(30, 20, 16);        // #1E1410
        public static readonly Color Chip = Color.FromArgb(43, 27, 20);       // #2B1B14
        public static readonly Color Text = Color.FromArgb(255, 255, 255);    // #FFFFFF
        public static readonly Color Dim = Color.FromArgb(212, 185, 170);     // #D4B9AA
        public static readonly Color Green = Color.FromArgb(52, 211, 153);    // #34D399
        public static readonly Color Amber = Color.FromArgb(255, 202, 58);    // #FFCA3A
        public static readonly Color Red = Color.FromArgb(255, 59, 78);       // #FF3B4E
        public static readonly Color Grey = Color.FromArgb(158, 138, 128);    // #9E8A80

        public static GraphicsPath Rounded(RectangleF r, float radius)
        {
            float d = radius * 2f;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            GraphicsPath p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static float Scale(Control c)
        {
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
            {
                return g.DpiX / 96f;
            }
        }

        public static Icon MakeIcon(int size)
        {
            using (Bitmap bmp = new Bitmap(size, size))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);
                    using (GraphicsPath p = Rounded(new RectangleF(0, 0, size, size), size * 0.26f))
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(16, 11, 9)))
                    {
                        g.FillPath(b, p);
                    }
                    float m = size * 0.27f;
                    using (Pen pen = new Pen(Color.FromArgb(236, 114, 43), Math.Max(2f, size * 0.11f)))
                    {
                        g.DrawEllipse(pen, m, m, size - 2 * m, size - 2 * m);
                    }
                }
                IntPtr h = bmp.GetHicon();
                Icon tmp = Icon.FromHandle(h);
                Icon copy = (Icon)tmp.Clone();
                Native.DestroyIcon(h);
                return copy;
            }
        }
    }
}
