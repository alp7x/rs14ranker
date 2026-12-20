# Level100 per path from the whole library (rule: official = disc + official DLC, no alt/bonus, no RS1, no CDLC,
# no disabled, no Notetrackers exercises; median D and median notes per 3 minutes taken separately).
# Needs full.tsv from Analysis/Library (Dnew = today's weights) and the player's library.json (for the population flags).
#   RS14_OUT=<folder with full.tsv> RS14_LIBRARY=<library.json> python3 level100.py
import json,csv,os,numpy as np
OUT=os.environ.get('RS14_OUT','.')
LIB=os.environ.get('RS14_LIBRARY','/mnt/user-data/uploads/Local--RS14Ranker/library.json')
PRE='c:\\program files (x86)\\steam\\steamapps\\common\\rocksmith2014\\'
d=json.load(open(LIB,encoding='utf-8-sig'))
full={(x['file'].lower(),x['pid']):x for x in csv.DictReader(open(os.path.join(OUT,'full.tsv')),delimiter='\t')}
miss=mism=0
for e in d['Entries']:
    f=e['File'].lower()
    x=full.get((f[len(PRE):].replace('\\','/'),e['PersistentId'])) if f.startswith(PRE) else None
    if x is None: miss+=1; continue
    if abs(float(x['Dold'])-e['Difficulty'])>1e-9: mism+=1
    e['Dnew']=float(x['Dnew'])
print(f"library entries {len(d['Entries'])}, not in the notes {miss}, Dold differing from library.json {mism} (0 = Dold weights = the library's model)")
pop=[e for e in d['Entries'] if 'Dnew' in e and e['Official'] and not e['AltOrBonus'] and 'rs1compat' not in e['File'].lower()
     and not e['File'].lower().endswith('.disabled') and e['Length']>0 and 'notetrackers' not in e['Artist'].lower()]
def fcexp(D,n): return 1000*((D+1)/5.65)**1.5*(n/506)**0.5
for p in ('Lead','Rhythm','Bass'):
    g=[e for e in pop if e['PathKind']==p]
    D=np.median([e['Dnew'] for e in g]); n3=np.median([e['Notes']/e['Length']*180 for e in g])
    print(f"{p:6} parts {len(g)}  median D {D:.4f}  notes/3 min {n3:.2f}  Level100 {round(fcexp(D,n3)*1000):,}")
