import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { NotFound } from '../api/read-json';
import { dateTime, money, when } from '../format';
import { stateLabels } from '../labels';
import { OverviewData } from '../overview-data';
import { BarChart } from '../ui/bar-chart';
import { Donut, DonutSlice } from '../ui/donut';
import { ListState } from '../ui/list-state';

interface Attention {
  readonly key: string;
  readonly tone: 'bad' | 'warn';
  readonly title: string;
  readonly text: string;
  readonly link: string;
  readonly query?: Record<string, string>;
  readonly action: string;
}

const stateColors: Readonly<Record<string, string>> = {
  Active: 'var(--c1)',
  Trialing: 'var(--c2)',
  PastDue: 'var(--c3)',
  Grace: 'var(--c4)',
  Locked: 'var(--c5)',
  Incomplete: 'var(--c6)',
};

/** The first page: subscribers by state, renewals ahead, what needs a look, and webhooks received. */
@Component({
  selector: 'sd-overview-page',
  imports: [RouterLink, BarChart, Donut, ListState],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h1 class="text-2xl font-semibold">Overview</h1>
    @if (data.value.hasValue()) {
      @let o = data.value.value();
      <p class="mt-1 text-muted">As of {{ asOf() }}. This dashboard only reads.</p>

      <div class="mt-5 grid grid-cols-2 gap-3 md:grid-cols-3 xl:grid-cols-5">
        @for (tile of tiles(); track tile.state) {
          <a routerLink="subscribers" [queryParams]="{ tab: tile.state }"
             class="rounded-xl border border-line bg-card p-4 shadow-xs hover:border-field">
            <p class="text-muted">{{ tile.label }}</p>
            <p class="mt-1 text-2xl font-semibold">{{ tile.value }}</p>
            <p class="mt-1 text-xs text-muted">{{ tile.note }}</p>
          </a>
        }
      </div>

      <div class="mt-4 grid gap-4 lg:grid-cols-3">
        <section class="rounded-xl border border-line bg-card p-5 lg:col-span-2" aria-labelledby="renewals">
          <h2 id="renewals" class="font-semibold">Renewals in the next 14 days</h2>
          <p class="text-xs text-muted">{{ firstWeek() }} of them in the first 7 days</p>
          <div class="mt-4"><sd-bar-chart [days]="o.renewalsNextFourteenDays" label="Renewals by day, next 14 days" /></div>
        </section>
        <section class="rounded-xl border border-line bg-card p-5" aria-labelledby="by-state">
          <div class="flex items-baseline justify-between">
            <h2 id="by-state" class="font-semibold">Subscribers by state</h2>
            <a routerLink="subscribers" class="text-accent hover:underline">All</a>
          </div>
          <div class="mt-4"><sd-donut [slices]="slices()" label="Subscribers by state" unit="subscribers" /></div>
        </section>
      </div>

      <div class="mt-4 grid gap-4 lg:grid-cols-2">
        <section class="rounded-xl border border-line bg-card" aria-labelledby="attention">
          <h2 id="attention" class="border-b border-line px-5 py-4 font-semibold">Needs attention</h2>
          <ul>
            @for (item of attention(); track item.key) {
              <li class="flex items-center gap-3 border-b border-line2 px-5 py-3 last:border-b-0">
                <span class="size-2 shrink-0 rounded-full" [class]="item.tone === 'bad' ? 'bg-bad-dot' : 'bg-warn-dot'" aria-hidden="true"></span>
                <span class="min-w-0 flex-1">
                  <span class="block font-medium">{{ item.title }}</span>
                  <span class="block text-xs text-muted">{{ item.text }}</span>
                </span>
                <a [routerLink]="item.link" [queryParams]="item.query" class="text-accent hover:underline">{{ item.action }}</a>
              </li>
            } @empty {
              <li class="px-5 py-8 text-center text-muted">Nothing needs attention.</li>
            }
          </ul>
        </section>
        <section class="rounded-xl border border-line bg-card p-5" aria-labelledby="received">
          <div class="flex items-baseline justify-between">
            <div>
              <h2 id="received" class="font-semibold">Webhooks received</h2>
              <p class="text-xs text-muted">Last 7 days</p>
            </div>
            @if (o.webhooksFailed + o.webhooksUnmatched) {
              <a routerLink="webhooks" class="text-accent hover:underline">{{ o.webhooksFailed + o.webhooksUnmatched }} to check</a>
            }
          </div>
          <div class="mt-4"><sd-bar-chart [days]="o.webhooksLastSevenDays" label="Webhooks received by day, last 7 days" [lastIsPartial]="true" /></div>
        </section>
      </div>
    } @else {
      <div class="mt-5 rounded-xl border border-line bg-card">
        <sd-list-state [kind]="data.value.isLoading() ? 'loading' : notFound() ? 'not-found' : 'error'" (retry)="data.value.reload()" />
      </div>
    }
  `,
})
export class OverviewPage {
  protected readonly data = inject(OverviewData);

  private readonly o = computed(() => (this.data.value.hasValue() ? this.data.value.value() : null));

  protected readonly notFound = computed(() => this.data.value.error() instanceof NotFound);
  protected readonly asOf = computed(() => dateTime(this.o()?.asOf));

  protected readonly tiles = computed(() => {
    const states = this.o()?.states ?? {};
    const total = Object.values(states).reduce((sum, n) => sum + n, 0);
    const count = (state: string) => states[state] ?? 0;
    return [
      { state: 'Active', label: 'Active', value: count('Active'), note: `of ${total} subscribers` },
      { state: 'Trialing', label: 'On trial', value: count('Trialing'), note: `${this.o()?.trialsEndingInSevenDays ?? 0} end in 7 days` },
      { state: 'PastDue', label: 'Past due', value: count('PastDue'), note: 'payment failed' },
      { state: 'Grace', label: 'In grace', value: count('Grace'), note: 'still have access' },
      { state: 'Locked', label: 'Locked', value: count('Locked'), note: 'no access' },
    ];
  });

  protected readonly firstWeek = computed(() =>
    (this.o()?.renewalsNextFourteenDays ?? []).slice(0, 7).reduce((sum, d) => sum + d.count, 0),
  );

  protected readonly slices = computed<DonutSlice[]>(() => {
    const states = this.o()?.states ?? {};
    return Object.keys(stateColors).map((key) => ({ key, label: stateLabels[key], value: states[key] ?? 0, color: stateColors[key] }));
  });

  protected readonly attention = computed<Attention[]>(() => {
    const o = this.o();
    if (!o) {
      return [];
    }
    const items: Attention[] = [];
    for (const p of o.pausedProviders) {
      items.push({
        key: `paused-${p.name}`,
        tone: 'bad',
        title: `${p.name} is paused`,
        text: `${p.pausedReason ?? 'It refused a call.'} Calls start again at ${when(p.pausedUntil)}.`,
        link: 'providers',
        action: 'Providers',
      });
    }
    if (o.webhooksFailed) {
      items.push({
        key: 'failed',
        tone: 'bad',
        title: `${o.webhooksFailed} ${o.webhooksFailed === 1 ? 'webhook' : 'webhooks'} failed`,
        text: 'They are tried again on their own.',
        link: 'webhooks',
        query: { tab: 'Failed' },
        action: 'Check',
      });
    }
    if (o.webhooksUnmatched) {
      items.push({
        key: 'unmatched',
        tone: 'warn',
        title: `${o.webhooksUnmatched} payment ${o.webhooksUnmatched === 1 ? 'event matches' : 'events match'} no subscriber`,
        text: 'Money may have arrived that no invoice shows.',
        link: 'webhooks',
        query: { tab: 'Unmatched' },
        action: 'See them',
      });
    }
    for (const d of o.disputed) {
      items.push({
        key: `disputed-${d.id}`,
        tone: 'warn',
        title: 'A payment is disputed',
        text: `${d.name ?? d.subscriberId}, ${money(d.amount, d.currency)}. ${d.provider} holds the money.`,
        link: 'payments',
        query: { tab: 'Disputed' },
        action: 'Open',
      });
    }
    return items;
  });
}
