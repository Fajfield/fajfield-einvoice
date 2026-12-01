# Fajfield e-invoicing SDK

Build, check and read e-invoices from any software. **UAE (Peppol PINT AE) first**; Oman, Saudi Arabia and India next.

One invoice model (plain JSON), the same results on every platform, plain-language errors, and logging and
debugging helpers built in. Every build is tested against the **official validation rules** and the official sample invoices,
and CI checks that all four SDKs give identical results: the same XML byte for byte, the same issues, the same parsed invoices.

| Platform | Package | Status |
|---|---|---|
| JavaScript / TypeScript (Node, browsers) | [`@fajfield/einvoice`](js/) | ✅ 0.1.0 |
| Python | [`fajfield-einvoice`](python/) | ✅ 0.1.0 |
| .NET (Framework 4.6.1+, .NET 6/8+) | [`Fajfield.EInvoice`](dotnet/) | ✅ 0.1.0 |
| Dart / Flutter | [`fajfield_einvoice`](dart/) | ✅ 0.1.0 |

Fajfield is not an accredited service provider (ASP). The SDK makes the invoice file; your ASP sends it and reports it
to the FTA. To connect any software (Odoo, ERPNext, in-house systems) to any ASP without code, see the
[Fajfield e-invoicing gateway](https://fajfield.com/e-invoicing/).

## Repository

```
spec/      shared test invoices (and broken ones) every SDK must handle the same way
js/        JavaScript / TypeScript SDK (the reference)
python/    Python SDK
dotnet/    .NET SDK
dart/      Dart / Flutter SDK
tools/     official-rules validator (Schematron → XSLT, run with Saxon) and the cross-SDK parity check
```

## Check against the official rules

```sh
pip install saxonche lxml
sh tools/fetch-rules.sh            # official PINT AE rules + sample invoices
cd js && npm install && npm run test:official
```

`tools/validate_pint.py any-invoice.xml` checks any PINT AE file, from any source.

## Releasing

Each SDK publishes from its own tag, through trusted publishing (no tokens stored):

| Tag | Publishes to | Workflow |
|---|---|---|
| `js-v0.1.0` | npm | publish-js.yml |
| `py-v0.1.0` | PyPI | publish-python.yml |
| `dotnet-v0.1.0` | NuGet | publish-dotnet.yml |
| `dart-v0.1.0` | pub.dev | publish-dart.yml |

The one-time setup for each registry is written at the top of its workflow file.

## License

MIT. The official rules and samples downloaded by `tools/fetch-rules.sh` belong to OpenPeppol and are not included in this repository.
