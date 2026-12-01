"""The invoice model is plain JSON (dicts), identical to the other Fajfield SDKs: see spec/invoices for examples.
Keys are camelCase so the same JSON works everywhere. Code lists below."""

EMIRATES = {'AUH': 'Abu Dhabi', 'DXB': 'Dubai', 'SHJ': 'Sharjah', 'UAQ': 'Umm Al Quwain', 'FUJ': 'Fujairah', 'AJM': 'Ajman', 'RAK': 'Ras Al Khaimah'}
VAT_CATEGORIES = {'S': 'Standard rate', 'Z': 'Zero rated', 'E': 'Exempt from VAT', 'O': 'Out of scope of VAT', 'AE': 'Reverse charge', 'N': 'Standard rate additional VAT'}
INVOICE_TYPES = {'380': 'Tax invoice', '480': 'Commercial invoice (out of scope of VAT)', '381': 'Tax credit note', '81': 'Credit note related to goods or services'}
PAYMENT_MEANS = {'1': 'Not defined', '10': 'Cash', '30': 'Credit transfer', '48': 'Bank card', '49': 'Direct debit', '54': 'Credit card', '55': 'Debit card', '58': 'SEPA credit transfer', '68': 'Online payment service'}
# Cases of Article 61(1) of the UAE VAT Decree-Law, and volume discounts. Check the official code list for exact wording.
CREDIT_REASONS = {'DL8.61.1.A': 'Article 61(1)(a)', 'DL8.61.1.B': 'Article 61(1)(b)', 'DL8.61.1.C': 'Article 61(1)(c)', 'DL8.61.1.D': 'Article 61(1)(d)', 'DL8.61.1.E': 'Article 61(1)(e)', 'VD': 'Volume discount'}
LEGAL_ID_TYPES = {'TL': 'Commercial / trade licence', 'EID': 'Emirates ID', 'PAS': 'Passport', 'CD': 'Cabinet decision'}
REVERSE_CHARGE_TYPES = ['DL8.48.3.1', 'DL8.48.3.2', 'DL8.48.3.3', 'DL8.48.8.1', 'DL8.48.8.2', 'DL8.48.8.3']
FREQUENCIES = {'DLY': 'Daily', 'WKY': 'Weekly', 'Q15': 'Every 15 days', 'MTH': 'Monthly', 'Q45': 'Every 45 days', 'Q60': 'Every 60 days', 'QTR': 'Quarterly', 'YRL': 'Yearly', 'HYR': 'Half-yearly', 'OTH': 'Other'}
