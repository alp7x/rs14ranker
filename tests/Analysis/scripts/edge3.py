import csv,numpy as np
from scipy.stats import rankdata
exec(open('edge1.py').read().split("def resid")[0])
P=[x for x in r if x['mastery']>=0 and x['path'] in ('Lead','Rhythm') and x['alt']==0 and x['plays']>0]
M=rankdata([x['mastery'] for x in P])
base=np.column_stack([np.ones(len(P)),rankdata([x['D'] for x in P]),np.log1p([x['plays'] for x in P])])
def partial(v):
    v=rankdata(v); bm=np.linalg.lstsq(base,M,rcond=None)[0]; bv=np.linalg.lstsq(base,v,rcond=None)[0]
    return np.corrcoef(M-base@bm, v-base@bv)[0,1]
for k in ('Pick','Fret','Shift','Chord','Tech','PickPk','FretPk','ShiftPk','ChordPk','TechPk'):
    print(k, '%+.3f'%partial([x[k] for x in P]))
print('lead share', '%+.3f'%partial([x['path']=='Lead' for x in P]))
# within path
for p in ('Lead','Rhythm'):
    Q=[x for x in P if x['path']==p]
    Mq=rankdata([x['mastery'] for x in Q]); bq=np.column_stack([np.ones(len(Q)),rankdata([x['D'] for x in Q]),np.log1p([x['plays'] for x in Q])])
    def pq(v):
        v=rankdata(v); a=np.linalg.lstsq(bq,Mq,rcond=None)[0]; b=np.linalg.lstsq(bq,v,rcond=None)[0]; return np.corrcoef(Mq-bq@a,v-bq@b)[0,1]
    for x in Q: x['s_leg']=x['s_PullOff']+x['s_HammerOn']
    print(p,len(Q),' '.join(f"{f} {pq([x[f] for x in Q]):+.2f}" for f in ('s_leg','s_Slide','s_Bend','s_Vibrato','maxfret','len','bpm','Tech','Chord')))
