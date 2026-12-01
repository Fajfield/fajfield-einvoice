"""All the arithmetic, with PINT rounding: each stated amount is rounded to 2 decimals; totals are sums of stated amounts."""
from decimal import Decimal, ROUND_HALF_UP


def r2(x) -> float:
    x = float(x)
    if x != x or x in (float('inf'), float('-inf')):
        return x
    return float(Decimal(repr(float(x))).quantize(Decimal('0.01'), rounding=ROUND_HALF_UP))


def amt(x) -> str:
    s = f'{r2(x):.2f}'
    if s.endswith('.00'):
        s = s[:-3]
    elif s.endswith('0') and '.' in s:
        s = s[:-1]
    return '0' if s == '-0' else s


def num(x) -> str:
    x = float(x)
    if x.is_integer():
        return str(int(x))
    return format(round(x, 6), 'f').rstrip('0').rstrip('.')


def rate_of(v: dict):
    c = v.get('category')
    if c in ('E', 'O'):
        return None
    if v.get('rate') is not None:
        return v['rate']
    return 0 if c == 'Z' else 5


def transaction_type(t=None) -> str:
    t = t or {}
    keys = ['freeZone', 'deemedSupply', 'marginScheme', 'summary', 'continuous', 'disclosedAgent', 'eCommerce', 'exports']
    return ''.join('1' if t.get(k) else '0' for k in keys)


def calculate(inv: dict) -> dict:
    cur = (inv.get('currency') or 'AED').upper()
    fx = 1 if cur == 'AED' else (inv.get('exchangeRate') or float('nan'))
    lines = []
    for i, ln in enumerate(inv.get('lines') or []):
        base = ln.get('baseQuantity') or 1
        gross = ln['grossPrice'] if ln.get('grossPrice') is not None else ln['price']
        net = r2(r2(ln['quantity'] * (ln['price'] / base)) - (ln.get('discount') or 0) + (ln.get('charge') or 0))
        rate = rate_of(ln['vat'])
        cat = ln['vat']['category']
        vat = None if cat == 'E' else (r2(net * (rate or 0) / 100) if cat == 'S' else 0)
        lines.append({'line': ln, 'index': i, 'id': ln.get('id') or str(i + 1), 'baseQuantity': base, 'grossPrice': gross,
                      'priceDiscount': r2(gross - ln['price']), 'net': net, 'vat': vat, 'rate': rate,
                      'aedAmount': r2((net + (vat or 0)) * fx), 'aedVat': None if vat is None else r2(vat * fx)})
    groups = {}

    def add(v, amount):
        rate = rate_of(v)
        key = f"{v['category']}|{'' if rate is None else rate}"
        g = groups.get(key)
        if g is None:
            g = {'category': v['category'], 'rate': rate, 'taxable': 0.0, 'tax': 0.0}
            if v.get('exemptionCode'): g['exemptionCode'] = v['exemptionCode']
            if v.get('exemptionReason'): g['exemptionReason'] = v['exemptionReason']
            groups[key] = g
        g['taxable'] = r2(g['taxable'] + amount)

    for l in lines: add(l['line']['vat'], l['net'])
    for a in inv.get('allowances') or []: add(a['vat'], -r2(a['amount']))
    for c in inv.get('charges') or []: add(c['vat'], r2(c['amount']))
    breakdown = [{**g, 'tax': r2(g['taxable'] * (g['rate'] or 0) / 100) if g['category'] == 'S' else 0.0} for g in groups.values()]
    s = lambda xs: r2(sum(r2(x['amount']) for x in (xs or [])))
    line_ext = r2(sum(l['net'] for l in lines))
    allow, charges = s(inv.get('allowances')), s(inv.get('charges'))
    tax_excl = r2(line_ext - allow + charges)
    tax = r2(sum(b['tax'] for b in breakdown))
    tax_incl = r2(tax_excl + tax)
    prepaid, rounding = r2(inv.get('prepaid') or 0), r2(inv.get('rounding') or 0)
    return {'currency': cur, 'fx': fx, 'lines': lines, 'breakdown': breakdown,
            'totals': {'lineExtension': line_ext, 'allowances': allow, 'charges': charges, 'taxExclusive': tax_excl, 'tax': tax,
                       'taxInclusive': tax_incl, 'prepaid': prepaid, 'rounding': rounding, 'payable': r2(tax_incl - prepaid + rounding)},
            'aed': {'tax': r2(tax * fx), 'totalInclVat': r2(tax_incl * fx)},
            'transactionType': transaction_type(inv.get('transaction'))}
