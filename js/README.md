# @fajfield/einvoice

Build, check and read **UAE e-invoices** (Peppol **PINT AE**, UBL 2.1) from any JavaScript or TypeScript app: Node, browsers, Electron, serverless. Plain JSON in, valid PINT AE XML out, with plain-language errors, logging and debugging helpers. **No dependencies.**

- **Tested against the official rules:** every build is checked against the official PINT AE Schematron in CI, and the SDK reads and rebuilds all 31 official PINT AE sample invoices into files that pass those rules.
- **Errors you can act on:** each problem names the field, says what is wrong and how to fix it, and cites the official rule.
- **All the maths done for you:** line amounts, VAT breakdown, totals, AED amounts for foreign-currency invoices, transaction type flags.
- **Read received invoices** back into the same model, with a check that their totals add up.
- **Logging and debugging built in:** trace IDs, timings, pluggable log sinks, a step-by-step `explain()`, and a masked `debugReport()` that is safe to attach to a support ticket.

Fajfield is not an accredited service provider (ASP). This SDK produces the invoice file; your ASP sends it on the Peppol network and reports it to the FTA. For connecting any software to any ASP without code, see the [Fajfield e-invoicing gateway](https://fajfield.com/e-invoicing/).

## Install

```sh
npm install @fajfield/einvoice
```

## Build an invoice

```js
import { createEInvoicing } from '@fajfield/einvoice';

const ei = createEInvoicing({ logLevel: 'info' });

const result = ei.build({
  number: 'INV-2026-0452',
  issueDate: '2026-11-30',
  dueDate: '2026-12-14',
  seller: {
    name: 'Harbour Foods Trading LLC',
    trn: '100234567800003',          // VAT registration number (TRN)
    tin: '1002345678',               // tax identification number, also the Peppol address
    legalId: { type: 'TL', id: 'CN-1234567', authority: 'Dubai Department of Economy and Tourism' },
    address: { street: 'Warehouse 14, Al Quoz Industrial 3', city: 'Dubai', emirate: 'DXB' },
  },
  buyer: {
    name: 'Fresh Mart Supermarket LLC',
    trn: '100987654300003',
    tin: '1009876543',
    legalId: { type: 'TL', id: 'CN-7654321', authority: 'Abu Dhabi Department of Economic Development' },
    address: { street: 'Shop 3, Al Wahda Mall', city: 'Abu Dhabi', emirate: 'AUH' },
  },
  payment: { means: '30', accountId: 'AE070331234567890123456' },
  lines: [
    { name: 'Basmati rice 5 kg', quantity: 40, price: 18.5, vat: { category: 'S' }, itemType: 'G', hsCode: '100630' },
    { name: 'Delivery service', quantity: 1, price: 75, vat: { category: 'S' }, itemType: 'S' },
  ],
});

if (result.ok) {
  sendToYourAsp(result.xml);          // the PINT AE XML
  saveUuid(result.invoice.uuid);      // generated if you did not give one: keep it
} else {
  console.log(ei.format(result.errors));
}
```

`build()` checks first and only writes XML when there are no errors. Use `{ throwOnError: true }` to get an `EInvoiceError` instead, or `{ strict: false }` to write it anyway.

## Errors in plain words

```
✗ buyer.trn: The buyer's TRN "12345" is not valid.
    → A TRN has 15 digits, starts with 1 and ends with 03, for example 100234567800003.  [ibr-132-ae]
✗ seller.address.emirate: "Dubai" is not an emirate code.
    → Use one of: AUH (Abu Dhabi), DXB (Dubai), SHJ (Sharjah), UAQ (Umm Al Quwain), FUJ (Fujairah), AJM (Ajman), RAK (Ras Al Khaimah).  [ibr-128-ae]
✗ lines[0].vat.exemptionCode: Line 1 is exempt, so the exemption reason code is required.
    → For example 'DL8.46.2'.  [ibr-167-ae]
```

Each issue is an object: `{ severity, code, path, message, hint, rule }`. Match on `code` (stable) to highlight the right field in your own screens.

## Logging and debugging

```js
import { createEInvoicing, createLogger, jsonSink, memorySink } from '@fajfield/einvoice';

// While integrating: everything to the console
const ei = createEInvoicing({ logLevel: 'debug' });

// In production: JSON lines to your log collector, plus the last 500 entries kept for support reports
const recent = memorySink(500);
const ei2 = createEInvoicing({ logger: createLogger({ level: 'info', sink: [jsonSink(), recent] }) });
```

```
10:42:01.118 INFO  build.start [tr_k2m9x0aq] Building invoice INV-2026-0452
10:42:01.120 DEBUG validate [tr_k2m9x0aq] done 1.2 ms
10:42:01.121 DEBUG calculate.done [tr_k2m9x0aq] Totals { lineExtension: 815, tax: 40.75, payable: 855.75, … }
10:42:01.123 INFO  build.done [tr_k2m9x0aq] Built INV-2026-0452: 855.75 AED due, 6320 bytes
```

Every entry for one invoice carries the same trace ID (`result.traceId`), so you can follow it through your own logs too.

**See how every amount was calculated:**

```js
console.log(ei.explain(invoice));
```

```
Invoice INV-2026-0452  2026-11-30  AED
Transaction: Standard supply [00000000]

Lines
  1. Basmati rice 5 kg
     40 × 18.5 = 740.00 AED
     VAT S Standard rate 5%: 37.00   in AED: amount 777.00, VAT 37.00
…
Totals
  Without VAT             815.00
  VAT                      40.75
  Amount due              855.75 AED
```

**Make a support report** with the invoice, issues, calculation and recent logs. Names, TRNs, addresses, contacts and bank details are masked by default:

```js
const report = ei.debugReport(invoice, { logs: recent.entries, traceId: result.traceId });
fs.writeFileSync('support-report.json', JSON.stringify(report, null, 2));
```

Other helpers: `describeTransactionType('10000001')` → `['Free zone supply', 'Export']`, `describe('vat', 'AE')` → `'Reverse charge'`, `redact(invoice)`, `mask(value)`.

## Read a received invoice

```js
const { invoice, mismatches } = ei.parse(xmlFromYourAsp);
if (mismatches.length) console.warn('Totals do not add up:', mismatches);
bookPurchaseInvoice(invoice);   // same model as the invoices you send
```

## What's supported

| | |
|---|---|
| Documents | Tax invoice (380), commercial invoice (480), tax credit note (381), credit note (81) |
| VAT | Standard 5%, zero-rated, exempt (with reason code), out of scope, reverse charge, additional rate |
| Special transactions | Free zone, deemed supply, margin scheme, summary, continuous supplies, disclosed agent, e-commerce, exports (the 8 flags of BTAE-02) |
| Amounts | Line discounts and charges, price discounts, document allowances and charges, prepaid amounts, rounding |
| Currency | Any currency, with the AED VAT total, AED line amounts and AED total the UAE requires |
| Parties | TRN, TIN, Peppol address, trade licence / Emirates ID / passport / cabinet decision, addresses, contacts |
| Items | Goods/services type, HS code, service accounting code (SAC), GTIN, reverse charge type |
| Payment | Payment means, bank account, card (last 4 digits), payment terms |

Also available for [Python](../python/), [.NET](../dotnet/) and [Dart/Flutter](../dart/), with identical results. Coming next: Oman (PINT OM), Saudi Arabia (ZATCA), India (IRP).

## The invoice model

The full model is typed in [`src/model.ts`](src/model.ts), with a comment on every field. Code lists are exported too: `EMIRATES`, `VAT_CATEGORIES`, `INVOICE_TYPES`, `PAYMENT_MEANS`, `CREDIT_REASONS`, `LEGAL_ID_TYPES`, `REVERSE_CHARGE_TYPES`, `FREQUENCIES`.

## Not tax advice

This SDK is software. It follows the published PINT AE specification and validation rules; your accountant or tax adviser decides how each transaction should be invoiced. Always test with your ASP before going live.

## License

MIT. Made by [Fajfield](https://fajfield.com): research and development for ERP, warehouse, POS and business data.
