# Partial rank correlations of positions.tsv features with Rocksmith's rating (official charts, given D) and with his
# Lead/Rhythm mastery (given D, log plays, days since played), 95 % bootstrap CIs. R79.
import csv,os,numpy as np,datetime
from scipy.stats import rankdata, spearmanr
r=list(csv.DictReader(open(os.path.join(os.environ.get('RS14_OUT','.'),'positions.tsv')),delimiter='\t'))
feats=['new10','new30','new30pm','newSong','winDistinct','high','mid','meanFhp','eps','shiftShare','bigShift','slowShift','shiftDist','posEnt','fretRange','jump','bigJump','tempoIrr','tempoDrift','novelty']
def num(x,k):
  try: return float(x[k])
  except: return np.nan
def resid(a,Z):
  a=rankdata(a); X=np.column_stack([np.ones(len(a))]+[rankdata(z) for z in Z]); b=np.linalg.lstsq(X,a,rcond=None)[0]; return a-X@b
rng=np.random.default_rng(1)
def pc(g,target,ctrl):
  y=np.array([num(x,target) for x in g]); Z=[np.array([num(x,c) if isinstance(c,str) else c(x) for x in g]) for c in ctrl]
  ry=resid(y,Z); out=[]
  for f in feats:
    v=np.array([num(x,f) for x in g]); 
    if np.std(v)==0 or np.isnan(v).any(): continue
    rf=resid(v,Z); c=np.corrcoef(rf,ry)[0,1]
    bs=[]
    for _ in range(300):
      i=rng.integers(0,len(g),len(g)); bs.append(np.corrcoef(rf[i],ry[i])[0,1])
    out.append((c,f,np.percentile(bs,2.5),np.percentile(bs,97.5)))
  return out
for p in ('Bass','Lead','Rhythm'):
  g=[x for x in r if x['path']==p and x['official']=='1' and x['alt']=='0' and num(x,'rs')>0 and not np.isnan(num(x,'tempoIrr'))]
  print(f'== {p}: Rocksmith rating vs feature, given D (n={len(g)}, rho(D,RS)={spearmanr([num(x,"D") for x in g],[num(x,"rs") for x in g]).correlation:.3f})')
  for c,f,lo,hi in sorted(pc(g,'rs',['D']),key=lambda z:-abs(z[0])): print(f'   {f:11s} {c:+.3f} [{lo:+.3f},{hi:+.3f}]')
# his guitar results, control D, log plays, age
now=datetime.datetime(2026,12,7)
def age(x):
  try: return (now-datetime.datetime.fromisoformat(x['las'][:19])).days
  except: return np.nan
P=[x for x in r if num(x,'mastery')>0 and x['path'] in('Lead','Rhythm') and x['alt']=='0' and not np.isnan(num(x,'tempoIrr')) and not np.isnan(age(x))]
print(f'== his mastery (Lead+Rhythm, n={len(P)}), given D, log plays, days since played')
for c,f,lo,hi in sorted(pc(P,'mastery',['D',lambda x:np.log(num(x,'plays')+1),age]),key=lambda z:-abs(z[0])): print(f'   {f:11s} {c:+.3f} [{lo:+.3f},{hi:+.3f}]')
