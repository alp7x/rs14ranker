import csv,numpy as np
from scipy.stats import rankdata
exec(open('edge1.py').read().split("def resid")[0])
P=[x for x in r if x['mastery']>=0 and x['path'] in ('Lead','Rhythm') and x['alt']==0]
P=[x for x in P if x['plays']>0]
M=rankdata([x['mastery'] for x in P])
base=np.column_stack([np.ones(len(P)),rankdata([x['D'] for x in P]),np.log1p([x['plays'] for x in P])])
def partial(v):
    v=rankdata(v)
    bm=np.linalg.lstsq(base,M,rcond=None)[0]; bv=np.linalg.lstsq(base,v,rcond=None)[0]
    return np.corrcoef(M-base@bm, v-base@bv)[0,1]
rng=np.random.default_rng(4)
feats2=['s_PullOff','s_HammerOn','s_Slide','s_Bend','len','maxfret','spike','bpm','eps','s_chord','s_Vibrato','s_UnpitchedSlide','s_Harmonic','s_PalmMute','notes','s_Tap','s_PinchHarmonic','s_Tremolo']
for x in P: x['s_legato']=x['s_PullOff']+x['s_HammerOn']
feats2=['s_legato']+feats2
print('n',len(P),'(controls: D rank, log plays)')
for f in feats2:
    v=np.array([x[f] for x in P]); c=partial(v)
    bs=[]
    for _ in range(400):
        i=rng.integers(0,len(P),len(P)); vi=rankdata(v[i]); Mi=rankdata(np.array([x['mastery'] for x in P])[i]); Bi=base[i]
        Bi=np.column_stack([np.ones(len(i)),rankdata(Bi[:,1]),Bi[:,2]])
        bm=np.linalg.lstsq(Bi,Mi,rcond=None)[0]; bv=np.linalg.lstsq(Bi,vi,rcond=None)[0]
        bs.append(np.corrcoef(Mi-Bi@bm, vi-Bi@bv)[0,1])
    lo,hi=np.percentile(bs,[2.5,97.5])
    print(f"  {f:16} partial {c:+.3f}  95% [{lo:+.3f}, {hi:+.3f}] {'*' if hi<0 or lo>0 else ''}")
