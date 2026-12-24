# stitched maps -> the two textures CloudSix ships: streaks (R hooks, G bands, 4096) and ripples (2048), 8-bit 1-exp(-1.2 t)
import sys,uuid,re,numpy as np
from PIL import Image
# python maps.py <work folder> <Unity project>/Assets/Volumetric clouds
W,U=sys.argv[1:3]
def load(n,floor): t=np.load(f"{W}/work/{n}.npy").astype(np.float32); return np.maximum(t-floor*np.exp(-(t/(2*floor))**2),0)
enc=lambda t:np.round((1-np.exp(-1.2*t))/.996*255).clip(0,255).astype(np.uint8)
h,b,c=load("q_hooks",.07),load("q_bands",.06),load("q_cells",.05); c=(c[::2,::2]+c[1::2,::2]+c[::2,1::2]+c[1::2,1::2])/4
A={"HighCloudStreaks":(np.dstack([enc(h),enc(b),np.zeros_like(enc(h))]),27,4096),"HighCloudRipples":(np.dstack([enc(c)]*3),26,2048)}
meta=open(U+"/MilkyWay.exr.meta",encoding="utf-8").read()
for n,(px,fmt,size) in A.items():
    m=re.sub(r"guid: \w+","guid: "+uuid.uuid5(uuid.NAMESPACE_URL,"cloudsix/"+n).hex,meta)
    for a,c_,k in (("enableMipMap: 0","enableMipMap: 1",1),("filterMode: 1","filterMode: 2",1),("aniso: 1","aniso: 8",1),("wrapV: 1","wrapV: 0",1),("textureFormat: 24",f"textureFormat: {fmt}",1)): assert m.count(a)==k,(a,m.count(a)); m=m.replace(a,c_)
    Image.fromarray(px[::-1]).save(f"{U}/{n}.png",optimize=False); open(f"{U}/{n}.png.meta","w",encoding="utf-8",newline="\n").write(m)
    print(n,px.shape,"empty",(px[...,0]==0).mean().round(2))
