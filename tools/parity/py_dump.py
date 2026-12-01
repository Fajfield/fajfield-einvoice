"""Parity dump from the Python SDK. Run from the repo root: python tools/parity/py_dump.py out.json"""
import json, os, sys
sys.path.insert(0, 'python/src')
import fajfield_einvoice as sdk

out = {'validate': {}, 'parse': {}, 'rebuilt': {}, 'explain': {}}
for f in sorted(os.listdir('spec/invoices')):
    if f.endswith('.json'):
        inv = json.load(open('spec/invoices/' + f, encoding='utf-8'))
        out['validate'][f] = sdk.validate(inv); out['explain'][f] = sdk.explain(inv)
for k, inv in json.load(open('spec/broken.json', encoding='utf-8')).items():
    out['validate'][k] = sdk.validate(inv)
R = 'tools/rules/samples/'
if os.path.isdir(R):
    for f in sorted(os.listdir(R)):
        if f.endswith('.xml'):
            p = sdk.from_pint_ae(open(R + f, encoding='utf-8').read())
            out['parse'][f] = p; out['validate']['s:' + f] = sdk.validate(p['invoice']); out['rebuilt'][f] = sdk.to_pint_ae(p['invoice'])
json.dump(out, open(sys.argv[1], 'w', encoding='utf-8'))
