# Render top view (looking down -Y; image right=+X, image up=+Z) and side view (looking along -X; image right=+Z, up=+Y)
import sys, numpy as np
from PIL import Image, ImageDraw
def load(p):
    V=[];F=[]
    for line in open(p, errors='ignore'):
        if line.startswith('v '): V.append([float(x) for x in line.split()[1:4]])
        elif line.startswith('f '):
            idx=[int(t.split('/')[0]) for t in line.split()[1:]]
            idx=[i-1 if i>0 else len(V)+i for i in idx]
            for k in range(1,len(idx)-1): F.append((idx[0],idx[k],idx[k+1]))
    return np.array(V), F
def render(V,F,ax_r,ax_u,ax_d,size=220):
    P=V[:,[ax_r,ax_u]]; D=V[:,ax_d]
    mn=P.min(0); mx=P.max(0); s=(size-20)/max(mx-mn)
    img=Image.new('RGB',(size,size),(30,30,40)); dr=ImageDraw.Draw(img)
    tris=sorted(F,key=lambda f:D[list(f)].mean())
    for f in tris:
        a,b,c=V[list(f)]; n=np.cross(b-a,c-a); nl=np.linalg.norm(n)
        if nl==0: continue
        sh=abs(n[ax_d])/nl*0.6+0.25 + 0.15*(n[ax_u]/nl)
        col=int(255*min(1,max(0,sh)))
        pts=[(10+(V[i,ax_r]-mn[0])*s, size-10-(V[i,ax_u]-mn[1])*s) for i in f]
        dr.polygon(pts,fill=(col,col,int(col*0.9)))
    return img
out=Image.new("RGB",(440*4, 250*((len(sys.argv)-2+3)//4)),(0,0,0)); d=ImageDraw.Draw(out)
for i,p in enumerate(sys.argv[2:]):
    V,F=load(p)
    top=render(V,F,0,2,1); side=render(V,F,2,1,0)
    x=(i%4)*440; y=(i//4)*250
    out.paste(top,(x,y+25)); out.paste(side,(x+220,y+25)); d.text((x+5,y+5),p.split('/')[-1]+'  top(X>,Z^) | side(Z>,Y^)',fill=(255,255,0))
out.save(sys.argv[1])
