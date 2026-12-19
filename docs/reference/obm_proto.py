"""Onyx Beam bridge protocol v1 — مرجع بايثون (يُستخدم للاختبار وكمرجع لمطوّر تطبيق الموبايل)."""
import hmac, hashlib, os, struct, socket, threading, json, base64
from cryptography.hazmat.primitives.ciphers import Cipher, algorithms, modes
from cryptography.hazmat.primitives import padding

SALT = b"OnyxBeam/v1/salt"
UDP_PORT, TCP_PORT = 47653, 47654

def hmac256(k, *parts):
    h = hmac.new(k, digestmod=hashlib.sha256)
    for p in parts: h.update(p)
    return h.digest()

def hkdf(ikm, salt, info, length):
    prk = hmac256(salt, ikm)
    out = b""; t = b""; i = 1
    while len(out) < length:
        t = hmac256(prk, t, info, bytes([i])); out += t; i += 1
    return out[:length]

def auth_key(K): return hkdf(K, SALT, b"auth", 32)

def hello(K, pc_id, nonce_c):
    return b"\x01" + pc_id + nonce_c + hmac256(auth_key(K), b"\x01", pc_id, nonce_c)

def welcome(K, nonce_c, nonce_p):
    return b"\x02" + nonce_p + hmac256(auth_key(K), b"\x02", nonce_c, nonce_p)

def session_keys(K, nonce_c, nonce_p):
    km = hkdf(K, nonce_c + nonce_p, b"session", 64)
    return km[:32], km[32:]          # enc, mac

def seal(enc, mac, direction, seq, plaintext, iv=None):
    iv = iv or os.urandom(16)
    pad = padding.PKCS7(128).padder(); pt = pad.update(plaintext) + pad.finalize()
    e = Cipher(algorithms.AES(enc), modes.CBC(iv)).encryptor()
    ct = e.update(pt) + e.finalize()
    tag = hmac256(mac, bytes([direction]), struct.pack(">Q", seq), iv, ct)
    return iv + ct + tag

def open_(enc, mac, direction, seq, frame):
    iv, ct, tag = frame[:16], frame[16:-32], frame[-32:]
    if not hmac.compare_digest(tag, hmac256(mac, bytes([direction]), struct.pack(">Q", seq), iv, ct)):
        raise ValueError("bad mac")
    d = Cipher(algorithms.AES(enc), modes.CBC(iv)).decryptor()
    pt = d.update(ct) + d.finalize()
    u = padding.PKCS7(128).unpadder()
    return u.update(pt) + u.finalize()

DIR_PC, DIR_PHONE = 0x43, 0x50

def send_frame(sock, body): sock.sendall(struct.pack(">I", len(body)) + body)
def recv_exact(sock, n):
    b = b""
    while len(b) < n:
        c = sock.recv(n - len(b))
        if not c: raise EOFError
        b += c
    return b
def recv_frame(sock):
    n = struct.unpack(">I", recv_exact(sock, 4))[0]
    if n > 4 * 1024 * 1024: raise ValueError("frame too big")
    return recv_exact(sock, n)

def discover_probe(K, pc_id, nonce8):
    return b"OBMD" + pc_id + nonce8 + hmac256(auth_key(K), b"OBMD", pc_id, nonce8)[:16]
def discover_reply(K, nonce8, port):
    p = struct.pack(">H", port)
    return b"OBMR" + nonce8 + p + hmac256(auth_key(K), b"OBMR", nonce8, p)[:16]

def pairing_uri(pc_id, K, name):
    from urllib.parse import quote
    k = base64.urlsafe_b64encode(K).rstrip(b"=").decode()
    return "onyxbeam://pair?v=1&i=%s&k=%s&n=%s" % (pc_id.hex(), k, quote(name, safe=""))

# ---------- هاتف وهمي + عميل للتجربة ----------
def phone_server(K, pc_id, port, ready, accounts, stop):
    srv = socket.socket(); srv.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    srv.bind(("127.0.0.1", port)); srv.listen(1); srv.settimeout(5); ready.set()
    try: c, _ = srv.accept()
    except Exception: return
    c.settimeout(5)
    h = recv_frame(c)
    assert h[0] == 1 and h[1:17] == pc_id
    assert hmac.compare_digest(h[33:], hmac256(auth_key(K), b"\x01", h[1:17], h[17:33]))
    nc = h[17:33]; np_ = os.urandom(16)
    send_frame(c, welcome(K, nc, np_))
    enc, mac = session_keys(K, nc, np_)
    sseq = 0; rseq = 0
    def tx(o):
        nonlocal sseq
        send_frame(c, seal(enc, mac, DIR_PHONE, sseq, json.dumps(o).encode())); sseq += 1
    def rx():
        nonlocal rseq
        o = json.loads(open_(enc, mac, DIR_PC, rseq, recv_frame(c))); rseq += 1; return o
    tx({"t": "hello", "name": "Pixel Sim", "v": 1})
    while True:
        try: m = rx()
        except Exception: break
        if m["t"] == "search":
            items = [{"a": a, "n": n, "u": u} for a, (n, u, _) in accounts.items() if m["q"].lower() in n.lower()]
            tx({"t": "results", "id": m["id"], "items": items})
        elif m["t"] == "code":
            tx({"t": "pending", "id": m["id"]})
            tx({"t": "code", "id": m["id"], "ok": True, "code": accounts[m["a"]][2], "secs": 20})
        elif m["t"] == "ping": tx({"t": "pong"})
        elif m["t"] == "bye": break
    c.close()

def pc_client(K, pc_id, port):
    s = socket.create_connection(("127.0.0.1", port), 3)
    nc = os.urandom(16)
    send_frame(s, hello(K, pc_id, nc))
    w = recv_frame(s)
    assert w[0] == 2
    npp = w[1:17]
    assert hmac.compare_digest(w[17:], hmac256(auth_key(K), b"\x02", nc, npp))
    enc, mac = session_keys(K, nc, npp)
    rseq = sseq = 0
    def rx():
        nonlocal rseq
        o = json.loads(open_(enc, mac, DIR_PHONE, rseq, recv_frame(s))); rseq += 1; return o
    def tx(o):
        nonlocal sseq
        send_frame(s, seal(enc, mac, DIR_PC, sseq, json.dumps(o).encode())); sseq += 1
    return s, rx, tx

if __name__ == "__main__":
    K = bytes(range(32)); pc_id = bytes(range(100, 116))
    # ---- متجهات اختبار ثابتة ----
    nc = bytes(range(16, 32)); npp = bytes(range(200, 216)); iv = bytes(range(50, 66))
    enc, mac = session_keys(K, nc, npp)
    pt = '{"t":"search","id":1,"q":"git"}'.encode()
    vec = {
      "K": K.hex(), "pcId": pc_id.hex(), "nonceC": nc.hex(), "nonceP": npp.hex(), "iv": iv.hex(),
      "authKey": auth_key(K).hex(), "hello": hello(K, pc_id, nc).hex(), "welcome": welcome(K, nc, npp).hex(),
      "encKey": enc.hex(), "macKey": mac.hex(), "plaintext": pt.decode(),
      "sealed_pc_seq0": seal(enc, mac, DIR_PC, 0, pt, iv).hex(),
      "probe": discover_probe(K, pc_id, bytes(range(8))).hex(),
      "reply": discover_reply(K, bytes(range(8)), 47654).hex(),
      "uri": pairing_uri(pc_id, K, "لابتوب أحمد"),
    }
    json.dump(vec, open("test_vectors.json", "w"), ensure_ascii=False, indent=1)
    assert open_(enc, mac, DIR_PC, 0, bytes.fromhex(vec["sealed_pc_seq0"])) == pt
    # ---- محاكاة كاملة PC <-> Phone ----
    accts = {"a1": ("GitHub", "ahmed", "123456"), "a2": ("Google", "ahmed@x.com", "654321")}
    ready = threading.Event(); t = threading.Thread(target=phone_server, args=(K, pc_id, 47999, ready, accts, None)); t.start(); ready.wait()
    s, rx, tx = pc_client(K, pc_id, 47999)
    assert rx()["t"] == "hello"
    tx({"t": "search", "id": 1, "q": "git"}); r = rx(); assert r["items"][0]["n"] == "GitHub", r
    tx({"t": "code", "id": 2, "a": "a1"}); assert rx()["t"] == "pending"; r = rx(); assert r["code"] == "123456", r
    tx({"t": "bye"}); t.join(); s.close()
    # ---- رفض: مفتاح خاطئ / MAC مُعبث به ----
    bad = bytearray(bytes.fromhex(vec["sealed_pc_seq0"])); bad[20] ^= 1
    try: open_(enc, mac, DIR_PC, 0, bytes(bad)); raise SystemExit("tamper not detected")
    except ValueError: pass
    try: open_(enc, mac, DIR_PC, 1, bytes.fromhex(vec["sealed_pc_seq0"])); raise SystemExit("replay not detected")
    except ValueError: pass
    print("OK: protocol loopback + tamper/replay checks passed"); print(json.dumps(vec, ensure_ascii=False, indent=1))
