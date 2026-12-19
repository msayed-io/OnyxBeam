using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace OnyxBeam
{
    /// تسليم الكود: كتابة مباشرة في النافذة السابقة (دون المرور بالحافظة)، أو نسخ مؤقت للحافظة.
    internal static class Typer
    {
        static System.Windows.Forms.Timer clearTimer;
        static string pending;

        public static void Deliver(string code, IntPtr target)
        {
            if (Cfg.CopyMode)
            {
                CopyTemporarily(code);
                return;
            }
            ThreadPool.QueueUserWorkItem(delegate { TypeIt(code, target); });
        }

        static void TypeIt(string code, IntPtr target)
        {
            try
            {
                if (target != IntPtr.Zero && Native.IsWindow(target)) Native.ForceForeground(target);
                Thread.Sleep(180);
                WaitModifiersUp();
                for (int i = 0; i < code.Length; i++)
                {
                    SendUnicode(code[i]);
                    Thread.Sleep(12);
                }
                if (Cfg.AutoEnter)
                {
                    Thread.Sleep(60);
                    SendVk(0x0D);
                }
            }
            catch (Exception) { }
        }

        static void WaitModifiersUp()
        {
            int[] mods = { 0x10, 0x11, 0x12, 0x5B, 0x5C };
            DateTime end = DateTime.UtcNow.AddMilliseconds(1500);
            while (DateTime.UtcNow < end)
            {
                bool any = false;
                for (int i = 0; i < mods.Length; i++)
                    if ((Native.GetAsyncKeyState(mods[i]) & 0x8000) != 0) any = true;
                if (!any) return;
                Thread.Sleep(30);
            }
        }

        static INPUT MakeKey(ushort vk, ushort scan, uint flags)
        {
            INPUT i = new INPUT();
            i.type = 1; // INPUT_KEYBOARD
            i.U.ki.wVk = vk;
            i.U.ki.wScan = scan;
            i.U.ki.dwFlags = flags;
            i.U.ki.time = 0;
            i.U.ki.dwExtraInfo = IntPtr.Zero;
            return i;
        }

        static void SendUnicode(char c)
        {
            INPUT[] a = new INPUT[2];
            a[0] = MakeKey(0, c, 0x0004);          // KEYEVENTF_UNICODE
            a[1] = MakeKey(0, c, 0x0004 | 0x0002); // + KEYUP
            Native.SendInput(2, a, Marshal.SizeOf(typeof(INPUT)));
        }

        static void SendVk(ushort vk)
        {
            INPUT[] a = new INPUT[2];
            a[0] = MakeKey(vk, 0, 0);
            a[1] = MakeKey(vk, 0, 0x0002);
            Native.SendInput(2, a, Marshal.SizeOf(typeof(INPUT)));
        }

        /// يجب استدعاؤها من خيط الواجهة. تستثني الكود من سجل الحافظة (Win+V) والمزامنة السحابية وتمسحه بعد 20 ثانية.
        static void CopyTemporarily(string code)
        {
            try
            {
                DataObject d = new DataObject();
                d.SetData(DataFormats.UnicodeText, code);
                d.SetData("ExcludeClipboardContentFromMonitorProcessing", new MemoryStream(new byte[] { 1, 0, 0, 0 }));
                d.SetData("CanIncludeInClipboardHistory", new MemoryStream(new byte[] { 0, 0, 0, 0 }));
                d.SetData("CanUploadToCloudClipboard", new MemoryStream(new byte[] { 0, 0, 0, 0 }));
                Clipboard.SetDataObject(d, true, 5, 50);
                pending = code;
                if (clearTimer == null)
                {
                    clearTimer = new System.Windows.Forms.Timer();
                    clearTimer.Interval = 20000;
                    clearTimer.Tick += delegate
                    {
                        clearTimer.Stop();
                        try
                        {
                            if (pending != null && Clipboard.ContainsText() && Clipboard.GetText() == pending) Clipboard.Clear();
                        }
                        catch (Exception) { }
                        pending = null;
                    };
                }
                clearTimer.Stop();
                clearTimer.Start();
            }
            catch (Exception) { }
        }
    }
}
