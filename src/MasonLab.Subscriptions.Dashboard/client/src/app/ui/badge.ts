import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { Tone } from '../labels';

const tones: Readonly<Record<Tone, string>> = {
  good: 'bg-good-bg text-good [--dot:var(--gd)]',
  info: 'bg-info-bg text-info [--dot:var(--id)]',
  warn: 'bg-warn-bg text-warn [--dot:var(--wd)]',
  bad: 'bg-bad-bg text-bad [--dot:var(--bd)]',
  none: 'bg-none-bg text-none [--dot:var(--nd)]',
  accent: 'bg-accent-bg text-accent-ink [--dot:var(--ac)]',
};

/** A small colored label with a dot, for a state or a status. */
@Component({
  selector: 'sd-badge',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <span class="inline-flex items-center gap-1.5 rounded-full px-2 py-0.5 text-xs font-medium whitespace-nowrap" [class]="classes()">
      <span class="size-1.5 rounded-full bg-(--dot)" aria-hidden="true"></span>{{ label() }}
    </span>
  `,
})
export class Badge {
  readonly label = input.required<string>();
  readonly tone = input<Tone>('none');

  protected readonly classes = computed(() => tones[this.tone()]);
}
