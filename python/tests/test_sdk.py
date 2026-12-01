import json, os, unittest
import fajfield_einvoice as sdk

SPEC = os.path.join(os.path.dirname(__file__), '..', '..', 'spec', 'invoices')
load = lambda n: json.load(open(os.path.join(SPEC, n + '.json'), encoding='utf-8'))


class Sdk(unittest.TestCase):
    def test_standard_totals(self):
        c = sdk.calculate(load('standard'))
        self.assertEqual(c['totals']['payable'], 1054.83)
        self.assertEqual(c['totals']['tax'], 50.23)

    def test_usd_export_aed_total(self):
        c = sdk.calculate(load('export-usd'))
        self.assertEqual(c['totals']['payable'], 12825)
        self.assertEqual(c['aed']['totalInclVat'], 47099.81)

    def test_all_fixtures_build_clean(self):
        ei = sdk.EInvoicing()
        for f in os.listdir(SPEC):
            if f.endswith('.json'):
                r = ei.build(json.load(open(os.path.join(SPEC, f), encoding='utf-8')))
                self.assertTrue(r.ok, f + ': ' + ei.format(r.errors))
                self.assertIn('urn:peppol:pint:billing-1@ae-1', r.xml)

    def test_roundtrip(self):
        inv = load('standard')
        p = sdk.from_pint_ae(sdk.to_pint_ae(inv))
        self.assertEqual(p['mismatches'], [])
        self.assertEqual(sdk.calculate(p['invoice'])['totals'], sdk.calculate(inv)['totals'])

    def test_clear_errors(self):
        inv = load('standard'); inv['buyer']['trn'] = '123'
        codes = [i['code'] for i in sdk.validate(inv)]
        self.assertIn('buyer.trn.format', codes)
        r = sdk.EInvoicing().build(inv)
        self.assertFalse(r.ok); self.assertIsNone(r.xml)
        with self.assertRaises(sdk.EInvoiceError) as e:
            sdk.EInvoicing().build(inv, throw_on_error=True)
        self.assertEqual(e.exception.code, 'buyer.trn.format')

    def test_logging_and_trace(self):
        mem = sdk.memory_sink()
        r = sdk.EInvoicing(log_level='debug', sink=mem).build(load('standard'))
        events = [e['event'] for e in mem.entries]
        self.assertIn('build.done', events)
        self.assertTrue(all(e['traceId'] == r.trace_id for e in mem.entries))

    def test_debug_report_is_masked(self):
        inv = load('standard')
        rep = sdk.debug_report(inv)
        self.assertNotIn(inv['seller']['trn'], json.dumps(rep))
        self.assertIn('Amount due', rep['explanation'])
        self.assertEqual(sdk.describe_transaction_type('10000001'), ['Free zone supply', 'Export'])

    def test_rejects_non_invoice(self):
        with self.assertRaises(ValueError):
            sdk.from_pint_ae('<Order/>')


if __name__ == '__main__':
    unittest.main()
