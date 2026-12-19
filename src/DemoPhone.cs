using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace OnyxBeam
{
    /// موبايل تجريبي داخل نفس البرنامج (للتجربة بدون تطبيق Onyx): يشتغل فقط مع الخيار --demo على 127.0.0.1.
    internal static class DemoPhone
    {
        sealed class Account
        {
            public string Id;
            public string Name;
            public string User;
            public byte[] Secret;
            public bool Secure;
        }

        static readonly List<Account> Accounts = new List<Account>();
        static TcpListener listener;

        static DemoPhone()
        {
            Add("a1", "GitHub", "ahmed-dev", "demo-secret-github", false);
            Add("a2", "Google", "ahmed@example.com", "demo-secret-google", false);
            Add("a3", "Microsoft", "ahmed@outlook.com", "demo-secret-microsoft", false);
            Add("a4", "Binance", "ahmed.trader", "demo-secret-binance", true);
            Add("a5", "Cloudflare", "ops@example.com", "demo-secret-cloudflare", false);
            Add("a6", "حساب البنك", "0100-demo", "demo-secret-bank", true);
        }

        static void Add(string id, string name, string user, string secret, bool secure)
        {
            Account a = new Account();
            a.Id = id;
            a.Name = name;
            a.User = user;
            a.Secret = Encoding.ASCII.GetBytes(secret);
            a.Secure = secure;
            Accounts.Add(a);
        }

        public static void Start()
        {
            listener = new TcpListener(IPAddress.Loopback, 47654);
            listener.Start();
            Thread t = new Thread(Loop);
            t.IsBackground = true;
            t.Start();
        }

        static void Loop()
        {
            while (true)
            {
                TcpClient c;
                try { c = listener.AcceptTcpClient(); }
                catch (Exception) { return; }
                ThreadPool.QueueUserWorkItem(Handle, c);
            }
        }

        static string Totp(byte[] secret)
        {
            long ctr = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds / 30;
            byte[] msg = new byte[8];
            for (int i = 7; i >= 0; i--) { msg[i] = (byte)(ctr & 0xFF); ctr >>= 8; }
            using (HMACSHA1 h = new HMACSHA1(secret))
            {
                byte[] hash = h.ComputeHash(msg);
                int o = hash[19] & 0xF;
                int bin = ((hash[o] & 0x7F) << 24) | ((hash[o + 1] & 0xFF) << 16) | ((hash[o + 2] & 0xFF) << 8) | (hash[o + 3] & 0xFF);
                return (bin % 1000000).ToString("D6");
            }
        }

        static void Handle(object state)
        {
            TcpClient c = (TcpClient)state;
            try
            {
                NetworkStream ns = c.GetStream();
                byte[] h = FrameIO.Read(ns, 3000);
                if (h.Length != 65 || h[0] != 1) return;
                byte[] pc = Crypto.Sub(h, 1, 16);
                if (!Crypto.Equal(pc, Cfg.PcId)) { FrameIO.Write(ns, new byte[] { 3, 1 }); return; }
                byte[] nc = Crypto.Sub(h, 17, 16);
                byte[] tag = Crypto.Sub(h, 33, 32);
                byte[] exp = Crypto.Hmac(Crypto.AuthKey(Cfg.Key), new byte[] { 1 }, pc, nc);
                if (!Crypto.Equal(tag, exp)) return;
                byte[] np = Crypto.Random(16);
                FrameIO.Write(ns, Crypto.Welcome(Cfg.Key, nc, np));
                byte[] enc;
                byte[] mac;
                Crypto.SessionKeys(Cfg.Key, nc, np, out enc, out mac);
                ulong sseq = 0;
                ulong rseq = 0;
                Dictionary<string, object> hello = new Dictionary<string, object>();
                hello["t"] = "hello";
                hello["name"] = "موبايل تجريبي";
                hello["v"] = 1;
                FrameIO.Write(ns, Crypto.Seal(enc, mac, Crypto.DirPhone, sseq++, Encoding.UTF8.GetBytes(Json.Write(hello)), null));
                while (true)
                {
                    byte[] frame = FrameIO.Read(ns, Timeout.Infinite);
                    byte[] plain = Crypto.Open(enc, mac, Crypto.DirPc, rseq++, frame);
                    Dictionary<string, object> m = Json.Read(Encoding.UTF8.GetString(plain));
                    string t = Json.Str(m, "t");
                    int id = Json.Int(m, "id");
                    List<Dictionary<string, object>> replies = new List<Dictionary<string, object>>();
                    int delay = 0;
                    if (t == "search")
                    {
                        string q = Json.Str(m, "q").ToLowerInvariant();
                        List<object> items = new List<object>();
                        for (int i = 0; i < Accounts.Count && items.Count < 5; i++)
                        {
                            Account a = Accounts[i];
                            if (q.Length == 0 || a.Name.ToLowerInvariant().Contains(q) || a.User.ToLowerInvariant().Contains(q))
                            {
                                Dictionary<string, object> it = new Dictionary<string, object>();
                                it["a"] = a.Id;
                                it["n"] = a.Name;
                                it["u"] = a.User;
                                items.Add(it);
                            }
                        }
                        Dictionary<string, object> r = new Dictionary<string, object>();
                        r["t"] = "results";
                        r["id"] = id;
                        r["items"] = items;
                        replies.Add(r);
                    }
                    else if (t == "code")
                    {
                        Account found = null;
                        string aid = Json.Str(m, "a");
                        for (int i = 0; i < Accounts.Count; i++) if (Accounts[i].Id == aid) found = Accounts[i];
                        Dictionary<string, object> p = new Dictionary<string, object>();
                        p["t"] = "pending";
                        p["id"] = id;
                        replies.Add(p);
                        Dictionary<string, object> r = new Dictionary<string, object>();
                        r["t"] = "code";
                        r["id"] = id;
                        if (found == null) { r["ok"] = false; r["err"] = "notfound"; }
                        else { r["ok"] = true; r["code"] = Totp(found.Secret); r["secs"] = 30 - (int)(DateTime.UtcNow.Second % 30); delay = found.Secure ? 2200 : 300; }
                        replies.Add(r);
                    }
                    else if (t == "qr")
                    {
                        Dictionary<string, object> p = new Dictionary<string, object>();
                        p["t"] = "pending";
                        p["id"] = id;
                        replies.Add(p);
                        Dictionary<string, object> r = new Dictionary<string, object>();
                        r["t"] = "qr";
                        r["id"] = id;
                        r["ok"] = true;
                        r["name"] = "حساب تجريبي";
                        replies.Add(r);
                        delay = 700;
                    }
                    else if (t == "ping")
                    {
                        Dictionary<string, object> r = new Dictionary<string, object>();
                        r["t"] = "pong";
                        replies.Add(r);
                    }
                    for (int i = 0; i < replies.Count; i++)
                    {
                        if (i == replies.Count - 1 && delay > 0 && replies.Count > 1) Thread.Sleep(delay);
                        FrameIO.Write(ns, Crypto.Seal(enc, mac, Crypto.DirPhone, sseq++, Encoding.UTF8.GetBytes(Json.Write(replies[i])), null));
                    }
                }
            }
            catch (Exception) { }
            finally
            {
                try { c.Close(); } catch (Exception) { }
            }
        }
    }
}
