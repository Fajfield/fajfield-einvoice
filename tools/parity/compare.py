"""Checks that every SDK's parity dump matches the JavaScript one exactly.
   python tools/parity/compare.py js.json python.json dotnet.json dart.json"""
import difflib, json, sys

ref = json.load(open(sys.argv[1], encoding='utf-8'))
total = sum(len(v) for v in ref.values())
failed = False
for path in sys.argv[2:]:
    other = json.load(open(path, encoding='utf-8'))
    bad = []
    for sec, items in ref.items():
        for k, a in items.items():
            if a != other.get(sec, {}).get(k):
                bad.append((sec, k, a, other.get(sec, {}).get(k)))
    print(f'{path}: {total - len(bad)}/{total} identical')
    for sec, k, a, b in bad[:5]:
        print(f'  DIFF {sec} {k}')
        if isinstance(a, str):
            print('\n'.join('    ' + l for l in list(difflib.unified_diff(a.splitlines(), (b or '').splitlines(), lineterm='', n=0))[2:8]))
        else:
            print('    js:', json.dumps(a)[:300]); print('    it:', json.dumps(b)[:300])
    failed |= bool(bad)
sys.exit(1 if failed else 0)
