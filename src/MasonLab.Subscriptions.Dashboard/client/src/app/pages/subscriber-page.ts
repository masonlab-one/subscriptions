import { ChangeDetectionStrategy, Component, computed, inject, input, resource } from '@angular/core';
import { RouterLink } from '@angular/router';
import { SubscriberDetail } from '../api/models';
import { NotFound, readJson } from '../api/read-json';
import { dateTime, day, money } from '../format';
import { nextLabel, stateLabels, stateTones } from '../labels';
import { Refresh } from '../refresh';
import { Badge } from '../ui/badge';
import { InvoiceTable } from '../ui/invoice-table';
import { ListState } from '../ui/list-state';
import { PaymentTable } from '../ui/payment-table';
import { Icon } from '../ui/icon';

/** One subscription: its plan, price, access and period, the provider's ids, and its invoices and payments. */
@Component({
  selector: 'sd-subscriber-page',
  imports: [Icon, RouterLink, Badge, InvoiceTable, ListState, PaymentTable],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <a routerLink="/subscribers" class="inline-flex items-center gap-1 text-accent hover:underline"><sd-icon name="previous" />Subscribers</a>
    @if (detail.hasValue()) {
      @let d = detail.value();
      @let s = d.subscription;
      <div class="mt-3 flex flex-wrap items-center gap-3">
        <h1 class="text-2xl font-semibold">{{ s.name ?? s.subscriberId }}</h1>
        <sd-badge [label]="labels[s.state] ?? s.state" [tone]="tones[s.state] ?? 'none'" />
      </div>
      <p class="mt-1 font-mono text-xs text-muted">{{ s.subscriberId }}</p>

      <section class="mt-5 rounded-xl border border-line bg-card p-5" aria-label="Subscription">
        <dl class="grid gap-x-8 gap-y-4 sm:grid-cols-2 lg:grid-cols-4">
          @for (fact of facts(); track fact.label) {
            <div>
              <dt class="text-xs text-muted">{{ fact.label }}</dt>
              <dd class="mt-0.5" [class.font-mono]="fact.mono" [class.text-xs]="fact.mono" [class.text-muted]="!fact.value">{{ fact.value || 'None' }}</dd>
            </div>
          }
        </dl>
      </section>

      <section class="mt-4 rounded-xl border border-line bg-card" aria-labelledby="invoices">
        <h2 id="invoices" class="border-b border-line px-5 py-4 font-semibold">Invoices</h2>
        @if (d.invoices.length) {
          <sd-invoice-table [rows]="d.invoices" [showSubscriber]="false" />
        } @else {
          <p class="px-5 py-8 text-center text-muted">No invoices yet.</p>
        }
      </section>

      <section class="mt-4 rounded-xl border border-line bg-card" aria-labelledby="payments">
        <h2 id="payments" class="border-b border-line px-5 py-4 font-semibold">Payments</h2>
        @if (d.payments.length) {
          <sd-payment-table [rows]="d.payments" [showSubscriber]="false" />
        } @else {
          <p class="px-5 py-8 text-center text-muted">No payments yet.</p>
        }
      </section>
    } @else {
      <div class="mt-4 rounded-xl border border-line bg-card">
        <sd-list-state [kind]="detail.isLoading() ? 'loading' : notFound() ? 'not-found' : 'error'" (retry)="detail.reload()" />
      </div>
    }
  `,
})
export class SubscriberPage {
  readonly id = input.required<string>();

  protected readonly labels = stateLabels;
  protected readonly tones = stateTones;
  private readonly refresh = inject(Refresh);

  protected readonly detail = resource({
    params: () => ({ id: this.id(), n: this.refresh.count() }),
    loader: ({ params, abortSignal }) => readJson<SubscriberDetail>(`subscribers/${encodeURIComponent(params.id)}`, abortSignal),
  });

  protected readonly notFound = computed(() => this.detail.error() instanceof NotFound);

  protected readonly facts = computed(() => {
    if (!this.detail.hasValue()) {
      return [];
    }
    const d = this.detail.value();
    const s = d.subscription;
    return [
      { label: 'Plan', value: [s.plan, s.interval?.toLowerCase()].filter(Boolean).join(', ') },
      { label: 'Price', value: money(s.amount, s.currency) },
      { label: 'Access', value: d.access },
      { label: 'Provider', value: s.provider ?? '' },
      { label: 'Units', value: d.units === null ? '' : String(d.units) },
      { label: 'At period end', value: nextLabel(s.next, s.nextAt, day) },
      { label: 'Current period', value: `${day(d.periodStart)} to ${day(s.periodEnd)}` },
      { label: 'Contract ends', value: day(d.contractTermEnd) },
      { label: 'Provider customer id', value: d.providerCustomerId ?? '', mono: true },
      { label: 'Provider subscription id', value: d.providerSubscriptionId ?? '', mono: true },
      { label: 'Provider last changed it', value: dateTime(d.providerModifiedAt) },
      { label: 'Subscription id', value: s.id, mono: true },
    ];
  });
}
