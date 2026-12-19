# مرجع بايثون لمُولِّد QR (بايت مود، ECC=M، الإصدارات 1..10) — يُختبر هنا ثم يُنقل حرفياً لـ C#
EC_M = {1:(10,[(1,16)]),2:(16,[(1,28)]),3:(26,[(1,44)]),4:(18,[(2,32)]),5:(24,[(2,43)]),
        6:(16,[(4,27)]),7:(18,[(4,31)]),8:(22,[(2,38),(2,39)]),9:(22,[(3,36),(2,37)]),10:(26,[(4,43),(1,44)])}
ALIGN = {1:[],2:[6,18],3:[6,22],4:[6,26],5:[6,30],6:[6,34],7:[6,22,38],8:[6,24,42],9:[6,26,46],10:[6,28,50]}
EXP=[0]*512; LOG=[0]*256
_x=1
for _i in range(255):
    EXP[_i]=_x; LOG[_x]=_i; _x<<=1
    if _x&0x100: _x^=0x11d
for _i in range(255,512): EXP[_i]=EXP[_i-255]
def gmul(a,b): return 0 if a==0 or b==0 else EXP[LOG[a]+LOG[b]]
def rs_gen(n):
    g=[1]
    for i in range(n):
        ng=[0]*(len(g)+1)
        for j in range(len(g)):
            ng[j]^=g[j]; ng[j+1]^=gmul(g[j],EXP[i])
        g=ng
    return g
def rs_ec(data,n):
    g=rs_gen(n); res=[0]*n
    for b in data:
        f=b^res[0]
        res=res[1:]+[0]
        for i in range(n): res[i]^=gmul(g[i+1],f)
    return res
def data_cw(v):
    return sum(c*d for c,d in EC_M[v][1])
def pick_version(n):
    for v in range(1,11):
        cap = data_cw(v)*8 - 4 - (8 if v<10 else 16)
        if n*8<=cap: return v
    raise ValueError("too long")
def build_codewords(data,v):
    bits=[]
    def put(val,n):
        for i in range(n-1,-1,-1): bits.append((val>>i)&1)
    put(4,4); put(len(data),8 if v<10 else 16)
    for b in data: put(b,8)
    cap=data_cw(v)*8
    t=min(4,cap-len(bits)); put(0,t)
    while len(bits)%8: bits.append(0)
    cw=[sum(bits[i+k]<<(7-k) for k in range(8)) for i in range(0,len(bits),8)]
    pad=[0xEC,0x11]; k=0
    while len(cw)<data_cw(v): cw.append(pad[k%2]); k+=1
    ecn,groups=EC_M[v]
    blocks=[];ecs=[];pos=0
    for cnt,dl in groups:
        for _ in range(cnt):
            blk=cw[pos:pos+dl]; pos+=dl; blocks.append(blk); ecs.append(rs_ec(blk,ecn))
    out=[]
    mx=max(len(b) for b in blocks)
    for i in range(mx):
        for b in blocks:
            if i<len(b): out.append(b[i])
    for i in range(ecn):
        for e in ecs: out.append(e[i])
    return out
def qr_matrix(data):
    v=pick_version(len(data)); size=17+4*v
    mod=[[0]*size for _ in range(size)]; fn=[[False]*size for _ in range(size)]
    def setf(x,y,d):
        if 0<=x<size and 0<=y<size: mod[y][x]=1 if d else 0; fn[y][x]=True
    for i in range(size): setf(6,i,i%2==0); setf(i,6,i%2==0)
    for (cx,cy) in ((3,3),(size-4,3),(3,size-4)):
        for dy in range(-4,5):
            for dx in range(-4,5):
                d=max(abs(dx),abs(dy)); setf(cx+dx,cy+dy,d!=2 and d!=4)
    ap=ALIGN[v]; n=len(ap)
    for i in range(n):
        for j in range(n):
            if (i==0 and j==0) or (i==0 and j==n-1) or (i==n-1 and j==0): continue
            for dy in range(-2,3):
                for dx in range(-2,3): setf(ap[i]+dx,ap[j]+dy,max(abs(dx),abs(dy))!=1)
    def fmt(mask):
        d=mask; rem=d
        for _ in range(10): rem=(rem<<1)^((rem>>9)*0x537)
        bits=((d<<10)|rem)^0x5412
        g=lambda i:((bits>>i)&1)==1
        for i in range(0,6): setf(8,i,g(i))
        setf(8,7,g(6)); setf(8,8,g(7)); setf(7,8,g(8))
        for i in range(9,15): setf(14-i,8,g(i))
        for i in range(0,8): setf(size-1-i,8,g(i))
        for i in range(8,15): setf(8,size-15+i,g(i))
        setf(8,size-8,True)
    fmt(0)
    if v>=7:
        rem=v
        for _ in range(12): rem=(rem<<1)^((rem>>11)*0x1F25)
        bits=(v<<12)|rem
        for i in range(18):
            b=((bits>>i)&1)==1; a=size-11+i%3; c=i//3
            setf(a,c,b); setf(c,a,b)
    cw=build_codewords(data,v)
    i=0; total=len(cw)*8
    right=size-1
    while right>=1:
        if right==6: right=5
        for vert in range(size):
            for j in range(2):
                x=right-j
                up=((right+1)&2)==0
                y=size-1-vert if up else vert
                if not fn[y][x] and i<total:
                    mod[y][x]=(cw[i>>3]>>(7-(i&7)))&1; i+=1
        right-=2
    def maskf(m,x,y):
        if m==0: return (x+y)%2==0
        if m==1: return y%2==0
        if m==2: return x%3==0
        if m==3: return (x+y)%3==0
        if m==4: return (x//3+y//2)%2==0
        if m==5: return (x*y)%2+(x*y)%3==0
        if m==6: return ((x*y)%2+(x*y)%3)%2==0
        return ((x+y)%2+(x*y)%3)%2==0
    def penalty(mm):
        p=0
        for lines in (mm,[list(c) for c in zip(*mm)]):
            for row in lines:
                run=1
                for k in range(1,size):
                    if row[k]==row[k-1]: run+=1
                    else:
                        if run>=5: p+=3+run-5
                        run=1
                if run>=5: p+=3+run-5
                s=''.join(map(str,row))
                for pat in ('10111010000','00001011101'):
                    st=0
                    while True:
                        k=s.find(pat,st)
                        if k<0: break
                        p+=40; st=k+1
        for y in range(size-1):
            for x in range(size-1):
                c=mm[y][x]
                if c==mm[y][x+1]==mm[y+1][x]==mm[y+1][x+1]: p+=3
        dark=sum(map(sum,mm)); tot=size*size
        k=(abs(dark*20-tot*10)+tot-1)//tot-1
        p+=k*10
        return p
    best=None
    for m in range(8):
        mm=[[mod[y][x]^(1 if (not fn[y][x] and maskf(m,x,y)) else 0) for x in range(size)] for y in range(size)]
        # الفورمات يتغير مع القناع: نعيد رسمه على نسخة
        saved=[r[:] for r in mod]; sf=[r[:] for r in fn]
        # رسم الفورمات على mm
        tmp_mod,tmp_fn=mod,fn
        mod=mm
        fmt(m)
        mod=tmp_mod
        pen=penalty(mm)
        if best is None or pen<best[0]: best=(pen,m,mm)
    return best[2]
def render(mm,scale=8,quiet=4):
    import numpy as np
    n=len(mm); img=np.full(((n+2*quiet)*scale,(n+2*quiet)*scale),255,dtype='uint8')
    for y in range(n):
        for x in range(n):
            if mm[y][x]: img[(y+quiet)*scale:(y+quiet+1)*scale,(x+quiet)*scale:(x+quiet+1)*scale]=0
    return img
if __name__=="__main__":
    import cv2, random, string
    det=cv2.QRCodeDetector(); bad=0; seen=set()
    random.seed(7)
    for n in list(range(1,214,3))+[213]:
        s=''.join(random.choice(string.ascii_letters+string.digits+"-_=&?:/%") for _ in range(n))
        mm=qr_matrix(s.encode()); v=(len(mm)-17)//4; seen.add(v)
        val,_,_=det.detectAndDecode(render(mm))
        if val!=s: bad+=1; print("FAIL len",n,"v",v)
    print("versions tested:",sorted(seen),"failures:",bad)
