using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace OnyxBeam
{
    internal static class Json
    {
        static JavaScriptSerializer Ser()
        {
            JavaScriptSerializer s = new JavaScriptSerializer();
            s.MaxJsonLength = int.MaxValue;
            return s;
        }

        public static string Write(object o) { return Ser().Serialize(o); }

        public static Dictionary<string, object> Read(string s)
        {
            return Ser().DeserializeObject(s) as Dictionary<string, object>;
        }

        public static string Str(Dictionary<string, object> d, string k)
        {
            object v;
            if (d != null && d.TryGetValue(k, out v) && v != null) return Convert.ToString(v);
            return "";
        }

        public static int Int(Dictionary<string, object> d, string k)
        {
            object v;
            if (d != null && d.TryGetValue(k, out v) && v != null)
            {
                try { return Convert.ToInt32(v); } catch (Exception) { }
            }
            return 0;
        }

        public static bool Bool(Dictionary<string, object> d, string k)
        {
            object v;
            if (d != null && d.TryGetValue(k, out v) && v is bool) return (bool)v;
            return false;
        }

        public static List<Dictionary<string, object>> Items(Dictionary<string, object> d, string k)
        {
            List<Dictionary<string, object>> res = new List<Dictionary<string, object>>();
            object v;
            if (d == null || !d.TryGetValue(k, out v) || v == null || v is string) return res;
            IEnumerable e = v as IEnumerable;
            if (e == null) return res;
            foreach (object o in e)
            {
                Dictionary<string, object> dd = o as Dictionary<string, object>;
                if (dd != null) res.Add(dd);
            }
            return res;
        }
    }

    internal static class FrameIO
    {
        public const int MaxFrame = 4 * 1024 * 1024;

        public static void Write(NetworkStream ns, byte[] body)
        {
            int n = body.Length;
            byte[] hdr = new byte[] { (byte)(n >> 24), (byte)(n >> 16), (byte)(n >> 8), (byte)n };
            ns.Write(hdr, 0, 4);
            ns.Write(body, 0, n);
            ns.Flush();
        }

        static byte[] Exact(NetworkStream ns, int n)
        {
            byte[] b = new byte[n];
            int o = 0;
            while (o < n)
            {
                int r = ns.Read(b, o, n - o);
                if (r <= 0) throw new IOException("closed");
                o += r;
            }
            return b;
        }

        public static byte[] Read(NetworkStream ns, int timeoutMs)
        {
            ns.ReadTimeout = timeoutMs;
            byte[] h = Exact(ns, 4);
            int n = (h[0] << 24) | (h[1] << 16) | (h[2] << 8) | h[3];
            if (n < 0 || n > MaxFrame) throw new InvalidDataException("frame too big");
            return Exact(ns, n);
        }
    }

    /// اتصال مشفّر واحد بالموبايل (طلب/رد بالتتابع).
    internal sealed class PhoneLink
    {
        public const int UdpPort = 47653;

        readonly byte[] key;
        readonly byte[] pcId;
        TcpClient tcp;
        NetworkStream ns;
        byte[] enc;
        byte[] mac;
        ulong sseq;
        ulong rseq;
        int reqId;
        readonly object sync = new object();

        public volatile bool Connected;
        public string PhoneName = "";
        public string Host = "";
        public int Port;
        public DateTime LastUse = DateTime.UtcNow;

        public PhoneLink(byte[] key, byte[] pcId)
        {
            this.key = key;
            this.pcId = pcId;
        }

        public bool ConnectTo(string host, int port, out string err)
        {
            Close();
            err = "";
            try
            {
                TcpClient c = new TcpClient();
                IAsyncResult ar = c.BeginConnect(host, port, null, null);
                if (!ar.AsyncWaitHandle.WaitOne(1500))
                {
                    try { c.Close(); } catch (Exception) { }
                    err = "timeout";
                    return false;
                }
                c.EndConnect(ar);
                c.NoDelay = true;
                tcp = c;
                ns = c.GetStream();
                Handshake();
                Host = host;
                Port = port;
                Connected = true;
                LastUse = DateTime.UtcNow;
                return true;
            }
            catch (Exception ex)
            {
                err = ex.Message;
                Close();
                return false;
            }
        }

        void Handshake()
        {
            byte[] nc = Crypto.Random(16);
            FrameIO.Write(ns, Crypto.Hello(key, pcId, nc));
            byte[] w = FrameIO.Read(ns, 3000);
            if (w.Length == 2 && w[0] == 3) throw new IOException("rejected");
            if (w.Length != 49 || w[0] != 2) throw new IOException("bad welcome");
            byte[] np = Crypto.Sub(w, 1, 16);
            byte[] tag = Crypto.Sub(w, 17, 32);
            byte[] exp = Crypto.Hmac(Crypto.AuthKey(key), new byte[] { 2 }, nc, np);
            if (!Crypto.Equal(tag, exp)) throw new IOException("phone auth failed");
            byte[] e2;
            byte[] m2;
            Crypto.SessionKeys(key, nc, np, out e2, out m2);
            enc = e2;
            mac = m2;
            sseq = 0;
            rseq = 0;
            Dictionary<string, object> hello = ReadMsg(3000);
            if (Json.Str(hello, "t") == "hello") PhoneName = Json.Str(hello, "name");
        }

        void SendMsg(Dictionary<string, object> m)
        {
            byte[] plain = Encoding.UTF8.GetBytes(Json.Write(m));
            ulong s = sseq;
            sseq++;
            FrameIO.Write(ns, Crypto.Seal(enc, mac, Crypto.DirPc, s, plain, null));
        }

        Dictionary<string, object> ReadMsg(int timeoutMs)
        {
            byte[] frame = FrameIO.Read(ns, timeoutMs);
            ulong s = rseq;
            rseq++;
            byte[] plain = Crypto.Open(enc, mac, Crypto.DirPhone, s, frame);
            Dictionary<string, object> d = Json.Read(Encoding.UTF8.GetString(plain));
            if (d == null) throw new InvalidDataException("bad json");
            return d;
        }

        /// يرسل طلبا وينتظر الرد المطابق. onStatus تُستدعى بـ "pending" عندما ينتظر الموبايل تأكيد المستخدم.
        public Dictionary<string, object> Request(Dictionary<string, object> msg, int timeoutMs, Action<string> onStatus)
        {
            lock (sync)
            {
                if (!Connected) throw new IOException("not connected");
                int id = ++reqId;
                msg["id"] = id;
                SendMsg(msg);
                DateTime end = DateTime.UtcNow.AddMilliseconds(timeoutMs);
                while (true)
                {
                    int left = (int)(end - DateTime.UtcNow).TotalMilliseconds;
                    if (left <= 0) throw new TimeoutException();
                    Dictionary<string, object> r;
                    try
                    {
                        r = ReadMsg(left);
                    }
                    catch (Exception ex)
                    {
                        bool timedOut = ex.InnerException is SocketException &&
                            ((SocketException)ex.InnerException).SocketErrorCode == SocketError.TimedOut;
                        Close();
                        if (timedOut) throw new TimeoutException();
                        throw;
                    }
                    LastUse = DateTime.UtcNow;
                    string t = Json.Str(r, "t");
                    if (t == "bye")
                    {
                        Close();
                        throw new IOException("bye");
                    }
                    if (t == "pending")
                    {
                        if (onStatus != null) onStatus("pending");
                        continue;
                    }
                    if (Json.Int(r, "id") == id) return r;
                }
            }
        }

        public void Close()
        {
            Connected = false;
            try { if (ns != null) ns.Close(); } catch (Exception) { }
            try { if (tcp != null) tcp.Close(); } catch (Exception) { }
        }

        // ---------------- الاكتشاف عبر UDP ----------------
        static List<IPAddress> BroadcastTargets()
        {
            List<IPAddress> list = new List<IPAddress>();
            list.Add(IPAddress.Broadcast);
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (UnicastIPAddressInformation ua in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork || ua.IPv4Mask == null) continue;
                        byte[] ip = ua.Address.GetAddressBytes();
                        byte[] mk = ua.IPv4Mask.GetAddressBytes();
                        byte[] bc = new byte[4];
                        for (int i = 0; i < 4; i++) bc[i] = (byte)(ip[i] | (~mk[i] & 0xFF));
                        list.Add(new IPAddress(bc));
                    }
                }
            }
            catch (Exception) { }
            return list;
        }

        public static IPEndPoint Discover(byte[] key, byte[] pcId, int timeoutMs)
        {
            try
            {
                byte[] ak = Crypto.AuthKey(key);
                byte[] nonce = Crypto.Random(8);
                byte[] probe = Crypto.Concat(Crypto.Ascii("OBMD"), pcId, nonce,
                    Crypto.Sub(Crypto.Hmac(ak, Crypto.Ascii("OBMD"), pcId, nonce), 0, 16));
                List<IPAddress> targets = BroadcastTargets();
                using (UdpClient udp = new UdpClient(new IPEndPoint(IPAddress.Any, 0)))
                {
                    udp.EnableBroadcast = true;
                    DateTime end = DateTime.UtcNow.AddMilliseconds(timeoutMs);
                    while (DateTime.UtcNow < end)
                    {
                        for (int i = 0; i < targets.Count; i++)
                        {
                            try { udp.Send(probe, probe.Length, new IPEndPoint(targets[i], UdpPort)); }
                            catch (Exception) { }
                        }
                        DateTime sliceEnd = DateTime.UtcNow.AddMilliseconds(600);
                        while (DateTime.UtcNow < sliceEnd && DateTime.UtcNow < end)
                        {
                            int left = (int)(sliceEnd - DateTime.UtcNow).TotalMilliseconds;
                            if (left < 20) break;
                            udp.Client.ReceiveTimeout = left;
                            IPEndPoint from = new IPEndPoint(IPAddress.Any, 0);
                            byte[] d;
                            try { d = udp.Receive(ref from); }
                            catch (SocketException) { break; }
                            if (d.Length != 30) continue;
                            if (d[0] != (byte)'O' || d[1] != (byte)'B' || d[2] != (byte)'M' || d[3] != (byte)'R') continue;
                            byte[] n2 = Crypto.Sub(d, 4, 8);
                            if (!Crypto.Equal(n2, nonce)) continue;
                            byte[] port2 = Crypto.Sub(d, 12, 2);
                            byte[] tag = Crypto.Sub(d, 14, 16);
                            byte[] exp = Crypto.Sub(Crypto.Hmac(ak, Crypto.Ascii("OBMR"), n2, port2), 0, 16);
                            if (!Crypto.Equal(tag, exp)) continue;
                            int port = (port2[0] << 8) | port2[1];
                            return new IPEndPoint(from.Address, port);
                        }
                    }
                }
            }
            catch (Exception) { }
            return null;
        }
    }

    /// نقطة الوصول الوحيدة للاتصال الحالي بالموبايل.
    internal static class Beam
    {
        static readonly object Gate = new object();
        public static PhoneLink Link;

        public static bool Connected
        {
            get { PhoneLink l = Link; return l != null && l.Connected; }
        }

        public static bool EnsureConnected(out string err)
        {
            err = "";
            lock (Gate)
            {
                if (!Cfg.IsPaired) { err = "not-paired"; return false; }
                if (Link != null && Link.Connected) return true;
                if (Link == null) Link = new PhoneLink(Cfg.Key, Cfg.PcId);
                string e1;
                if (Cfg.LastIp.Length > 0 && Link.ConnectTo(Cfg.LastIp, Cfg.Port, out e1)) return true;
                IPEndPoint ep = PhoneLink.Discover(Cfg.Key, Cfg.PcId, 2500);
                if (ep == null) { err = "not-found"; return false; }
                string e2;
                if (Link.ConnectTo(ep.Address.ToString(), ep.Port, out e2))
                {
                    Cfg.LastIp = ep.Address.ToString();
                    Cfg.Port = ep.Port;
                    Cfg.Save();
                    return true;
                }
                err = (e2 == "rejected" || e2 == "phone auth failed") ? e2 : "unreachable";
                return false;
            }
        }

        public static Dictionary<string, object> Call(Dictionary<string, object> msg, int timeoutMs, Action<string> onStatus)
        {
            PhoneLink l = Link;
            if (l == null || !l.Connected) throw new IOException("not connected");
            return l.Request(msg, timeoutMs, onStatus);
        }

        public static void Abort()
        {
            PhoneLink l = Link;
            if (l != null) l.Close();
        }

        public static void Reset()
        {
            lock (Gate)
            {
                if (Link != null) Link.Close();
                Link = null;
            }
        }

        public static void CloseIfIdle(int seconds)
        {
            PhoneLink l = Link;
            if (l != null && l.Connected && (DateTime.UtcNow - l.LastUse).TotalSeconds > seconds) l.Close();
        }
    }
}
