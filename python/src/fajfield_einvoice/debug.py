"""Debugging helpers: how every amount was calculated, codes in plain words, and a support report with personal data masked."""
import copy
import platform
import re
import traceback
from datetime import datetime, timezone
from .calc import calculate
from .model import CREDIT_REASONS, INVOICE_TYPES, PAYMENT_MEANS, VAT_CATEGORIES
from .validate import validate

SDK_VERSION = '0.1.0'
SPEC = {'country': 'AE', 'name': 'Peppol PINT AE', 'version': '1.0.4'}
FLAGS = ['Free zone supply', 'Deemed supply', 'Margin scheme', 'Summary invoice', 'Continuous supplies', 'Disclosed agent billing', 'E-commerce supply', 'Export']


def describe_transaction_type(code: str) -> list:
    if not re.match(r'^[01]{8}$', code or ''):
        return [f'Not a valid transaction type: "{code}" (must be 8 characters of 0 and 1)']
    return [f for i, f in enumerate(FLAGS) if code[i] == '1'] or ['Standard supply']


def describe(kind: str, code: str) -> str:
    table = {'vat': VAT_CATEGORIES, 'type': INVOICE_TYPES, 'payment': PAYMENT_MEANS, 'creditReason': CREDIT_REASONS}[kind]
    return table.get(code, f'Unknown {kind} code "{code}"')


def _g(x):
    return f'{x:g}' if isinstance(x, float) else str(x)


def explain(inv: dict, c: dict = None) -> str:
    c = c or calculate(inv)
    cur = c['currency']
    f = lambda x: '-' if x is None else f'{x:.2f}'
    fx = f" (1 {cur} = {_g(c['fx'])} AED)" if cur != 'AED' else ''
    kind = 'Credit note' if inv.get('kind') == 'credit-note' else 'Invoice'
    out = [f"{kind} {inv.get('number')}  {inv.get('issueDate')}  {cur}{fx}",
           f"Transaction: {', '.join(describe_transaction_type(c['transactionType']))} [{c['transactionType']}]", '', 'Lines']
    for l in c['lines']:
        ln = l['line']
        per = f" per {_g(l['baseQuantity'])}" if l['baseQuantity'] != 1 else ''
        was = f" (was {_g(l['grossPrice'])})" if l['priceDiscount'] else ''
        disc = f" − discount {_g(ln['discount'])}" if ln.get('discount') else ''
        out.append(f"  {l['id']}. {ln['name']}")
        out.append(f"     {_g(ln['quantity'])} × {_g(ln['price'])}{per}{was}{disc} = {f(l['net'])} {cur}")
        rate = f" {_g(l['rate'])}%" if l['rate'] is not None else ''
        out.append(f"     VAT {ln['vat']['category']} {describe('vat', ln['vat']['category'])}{rate}: {f(l['vat'])}   in AED: amount {f(l['aedAmount'])}, VAT {f(l['aedVat'])}")
    if inv.get('allowances') or inv.get('charges'):
        out += ['', 'Document allowances and charges']
        for a in inv.get('allowances') or []: out.append(f"  − {f(a['amount'])}  {a.get('reason') or a.get('reasonCode') or 'allowance'} (VAT {a['vat']['category']})")
        for a in inv.get('charges') or []: out.append(f"  + {f(a['amount'])}  {a.get('reason') or a.get('reasonCode') or 'charge'} (VAT {a['vat']['category']})")
    out += ['', 'VAT breakdown']
    for b in c['breakdown']:
        out.append(f"  {b['category']:<2} {(_g(b['rate']) + '%' if b['rate'] is not None else ''):<4} taxable {f(b['taxable']):>12}   VAT {f(b['tax']):>10}")
    t = c['totals']
    out += ['', 'Totals', f"  Lines              {f(t['lineExtension']):>12}"]
    if t['allowances']: out.append(f"  − Allowances       {f(t['allowances']):>12}")
    if t['charges']: out.append(f"  + Charges          {f(t['charges']):>12}")
    out += [f"  Without VAT        {f(t['taxExclusive']):>12}", f"  VAT                {f(t['tax']):>12}", f"  With VAT           {f(t['taxInclusive']):>12}"]
    if t['prepaid']: out.append(f"  − Prepaid          {f(t['prepaid']):>12}")
    out.append(f"  Amount due         {f(t['payable']):>12} {cur}")
    if cur != 'AED': out.append(f"  In AED: VAT {f(c['aed']['tax'])}, total with VAT {f(c['aed']['totalInclVat'])}")
    return '\n'.join(out)


def mask(v):
    """'100234567800003' → '1002•••••••0003'-style: keeps enough to recognise it."""
    if not v:
        return v
    if len(v) <= 4:
        return '•' * len(v)
    keep = min(4, len(v) // 4)
    return v[:keep] + '•' * (len(v) - keep * 2) + v[-keep:]


def redact(inv: dict) -> dict:
    """A copy with names, tax numbers, addresses, contacts and bank details masked. Amounts and codes stay."""
    c = copy.deepcopy(inv)
    def m(d, *keys):
        for k in keys:
            if d.get(k): d[k] = mask(d[k])
    for p in (c.get('seller'), c.get('buyer')):
        if not p: continue
        m(p, 'name', 'tradingName', 'trn', 'tin')
        if p.get('endpoint'): m(p['endpoint'], 'id')
        if p.get('legalId'): m(p['legalId'], 'id')
        if p.get('address'): m(p['address'], 'street', 'street2', 'postalCode')
        if p.get('contact'): m(p['contact'], *list(p['contact']))
    if c.get('payment'): m(c['payment'], 'accountId', 'accountName')
    if (c.get('delivery') or {}).get('address'): m(c['delivery']['address'], 'street')
    m(c, 'principalTrn', 'freeZoneBeneficiaryId')
    return c


def debug_report(inv: dict, redact_data=True, logs=None, trace_id=None, error=None) -> dict:
    """Everything needed to investigate a problem, in one dict. Safe for a support ticket when redact_data is True (default)."""
    calc = expl = None
    try:
        calc = calculate(inv); expl = explain(inv, calc)
    except Exception:  # noqa: BLE001 - reported through issues
        pass
    if calc and redact_data:
        calc = {**calc, 'lines': [{**l, 'line': redact({'x': l['line']})['x']} for l in calc['lines']]}
    r = {'sdk': f'fajfield-einvoice {SDK_VERSION}', 'spec': SPEC, 'createdAt': datetime.now(timezone.utc).isoformat(timespec='seconds').replace('+00:00', 'Z'),
         'runtime': f'python {platform.python_version()}', 'redacted': redact_data, 'invoice': redact(inv) if redact_data else inv,
         'issues': validate(inv), 'calculation': calc, 'explanation': expl}
    if trace_id: r['traceId'] = trace_id
    if logs: r['logs'] = list(logs)[-200:]
    if error: r['error'] = ''.join(traceback.format_exception(type(error), error, error.__traceback__)) if isinstance(error, BaseException) else str(error)
    return r


def format_issues(issues: list) -> str:
    if not issues:
        return 'No problems found.'
    return '\n'.join(f"{'✗' if i['severity'] == 'error' else '!'} {i['path'] or '(invoice)'}: {i['message']}" + (f"\n    → {i['hint']}" if i.get('hint') else '') + (f"  [{i['rule']}]" if i.get('rule') else '') for i in issues)
