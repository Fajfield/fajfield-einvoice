# Shared test invoices

Every SDK in this repository (JavaScript now; Dart, .NET and Python next) builds these invoices and must produce
XML that passes the official PINT AE rules, with the same totals. That keeps the SDKs identical.

| File | What it covers |
|---|---|
| `invoices/standard.json` | Tax invoice, goods and a service, price discount, credit transfer |
| `invoices/credit-note.json` | Tax credit note with reason and the invoice it corrects |
| `invoices/zero-rated-with-discount.json` | Zero-rated and standard lines, a document-level discount |
| `invoices/reverse-charge.json` | Reverse charge (gold), GTIN, reverse charge type |
| `invoices/export-usd.json` | Export in USD with exchange rate, AED totals, Incoterms, foreign buyer |

The names, TRNs and licence numbers are fictional.
