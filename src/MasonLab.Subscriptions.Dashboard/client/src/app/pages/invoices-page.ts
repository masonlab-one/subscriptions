import { ChangeDetectionStrategy, Component, computed, inject, input, numberAttribute, resource } from '@angular/core';
import { InvoiceRow, ListPage } from '../api/models';
import { readJson } from '../api/read-json';
import { listAddress } from '../list-address';
import { Refresh } from '../refresh';
import { InvoiceTable } from '../ui/invoice-table';
import { ListFilters } from '../ui/list-filters';
import { ListState } from '../ui/list-state';
import { Pager } from '../ui/pager';
import { TabBar, TabItem } from '../ui/tab-bar';

/** Every invoice, newest first; overdue means open past its due date. */
@Component({
  selector: 'sd-invoices-page',
  imports: [InvoiceTable, ListFilters, ListState, Pager, TabBar],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h1 class="text-2xl font-semibold">Invoices</h1>
    <p class="mt-1 text-muted">What each subscriber was billed, and whether it is paid.</p>
    <section class="mt-5 rounded-xl border border-line bg-card">
      <div class="flex flex-wrap items-center justify-between gap-3 border-b border-line p-4">
        <sd-tab-bar [tabs]="tabItems()" [countedAt]="rows.hasValue() ? rows.value().countsAsOf : null" [current]="tab() ?? ''" label="Status" (selected)="address.tab($event)" />
        <sd-list-filters [search]="q() ?? ''" [provider]="provider() ?? ''" placeholder="Name, id or number"
                         (searched)="address.search($event)" (providerChosen)="address.provider($event)" />
      </div>
      @if (rows.hasValue() && rows.value().items.length) {
        <sd-invoice-table [rows]="rows.value().items" />
        <sd-pager [page]="page() ?? 1" [total]="rows.value().total" (go)="address.page($event)" />
      } @else {
        <sd-list-state [kind]="state()" emptyTitle="No invoices yet." emptyText="Invoices show here once the first period is billed."
                       (retry)="rows.reload()" (clear)="address.clear()" />
      }
    </section>
  `,
})
export class InvoicesPage {
  readonly tab = input<string>();
  readonly provider = input<string>();
  readonly q = input<string>();
  readonly page = input(1, { transform: (v: unknown) => numberAttribute(v, 1) });

  protected readonly address = listAddress();
  private readonly refresh = inject(Refresh);

  protected readonly rows = resource({
    params: () => ({ tab: this.tab(), provider: this.provider(), q: this.q(), page: this.page(), n: this.refresh.count() }),
    loader: ({ params, abortSignal }) => readJson<ListPage<InvoiceRow>>('invoices', abortSignal, params),
  });

  protected readonly tabItems = computed<TabItem[]>(() => {
    const c = this.rows.hasValue() ? this.rows.value().counts : null;
    const n = (key: string) => (c ? (c[key] ?? 0) : null);
    const all = c ? (c['Open'] ?? 0) + (c['Paid'] ?? 0) + (c['Void'] ?? 0) : null;
    return [
      { key: '', label: 'All', count: all },
      { key: 'Open', label: 'Open', count: n('Open') },
      { key: 'Overdue', label: 'Overdue', count: n('Overdue') },
      { key: 'Paid', label: 'Paid', count: n('Paid') },
      { key: 'Void', label: 'Void', count: n('Void') },
    ];
  });

  protected readonly state = computed(() =>
    this.rows.isLoading() ? 'loading' : this.rows.error() ? 'error' : this.tab() || this.provider() || this.q() ? 'no-match' : 'empty',
  );
}
