import { ChangeDetectionStrategy, Component, computed, inject, input, numberAttribute, resource } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { WebhookPage } from '../api/models';
import { readJson } from '../api/read-json';
import { when } from '../format';
import { statusTones } from '../labels';
import { listAddress } from '../list-address';
import { Refresh } from '../refresh';
import { Badge } from '../ui/badge';
import { BarChart } from '../ui/bar-chart';
import { ListFilters } from '../ui/list-filters';
import { ListState } from '../ui/list-state';
import { Pager } from '../ui/pager';
import { TabBar, TabItem } from '../ui/tab-bar';

/** Events the providers sent: the ones that failed or matched no one come first. */
@Component({
  selector: 'sd-webhooks-page',
  imports: [RouterLink, Badge, BarChart, ListFilters, ListState, Pager, TabBar],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h1 class="text-2xl font-semibold">Webhooks</h1>
    <p class="mt-1 text-muted">Events from the providers. Failed ones are tried again on their own.</p>
    @if (rows.hasValue()) {
      <section class="mt-5 rounded-xl border border-line bg-card p-5" aria-labelledby="received">
        <h2 id="received" class="font-semibold">Received in the last 7 days</h2>
        <div class="mt-3"><sd-bar-chart [days]="rows.value().lastSevenDays" label="Webhooks received by day, last 7 days" [lastIsPartial]="true" /></div>
      </section>
    }
    <section class="mt-4 rounded-xl border border-line bg-card">
      <div class="flex flex-wrap items-center justify-between gap-3 border-b border-line p-4">
        <sd-tab-bar [tabs]="tabItems()" [countedAt]="rows.hasValue() ? rows.value().list.countsAsOf : null" [current]="tab() || 'ToCheck'" label="Outcome" (selected)="address.tab($event)" />
        <sd-list-filters [search]="q() ?? ''" [provider]="provider() ?? ''" placeholder="Event type or id"
                         (searched)="address.search($event)" (providerChosen)="address.provider($event)" />
      </div>
      @if (rows.hasValue() && rows.value().list.items.length) {
        <div class="overflow-x-auto">
          <table class="w-full text-left">
            <thead class="text-xs text-muted">
              <tr class="border-b border-line">
                <th scope="col" class="px-5 py-2.5 font-medium">Received</th>
                <th scope="col" class="px-3 py-2.5 font-medium">Provider</th>
                <th scope="col" class="px-3 py-2.5 font-medium">Event</th>
                <th scope="col" class="px-3 py-2.5 font-medium">Outcome</th>
                <th scope="col" class="px-3 py-2.5 text-right font-medium">Tries</th>
                <th scope="col" class="px-5 py-2.5 font-medium">Why, and next try</th>
              </tr>
            </thead>
            <tbody>
              @for (row of rows.value().list.items; track row.id) {
                <tr class="cursor-pointer border-b border-line2 last:border-b-0 hover:bg-hover" (click)="open(row.id)">
                  <td class="px-5 py-2.5 whitespace-nowrap">{{ when(row.receivedAt) }}</td>
                  <td class="px-3 py-2.5">{{ row.provider }}</td>
                  <td class="px-3 py-2.5">
                    <a [routerLink]="row.id" (click)="$event.stopPropagation()" class="hover:underline">{{ row.eventType }}</a>
                    <span class="block font-mono text-xs text-muted">{{ row.providerEventId }}</span>
                  </td>
                  <td class="px-3 py-2.5"><sd-badge [label]="row.outcome" [tone]="tones[row.outcome] ?? 'none'" /></td>
                  <td class="px-3 py-2.5 text-right">{{ row.attempts }}</td>
                  <td class="px-5 py-2.5">
                    <span class="block">{{ row.error ?? '' }}</span>
                    @if (row.nextAttemptAt) {
                      <span class="block text-xs text-muted">Next try {{ when(row.nextAttemptAt) }}</span>
                    }
                  </td>
                </tr>
              }
            </tbody>
          </table>
        </div>
        <sd-pager [page]="page() ?? 1" [total]="rows.value().list.total" (go)="address.page($event)" />
      } @else {
        <sd-list-state [kind]="state()" emptyTitle="Nothing to check." emptyText="Every event the providers sent was applied."
                       (retry)="rows.reload()" (clear)="address.clear()" />
      }
    </section>
  `,
})
export class WebhooksPage {
  readonly tab = input<string>();
  readonly provider = input<string>();
  readonly q = input<string>();
  readonly page = input(1, { transform: (v: unknown) => numberAttribute(v, 1) });

  protected readonly address = listAddress();
  protected readonly tones = statusTones;
  protected readonly when = when;
  private readonly router = inject(Router);
  private readonly refresh = inject(Refresh);

  protected readonly rows = resource({
    params: () => ({ tab: this.tab(), provider: this.provider(), q: this.q(), page: this.page(), n: this.refresh.count() }),
    loader: ({ params, abortSignal }) => readJson<WebhookPage>('webhooks', abortSignal, params),
  });

  protected readonly tabItems = computed<TabItem[]>(() => {
    const c = this.rows.hasValue() ? this.rows.value().list.counts : null;
    const n = (key: string) => (c ? (c[key] ?? 0) : null);
    return [
      { key: 'ToCheck', label: 'To check', count: c ? (c['Failed'] ?? 0) + (c['Unmatched'] ?? 0) : null },
      { key: 'Failed', label: 'Failed', count: n('Failed') },
      { key: 'Unmatched', label: 'Unmatched', count: n('Unmatched') },
      { key: 'All', label: 'All', count: c ? Object.values(c).reduce((s, v) => s + v, 0) : null },
    ];
  });

  protected readonly state = computed(() => {
    if (this.rows.isLoading()) {
      return 'loading';
    }
    if (this.rows.error()) {
      return 'error';
    }
    return this.provider() || this.q() || (this.tab() && this.tab() !== 'ToCheck') ? 'no-match' : 'empty';
  });

  protected open(id: string): void {
    void this.router.navigate(['webhooks', id]);
  }
}
