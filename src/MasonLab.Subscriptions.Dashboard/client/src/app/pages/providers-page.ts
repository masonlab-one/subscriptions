import { ChangeDetectionStrategy, Component, computed, inject, resource } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ProviderView } from '../api/models';
import { readJson } from '../api/read-json';
import { when } from '../format';
import { allRoles, roleLabels } from '../labels';
import { Refresh } from '../refresh';
import { Badge } from '../ui/badge';
import { ListState } from '../ui/list-state';

/** The installed payment providers: whether each one is answering, and what each one can do. */
@Component({
  selector: 'sd-providers-page',
  imports: [RouterLink, Badge, ListState],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h1 class="text-2xl font-semibold">Providers</h1>
    <p class="mt-1 text-muted">The payment providers this app has installed.</p>
    @if (list.hasValue() && list.value().length) {
      @for (p of paused(); track p.name) {
        <div class="mt-5 rounded-xl border border-bad-dot/40 bg-bad-bg px-5 py-3 text-bad" role="status">
          <strong>{{ p.name }} is paused.</strong> {{ p.pausedReason ?? 'It refused a call.' }}
          Calls to it start again at {{ when(p.pausedUntil) }}; checkouts and changes with it wait until then.
        </div>
      }
      <div class="mt-5 grid gap-4 md:grid-cols-2 xl:grid-cols-3">
        @for (p of list.value(); track p.name) {
          <section class="rounded-xl border border-line bg-card p-5" [attr.aria-label]="p.name">
            <div class="flex items-center justify-between gap-3">
              <h2 class="text-base font-semibold">{{ p.name }}</h2>
              @if (p.pausedUntil) {
                <sd-badge label="Paused" tone="bad" />
              } @else {
                <sd-badge label="Answering" tone="good" />
              }
            </div>
            <dl class="mt-4 grid grid-cols-3 gap-3">
              <div>
                <dt class="text-xs text-muted">Subscriptions</dt>
                <dd class="mt-0.5 text-lg font-semibold">{{ p.activeSubscriptions }}</dd>
              </div>
              <div>
                <dt class="text-xs text-muted">Last webhook</dt>
                <dd class="mt-0.5" [class.text-muted]="!p.lastWebhookAt">{{ p.lastWebhookAt ? when(p.lastWebhookAt) : 'None' }}</dd>
              </div>
              <div>
                <dt class="text-xs text-muted">To check</dt>
                <dd class="mt-0.5">
                  @if (p.webhooksToCheck) {
                    <a routerLink="/webhooks" [queryParams]="{ provider: p.name }" class="text-accent hover:underline">{{ p.webhooksToCheck }}</a>
                  } @else {
                    <span class="text-muted">0</span>
                  }
                </dd>
              </div>
            </dl>
          </section>
        }
      </div>
      <section class="mt-4 rounded-xl border border-line bg-card" aria-labelledby="can-do">
        <h2 id="can-do" class="border-b border-line px-5 py-4 font-semibold">What each provider can do</h2>
        <div class="overflow-x-auto">
          <table class="w-full text-left">
            <thead class="text-xs text-muted">
              <tr class="border-b border-line">
                <th scope="col" class="px-5 py-2.5 font-medium">Role</th>
                @for (p of list.value(); track p.name) {
                  <th scope="col" class="px-3 py-2.5 text-center font-medium">{{ p.name }}</th>
                }
              </tr>
            </thead>
            <tbody>
              @for (role of roles; track role) {
                <tr class="border-b border-line2 last:border-b-0">
                  <th scope="row" class="px-5 py-2.5 font-normal">{{ roleLabels[role] }}</th>
                  @for (p of list.value(); track p.name) {
                    <td class="px-3 py-2.5 text-center">
                      @if (p.roles.includes(role)) {
                        <span class="text-good" aria-label="Yes">✓</span>
                      } @else {
                        <span class="text-muted" aria-label="No">—</span>
                      }
                    </td>
                  }
                </tr>
              }
            </tbody>
          </table>
        </div>
      </section>
    } @else {
      <div class="mt-5 rounded-xl border border-line bg-card">
        <sd-list-state [kind]="list.isLoading() ? 'loading' : list.error() ? 'error' : 'empty'"
                       emptyTitle="No providers installed." emptyText="Manual billing still works; add Polar or Stripe to take payments online."
                       (retry)="list.reload()" />
      </div>
    }
  `,
})
export class ProvidersPage {
  protected readonly roles = allRoles;
  protected readonly roleLabels = roleLabels;
  protected readonly when = when;
  private readonly refresh = inject(Refresh);

  protected readonly list = resource({
    params: () => ({ n: this.refresh.count() }),
    loader: ({ abortSignal }) => readJson<ProviderView[]>('providers', abortSignal),
  });

  protected readonly paused = computed(() => (this.list.hasValue() ? this.list.value().filter((p) => p.pausedUntil) : []));
}
