"""Keeps the names and sizes of the only gear types that come in more than one size.
Usage: python -I make_sizes.py base_items.min.json item-sizes.json   (data: repoe-fork.github.io/poe2)"""
import json,sys
KINDS={'CrestShield','Targe','TowerShield','Wand'}
out={}
for x in json.load(open(sys.argv[1],encoding='utf-8')).values():
    w,h,n=x['inventory_width'],x['inventory_height'],x['name']
    if x['item_class'] in KINDS and isinstance(n,str) and n and '[' not in n and len(n)<60:
        assert type(w) is int and type(h) is int and 1<=w<=2 and 1<=h<=4
        assert out.setdefault(n,[w,h])==[w,h],n
json.dump(dict(sorted(out.items())),open(sys.argv[2],'w',encoding='utf-8',newline='\n'),indent=0,ensure_ascii=False)
print(len(out),[ (n,s) for n,s in out.items() if s==[2,3]][-6:])
