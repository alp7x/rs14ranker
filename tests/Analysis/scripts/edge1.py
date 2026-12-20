import csv,numpy as np
from scipy.stats import rankdata, spearmanr
r=list(csv.DictReader(open('edge.tsv'),delimiter='\t'))
num=[k for k in r[0] if k not in ('file','pid','song','path')]
for x in r:
    for k in num: x[k]=float(x[k]) if x[k]!='' else np.nan
techs=['HammerOn','PullOff','Slide','UnpitchedSlide','Bend','Vibrato','Tremolo','Harmonic','PinchHarmonic','PalmMute','FretHandMute','Tap','Slap','Pop','Accent','RightHand']
for x in r:
    n=max(1,x['notes'])
    for t in techs: x['s_'+t]=x[t]/n
    x['s_chord']=x['chords']/n; x['s_sus']=x['sustained']/n
    x['spike']=x['gmax']/max(0.01,x['gp90'])
feats=['s_'+t for t in techs]+['s_chord','s_sus','eps','maxfret','bpm','spike','notes','len','lowtune']
def resid(a,b):
    a=rankdata(a);b=rankdata(b); c=np.polyfit(b,a,1); return a-np.polyval(c,b)
print('== B: what Rocksmith rates harder than the app (official, partial rank corr of feature with RS given D)')
for p in ('Lead','Rhythm','Bass'):
    g=[x for x in r if x['path']==p and x['official']==1 and x['alt']==0 and x['rs']==x['rs'] and x['rs']>0]
    D=np.array([x['D'] for x in g]); RS=np.array([x['rs'] for x in g])
    res=resid(RS,D)
    out=[]
    for f in feats:
        v=np.array([x[f] for x in g])
        if np.std(v)==0: continue
        rf=resid(v,D)
        out.append((np.corrcoef(rf,res)[0,1],f,np.mean(v>0)))
    out.sort()
    print(p,len(g),'rho(D,RS)=%.3f'%spearmanr(D,RS).correlation)
    print('   RS harder when more:',', '.join(f"{f} {c:+.2f} ({100*z:.0f}% have)" for c,f,z in out[::-1][:6]))
    print('   RS easier when more:',', '.join(f"{f} {c:+.2f} ({100*z:.0f}% have)" for c,f,z in out[:5]))
print('== C: his results (played Lead/Rhythm): mastery lower than D predicts when feature higher')
P=[x for x in r if x['mastery']>=0 and x['path'] in ('Lead','Rhythm') and x['alt']==0]
D=np.array([x['D'] for x in P]); M=np.array([x['mastery'] for x in P])
res=resid(M,D); out=[]
for f in feats:
    v=np.array([x[f] for x in P])
    if np.std(v)==0: continue
    rf=resid(v,D); out.append((np.corrcoef(rf,res)[0,1],f,np.mean(v>0)))
out.sort()
print(len(P),'charts; lower mastery than D predicts with more:',', '.join(f"{f} {c:+.2f} ({100*z:.0f}% have)" for c,f,z in out[:7]))
print('   higher mastery than D predicts with more:',', '.join(f"{f} {c:+.2f}" for c,f,z in out[::-1][:6]))
