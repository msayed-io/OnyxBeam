using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace OnyxBeam
{
    /// الإعدادات تُحفظ في %APPDATA%\OnyxBeam\config.ini
    /// مفتاح الربط فقط محفوظ ومحمي بـ DPAPI (مرتبط بحساب ويندوز الحالي). لا توجد أي أسرار حسابات هنا.
    internal static class Cfg
    {
        public static bool Ephemeral;
        public static byte[] PcId;
        public static byte[] Key;
        public static string PcName = "PC";
        public static string PhoneName = "";
        public static string LastIp = "";
        public static int Port = 47654;
        public static string HotkeyBar = "Ctrl+Alt+O";
        public static string HotkeyQr = "Ctrl+Alt+Q";
        public static bool AutoEnter = true;
        public static bool CopyMode = false;

        static readonly byte[] Entropy = Encoding.ASCII.GetBytes("OnyxBeam.cfg.v1");

        public static string Dir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OnyxBeam"); }
        }

        public static string FilePath
        {
            get { return Path.Combine(Dir, "config.ini"); }
        }

        public static bool IsPaired
        {
            get { return Key != null; }
        }

        public static void Load(bool demo)
        {
            string mn = Environment.MachineName;
            PcName = mn.Length > 16 ? mn.Substring(0, 16) : mn;
            if (demo)
            {
                Ephemeral = true;
                using (SHA256 sha = SHA256.Create())
                {
                    PcId = Crypto.Sub(sha.ComputeHash(Encoding.ASCII.GetBytes("onyx-demo-pc")), 0, 16);
                    Key = sha.ComputeHash(Encoding.ASCII.GetBytes("onyx-demo-key"));
                }
                LastIp = "127.0.0.1";
                PhoneName = "موبايل تجريبي";
                return;
            }
            try
            {
                if (File.Exists(FilePath))
                {
                    string[] lines = File.ReadAllLines(FilePath, Encoding.UTF8);
                    for (int i = 0; i < lines.Length; i++)
                    {
                        string ln = lines[i].Trim();
                        if (ln.Length == 0 || ln.StartsWith("#")) continue;
                        int eq = ln.IndexOf('=');
                        if (eq <= 0) continue;
                        string k = ln.Substring(0, eq).Trim().ToLowerInvariant();
                        string v = ln.Substring(eq + 1).Trim();
                        Apply(k, v);
                    }
                }
            }
            catch (Exception) { }
            if (PcId == null || PcId.Length != 16)
            {
                PcId = Crypto.Random(16);
                Save();
            }
        }

        static void Apply(string k, string v)
        {
            int n;
            switch (k)
            {
                case "pc_id": try { PcId = Crypto.FromHex(v); } catch (Exception) { } break;
                case "key_dpapi":
                    try
                    {
                        byte[] raw = ProtectedData.Unprotect(Convert.FromBase64String(v), Entropy, DataProtectionScope.CurrentUser);
                        if (raw.Length == 32) Key = raw;
                    }
                    catch (Exception) { Key = null; }
                    break;
                case "phone_name": PhoneName = v; break;
                case "last_ip": LastIp = v; break;
                case "port": if (int.TryParse(v, out n) && n > 0 && n < 65536) Port = n; break;
                case "hotkey_bar": if (v.Length > 0) HotkeyBar = v; break;
                case "hotkey_qr": if (v.Length > 0) HotkeyQr = v; break;
                case "auto_enter": AutoEnter = (v == "1"); break;
                case "copy_mode": CopyMode = (v == "1"); break;
            }
        }

        public static void Save()
        {
            if (Ephemeral) return;
            try
            {
                Directory.CreateDirectory(Dir);
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("# إعدادات Onyx Beam — عدّل هنا ثم أعد تشغيل الأداة (خروج من أيقونة الشريط ثم تشغيلها مرة أخرى)");
                sb.AppendLine("# الاختصارات: Ctrl / Alt / Shift / Win + حرف أو رقم أو F1..F12، مثال: Ctrl+Alt+O");
                sb.AppendLine("hotkey_bar=" + HotkeyBar);
                sb.AppendLine("hotkey_qr=" + HotkeyQr);
                sb.AppendLine("# 1 = اضغط Enter تلقائيا بعد كتابة الكود، 0 = لا");
                sb.AppendLine("auto_enter=" + (AutoEnter ? "1" : "0"));
                sb.AppendLine("# 1 = انسخ الكود للحافظة (يُمسح بعد 20 ثانية) بدل كتابته مباشرة");
                sb.AppendLine("copy_mode=" + (CopyMode ? "1" : "0"));
                sb.AppendLine("# منفذ الاتصال بالموبايل (لا تغيّره إلا إذا غيّرته في التطبيق)");
                sb.AppendLine("port=" + Port);
                sb.AppendLine();
                sb.AppendLine("# ---- بيانات الربط (لا تعدّلها يدويا) ----");
                sb.AppendLine("pc_id=" + Crypto.ToHex(PcId));
                if (Key != null)
                    sb.AppendLine("key_dpapi=" + Convert.ToBase64String(ProtectedData.Protect(Key, Entropy, DataProtectionScope.CurrentUser)));
                sb.AppendLine("phone_name=" + PhoneName);
                sb.AppendLine("last_ip=" + LastIp);
                File.WriteAllText(FilePath, sb.ToString(), new UTF8Encoding(false));
            }
            catch (Exception) { }
        }

        public static void SetPaired(byte[] key, string phoneName, string ip, int port)
        {
            Key = key;
            PhoneName = phoneName == null ? "" : phoneName;
            LastIp = ip;
            Port = port;
            Save();
        }

        public static void Unpair()
        {
            Key = null;
            PhoneName = "";
            LastIp = "";
            Save();
        }
    }
}
