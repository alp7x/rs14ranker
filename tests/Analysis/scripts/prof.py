# Decrypts the profile (read only) and writes its per-chart stats to prof_songs.json. Needs pycryptodome.
import json,zlib,os
from Crypto.Cipher import AES
raw=open(os.environ.get('RS14_PROFILE','profile_PRFLDB'),'rb').read()
key=bytes.fromhex('728B369E24ED0134768511021812AFC0A3C25D02065F166B4BCC58CD2644F29E')
body=raw[20:]; body=body[:len(body)//16*16]
z=zlib.decompressobj().decompress(AES.new(key,AES.MODE_ECB).decrypt(body))
j=json.loads(z.decode('utf-8').rstrip('\0'))
json.dump(j['Stats']['Songs'],open(os.path.join(os.environ.get('RS14_OUT','.'),'prof_songs.json'),'w'))
