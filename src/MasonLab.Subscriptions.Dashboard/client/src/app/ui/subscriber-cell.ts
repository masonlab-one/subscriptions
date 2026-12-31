import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { initials } from '../format';

/** A subscriber as the app names it, with its id underneath; just the id when the app gives no name. */
@Component({
  selector: 'sd-subscriber-cell',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <span class="flex items-center gap-2.5">
      <span class="grid size-8 shrink-0 place-items-center rounded-md bg-none-bg text-[11px] font-semibold text-none" aria-hidden="true">{{ letters() }}</span>
      <span class="min-w-0">
        @if (name()) {
          <span class="block truncate font-medium">{{ name() }}</span>
          <span class="block truncate font-mono text-xs text-muted">{{ id() }}</span>
        } @else {
          <span class="block truncate font-medium">{{ id() }}</span>
        }
      </span>
    </span>
  `,
})
export class SubscriberCell {
  readonly name = input<string | null>(null);
  readonly id = input.required<string>();

  protected readonly letters = computed(() => initials(this.name(), this.id()));
}
