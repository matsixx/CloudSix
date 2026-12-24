# photo -> cloud thickness map as seen from straight below, METRES per pixel, with how far each point is inside the usable sky
import sys,numpy as np
from PIL import Image,ImageDraw
Image.MAX_IMAGE_PIXELS=None
S,n=sys.argv[1],sys.argv[2]; M=7.8125; HIGH=9000.
SKY={"1":(42,[(0,0),(.72,0),(.75,.12),(.78,.28),(.78,.42),(.82,.53),(.89,.61),(.97,.645),(1,.65),(1,.92),(.70,.96),(.67,.92),(.50,.87),(.485,.79),(.40,.79),(.32,.86),(0,.86)]),
"2":(42,[(0,0),(.85,0),(.86,.08),(.88,.1),(.875,.45),(.92,.56),(1,.65),(1,.72),(.94,.74),(.94,.82),(.88,.81),(.68,.87),(.67,.78),(.55,.71),(.5,.65),(.28,.6),(0,.58)]),
"3":(42,[(.215,0),(1,0),(1,.66),(.96,.69),(.9,.72),(.75,.73),(.62,.82),(.13,.825),(0,.83),(0,.62),(.12,.56),(.11,.39),(.27,.31),(.26,.19),(.19,.14)]),
"4":(44,[(.37,0),(.795,0),(.91,.32),(.85,.40),(.85,.5),(.825,.57),(.825,.66),(.85,.74),(.855,.81),(.86,.86),(.75,.875),(.6,.91),(.54,.975),(.47,.975),(.395,.92),(.345,.85),(.2,.785),(.2,.47),(.295,.40),(.30,.27),(.365,.14)]),
"5":(48,[(.17,0),(.79,0),(.765,.12),(.82,.25),(.845,.55),(.89,.64),(1,.71),(1,.74),(.87,.74),(.785,.86),(.785,.92),(.6,.93),(.55,.95),(.30,.95),(.26,.80),(.21,.70),(.17,.66)]),
"6":(38,[(0,0),(1,0),(1,.40),(.85,.36),(.65,.36),(.52,.45),(.45,.56),(.42,.66),(.30,.595),(.12,.455),(0,.395)]),
"7":(45,[(0,0),(.78,0),(.74,.55),(.70,.62),(.33,.64),(.25,.655),(.22,.65),(.1,.68),(0,.69)]),
"8":(13,[(0,0),(1,0),(1,.36),(.9,.45),(.82,.49),(.68,.49),(.67,.37),(.43,.355),(.39,.45),(.22,.475),(.1,.5),(0,.5)]),
"9":(40,[(.165,0),(.93,0),(.95,.1),(1,.1),(1,.68),(.84,.71),(.62,.79),(0,.81),(0,.72),(.095,.68),(.115,.50),(.195,.46),(.16,.3),(.155,.14)])}
WIDE={"6":27/34.6,"7":25/34.6,"8":15/36.}
pitch,poly=SKY[n]; im=Image.open(f"{S}/raw/{n}.jpg").convert("RGB"); im=im.resize((im.width//2,im.height//2),Image.BOX) if im.width>5000 else im; W,H=im.size
mk=Image.new("L",(W,H)); ImageDraw.Draw(mk).polygon([(x*W,y*H) for x,y in poly],fill=255); ok=np.asarray(mk)>0
a=np.asarray(im).astype(np.float32)/255; a=np.where(a<=.04045,a/12.92,((a+.055)/1.055)**2.4).astype(np.float32); R,G,B=a[...,0],a[...,1],a[...,2]
yy,xx=np.mgrid[0:H,0:W].astype(np.float32); u=xx/W-.5; v=yy/H-.5
def basis(u,v): return np.stack([np.ones_like(u),u,v,u*u,u*v,v*v],-1)
def floor_fit(f,q,block=70,rounds=4):   # smooth surface under the lowest values = the bare sky
    P=[];V=[]
    for j in range(0,H-block,block):
        for i in range(0,W-block,block):
            m=ok[j:j+block,i:i+block]
            if m.mean()>.95: P.append((u[j+block//2,i+block//2],v[j+block//2,i+block//2])); V.append(np.percentile(f[j:j+block:3,i:i+block:3],q))
    P=np.array(P,np.float32);V=np.array(V,np.float32);w=np.ones(len(V),np.float32);A=basis(P[:,0],P[:,1])
    for _ in range(rounds*4):
        c=np.linalg.lstsq(A*w[:,None],V*w,rcond=None)[0]; r=V-A@c; s=np.median(np.abs(r))+1e-6; w=np.where(r>0,1/(1+(r/(.6*s))**2),1.).astype(np.float32)
    return basis(u,v)@c.astype(np.float32)
rb=np.clip(floor_fit(R/np.maximum(B,1e-3),8),.005,.9); gb=np.clip(floor_fit(G/np.maximum(B,1e-3),8),.02,.98)
lum=(R+G+B)/3; top=ok&(lum>np.percentile(lum[ok],99.7)); w=np.array([R[top].mean(),G[top].mean(),B[top].mean()]); w/=w.max(); w=np.maximum(w,.8)
ss=rb*rb+gb*gb+1; sw=rb*w[0]+gb*w[1]+w[2]; ww=float((w*w).sum()); ps=R*rb+G*gb+B; pw=R*w[0]+G*w[1]+B*w[2]; c=(pw*ss-ps*sw)/np.maximum(ss*ww-sw*sw,1e-4)
c=c-floor_fit(c,10); full=np.percentile(c[ok],99.9)*1.12; t=-np.log(1-np.clip(c/full,0,.97)); t[~ok]=0
prev=(1-np.exp(-1.6*np.clip(t,0,None)))*255; Image.fromarray(np.where(ok,prev,60).astype(np.uint8)).resize((W//4,H//4),Image.BOX).save(f"{S}/work/{n}_cloud.png")
# distance to the edge of the usable sky, coarse
k=16; d=np.asarray(mk.resize((W//k,H//k),Image.BOX)).astype(np.float32)>250; dist=np.zeros(d.shape,np.float32); e=np.pad(d,1); 
while e.any(): dist+=e[1:-1,1:-1]; e=e&np.roll(e,1,0)&np.roll(e,-1,0)&np.roll(e,1,1)&np.roll(e,-1,1); e[0]=e[-1]=False; e[:,0]=e[:,-1]=False
f=W*WIDE.get(n,28/36.); p=np.radians(pitch); lo=np.radians(21); X=np.arange(-15000,15000,M,dtype=np.float32); Z=np.arange(HIGH/np.tan(np.radians(min(pitch+34,80))),HIGH/np.tan(lo),M,dtype=np.float32); out=np.zeros((len(Z),len(X)),np.float32); inside=np.zeros_like(out)
def pick(img,x,y):
    h,w_=img.shape; x0=np.floor(x).astype(np.int32); y0=np.floor(y).astype(np.int32); g=(x0>=0)&(y0>=0)&(x0<w_-1)&(y0<h-1); x0c=np.clip(x0,0,w_-2); y0c=np.clip(y0,0,h-2); a_=(x-x0).astype(np.float32); b_=(y-y0).astype(np.float32)
    return g*((img[y0c,x0c]*(1-a_)+img[y0c,x0c+1]*a_)*(1-b_)+(img[y0c+1,x0c]*(1-a_)+img[y0c+1,x0c+1]*a_)*b_)
for ox in (-.25,.25):
    for oz in (-.25,.25):
        x=X[None]+ox*M; z=Z[:,None]+oz*M; fwd=z*np.cos(p)+HIGH*np.sin(p); up=HIGH*np.cos(p)-z*np.sin(p); px=W/2+f*x/fwd; py=H/2-f*(up/fwd)*np.ones_like(x); slant=np.sqrt(x*x+z*z+HIGH*HIGH); out+=pick(t,px,py)*(HIGH/slant)/4
        if ox>0 and oz>0: inside=pick(dist,px/k-.5,py/k-.5)*k
out[inside<=0]=0; np.savez(f"{S}/work/{n}_flat.npz",t=out.astype(np.float16),inside=inside.astype(np.float16)); q=np.where(inside>0,(1-np.exp(-1.6*np.clip(out,0,None)*1.5))*255,60).astype(np.uint8)
Image.fromarray(q[::-1]).resize((q.shape[1]//4,q.shape[0]//4),Image.BOX).save(f"{S}/work/{n}_flat.png"); print(n,out.shape,"white",w.round(2),"full",round(float(full),3),"pct",np.percentile(t[ok],[5,50,90,99]).round(3))
