"""Checks an invoice against the UAE rules and explains every problem: field, what is wrong, how to fix it, official rule."""
import re
from datetime import date
from .calc import calculate, rate_of
from .model import CREDIT_REASONS, EMIRATES, INVOICE_TYPES, LEGAL_ID_TYPES, REVERSE_CHARGE_TYPES, VAT_CATEGORIES

TRN = re.compile(r'^1\d{12}03$')
TIN = re.compile(r'^1\d{9}$')
TRN_HINT = 'A TRN has 15 digits, starts with 1 and ends with 03, for example 100234567800003.'


def _valid_date(s):
    if not isinstance(s, str) or not re.match(r'^\d{4}-\d{2}-\d{2}$', s):
        return False
    try:
        date.fromisoformat(s); return True
    except ValueError:
        return False


def _endpoint(p):
    if not p:
        return None
    return p.get('endpoint') or ({'scheme': '0235', 'id': p['tin']} if p.get('tin') else None)


def validate(inv: dict) -> list:
    out = []
    def issue(sev, code, path, message, hint=None, rule=None):
        i = {'severity': sev, 'code': code, 'path': path, 'message': message}
        if hint: i['hint'] = hint
        if rule: i['rule'] = rule
        out.append(i)
    err = lambda *a: issue('error', *a)
    warn = lambda *a: issue('warning', *a)
    if not isinstance(inv, dict):
        err('invoice.missing', '', 'No invoice was given.'); return out
    credit = inv.get('kind') == 'credit-note'
    typ = inv.get('typeCode') or ('381' if credit else '380')
    out_of_scope = typ in ('480', '81')
    t = inv.get('transaction') or {}
    if not (inv.get('number') or '').strip(): err('number.missing', 'number', 'The invoice number is missing.')
    if not _valid_date(inv.get('issueDate')): err('issueDate.format', 'issueDate', f"The issue date \"{inv.get('issueDate') or ''}\" is not a valid date.", "Use 'YYYY-MM-DD', for example '2026-11-30'.")
    if inv.get('dueDate') and not _valid_date(inv['dueDate']): err('dueDate.format', 'dueDate', f"The due date \"{inv['dueDate']}\" is not a valid date.", "Use 'YYYY-MM-DD'.")
    if inv.get('dueDate') and _valid_date(inv.get('issueDate')) and _valid_date(inv['dueDate']) and inv['dueDate'] < inv['issueDate']: warn('dueDate.beforeIssue', 'dueDate', 'The due date is before the issue date.')
    if typ not in INVOICE_TYPES: err('typeCode.unknown', 'typeCode', f'Type code "{typ}" is not used in the UAE.', f"Use one of: {', '.join(INVOICE_TYPES)}.")
    if credit and typ not in ('381', '81'): err('typeCode.notCredit', 'typeCode', f'A credit note cannot use type code {typ}.', "Use '381' (tax credit note) or '81'.")
    if not credit and typ in ('381', '81'): err('typeCode.credit', 'typeCode', f'Type code {typ} is a credit note.', "Set kind: 'credit-note'.")
    cur = (inv.get('currency') or 'AED').upper()
    if not re.match(r'^[A-Z]{3}$', cur): err('currency.format', 'currency', f"\"{inv.get('currency')}\" is not a currency code.", "Use a 3-letter ISO code such as 'AED' or 'USD'.")
    if cur != 'AED':
        fx = inv.get('exchangeRate')
        if not (isinstance(fx, (int, float)) and fx > 0): err('exchangeRate.missing', 'exchangeRate', f'The invoice is in {cur}, so the exchange rate to AED is required.', 'Set exchangeRate: how many AED one unit of the currency is worth, e.g. 3.6725 for USD.', 'ibr-159-ae')
        elif not re.match(r'^\d+(\.\d{1,6})?$', repr(float(fx)).rstrip('0').rstrip('.') if not float(fx).is_integer() else str(int(fx))): err('exchangeRate.decimals', 'exchangeRate', 'The exchange rate has more than 6 decimal places.', None, 'ibr-002-ae')
    cn = inv.get('creditNote') or {}
    if credit:
        reasons = ', '.join(CREDIT_REASONS)
        if not cn.get('reason'): err('creditNote.reason.missing', 'creditNote.reason', 'A credit note needs a reason.', f'Use one of: {reasons}.', 'ibr-055-ae')
        elif cn['reason'] not in CREDIT_REASONS: err('creditNote.reason.unknown', 'creditNote.reason', f"\"{cn['reason']}\" is not a credit note reason code.", f'Use one of: {reasons}.', 'ibr-001-ae')
        if not cn.get('invoiceNumber'): warn('creditNote.invoice.missing', 'creditNote.invoiceNumber', 'The credit note does not say which invoice it corrects.')
        if t.get('summary') or t.get('deemedSupply') or t.get('marginScheme'): err('transaction.credit', 'transaction', 'A credit note cannot be a summary invoice, deemed supply or margin scheme.', None, 'ibr-157-ae')
    if t.get('freeZone') and not inv.get('freeZoneBeneficiaryId'): err('freeZone.beneficiary', 'freeZoneBeneficiaryId', 'A free zone supply needs the beneficiary ID.', None, 'ibr-007-ae')
    if t.get('disclosedAgent'):
        pt = inv.get('principalTrn')
        if not pt: err('disclosedAgent.principal', 'principalTrn', "Disclosed agent billing needs the principal's TRN.", None, 'ibr-137-ae')
        elif pt == (inv.get('seller') or {}).get('trn'): err('disclosedAgent.sameTrn', 'principalTrn', "The principal's TRN must be different from the seller's TRN.", None, 'ibr-176-ae')
        elif not TRN.match(pt): err('principalTrn.format', 'principalTrn', f'The principal\'s TRN "{pt}" is not valid.', TRN_HINT, 'ibr-132-ae')
    per = inv.get('period')
    if t.get('summary') and not per: err('summary.period', 'period', 'A summary invoice needs the invoicing period (start and end dates).', None, 'ibr-138-ae')
    if per:
        if not _valid_date(per.get('start')) or not _valid_date(per.get('end')): err('period.format', 'period', 'The invoicing period dates are not valid.', "Use 'YYYY-MM-DD'.")
        if per.get('frequency') == 'OTH' and not inv.get('note'): err('period.frequency.note', 'note', "Billing frequency is 'Other', so explain it in the note.", None, 'ibr-160-ae')

    def address(a, path, rule=None):
        if not (a.get('street') or '').strip(): err('address.street.missing', f'{path}.street', f'Address line 1 is missing ({path}).', None, rule)
        if not (a.get('city') or '').strip(): err('address.city.missing', f'{path}.city', f'The city is missing ({path}).', None, rule)
        country = (a.get('country') or 'AE').upper()
        if not re.match(r'^[A-Z]{2}$', country): err('address.country.format', f'{path}.country', f"\"{a.get('country')}\" is not a 2-letter country code.")
        em = a.get('emirate')
        if not em:
            err('address.emirate.missing', f'{path}.emirate', f'The emirate is missing ({path}).' if country == 'AE' else f'The state or region is missing ({path}).',
                f"Use one of: {', '.join(EMIRATES)}." if country == 'AE' else None, rule)
        elif country == 'AE' and em not in EMIRATES:
            err('address.emirate.unknown', f'{path}.emirate', f'"{em}" is not an emirate code.', 'Use one of: ' + ', '.join(f'{k} ({v})' for k, v in EMIRATES.items()) + '.', 'ibr-128-ae')

    def party(p, who, seller):
        if not p:
            err(f'{who}.missing', who, f'The {who} is missing.'); return
        if not (p.get('name') or '').strip(): err(f'{who}.name.missing', f'{who}.name', f"The {who}'s legal name is missing.")
        if p.get('trn') and not TRN.match(p['trn']): err(f'{who}.trn.format', f'{who}.trn', f"The {who}'s TRN \"{p['trn']}\" is not valid.", TRN_HINT, 'ibr-132-ae')
        if p.get('tin') and not TIN.match(p['tin']): err(f'{who}.tin.format', f'{who}.tin', f"The {who}'s TIN \"{p['tin']}\" is not valid.", 'A TIN has 10 digits and starts with 1. It is usually the first 10 digits of the TRN.', 'ibr-148-ae')
        if p.get('trn') and p.get('tin') and TRN.match(p['trn']) and TIN.match(p['tin']) and not p['trn'].startswith(p['tin']): warn(f'{who}.tin.mismatch', f'{who}.tin', f"The {who}'s TIN is not the start of its TRN. Check both numbers.")
        ep = _endpoint(p)
        if not ep: err(f'{who}.endpoint.missing', f'{who}.tin', f'The {who} needs a Peppol address: give its TIN, or set endpoint.',
                       "For a buyer abroad without a UAE TIN, the official samples use endpoint { scheme: '0235', id: '9900000099' }." if who == 'buyer' else None)
        if seller and ep and ep['scheme'] == '0235' and not p.get('legalId'): err('seller.legalId.missing', 'seller.legalId', "The seller's legal registration (for example the trade licence) is required.", None, 'ibr-150-ae')
        l = p.get('legalId')
        if l:
            lp, uae = f'{who}.legalId', bool(ep and ep['scheme'] == '0235')
            if uae and not l.get('type'): err(f'{who}.legalId.type.missing', f'{lp}.type', f"The type of the {who}'s legal registration is required.", 'Use one of: ' + ', '.join(f'{k} ({v})' for k, v in LEGAL_ID_TYPES.items()) + '.', 'ibr-181-ae' if seller else 'ibr-180-ae')
            if l.get('type') and l['type'] not in LEGAL_ID_TYPES: err(f'{who}.legalId.type', f'{lp}.type', f"\"{l['type']}\" is not a legal registration type.", f"Use one of: {', '.join(LEGAL_ID_TYPES)}.", 'ibr-173-ae' if seller else 'ibr-183-ae')
            if not (l.get('id') or '').strip(): err(f'{who}.legalId.id', f'{lp}.id', f"The {who}'s legal registration number is missing.")
            if uae and l.get('type') == 'TL' and not l.get('authority'): err(f'{who}.legalId.authority', f'{lp}.authority', 'For a trade licence, the issuing authority is required.', "For example 'Dubai Department of Economy and Tourism'.", 'ibr-172-ae' if seller else 'ibr-101-ae')
            if l.get('type') == 'PAS' and not re.match(r'^[A-Z]{2}$', l.get('passportCountry') or ''): err(f'{who}.legalId.passportCountry', f'{lp}.passportCountry', 'For a passport, the issuing country is required as a 2-letter code.', "For example 'IN' or 'GB'.", 'ibr-012-ae' if seller else 'ibr-010-ae')
        if not p.get('address'): err(f'{who}.address.missing', f'{who}.address', f"The {who}'s address is missing.", None, 'ibr-143-ae' if seller else 'ibr-144-ae')
        else: address(p['address'], f'{who}.address', 'ibr-143-ae' if seller else 'ibr-144-ae')

    seller, buyer = inv.get('seller'), inv.get('buyer')
    party(seller, 'seller', True); party(buyer, 'buyer', False)
    if seller and not out_of_scope and not seller.get('trn'): err('seller.trn.missing', 'seller.trn', "The seller's TRN is required on a tax invoice.", TRN_HINT, 'ibr-134-ae')
    if seller and not seller.get('trn') and not seller.get('tin'): err('seller.taxId.missing', 'seller', 'The seller needs a TRN or a TIN.', None, 'ibr-177-ae')
    bep = _endpoint(buyer)
    if buyer and bep and bep['scheme'] == '0235' and not re.match(r'^[19]\d{9}$', bep['id']) and not buyer.get('legalId'): err('buyer.legalId.missing', 'buyer.legalId', "The buyer's legal registration (for example the trade licence) is required.", None, 'ibr-149-ae')
    if buyer and out_of_scope and not buyer.get('legalId'): err('buyer.legalId.outOfScope', 'buyer.legalId', "This document type needs the buyer's legal registration.", None, 'ibr-136-ae')
    if buyer and not t.get('exports') and bep and bep['scheme'] == '0235' and not re.match(r'^1\d{9}$', bep['id']) and not buyer.get('trn'): err('buyer.trn.required', 'buyer.trn', "The buyer's TRN is required unless the buyer has a UAE TIN as its Peppol address, or this is an export.", None, 'ibr-135-ae')
    pay = inv.get('payment') or {}
    if not credit and not out_of_scope and not t.get('deemedSupply') and not pay.get('means'): err('payment.means.missing', 'payment.means', 'How the buyer pays is missing.', "Set payment.means, e.g. '30' credit transfer, '10' cash, '55' debit card.", 'ibr-191-ae')
    if pay.get('means') == '30' and not pay.get('accountId'): err('payment.account.missing', 'payment.accountId', 'For a credit transfer, the bank account (IBAN) to pay into is required.', None, 'ibr-192-ae')
    dl = inv.get('delivery')
    if t.get('exports') and dl and not ((dl.get('address') or {}).get('street') and dl['address'].get('city') and dl['address'].get('emirate')): err('delivery.address.export', 'delivery.address', 'For an export, the delivery address needs street, city and state or emirate.', None, 'ibr-152-ae')
    if dl and dl.get('address'): address(dl['address'], 'delivery.address')

    def vat(v, path, label, exempt_rule):
        rate = rate_of(v)
        if v['category'] == 'S' and rate != 5: err('vat.rate.standard', f'{path}.rate', f'{label}: the standard VAT rate in the UAE is 5%, not {rate:g}%.', None, 'ibr-190-ae')
        if v['category'] == 'Z' and rate != 0: err('vat.rate.zero', f'{path}.rate', f'{label}: a zero-rated supply must have rate 0.', None, 'ibr-120-ae')
        if v['category'] == 'E' and not v.get('exemptionCode'): err('vat.exemption.missing', f'{path}.exemptionCode', f'{label} is exempt, so the exemption reason code is required.', "For example 'DL8.46.2'.", exempt_rule)

    lines = inv.get('lines') or []
    if not lines: err('lines.missing', 'lines', 'The invoice has no lines.')
    cats = set()
    rc_types = ', '.join(REVERSE_CHARGE_TYPES)
    for i, l in enumerate(lines):
        p, n = f'lines[{i}]', i + 1
        if not (l.get('name') or '').strip(): err('line.name.missing', f'{p}.name', f'Line {n} has no item name.')
        q = l.get('quantity')
        if not isinstance(q, (int, float)) or isinstance(q, bool): err('line.quantity.invalid', f'{p}.quantity', f'Line {n}: the quantity is not a number.')
        pr = l.get('price')
        if not isinstance(pr, (int, float)) or pr < 0: err('line.price.invalid', f'{p}.price', f'Line {n}: the price must be a number of 0 or more.')
        if l.get('baseQuantity') is not None and not l['baseQuantity'] > 0: err('line.baseQuantity.invalid', f'{p}.baseQuantity', f'Line {n}: the base quantity must be more than 0.')
        if l.get('grossPrice') is not None and isinstance(pr, (int, float)) and l['grossPrice'] < pr: err('line.grossPrice.low', f'{p}.grossPrice', f'Line {n}: the price before discount is lower than the price.')
        v = l.get('vat') or {}
        if v.get('category') not in VAT_CATEGORIES:
            err('line.vat.category', f'{p}.vat.category', f"Line {n}: unknown VAT category \"{v.get('category') or ''}\".", f"Use one of: {', '.join(VAT_CATEGORIES)}.", 'ibr-139-ae'); continue
        cats.add(v['category'])
        vat(v, f'{p}.vat', f'Line {n}', 'ibr-167-ae')
        if v['category'] == 'AE':
            rt = l.get('reverseChargeType')
            if not rt: err('line.reverseCharge.type', f'{p}.reverseChargeType', f'Line {n} is reverse charge, so the type of goods or services is required.', f'Use one of: {rc_types}.', 'ibr-166-ae')
            elif rt not in REVERSE_CHARGE_TYPES: err('line.reverseCharge.unknown', f'{p}.reverseChargeType', f'Line {n}: "{rt}" is not a reverse charge type.', f'Use one of: {rc_types}.', 'ibr-006-ae')
            if (l.get('standardItemId') or {}).get('scheme') != '0160': err('line.reverseCharge.gtin', f'{p}.standardItemId', f"Line {n} is reverse charge, so the item's standard identifier (GTIN, scheme 0160) is required.", None, 'ibr-174-ae')
            if buyer and not buyer.get('trn'): err('buyer.trn.reverseCharge', 'buyer.trn', "Reverse charge lines need the buyer's TRN.", None, 'ibr-103-ae')
        if l.get('itemType') in ('G', 'B') and not l.get('hsCode'): err('line.hsCode.missing', f'{p}.hsCode', f'Line {n} is goods, so the HS code is required.', None, 'ibr-184-ae')
        if not l.get('itemType'): warn('line.itemType.missing', f'{p}.itemType', f"Line {n}: say whether it is goods ('G'), services ('S') or both ('B').")
        if l.get('hsCode') and not re.match(r'^\d+$', l['hsCode']): warn('line.hsCode.format', f'{p}.hsCode', f"Line {n}: the HS code \"{l['hsCode']}\" should be digits only.")
    if typ in ('380', '381') and cats and all(c in ('E', 'O') for c in cats): err('lines.onlyExempt', 'lines', 'A tax invoice or tax credit note needs at least one line that is not exempt or out of scope.', "If nothing on it is taxable, use typeCode '480' (commercial invoice).", 'ibr-151-ae')

    def ac(a, path, what, n_rule, e_rule):
        if not (isinstance(a.get('amount'), (int, float)) and a['amount'] > 0): err(f'{what}.amount', f'{path}.amount', f'The {what} amount must be more than 0.')
        v = a.get('vat') or {}
        if v.get('category') not in VAT_CATEGORIES:
            err(f'{what}.vat', f'{path}.vat.category', f'The {what} needs a VAT category.', None, 'ibr-139-ae'); return
        if v['category'] == 'N': err(f'{what}.vat.additional', f'{path}.vat.category', f"A document {what} cannot use 'Standard rate additional VAT'.", None, n_rule)
        vat(v, f'{path}.vat', f'The {what}', e_rule)
        if not a.get('reason') and not a.get('reasonCode'): warn(f'{what}.reason', f'{path}.reason', f'Say why the {what} applies.')
    for i, a in enumerate(inv.get('allowances') or []): ac(a, f'allowances[{i}]', 'allowance', 'ibr-115-ae', 'ibr-168-ae')
    for i, a in enumerate(inv.get('charges') or []): ac(a, f'charges[{i}]', 'charge', 'ibr-114-ae', 'ibr-169-ae')
    if not any(x['severity'] == 'error' for x in out):
        c = calculate(inv)
        if not credit and not t.get('deemedSupply') and c['totals']['payable'] > 0 and not inv.get('dueDate'): err('dueDate.missing', 'dueDate', 'An amount is due, so the payment due date is required.', None, 'ibr-127-ae')
        if c['totals']['payable'] < 0: warn('totals.negative', 'lines', f"The amount due is negative ({c['totals']['payable']:g}). Use a credit note instead.")
    return out
