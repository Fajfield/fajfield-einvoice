// The invoice model: plain JSON your software fills in. One model for every country; the UAE (PINT AE) first.
// Amounts are numbers in the invoice currency; dates are 'YYYY-MM-DD'.

/** The seven emirates, as PINT AE country-subdivision codes. */
export const EMIRATES = { AUH: 'Abu Dhabi', DXB: 'Dubai', SHJ: 'Sharjah', UAQ: 'Umm Al Quwain', FUJ: 'Fujairah', AJM: 'Ajman', RAK: 'Ras Al Khaimah' } as const;
export type Emirate = keyof typeof EMIRATES;

/** VAT categories. S standard 5%, Z zero-rated, E exempt, O out of scope, AE reverse charge, N standard rate additional VAT. */
export const VAT_CATEGORIES = { S: 'Standard rate', Z: 'Zero rated', E: 'Exempt from VAT', O: 'Out of scope of VAT', AE: 'Reverse charge', N: 'Standard rate additional VAT' } as const;
export type VatCategory = keyof typeof VAT_CATEGORIES;

/** Document types. */
export const INVOICE_TYPES = { '380': 'Tax invoice', '480': 'Commercial invoice (out of scope of VAT)', '381': 'Tax credit note', '81': 'Credit note related to goods or services' } as const;

/** How the buyer pays (UN/ECE 4461 codes seen in PINT AE). */
export const PAYMENT_MEANS = { '1': 'Not defined', '10': 'Cash', '30': 'Credit transfer', '48': 'Bank card', '49': 'Direct debit', '54': 'Credit card', '55': 'Debit card', '58': 'SEPA credit transfer', '68': 'Online payment service' } as const;

/** Reasons for a credit note (BTAE-03): the cases of Article 61(1) of the UAE VAT Decree-Law, and volume discounts.
 *  Check the official code list for the exact wording of each case. */
export const CREDIT_REASONS = { 'DL8.61.1.A': 'Article 61(1)(a)', 'DL8.61.1.B': 'Article 61(1)(b)', 'DL8.61.1.C': 'Article 61(1)(c)', 'DL8.61.1.D': 'Article 61(1)(d)', 'DL8.61.1.E': 'Article 61(1)(e)', VD: 'Volume discount' } as const;
export type CreditReason = keyof typeof CREDIT_REASONS;

/** Type of legal registration identifier (BTAE-15 / BTAE-16). */
export const LEGAL_ID_TYPES = { TL: 'Commercial / trade licence', EID: 'Emirates ID', PAS: 'Passport', CD: 'Cabinet decision' } as const;
export type LegalIdType = keyof typeof LEGAL_ID_TYPES;

/** Reverse-charge goods or services types (BTAE-09). */
export const REVERSE_CHARGE_TYPES = ['DL8.48.3.1', 'DL8.48.3.2', 'DL8.48.3.3', 'DL8.48.8.1', 'DL8.48.8.2', 'DL8.48.8.3'] as const;

/** Billing frequency for continuous or summary invoices (IBT-008). */
export const FREQUENCIES = { DLY: 'Daily', WKY: 'Weekly', Q15: 'Every 15 days', MTH: 'Monthly', Q45: 'Every 45 days', Q60: 'Every 60 days', QTR: 'Quarterly', YRL: 'Yearly', HYR: 'Half-yearly', OTH: 'Other' } as const;

export type Address = {
  street: string;           // address line 1
  street2?: string;
  city: string;
  /** Required in the UAE: AUH, DXB, SHJ, UAQ, FUJ, AJM or RAK. For other countries, the state or region. */
  emirate?: Emirate | string;
  postalCode?: string;
  country?: string;         // ISO 3166-1 alpha-2, default 'AE'
};

export type Party = {
  name: string;             // registered legal name
  tradingName?: string;
  /** VAT registration number (TRN): 15 digits, starts with 1, ends with 03. */
  trn?: string;
  /** Tax identification number (TIN): 10 digits starting with 1. Also used as the Peppol address (scheme 0235). */
  tin?: string;
  /** Peppol electronic address. Defaults to { scheme: '0235', id: tin }. */
  endpoint?: { scheme: string; id: string };
  /** Legal registration (trade licence, Emirates ID, passport, cabinet decision). */
  /** Type is required when the Peppol address uses scheme 0235 (UAE). */
  legalId?: { type?: LegalIdType; id: string; authority?: string; passportCountry?: string };
  address: Address;
  contact?: { name?: string; phone?: string; email?: string };
};

export type Vat = {
  category: VatCategory;
  /** Percent. Defaults: S and AE 5, Z 0; omitted for E and O. */
  rate?: number;
  /** Required for E (exempt), e.g. 'DL8.46.2'. */
  exemptionCode?: string;
  exemptionReason?: string;
};

export type Line = {
  id?: string;              // defaults to 1, 2, 3…
  name: string;
  description?: string;     // required by the UAE; defaults to the name
  quantity: number;
  unit?: string;            // UN/ECE rec 20 unit code, default 'H87' (piece)
  /** Net unit price, excluding VAT, per baseQuantity. */
  price: number;
  baseQuantity?: number;    // default 1
  /** Unit price before a price discount. Defaults to price. */
  grossPrice?: number;
  /** Line discount amount (not per unit). */
  discount?: number;
  discountReason?: string;
  /** Line charge amount (added to the line, not per unit). */
  charge?: number;
  chargeReason?: string;
  vat: Vat;
  /** G goods, S services, B both. */
  itemType?: 'G' | 'S' | 'B';
  hsCode?: string;          // required for goods
  serviceCode?: string;     // SAC, for services
  /** Reverse charge only: type of goods or services, one of REVERSE_CHARGE_TYPES. */
  reverseChargeType?: string;
  sellerItemId?: string;
  standardItemId?: { scheme: string; id: string };
};

export type AllowanceCharge = { amount: number; reason?: string; reasonCode?: string; vat: Vat };

export type Invoice = {
  /** 'invoice' (default) or 'credit-note'. */
  kind?: 'invoice' | 'credit-note';
  number: string;
  /** BTAE-07. Generated when missing; keep it to resend the same invoice. */
  uuid?: string;
  issueDate: string;
  issueTime?: string;       // 'HH:MM:SS' or with offset
  dueDate?: string;
  /** Defaults: '380' for invoices, '381' for credit notes. */
  typeCode?: keyof typeof INVOICE_TYPES;
  /** Invoice currency, default 'AED'. */
  currency?: string;
  /** Required when currency is not AED: 1 unit of currency = rate AED. */
  exchangeRate?: number;
  /** Special transactions; each sets one flag of the 8-character transaction type (BTAE-02). */
  transaction?: { freeZone?: boolean; deemedSupply?: boolean; marginScheme?: boolean; summary?: boolean; continuous?: boolean; disclosedAgent?: boolean; eCommerce?: boolean; exports?: boolean };
  /** Free zone beneficiary (BTAE-01), required when transaction.freeZone. */
  freeZoneBeneficiaryId?: string;
  /** Principal's TRN (BTAE-14), required when transaction.disclosedAgent. */
  principalTrn?: string;
  period?: { start: string; end: string; frequency?: keyof typeof FREQUENCIES };
  seller: Party;
  buyer: Party;
  delivery?: { date?: string; address?: Address; partyName?: string; incoterms?: string };
  payment?: { means: keyof typeof PAYMENT_MEANS | string; accountId?: string; accountName?: string; terms?: string; card?: { last4: string; network?: string; holder?: string } };
  note?: string;
  buyerReference?: string;
  orderReference?: string;
  /** Credit notes: why, and the invoice it corrects. */
  creditNote?: { reason: CreditReason; invoiceNumber: string; invoiceDate?: string };
  lines: Line[];
  allowances?: AllowanceCharge[];
  charges?: AllowanceCharge[];
  prepaid?: number;
  /** Rounding added to the amount due, e.g. 0.25 to round 99.75 up to 100. */
  rounding?: number;
};
