import { ChangeDetectionStrategy, Component, computed, inject, input, numberAttribute, resource } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { ListPage, SubscriberRow } from '../api/models';
import { readJson } from '../api/read-json';
import { day, money } from '../format';
import { nextLabel, stateLabels, stateTones } from '../labels';
import { listAddress } from '../list-address';
import { Refresh } from '../refresh';
import { Badge } from '../ui/badge';
import { ListFilters } from '../ui/list-filters';
import { ListState } from '../ui/list-state';
import { Pager } from '../ui/pager';
import { SubscriberCell } from '../ui/subscriber-cell';
import { TabBar, TabItem } from '../ui/tab-bar';

const tabs = ['Active', 'Trialing', 'PastDue', 'Grace', 'Locked'];

/** Everyone with a subscription, by state, with what happens when each period ends. */
@Component({
  selector: 'sd-subscribers-page',
  imports: [RouterLink, Badge, ListFilters, ListState, Pager, SubscriberCell, TabBar],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h1 class="text-2xl font-semibold">Subscribers</h1>
    <p class="mt-1 text-muted">Everyone with a subscription, and where each one stands.</p>
    <section class="mt-5 rounded-xl border border-line bg-card">
      <div class="flex flex-wrap items-center justify-between gap-3 border-b border-line p-4">
        <sd-tab-bar [tabs]="tabItems()" [countedAt]="rows.hasValue() ? rows.value().countsAsOf : null" [current]="tab() ?? ''" label="State" (selected)="address.tab($event)" />
        <sd-list-filters [search]="q() ?? ''" [provider]="provider() ?? ''" (searched)="address.search($event)" (providerChosen)="address.provider($event)" />
      </div>
      @if (rows.hasValue() && rows.value().items.length) {
        <div class="overflow-x-auto">
          <table class="w-full text-left">
            <thead class="text-xs text-muted">
              <tr class="border-b border-line">
                <th scope="col" class="px-5 py-2.5 font-medium">Subscriber</th>
                <th scope="col" class="px-3 py-2.5 font-medium">State</th>
                <th scope="col" class="px-3 py-2.5 font-medium">Plan</th>
                <th scope="col" class="px-3 py-2.5 font-medium">Provider</th>
                <th scope="col" class="px-3 py-2.5 font-medium">Period ends</th>
                <th scope="col" class="px-3 py-2.5 font-medium">Then</th>
                <th scope="col" class="px-5 py-2.5 text-right font-medium">Price</th>
              </tr>
            </thead>
            <tbody>
              @for (row of rows.value().items; track row.id) {
                <tr class="cursor-pointer border-b border-line2 last:border-b-0 hover:bg-hover" (click)="open(row.id)">
                  <td class="px-5 py-2.5">
                    <a [routerLink]="row.id" (click)="$event.stopPropagation()"><sd-subscriber-cell [name]="row.name" [id]="row.subscriberId" /></a>
                  </td>
                  <td class="px-3 py-2.5"><sd-badge [label]="stateLabel(row.state)" [tone]="stateTone(row.state)" /></td>
                  <td class="px-3 py-2.5 whitespace-nowrap">{{ plan(row) }}</td>
                  <td class="px-3 py-2.5" [class.text-muted]="!row.provider">{{ row.provider || 'Not yet' }}</td>
                  <td class="px-3 py-2.5 whitespace-nowrap">{{ day(row.periodEnd) }}</td>
                  <td class="px-3 py-2.5 whitespace-nowrap">{{ then(row) }}</td>
                  <td class="px-5 py-2.5 text-right whitespace-nowrap">{{ money(row.amount, row.currency) }}</td>
                </tr>
              }
            </tbody>
          </table>
        </div>
        <sd-pager [page]="page() ?? 1" [total]="rows.value().total" (go)="address.page($event)" />
      } @else {
        <sd-list-state [kind]="state()" emptyTitle="No subscribers yet." emptyText="Subscribers show here once someone starts a trial or pays."
                       (retry)="rows.reload()" (clear)="address.clear()" />
      }
    </section>
  `,
})
export class SubscribersPage {
  readonly tab = input<string>();
  readonly provider = input<string>();
  readonly q = input<string>();
  readonly page = input(1, { transform: (v: unknown) => numberAttribute(v, 1) });

  protected readonly address = listAddress();
  protected readonly day = day;
  protected readonly money = money;
  private readonly router = inject(Router);
  private readonly refresh = inject(Refresh);

  protected readonly rows = resource({
    params: () => ({ tab: this.tab(), provider: this.provider(), q: this.q(), page: this.page(), n: this.refresh.count() }),
    loader: ({ params, abortSignal }) => readJson<ListPage<SubscriberRow>>('subscribers', abortSignal, params),
  });

  protected readonly tabItems = computed<TabItem[]>(() => {
    const counts = this.rows.hasValue() ? this.rows.value().counts : null;
    const all = counts ? Object.values(counts).reduce((sum, n) => sum + n, 0) : null;
    return [
      { key: '', label: 'All', count: all },
      ...tabs.map((key) => ({ key, label: stateLabels[key], count: counts ? (counts[key] ?? 0) : null })),
    ];
  });

  protected readonly state = computed(() => {
    if (this.rows.isLoading()) {
      return 'loading';
    }
    if (this.rows.error()) {
      return 'error';
    }
    return this.tab() || this.provider() || this.q() ? 'no-match' : 'empty';
  });

  protected stateLabel(state: string): string {
    return stateLabels[state] ?? state;
  }

  protected stateTone(state: string) {
    return stateTones[state] ?? 'none';
  }

  protected plan(row: SubscriberRow): string {
    return [row.plan, row.interval?.toLowerCase()].filter(Boolean).join(', ');
  }

  protected then(row: SubscriberRow): string {
    return nextLabel(row.next, row.nextAt, day);
  }

  protected open(id: string): void {
    void this.router.navigate(['subscribers', id]);
  }
}
