// @fajfield/einvoice: build, check and read e-invoices. UAE (Peppol PINT AE) first.
// https://fajfield.com/developers/e-invoicing/
import { calculate, type Calc } from './calc.js';
import { debugReport, explain, formatIssues } from './debug.js';
import { createLogger, newTraceId, silentLogger, type Logger, type Sink } from './log.js';
import type { Invoice } from './model.js';
import { fromPintAE, type Parsed } from './parse.js';
import { prepare, toPintAE } from './pint-ae.js';
import { validate, type Issue } from './validate.js';

export * from './model.js';
export { calculate, transactionType, r2, type Calc, type LineCalc, type Breakdown } from './calc.js';
export { validate, TRN, TIN, type Issue } from './validate.js';
export { toPintAE, prepare, PINT_AE } from './pint-ae.js';
export { fromPintAE, type Parsed } from './parse.js';
export { explain, debugReport, redact, mask, describe, describeTransactionType, formatIssues, SDK_VERSION, SPEC, type DebugReport } from './debug.js';
export { createLogger, consoleSink, jsonSink, memorySink, silentLogger, newTraceId, type Logger, type LogEntry, type Level, type Sink } from './log.js';
export { parseXml, XmlWriter } from './xml.js';

/** Thrown by `build({ strict: true })` (the default) when the invoice has errors. */
export class EInvoiceError extends Error {
  constructor(readonly issues: Issue[], readonly traceId: string) {
    super(`The invoice has ${issues.filter((i) => i.severity === 'error').length} problem(s):\n${formatIssues(issues.filter((i) => i.severity === 'error'))}`);
    this.name = 'EInvoiceError';
  }
  /** The first error's code, e.g. 'buyer.trn.format'. */
  get code() { return this.issues.find((i) => i.severity === 'error')?.code; }
}

export type BuildResult = {
  ok: boolean;
  /** The PINT AE XML, when ok (or when built with { strict: false }). */
  xml?: string;
  issues: Issue[];
  errors: Issue[];
  warnings: Issue[];
  /** The invoice as sent, including the generated UUID (store it). */
  invoice: Invoice;
  calculation: Calc;
  traceId: string;
  ms: number;
};

export type Options = {
  /** Where logs go. Default: silent. Pass `createLogger({ level: 'debug' })` while integrating. */
  logger?: Logger;
  /** Shortcut: 'debug' | 'info' | 'warn' | 'error' with console output, instead of a logger. */
  logLevel?: 'debug' | 'info' | 'warn' | 'error';
  sink?: Sink;
};

/**
 * The main entry point.
 * ```ts
 * const ei = createEInvoicing({ logLevel: 'info' });
 * const r = ei.build(invoice);           // checks, then writes PINT AE XML
 * if (!r.ok) console.log(ei.format(r.errors));
 * ```
 */
export function createEInvoicing(opts: Options = {}) {
  const base = opts.logger ?? (opts.logLevel ? createLogger({ level: opts.logLevel, sink: opts.sink }) : silentLogger);
  return {
    logger: base,
    /** Checks the invoice and, if there are no errors, writes the XML. Never throws unless `throwOnError` is set. */
    build(input: Invoice, o: { strict?: boolean; throwOnError?: boolean; traceId?: string } = {}): BuildResult {
      const t0 = Date.now(), traceId = o.traceId || newTraceId(), log = base.child(traceId);
      const inv = prepare(input);
      log.info('build.start', `Building ${inv.kind === 'credit-note' ? 'credit note' : 'invoice'} ${inv.number}`, { lines: inv.lines?.length ?? 0, currency: inv.currency, uuid: inv.uuid });
      const issues = log.time('validate', () => validate(inv));
      const errors = issues.filter((i) => i.severity === 'error'), warnings = issues.filter((i) => i.severity === 'warning');
      for (const e of errors) log.warn('validate.error', `${e.path}: ${e.message}`, { code: e.code, rule: e.rule, hint: e.hint });
      for (const w of warnings) log.info('validate.warning', `${w.path}: ${w.message}`, { code: w.code });
      let calculation: Calc;
      try { calculation = calculate(inv); } catch (e) { log.error('calculate.failed', String(e)); throw e; }
      log.debug('calculate.done', 'Totals', { ...calculation.totals, aed: calculation.aed, transactionType: calculation.transactionType });
      const strict = o.strict !== false;
      if (errors.length && strict) {
        log.warn('build.rejected', `Not built: ${errors.length} error(s)`, { codes: errors.map((e) => e.code) });
        if (o.throwOnError) throw new EInvoiceError(issues, traceId);
        return { ok: false, issues, errors, warnings, invoice: inv, calculation, traceId, ms: Date.now() - t0 };
      }
      const xml = log.time('xml.write', () => toPintAE(inv, calculation));
      log.info('build.done', `Built ${inv.number}: ${calculation.totals.payable} ${calculation.currency} due, ${xml.length} bytes`, { errors: errors.length, warnings: warnings.length });
      return { ok: errors.length === 0, xml, issues, errors, warnings, invoice: inv, calculation, traceId, ms: Date.now() - t0 };
    },
    validate,
    calculate,
    /** Reads a received PINT AE invoice or credit note. */
    parse(xml: string): Parsed {
      const traceId = newTraceId(), log = base.child(traceId);
      try {
        const p = log.time('parse', () => fromPintAE(xml));
        log.info('parse.done', `Read ${p.invoice.kind} ${p.invoice.number} from ${p.invoice.seller.name}`, { lines: p.invoice.lines.length, mismatches: p.mismatches.length });
        for (const m of p.mismatches) log.warn('parse.mismatch', m);
        return p;
      } catch (e) { log.error('parse.failed', String((e as Error).message)); throw e; }
    },
    explain,
    debugReport,
    format: formatIssues,
  };
}
