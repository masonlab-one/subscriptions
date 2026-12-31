import { ChangeDetectionStrategy, Component, computed, inject, input, numberAttribute, resource } from '@angular/core';
import { ListPage, PaymentRow } from '../api/models';
import { readJson } from '../api/read-json';
import { listAddress } from '../list-address';
import { Refresh } from '../refresh';
import { ListFilters } from '../ui/list-filters';
import { ListState } from '../ui/list-state';
import { Pager } from '../ui/pager';
import { PaymentTable } from '../ui/payment-table';
import { TabBar, TabItem } from '../ui/tab-bar';

/** Every payment received, newest first, and the ones a customer disputed. */
@Component({
  selector: 'sd-payments-page',
  imports: [ListFilters, ListState, Pager, PaymentTable, TabBar],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h1 class="text-2xl font-semibold">Payments</h1>
    <p class="mt-1 text-muted">Money received against invoices, by hand or through a provider.</p>
    <section class="mt-5 rounded-xl border border-line bg-card">
      <div class="flex flex-wrap items-center justify-between gap-3 border-b border-line p-4">
        <sd-tab-bar [tabs]="tabItems()" [countedAt]="rows.hasValue() ? rows.value().countsAsOf : null" [current]="tab() ?? ''" label="Status" (selected)="address.tab($event)" />
        <sd-list-filters [search]="q() ?? ''" [provider]="provider() ?? ''" placeholder="Name, id or reference"
                         (searched)="address.search($event)" (providerChosen)="address.provider($event)" />
      </div>
      @if (rows.hasValue() && rows.value().items.length) {
        <sd-payment-table [rows]="rows.value().items" />
        <sd-pager [page]="page() ?? 1" [total]="rows.value().total" (go)="address.page($event)" />
      } @else {
        <sd-list-state [kind]="state()" emptyTitle="No payments yet." emptyText="Payments show here once an invoice is paid."
                       (retry)="rows.reload()" (clear)="address.clear()" />
      }
    </section>
  `,
})
export class PaymentsPage {
  readonly tab = input<string>();
  readonly provider = input<string>();
  readonly q = input<string>();
  readonly page = input(1, { transform: (v: unknown) => numberAttribute(v, 1) });

  protected readonly address = listAddress();
  private readonly refresh = inject(Refresh);

  protected readonly rows = resource({
    params: () => ({ tab: this.tab(), provider: this.provider(), q: this.q(), page: this.page(), n: this.refresh.count() }),
    loader: ({ params, abortSignal }) => readJson<ListPage<PaymentRow>>('payments', abortSignal, params),
  });

  protected readonly tabItems = computed<TabItem[]>(() => {
    const c = this.rows.hasValue() ? this.rows.value().counts : null;
    const n = (key: string) => (c ? (c[key] ?? 0) : null);
    return [
      { key: '', label: 'All', count: c ? Object.values(c).reduce((s, v) => s + v, 0) : null },
      { key: 'Received', label: 'Received', count: n('Received') },
      { key: 'Disputed', label: 'Disputed', count: n('Disputed') },
      { key: 'DisputeLost', label: 'Dispute lost', count: n('DisputeLost') },
    ];
  });

  protected readonly state = computed(() =>
    this.rows.isLoading() ? 'loading' : this.rows.error() ? 'error' : this.tab() || this.provider() || this.q() ? 'no-match' : 'empty',
  );
}
