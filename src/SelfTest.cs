using System;
using System.Collections.Generic;
using System.Text;
using System.Windows.Forms;

namespace OnyxBeam
{
    /// اختبار ذاتي: يتحقق أن التشفير وتوليد الـ QR يطابقان المرجع المُختبَر (متجهات اختبار ثابتة). شغّله بـ: OnyxBeam.exe --selftest
    internal static class SelfTest
    {
        static readonly List<string> Lines = new List<string>();
        static int fails;

        static void Check(string name, bool ok)
        {
            Lines.Add((ok ? "✓  " : "✗  ") + name);
            if (!ok) fails++;
        }

        static bool Hex(byte[] b, string hex) { return Crypto.ToHex(b) == hex; }

        public static void Run()
        {
            Run(true);
        }

        public static int Run(bool showDialog)
        {
            Lines.Clear();
            fails = 0;
            byte[] K = Crypto.FromHex("000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f");
            byte[] pcId = Crypto.FromHex("6465666768696a6b6c6d6e6f70717273");
            byte[] nc = Crypto.FromHex("101112131415161718191a1b1c1d1e1f");
            byte[] np = Crypto.FromHex("c8c9cacbcccdcecfd0d1d2d3d4d5d6d7");
            byte[] iv = Crypto.FromHex("32333435363738393a3b3c3d3e3f4041");
            try
            {
                Check("مفتاح التوثيق (HKDF)", Hex(Crypto.AuthKey(K), "99e9ea5f1ce3bbd0a19ae56d9f721fe83a14b2b20350463ee39526268a66f903"));
                Check("رسالة HELLO", Hex(Crypto.Hello(K, pcId, nc), "016465666768696a6b6c6d6e6f70717273101112131415161718191a1b1c1d1e1fed54de607fbb5b2e8bf399cb08b7a136cf9dcdf847f02c01c332dd6562a2b4a7"));
                Check("رسالة WELCOME", Hex(Crypto.Welcome(K, nc, np), "02c8c9cacbcccdcecfd0d1d2d3d4d5d6d7abb1694f79e1c9c072014681eb21bd17e3517c277895d56e3e61d5635b741ba7"));
                byte[] enc;
                byte[] mac;
                Crypto.SessionKeys(K, nc, np, out enc, out mac);
                Check("مفاتيح الجلسة", Hex(enc, "96f70d2746effb29bde7b753946d130414a3ce9d41f14f0cf1b26dfe910cf3be") && Hex(mac, "9551b66167220bed46b979418faf68da3051c4028eef6889fdff06e0ee87ad64"));
                byte[] plain = Encoding.UTF8.GetBytes("{\"t\":\"search\",\"id\":1,\"q\":\"git\"}");
                byte[] sealed1 = Crypto.Seal(enc, mac, Crypto.DirPc, 0, plain, iv);
                Check("تشفير الإطار", Hex(sealed1, "32333435363738393a3b3c3d3e3f4041e5db237aa59ca2827b2299292644666ae21909d4b7e0e3c16f1659c9a7c7961c4e89c993c987ebcd43b73d08ba431617082f2d319078f1cab44c50bb8bc176e9"));
                Check("فك التشفير", Encoding.UTF8.GetString(Crypto.Open(enc, mac, Crypto.DirPc, 0, sealed1)) == "{\"t\":\"search\",\"id\":1,\"q\":\"git\"}");
                bool tamperCaught = false;
                try
                {
                    byte[] bad = (byte[])sealed1.Clone();
                    bad[20] ^= 1;
                    Crypto.Open(enc, mac, Crypto.DirPc, 0, bad);
                }
                catch (Exception) { tamperCaught = true; }
                Check("كشف العبث بالرسالة", tamperCaught);
                bool replayCaught = false;
                try { Crypto.Open(enc, mac, Crypto.DirPc, 1, sealed1); }
                catch (Exception) { replayCaught = true; }
                Check("كشف إعادة الإرسال", replayCaught);
                byte[] ak = Crypto.AuthKey(K);
                byte[] n8 = Crypto.FromHex("0001020304050607");
                byte[] probe = Crypto.Concat(Crypto.Ascii("OBMD"), pcId, n8, Crypto.Sub(Crypto.Hmac(ak, Crypto.Ascii("OBMD"), pcId, n8), 0, 16));
                Check("حزمة الاكتشاف", Hex(probe, "4f424d446465666768696a6b6c6d6e6f707172730001020304050607e72c25f1bf8c575da6ecd8a3fccbe0ba"));
                byte[] p2 = new byte[] { 0xBA, 0x26 };
                byte[] reply = Crypto.Concat(Crypto.Ascii("OBMR"), n8, p2, Crypto.Sub(Crypto.Hmac(ak, Crypto.Ascii("OBMR"), n8, p2), 0, 16));
                Check("رد الاكتشاف", Hex(reply, "4f424d520001020304050607ba261309eb0695263e7b3911f66816d73ac9"));
                string uri = "onyxbeam://pair?v=1&i=" + Crypto.ToHex(pcId) + "&k=" + Crypto.B64Url(K) + "&n=" + Uri.EscapeDataString("لابتوب أحمد");
                Check("رابط الربط", uri == "onyxbeam://pair?v=1&i=6465666768696a6b6c6d6e6f70717273&k=AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8&n=%D9%84%D8%A7%D8%A8%D8%AA%D9%88%D8%A8%20%D8%A3%D8%AD%D9%85%D8%AF");
                Check("QR للرابط", QrCode.Fingerprint(QrCode.Encode(uri)) == "b5e6801dfa03fa222b3ebc93ce08c1e32ab5cf89b8c892183a693737fc07b90f");
                Check("QR طويل (إصدار 10)", QrCode.Fingerprint(QrCode.Encode(Repeat("OnyxBeam", 25))) == "344901985b076268479abfe6aab907d5ef47ebdfc7a97b86cb28cb56bc2ef05d");
                Check("QR قصير (إصدار 1)", QrCode.Fingerprint(QrCode.Encode("A")) == "2092585037e9da5651bc5530c31a5a1faebf5717f680e96bd47ad1394a60eeed");
            }
            catch (Exception ex)
            {
                Check("استثناء غير متوقع: " + ex.GetType().Name + " — " + ex.Message, false);
            }
            try
            {
                Cfg.Load(true);
                DemoPhone.Start();
                PhoneLink l = new PhoneLink(Cfg.Key, Cfg.PcId);
                string err;
                bool ok = l.ConnectTo("127.0.0.1", 47654, out err);
                Check("اتصال مشفّر بالموبايل التجريبي", ok && l.PhoneName.Length > 0);
                if (ok)
                {
                    Dictionary<string, object> m = new Dictionary<string, object>();
                    m["t"] = "search";
                    m["q"] = "git";
                    Dictionary<string, object> r = l.Request(m, 3000, null);
                    List<Dictionary<string, object>> items = Json.Items(r, "items");
                    Check("بحث عن حساب", items.Count == 1 && Json.Str(items[0], "n") == "GitHub");
                    Dictionary<string, object> m2 = new Dictionary<string, object>();
                    m2["t"] = "code";
                    m2["a"] = "a1";
                    Dictionary<string, object> r2 = l.Request(m2, 4000, null);
                    string code = Json.Str(r2, "code");
                    Check("طلب كود 6 أرقام", Json.Bool(r2, "ok") && code.Length == 6);
                    l.Close();
                }
            }
            catch (Exception ex)
            {
                Check("اختبار الاتصال التجريبي فشل: " + ex.Message, false);
            }
            string head = fails == 0 ? "نجحت كل الاختبارات ✓" : "فشل " + fails + " اختبار ✗ — صوّر هذه النافذة وأرسلها لي";
            if (showDialog)
            {
                MessageBox.Show(head + "\n\n" + string.Join("\n", Lines.ToArray()), "Onyx Beam — الاختبار الذاتي",
                    MessageBoxButtons.OK, fails == 0 ? MessageBoxIcon.Information : MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button1, MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign);
            }
            else
            {
                Console.WriteLine(head);
                for (int i = 0; i < Lines.Count; i++) Console.WriteLine(Lines[i]);
            }
            return fails;
        }

        static string Repeat(string s, int n)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < n; i++) sb.Append(s);
            return sb.ToString();
        }
    }
}
