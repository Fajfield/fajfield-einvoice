"""fajfield-einvoice: build, check and read e-invoices. UAE (Peppol PINT AE) first.
https://fajfield.com/developers/e-invoicing/

    from fajfield_einvoice import EInvoicing
    ei = EInvoicing(log_level='info')
    r = ei.build(invoice)          # checks, then writes PINT AE XML
    if not r.ok: print(ei.format(r.errors))
"""
import time as _time
from dataclasses import dataclass, field
from typing import Optional

from .calc import calculate, r2, transaction_type
from .debug import SDK_VERSION, SPEC, debug_report, describe, describe_transaction_type, explain, format_issues, mask, redact
from .log import Logger, MemorySink, console_sink, create_logger, json_sink, memory_sink, new_trace_id, silent_logger
from .model import CREDIT_REASONS, EMIRATES, FREQUENCIES, INVOICE_TYPES, LEGAL_ID_TYPES, PAYMENT_MEANS, REVERSE_CHARGE_TYPES, VAT_CATEGORIES
from .parse import from_pint_ae
from .pint_ae import PINT_AE, prepare, to_pint_ae
from .validate import TIN, TRN, validate
from .xmlio import XmlWriter, parse_xml

__version__ = SDK_VERSION


class EInvoiceError(Exception):
    """Raised by build(throw_on_error=True) when the invoice has errors."""
    def __init__(self, issues, trace_id):
        self.issues, self.trace_id = issues, trace_id
        errs = [i for i in issues if i['severity'] == 'error']
        super().__init__(f'The invoice has {len(errs)} problem(s):\n{format_issues(errs)}')

    @property
    def code(self):
        """The first error's code, e.g. 'buyer.trn.format'."""
        return next((i['code'] for i in self.issues if i['severity'] == 'error'), None)


@dataclass
class BuildResult:
    ok: bool
    xml: Optional[str]
    issues: list
    errors: list
    warnings: list
    invoice: dict          # as sent, including the generated UUID (store it)
    calculation: dict
    trace_id: str
    ms: float = field(default=0)


class EInvoicing:
    """The main entry point. Silent by default; pass log_level='debug' while integrating, or your own Logger."""

    def __init__(self, logger: Logger = None, log_level: str = None, sink=None):
        self.logger = logger or (create_logger(log_level, sink) if log_level else silent_logger)

    def build(self, invoice: dict, strict: bool = True, throw_on_error: bool = False, trace_id: str = None) -> BuildResult:
        """Checks the invoice and, if there are no errors, writes the XML. Never raises unless throw_on_error is set."""
        t0, tid = _time.perf_counter(), trace_id or new_trace_id()
        log = self.logger.child(tid)
        inv = prepare(invoice)
        log.info('build.start', f"Building {'credit note' if inv.get('kind') == 'credit-note' else 'invoice'} {inv.get('number')}",
                 {'lines': len(inv.get('lines') or []), 'currency': inv['currency'], 'uuid': inv['uuid']})
        issues = log.time('validate', lambda: validate(inv))
        errors = [i for i in issues if i['severity'] == 'error']
        warnings = [i for i in issues if i['severity'] == 'warning']
        for e in errors: log.warn('validate.error', f"{e['path']}: {e['message']}", {'code': e['code'], 'rule': e.get('rule'), 'hint': e.get('hint')})
        for w in warnings: log.info('validate.warning', f"{w['path']}: {w['message']}", {'code': w['code']})
        try:
            calc = calculate(inv)
        except Exception as e:
            log.error('calculate.failed', str(e)); raise
        log.debug('calculate.done', 'Totals', {**calc['totals'], 'aed': calc['aed'], 'transactionType': calc['transactionType']})
        ms = lambda: round((_time.perf_counter() - t0) * 1000, 1)
        if errors and strict:
            log.warn('build.rejected', f'Not built: {len(errors)} error(s)', {'codes': [e['code'] for e in errors]})
            if throw_on_error:
                raise EInvoiceError(issues, tid)
            return BuildResult(False, None, issues, errors, warnings, inv, calc, tid, ms())
        xml = log.time('xml.write', lambda: to_pint_ae(inv, calc))
        log.info('build.done', f"Built {inv['number']}: {calc['totals']['payable']:g} {calc['currency']} due, {len(xml)} bytes", {'errors': len(errors), 'warnings': len(warnings)})
        return BuildResult(not errors, xml, issues, errors, warnings, inv, calc, tid, ms())

    def parse(self, xml) -> dict:
        """Reads a received PINT AE invoice or credit note."""
        log = self.logger.child(new_trace_id())
        try:
            p = log.time('parse', lambda: from_pint_ae(xml))
        except Exception as e:
            log.error('parse.failed', str(e)); raise
        log.info('parse.done', f"Read {p['invoice']['kind']} {p['invoice']['number']} from {p['invoice']['seller']['name']}", {'lines': len(p['invoice']['lines']), 'mismatches': len(p['mismatches'])})
        for m in p['mismatches']: log.warn('parse.mismatch', m)
        return p

    validate = staticmethod(validate)
    calculate = staticmethod(calculate)
    explain = staticmethod(explain)
    debug_report = staticmethod(debug_report)
    format = staticmethod(format_issues)


def create_einvoicing(**kw) -> EInvoicing:
    return EInvoicing(**kw)
