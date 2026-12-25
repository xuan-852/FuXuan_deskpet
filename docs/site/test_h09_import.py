from pathlib import Path
import hashlib,json,sys
if __name__ == '__main__':
    root=Path(sys.argv[1])
    out=[]
    for line in (root/'INPUTS.sha256').read_text().splitlines():
        digest,name=line.split()
        raw=(root/name).read_bytes()
        if hashlib.sha256(raw).hexdigest()!=digest: raise ValueError(name)
        for w in json.loads(raw):
            e,r=w['exp'],w['room']
            out.append(dict(id=w['id'],split=Path(name).stem,ids=e['ids'],A=e['A'],B=e['B'],tail=e['common_tail'],start=r['start'],history=r['history'],T=r['T']))
    Path(__file__).with_name('data').joinpath('h09_worlds.json').write_text(json.dumps(out,separators=(',',':')),encoding='utf8')
    
