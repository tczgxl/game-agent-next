"""Compile offline research notes into game-specific indexes. Never runs input code or fetches URLs."""
import argparse, csv, json, hashlib, pathlib, re, tempfile, os
from urllib.parse import urlsplit
P=pathlib.Path
TARGET=P(__file__).resolve().parents[2]/"packs"/"game-center"/"steam-1782120"
BUILD="27653889"
def encode(data):
    return (json.dumps(data,ensure_ascii=False,separators=(',',':'))+'\n').encode()
def rows(path):
    if path.stat().st_size>4_000_000: raise ValueError("输入超出 4 MB")
    with path.open(encoding='utf-8-sig', newline="") as h:
        if path.suffix.lower()=='.json':
            data=json.load(h)
            if not isinstance(data,list):raise ValueError("需要卡片数组")
            return data
        if path.suffix.lower() not in ['.csv','.tsv']:raise ValueError("仅支持 JSON、CSV 或 TSV")
        return list(csv.DictReader(h,delimiter='\t' if path.suffix.lower()=='.tsv' else ','))
def strings(a,maxlen):
    if isinstance(a,str): a=[v.strip() for v in re.split(r'[|，,、]',a) if v.strip()]
    if not isinstance(a,list) or len(a)>128 or any(not isinstance(i,str) or not 0<len(i)<=maxlen for i in a):raise ValueError("请检查标签或物品编号")
    return list(dict.fromkeys(a))
def compile_notes(paths,items):
    result={}
    for p in paths:
        for n,r in enumerate(rows(p),1):
            def field(k,maxlen):
                val=r.get(k,'')
                if not isinstance(val,str) or not val.strip() or len(val)>maxlen or any(ord(i)<32 and i not in '\n\r\t' for i in val):raise ValueError(f"{p} 条目 {n} 的 {k} 缺失或过长")
                return val.strip()
            card={k:field(k,m)for k,m in {'id':130,'kind':32,'title':150,'answer':1600,'url':850,'author':160,'version':120,'locator':450,'status':32}.items()}
            address=urlsplit(card['url'])
            if address.scheme!='https' or not address.hostname or address.username or address.password: raise ValueError(f"{p} 条目 {n} 需要原始 HTTPS 来源")
            if card['kind'] not in ('gun','route','chart','table') or card['status'] not in ('reviewed','candidate','historical'):raise ValueError(card['id'])
            card['keywords']=strings(r.get('keywords',[]),110)
            card['items']=strings(r.get('items',[]),120)
            if card['status']=='reviewed' and card['version'] not in ('1.5.2',BUILD):card['status']='historical'
            if card['status']=='reviewed' and (not card['keywords'] or set(card['items'])-items.keys()):raise ValueError(f"未核对 ID {card['id']} {set(card['items'])-items.keys()}")
            if card['id'] in result:raise ValueError("重复卡号 "+card['id'])
            # Third-party opinions never grant the ability to sell or trigger actions.
            result[card['id']]=card
    return list(result.values())

def catalog(vm):
    acf=vm.parents[2]/'appmanifest_1782120.acf'
    if not re.search(r'"buildid"\s+"'+BUILD+r'"',acf.read_text()):raise ValueError("游戏版本变化，请重新核对")
    folder=vm/'ZS_vanilla'
    def csvdata(file):
        with file.open(encoding='utf-8-sig',newline="") as f:return list(csv.reader(f))
    z={row[1]:row[4] for row in csvdata(folder/'languages/chinese_simplified/chinese_simplified.csv') if len(row)>4}
    aliases={row[0].casefold():row[1] for row in csvdata(folder/'gamedata/alias_map.csv') if len(row)>1}
    result={}
    tables='ammo armor backpack barter book book_r cassette_radio consumable container documents grenade headset injector key medication premium repair_armor repair_weapon upgrade_base_kit w_mod weapon'.split()
    for table in tables:
        raw=(folder/f'gamedata/{table}.json').read_text(encoding='utf-8-sig')
        data=json.loads(re.sub(r',\s*([}\]])',r'\1',raw))['data']
        for key,detail in data.items():
            if key in ('no_item','no_weapon') or not isinstance(detail,dict):continue
            b=detail.get('basic',{})
            if not isinstance(b.get('can_be_sold'),bool):continue
            name=b['name']
            loc=aliases.get(name.casefold(),name)
            if key in result: raise ValueError('物品 ID 重复 '+key)
            result[key]={'name':z.get(loc,name),'table':table,'quest':bool(b.get('quest_item')),'canSell':b['can_be_sold'],
                'value':int(b['value']),'stack':int(b['stack_max'])}
    if len(result)<900 or result['smartphone']['name']!='智能手机':raise ValueError('索引缺失')
    return result

def main():
    ap=argparse.ArgumentParser()
    ap.add_argument('--vm',type=P,default=P(r'C:\Program Files (x86)\Steam\steamapps\common\ZERO Sievert\VM'))
    ap.add_argument('--dest',type=P,default=TARGET)
    ap.add_argument('--publish',action='store_true',help='核对完成后才写入。默认仅预览')
    ap.add_argument('notes',nargs='+',type=P)
    args=ap.parse_args()
    items=catalog(args.vm)
    notes=compile_notes(args.notes,items)
    print('物品',len(items),'攻略',len(notes),{s:sum(n['status']==s for n in notes) for s in ['reviewed','historical','candidate']})
    if not args.publish:return
    args.dest.mkdir(parents=True,exist_ok=True)
    payload=encode({'schema':1,'app':1782120,'build':BUILD,'version':'1.5.2','items':items,'cards':notes})
    target=args.dest/'field-guide.json'
    if target.exists() and target.read_bytes()==payload:return
    # Single-file publication. Keep editorial inputs in tools, never mix a player save into a pack.
    with tempfile.NamedTemporaryFile(dir=args.dest,delete=False) as out:
        out.write(payload);tmp=out.name
    os.replace(tmp,target)
    print(target, hashlib.sha256(payload).hexdigest())
if __name__=='__main__':main()
