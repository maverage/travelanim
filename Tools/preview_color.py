import sys, os, numpy as np
from PIL import Image, ImageDraw
D = sys.argv[1]; outp = sys.argv[2]; ids = sys.argv[3:]
def load(mid):
    V=[];VT=[];F=[];cur=None;mats={};tex={}
    for l in open(os.path.join(D, mid + '.mtl')):
        p=l.split()
        if not p: continue
        if p[0]=='newmtl': cur=p[1]; mats[cur]=[1,1,1,None]
        elif p[0]=='Kd': mats[cur][:3]=map(float,p[1:4])
        elif p[0]=='map_Kd': mats[cur][3]=np.asarray(Image.open(os.path.join(D,p[1])).convert('RGB'))/255.0
    cur=None
    for l in open(os.path.join(D, mid + '.obj')):
        p=l.split()
        if not p: continue
        if p[0]=='v': V.append(list(map(float,p[1:4])))
        elif p[0]=='vt': VT.append(list(map(float,p[1:3])))
        elif p[0]=='usemtl': cur=p[1]
        elif p[0]=='f':
            idx=[t.split('/') for t in p[1:]]
            vi=[int(t[0])-1 for t in idx]; ti=[int(t[1])-1 if len(t)>1 and t[1] else -1 for t in idx]
            for k in range(1,len(vi)-1): F.append(((vi[0],vi[k],vi[k+1]),(ti[0],ti[k],ti[k+1]),cur))
    return np.array(V),VT,F,mats
def col(f,VT,mats):
    m=mats.get(f[2],[0.7,0.7,0.7,None]); c=np.array(m[:3])
    if m[3] is not None and f[1][0]>=0:
        uv=np.mean([VT[i] for i in f[1]],axis=0); t=m[3]; h,w,_=t.shape
        c=c*t[int((1-uv[1]%1)*(h-1)), int((uv[0]%1)*(w-1))]
    return c
def render(V,VT,F,mats,ar,au,ad,flip=False,size=200):
    P=V[:,[ar,au]].copy(); D_=V[:,ad]*(-1 if flip else 1)
    if flip: P[:,0]*=-1
    mn=P.min(0); mx=P.max(0); s=(size-16)/max(mx-mn)
    img=Image.new('RGB',(size,size),(40,44,60)); dr=ImageDraw.Draw(img)
    for f in sorted(F,key=lambda f:D_[list(f[0])].mean()):
        a,b,c=V[list(f[0])]; n=np.cross(b-a,c-a); nl=np.linalg.norm(n)
        if nl==0: continue
        sh=0.55+0.45*abs(n[ad])/nl
        cc=np.clip(col(f,VT,mats)*sh,0,1)
        pts=[(8+(P[i,0]-mn[0])*s, size-8-(P[i,1]-mn[1])*s) for i in f[0]]
        dr.polygon(pts,fill=tuple(int(255*x) for x in cc))
    return img
n=len(ids); cols=3
out=Image.new('RGB',(cols*420,((n+cols-1)//cols)*225),(0,0,0)); d=ImageDraw.Draw(out)
for i,mid in enumerate(ids):
    V,VT,F,mats=load(mid)
    top=render(V,VT,F,mats,0,2,1); side=render(V,VT,F,mats,2,1,0)
    x=(i%cols)*420; y=(i//cols)*225
    out.paste(top,(x,y+22)); out.paste(side,(x+205,y+22)); d.text((x+4,y+4),mid+'  top(Z up) | side(Z ->)',fill=(255,255,0))
out.save(outp)
