# one continuous repeating sky stitched from the flattened photos: each piece is picked to continue its neighbours,
# and the join follows the path where both agree best (mostly the clear gaps)
import sys,json,numpy as np
from PIL import Image
S,name,seed=sys.argv[1],sys.argv[2],int(sys.argv[3]); o=json.loads(sys.argv[4]); KM=o.get("km",64)*1000.; N=o.get("n",4096); M=7.8125; C=o.get("coarse",62.5); n=int(KM/C); r=np.random.default_rng(seed)
P=int(o.get("patch",9000)/C); steps=int(np.ceil(n/(P*o.get('step',.56)))); pos=[round(k*n/steps) for k in range(steps)]; ov=P-max(b-a for a,b in zip(pos,pos[1:]+[n])); amt=o.get("cloud",0.); 
bank=[]; P2=P//2         # searched at half the coarse size, every position
def blur(v,s): return np.fft.irfft2(np.fft.rfft2(v)*np.exp(-2*np.pi**2*s*s*(np.fft.fftfreq(v.shape[0])[:,None]**2+np.fft.rfftfreq(v.shape[1])[None]**2)),v.shape).astype(np.float32)
for q in o["photos"]:
    z=np.load(f"{S}/work/{q['n']}_flat.npz"); t=z["t"].astype(np.float32); i=z["inside"].astype(np.float32); hi=np.percentile(t[i>40],q.get("hi",98)); t=np.clip(t/hi-.02,0,1.7); f=int(C/M); H,W=t.shape; H2,W2=H//f,W//f; tc=t[:H2*f,:W2*f].reshape(H2,f,W2,f).mean((1,3)); ic=i[:H2*f:f,:W2*f:f][:H2,:W2]>30
    in_=blur((i>30).astype(np.float32),o.get("wide",420)/M); q["lo"]=np.where(i>30,blur(t*(i>30),o.get("wide",420)/M)/np.maximum(in_,.2),0).astype(np.float32); q["t"]=t; q["seen"]=np.zeros((H2,W2),np.float32); q["yx"]=np.mgrid[0:H2,0:W2].astype(np.float32)
    for flip in (1,-1):
        for rot in o.get("rots",(-9,-3,3,9)):
            for size in (.88,1.06):
                a=np.radians(q["turn"]+rot); ys,xs=np.nonzero(ic); L=int(np.hypot(H2,W2)*size)+4; y,x=np.mgrid[0:L,0:L].astype(np.float32); dx=(x-L/2)/size; dy=flip*(y-L/2)/size; u=dx*np.cos(a)+dy*np.sin(a)+W2/2; v=-dx*np.sin(a)+dy*np.cos(a)+H2/2
                ui=np.round(u).astype(int); vi=np.round(v).astype(int); g=(ui>=0)&(vi>=0)&(ui<W2)&(vi<H2); ui=np.clip(ui,0,W2-1); vi=np.clip(vi,0,H2-1); ok=g&ic[vi,ui]; pic=((1-np.exp(-2*tc[vi,ui]))*ok).astype(np.float32)
                L2=L//2; sm=pic[:L2*2,:L2*2].reshape(L2,2,L2,2).mean((1,3)); o2=ok[:L2*2,:L2*2].reshape(L2,2,L2,2).min((1,3)); yy,xx=np.nonzero(o2)
                if not len(yy): continue
                y1,x1=yy.min(),xx.min(); sm=sm[y1:yy.max()+1,x1:xx.max()+1]; o2=o2[y1:yy.max()+1,x1:xx.max()+1]
                if min(sm.shape)<=P2: continue
                s_=np.pad(np.cumsum(np.cumsum(o2,0),1),((1,0),(1,0))); full=(s_[P2:,P2:]-s_[:-P2,P2:]-s_[P2:,:-P2]+s_[:-P2,:-P2])>=P2*P2*o.get("full",.995)
                if not full.any(): continue
                s_=np.pad(np.cumsum(np.cumsum(sm,0),1),((1,0),(1,0))); mean=(s_[P2:,P2:]-s_[:-P2,P2:]-s_[P2:,:-P2]+s_[:-P2,:-P2])/(P2*P2); F=[int(2*np.ceil((d+P2)/2/8)*8) for d in sm.shape]; cc=np.ix_(2*(y1+np.arange(full.shape[0]))+P2,2*(x1+np.arange(full.shape[1]))+P2)
                bank.append(dict(pic=pic,q=q,a=a,flip=flip,size=size,L=L,H2=H2,W2=W2,y1=y1,x1=x1,full=full,mean=mean,F=F,f1=np.fft.rfft2(sm,F),f2=np.fft.rfft2(sm*sm,F),at=(vi[cc],ui[cc])))
can=np.zeros((n,n),np.float32); done=np.zeros((n,n),bool); own=np.full((n,n),-1,np.int32); picks=[]
k=np.hypot(np.fft.fftfreq(n,1/n)[:,None],np.fft.rfftfreq(n,1/n)[None]); want=np.fft.irfft2(np.fft.rfft2(r.standard_normal((n,n)))*np.where((k>=1)&(k<=5),1,0),(n,n)); want=want/want.std()
def cut(e):                  # cheapest top-to-bottom path through the overlap
    c=e.copy(); 
    for y in range(1,len(c)): p=np.pad(c[y-1],1,constant_values=1e9); c[y]+=np.minimum(np.minimum(p[:-2],p[1:-1]),p[2:])
    x=int(c[-1].argmin()); path=[x]
    for y in range(len(c)-2,-1,-1): lo=max(0,x-1); x=lo+int(c[y,lo:x+2].argmin()); path.append(x)
    return np.array(path[::-1])
for jy in pos:
    for ix in pos:
        J=(np.arange(P)+jy)%n; I=(np.arange(P)+ix)%n; G=np.ix_(J,I); old=can[G]; was=done[G]; aim=want[(jy+P//2)%n,(ix+P//2)%n]; best=(9e9,); half=lambda v:v[:P2*2,:P2*2].reshape(P2,2,P2,2).mean((1,3)); B=half(was.astype(np.float32)); O_=half(old*was); area=max(B.sum(),1); base=(half(old*old*was)).sum(); cache={}
        for bi,k_ in enumerate(bank):
            F=tuple(k_["F"])
            if F not in cache: cache[F]=(np.conj(np.fft.rfft2(B,F)),np.conj(np.fft.rfft2(O_,F)))
            fb,fo=cache[F]; h_,w_=k_["full"].shape; e=np.fft.irfft2(k_["f2"]*fb-2*k_["f1"]*fo,F)[:h_,:w_]; cost=(e+base)/area*(1 if was.any() else 0)+k_["q"]["seen"][k_["at"]]*o.get("reuse",.012)/k_["q"].get("w",1)+o.get("guide",.12)*(k_["mean"]-(o.get("mean",.22)+o.get("swing",.10)*aim))**2+r.random((h_,w_))*.002+np.where(k_["full"],0,9e9); at=int(cost.argmin()); c_=cost.flat[at]
            if c_<best[0]: best=(c_,bi,2*(k_["y1"]+at//w_),2*(k_["x1"]+at%w_))
        _,b,y0,x0=best; k_=bank[b]; new=k_["pic"][y0:y0+P,x0:x0+P]; q=k_["q"]; cx,cy=(x0+P/2-k_["L"]/2)/k_["size"],k_["flip"]*(y0+P/2-k_["L"]/2)/k_["size"]; su=cx*np.cos(k_["a"])+cy*np.sin(k_["a"])+k_["W2"]/2; sv=-cx*np.sin(k_["a"])+cy*np.cos(k_["a"])+k_["H2"]/2; q["seen"]+=np.exp(-((q["yx"][0]-sv)**2+(q["yx"][1]-su)**2)/(P*.42)**2); q["count"]=q.get("count",0)+1; m=np.ones((P,P),bool); e=(new-old)**2+3e-3*(new+old)+1e-4; yy,xx=np.mgrid[0:P,0:P]
        if was[P//2,:ov//2].any(): m&=xx>=cut(e[:,:ov])[:,None]
        if was[:ov//2,P//2].any(): m&=yy>=cut(e[:ov].T)[None]
        if was[P//2,-ov//2:].any(): m&=xx<(P-ov+cut(e[:,-ov:]))[:,None]
        if was[-ov//2:,P//2].any(): m&=yy<(P-ov+cut(e[-ov:].T))[None]
        m|=~was; T=can[G]; T[m]=new[m]; can[G]=T; A=own[G]; A[m]=len(picks); own[G]=A; done[G]=True; picks.append((b,y0,x0,jy,ix))
# full size
f=N/n; out=np.zeros((N,N),np.float32); wsum=np.zeros((N,N),np.float32); soft2=np.exp(-2*np.pi**2*(o.get('wide',420)/C)**2*(np.fft.fftfreq(n)[:,None]**2+np.fft.rfftfreq(n)[None]**2)); wide=np.zeros((N,N),np.float32); wsum2=np.zeros((N,N),np.float32); ky=np.fft.fftfreq(n)[:,None]; kx=np.fft.rfftfreq(n)[None]; soft=np.exp(-2*np.pi**2*(o.get("feather",90)/C)**2*(ky**2+kx**2))
wob=[np.fft.irfft2(np.fft.rfft2(r.standard_normal((n,n)))*np.where((k>=KM/9000)&(k<=KM/1500),k.clip(1)**-1.6,0),(n,n)) for _ in range(2)]; wob=[v/v.std() for v in wob]
def up(img,y,x): h,l=img.shape; y0=np.floor(y).astype(int); x0=np.floor(x).astype(int); a=(x-x0).astype(np.float32); b=(y-y0).astype(np.float32); return (img[y0%h,x0%l]*(1-a)+img[y0%h,(x0+1)%l]*a)*(1-b)+(img[(y0+1)%h,x0%l]*(1-a)+img[(y0+1)%h,(x0+1)%l]*a)*b
for idx,(b,y0,x0,jy,ix) in enumerate(picks):
    k_=bank[b]; q,a,flip,size,L,H2,W2=(k_[v] for v in ("q","a","flip","size","L","H2","W2")); pad=int(o.get("wide",420)/C*2.2); mask2=np.fft.irfft2(np.fft.rfft2((own==idx).astype(np.float32))*soft2,(n,n)).astype(np.float32); mask=np.fft.irfft2(np.fft.rfft2((own==idx).astype(np.float32))*soft,(n,n)).astype(np.float32)
    jj=np.arange(int((jy-pad)*f),int((jy+P+pad)*f)); ii=np.arange(int((ix-pad)*f),int((ix+P+pad)*f)); JJ,II=np.meshgrid(jj,ii,indexing="ij"); cy=(JJ+.5)/f-.5; cx=(II+.5)/f-.5; wt=up(mask,cy,cx); py=cy-jy+y0+up(wob[0],cy,cx)*o.get("wobble",1.0); px=cx-ix+x0+up(wob[1],cy,cx)*o.get("wobble",1.0)
    dx=(px-L/2)/size; dy=flip*(py-L/2)/size; g=C/M; u=(dx*np.cos(a)+dy*np.sin(a)+W2/2+.5)*g-.5; v=(-dx*np.sin(a)+dy*np.cos(a)+H2/2+.5)*g-.5; t=q["t"]; u=np.clip(u,0,t.shape[1]-2); v=np.clip(v,0,t.shape[0]-2); K=np.ix_(jj%N,ii%N); wt=np.maximum(wt,0); w2=np.maximum(up(mask2,cy,cx),0); sl=up(q["lo"],v,u); out[K]+=wt*(up(t,v,u)-sl); wsum[K]+=wt; wide[K]+=w2*sl; wsum2[K]+=w2
out=np.maximum(out/np.maximum(wsum,.2)+wide/np.maximum(wsum2,.2),0); out/=np.percentile(out[out>.05],96); np.save(f"{S}/work/{name}.npy",out.astype(np.float16)); al=(1-np.exp(-1.7*out))[...,None]; im=Image.fromarray((np.array([36,74,134])*(1-al)+np.array([250,251,255])*al).astype(np.uint8)); im.resize((1100,1100),Image.LANCZOS).save(f"{S}/work/{name}.png"); c=N//3; im.crop((c,c,c+1100,c+1100)).save(f"{S}/work/{name}_near.png")
print(name,"variants",len(bank),"pieces",len(picks),"from",{q["n"]:q.get("count",0) for q in o["photos"]},"covered",(out>.1).mean().round(3))
