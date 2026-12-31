import { ChangeDetectionStrategy, Component, computed, inject, input, resource } from '@angular/core';
import { RouterLink } from '@angular/router';
import { WebhookDetail } from '../api/models';
import { NotFound, readJson } from '../api/read-json';
import { dateTime } from '../format';
import { statusTones } from '../labels';
import { Refresh } from '../refresh';
import { Badge } from '../ui/badge';
import { ListState } from '../ui/list-state';
import { Icon } from '../ui/icon';

/** One webhook event: what came in, what happened to it, and the body as the provider sent it. */
@Component({
  selector: 'sd-webhook-page',
  imports: [Icon, RouterLink, Badge, ListState],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <a routerLink="/webhooks" class="inline-flex items-center gap-1 text-accent hover:underline"><sd-icon name="previous" />Webhooks</a>
    @if (detail.hasValue()) {
      @let d = detail.value();
      <div class="mt-3 flex flex-wrap items-center gap-3">
        <h1 class="text-2xl font-semibold">{{ d.event.eventType }}</h1>
        <sd-badge [label]="d.event.outcome" [tone]="tones[d.event.outcome] ?? 'none'" />
      </div>
      <p class="mt-1 font-mono text-xs text-muted">{{ d.event.providerEventId }}</p>
      @if (d.event.error) {
        <p class="mt-4 rounded-xl bg-bad-bg px-5 py-3 text-bad" role="status">{{ d.event.error }}</p>
      }
      <section class="mt-4 rounded-xl border border-line bg-card p-5" aria-label="Event">
        <dl class="grid gap-x-8 gap-y-4 sm:grid-cols-2 lg:grid-cols-3">
          @for (fact of facts(); track fact.label) {
            <div>
              <dt class="text-xs text-muted">{{ fact.label }}</dt>
              <dd class="mt-0.5" [class.text-muted]="!fact.value">{{ fact.value || 'None' }}</dd>
            </div>
          }
        </dl>
      </section>
      <section class="mt-4 rounded-xl border border-line bg-card" aria-labelledby="payload">
        <h2 id="payload" class="border-b border-line px-5 py-4 font-semibold">Body</h2>
        <pre class="overflow-x-auto p-5 font-mono text-xs leading-relaxed">{{ payload() }}</pre>
      </section>
    } @else {
      <div class="mt-4 rounded-xl border border-line bg-card">
        <sd-list-state [kind]="detail.isLoading() ? 'loading' : notFound() ? 'not-found' : 'error'" (retry)="detail.reload()" />
      </div>
    }
  `,
})
export class WebhookPage {
  readonly id = input.required<string>();

  protected readonly tones = statusTones;
  private readonly refresh = inject(Refresh);

  protected readonly detail = resource({
    params: () => ({ id: this.id(), n: this.refresh.count() }),
    loader: ({ params, abortSignal }) => readJson<WebhookDetail>(`webhooks/${encodeURIComponent(params.id)}`, abortSignal),
  });

  protected readonly notFound = computed(() => this.detail.error() instanceof NotFound);

  protected readonly payload = computed(() => {
    const text = this.detail.hasValue() ? this.detail.value().payload : '';
    try {
      return JSON.stringify(JSON.parse(text), null, 2);
    } catch {
      return text;
    }
  });

  protected readonly facts = computed(() => {
    if (!this.detail.hasValue()) {
      return [];
    }
    const d = this.detail.value();
    return [
      { label: 'Provider', value: d.event.provider },
      { label: 'Received', value: dateTime(d.event.receivedAt) },
      { label: 'Applied', value: dateTime(d.processedAt) },
      { label: 'Tries', value: String(d.event.attempts) },
      { label: 'Next try', value: dateTime(d.event.nextAttemptAt) },
      { label: 'Stored id', value: d.event.id },
    ];
  });
}
