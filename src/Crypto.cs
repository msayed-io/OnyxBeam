using System;
using System.Security.Cryptography;
using System.Text;

namespace OnyxBeam
{
    /// كل التشفير هنا: HKDF-SHA256 + HMAC-SHA256 + AES-256-CBC (تشفير ثم توثيق).
    internal static class Crypto
    {
        static readonly RandomNumberGenerator Rng = RandomNumberGenerator.Create();
        public static readonly byte[] Salt = Encoding.ASCII.GetBytes("OnyxBeam/v1/salt");
        public const byte DirPc = 0x43;
        public const byte DirPhone = 0x50;

        public static byte[] Random(int n)
        {
            byte[] b = new byte[n];
            lock (Rng) { Rng.GetBytes(b); }
            return b;
        }

        public static byte[] Ascii(string s) { return Encoding.ASCII.GetBytes(s); }

        public static byte[] Concat(params byte[][] parts)
        {
            int total = 0;
            for (int i = 0; i < parts.Length; i++) total += parts[i].Length;
            byte[] r = new byte[total];
            int pos = 0;
            for (int i = 0; i < parts.Length; i++)
            {
                Buffer.BlockCopy(parts[i], 0, r, pos, parts[i].Length);
                pos += parts[i].Length;
            }
            return r;
        }

        public static byte[] Sub(byte[] a, int off, int len)
        {
            byte[] r = new byte[len];
            Buffer.BlockCopy(a, off, r, 0, len);
            return r;
        }

        public static bool Equal(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            int d = 0;
            for (int i = 0; i < a.Length; i++) d |= a[i] ^ b[i];
            return d == 0;
        }

        public static byte[] Hmac(byte[] key, params byte[][] parts)
        {
            byte[] data = Concat(parts);
            using (HMACSHA256 h = new HMACSHA256(key))
            {
                return h.ComputeHash(data);
            }
        }

        public static byte[] Hkdf(byte[] ikm, byte[] salt, byte[] info, int length)
        {
            byte[] prk = Hmac(salt, ikm);
            byte[] okm = new byte[length];
            byte[] t = new byte[0];
            int pos = 0;
            byte counter = 1;
            while (pos < length)
            {
                t = Hmac(prk, t, info, new byte[] { counter });
                int n = Math.Min(t.Length, length - pos);
                Buffer.BlockCopy(t, 0, okm, pos, n);
                pos += n;
                counter++;
            }
            return okm;
        }

        public static byte[] AuthKey(byte[] k)
        {
            return Hkdf(k, Salt, Ascii("auth"), 32);
        }

        public static byte[] Hello(byte[] k, byte[] pcId, byte[] nonceC)
        {
            byte[] tag = Hmac(AuthKey(k), new byte[] { 1 }, pcId, nonceC);
            return Concat(new byte[] { 1 }, pcId, nonceC, tag);
        }

        public static byte[] Welcome(byte[] k, byte[] nonceC, byte[] nonceP)
        {
            byte[] tag = Hmac(AuthKey(k), new byte[] { 2 }, nonceC, nonceP);
            return Concat(new byte[] { 2 }, nonceP, tag);
        }

        public static void SessionKeys(byte[] k, byte[] nonceC, byte[] nonceP, out byte[] enc, out byte[] mac)
        {
            byte[] km = Hkdf(k, Concat(nonceC, nonceP), Ascii("session"), 64);
            enc = Sub(km, 0, 32);
            mac = Sub(km, 32, 32);
        }

        static byte[] SeqBytes(ulong seq)
        {
            byte[] b = new byte[8];
            for (int i = 7; i >= 0; i--) { b[i] = (byte)(seq & 0xFF); seq >>= 8; }
            return b;
        }

        public static byte[] Seal(byte[] enc, byte[] mac, byte dir, ulong seq, byte[] plain, byte[] iv)
        {
            if (iv == null) iv = Random(16);
            byte[] ct;
            using (Aes aes = Aes.Create())
            {
                aes.Key = enc;
                aes.IV = iv;
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.PKCS7;
                using (ICryptoTransform t = aes.CreateEncryptor())
                {
                    ct = t.TransformFinalBlock(plain, 0, plain.Length);
                }
            }
            byte[] tag = Hmac(mac, new byte[] { dir }, SeqBytes(seq), iv, ct);
            return Concat(iv, ct, tag);
        }

        public static byte[] Open(byte[] enc, byte[] mac, byte dir, ulong seq, byte[] frame)
        {
            if (frame == null || frame.Length < 16 + 16 + 32) throw new System.IO.InvalidDataException("frame too short");
            byte[] iv = Sub(frame, 0, 16);
            byte[] ct = Sub(frame, 16, frame.Length - 48);
            byte[] tag = Sub(frame, frame.Length - 32, 32);
            byte[] exp = Hmac(mac, new byte[] { dir }, SeqBytes(seq), iv, ct);
            if (!Equal(tag, exp)) throw new System.IO.InvalidDataException("bad mac");
            using (Aes aes = Aes.Create())
            {
                aes.Key = enc;
                aes.IV = iv;
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.PKCS7;
                using (ICryptoTransform t = aes.CreateDecryptor())
                {
                    return t.TransformFinalBlock(ct, 0, ct.Length);
                }
            }
        }

        public static string ToHex(byte[] b)
        {
            StringBuilder sb = new StringBuilder(b.Length * 2);
            for (int i = 0; i < b.Length; i++) sb.Append(b[i].ToString("x2"));
            return sb.ToString();
        }

        public static byte[] FromHex(string s)
        {
            byte[] r = new byte[s.Length / 2];
            for (int i = 0; i < r.Length; i++) r[i] = Convert.ToByte(s.Substring(i * 2, 2), 16);
            return r;
        }

        public static string B64Url(byte[] b)
        {
            return Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }
    }
}
