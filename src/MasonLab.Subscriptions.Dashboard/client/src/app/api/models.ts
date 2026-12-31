/** The shapes the dashboard's read endpoints answer with. Times are UTC strings ending in Z. */

export interface DayCount {
  readonly day: string;
  readonly count: number;
}

export interface ListPage<T> {
  readonly total: number;
  readonly counts: Readonly<Record<string, number>>;
  readonly items: readonly T[];
  /** Set when the counts came from the server's cache: when they were counted. */
  readonly countsAsOf?: string | null;
}

export interface SubscriberRow {
  readonly id: string;
  readonly subscriberId: string;
  readonly name: string | null;
  readonly state: string;
  readonly plan: string | null;
  readonly interval: string | null;
  readonly provider: string | null;
  readonly periodEnd: string;
  readonly next: string;
  readonly nextAt: string | null;
  readonly amount: number | null;
  readonly currency: string | null;
}

export interface InvoiceRow {
  readonly id: string;
  readonly subscriberId: string;
  readonly name: string | null;
  readonly subscriptionId: string | null;
  readonly number: string | null;
  readonly status: string;
  readonly provider: string | null;
  readonly issuedAt: string;
  readonly dueAt: string;
  readonly total: number;
  readonly currency: string;
}

export interface PaymentRow {
  readonly id: string;
  readonly subscriberId: string;
  readonly name: string | null;
  readonly invoiceNumber: string | null;
  readonly status: string;
  readonly provider: string;
  readonly reference: string;
  readonly receivedAt: string;
  readonly withheld: number;
  readonly amount: number;
  readonly currency: string;
}

export interface SubscriberDetail {
  readonly subscription: SubscriberRow;
  readonly units: number | null;
  readonly periodStart: string;
  readonly access: string;
  readonly cancelAtPeriodEnd: boolean;
  readonly contractTermEnd: string | null;
  readonly providerCustomerId: string | null;
  readonly providerSubscriptionId: string | null;
  readonly providerModifiedAt: string | null;
  readonly invoices: readonly InvoiceRow[];
  readonly payments: readonly PaymentRow[];
}

export interface ProviderView {
  readonly name: string;
  readonly pausedUntil: string | null;
  readonly pausedReason: string | null;
  readonly activeSubscriptions: number;
  readonly lastWebhookAt: string | null;
  readonly webhooksToCheck: number;
  readonly roles: readonly string[];
}

export interface DisputedPayment {
  readonly id: string;
  readonly subscriberId: string;
  readonly name: string | null;
  readonly provider: string;
  readonly amount: number;
  readonly currency: string;
}

export interface Overview {
  readonly asOf: string;
  readonly states: Readonly<Record<string, number>>;
  readonly trialsEndingInSevenDays: number;
  readonly renewalsNextFourteenDays: readonly DayCount[];
  readonly webhooksLastSevenDays: readonly DayCount[];
  readonly webhooksFailed: number;
  readonly webhooksUnmatched: number;
  readonly disputed: readonly DisputedPayment[];
  readonly pausedProviders: readonly ProviderView[];
}

export interface WebhookRow {
  readonly id: string;
  readonly provider: string;
  readonly eventType: string;
  readonly providerEventId: string;
  readonly outcome: string;
  readonly error: string | null;
  readonly attempts: number;
  readonly nextAttemptAt: string | null;
  readonly receivedAt: string;
}

export interface WebhookPage {
  readonly list: ListPage<WebhookRow>;
  readonly lastSevenDays: readonly DayCount[];
}

export interface WebhookDetail {
  readonly event: WebhookRow;
  readonly payload: string;
  readonly processedAt: string | null;
}

/** What a list asks for: the tab, a provider, search text and the page, all kept in the address. */
export interface ListQuery {
  readonly tab?: string | null;
  readonly provider?: string | null;
  readonly q?: string | null;
  readonly page?: number | null;
}
