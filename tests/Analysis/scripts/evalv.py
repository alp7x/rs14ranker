import csv,sys,os,numpy as np
OUT=os.environ.get('RS14_OUT','.')
from scipy.stats import spearmanr, rankdata
r=list(csv.DictReader(open(os.path.join(OUT,'var.tsv')),delimiter='\t'))
import json
from datetime import datetime
songs=json.load(open(os.path.join(OUT,'prof_songs.json')))
def age(pid):
    t=songs.get(pid,{}).get('DateLAS')
    try: return (datetime(2026,12,7)-datetime.strptime(t[:19],'%Y-%m-%d %H:%M:%S')).days
    except: return None
for x in r:
    for k in x:
        if k not in ('file','song','path','pid'): x[k]=float(x[k])
    x['age']=age(x['pid'])
ks=[c for c in r[0] if c.startswith('D_')]
P=[x for x in r if x['mastery']>=0 and x['path'] in ('Lead','Rhythm') and x['alt']==0 and x['age'] is not None]
ar=rankdata([x['age'] for x in P]); mr=rankdata([x['mastery'] for x in P]); madj=mr-np.polyval(np.polyfit(ar,mr,1),ar)
def fc(x): return x['mastery']>=0.9995 and x['streak']>=x['notes']
def auc(s,y):
    s=np.array(s); y=np.array(y); rk=rankdata(-s); pos=y.sum(); neg=len(y)-pos
    return (rk[y].sum()-pos*(pos+1)/2)/(pos*neg)
m=np.array([x['mastery'] for x in P]); y=np.array([fc(x) for x in P]); hi=np.array([x['D_cur']>=4 for x in P])
lead=np.array([x['path']=='Lead' for x in P])
base=np.array([x['D_cur'] for x in P]); rng=np.random.default_rng(3); idx=[rng.integers(0,len(P),len(P)) for _ in range(300)]
for k in ks:
    s=np.array([x[k] for x in P])
    w=np.mean([spearmanr(s[i],m[i]).correlation < spearmanr(base[i],m[i]).correlation for i in idx])
    rs={p:spearmanr([x[k] for x in r if x['path']==p and x['official']==1 and x['alt']==0 and x['rs']>0],[x['rs'] for x in r if x['path']==p and x['official']==1 and x['alt']==0 and x['rs']>0]).correlation for p in ('Lead','Rhythm','Bass')}
    ch=np.array([abs(x[k]-x['D_cur']) for x in r])
    wa=np.mean([spearmanr(s[i],madj[i]).correlation < spearmanr(base[i],madj[i]).correlation for i in idx])
    print(f"{k:10} age-adjusted rho {spearmanr(s,madj).correlation:.4f} better {100*wa:.0f}% | his rho {spearmanr(s,m).correlation:.4f} (D>=4 {spearmanr(s[hi],m[hi]).correlation:.4f}; Lead {spearmanr(s[lead],m[lead]).correlation:.4f}) AUC {auc(-s,y):.4f} better {100*w:.0f}% | RS L {rs['Lead']:.4f} R {rs['Rhythm']:.4f} B {rs['Bass']:.4f} | >0.5 changed {(ch>0.5).sum()}")
