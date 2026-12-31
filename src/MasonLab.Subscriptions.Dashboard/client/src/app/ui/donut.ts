import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

export interface DonutSlice {
  readonly key: string;
  readonly label: string;
  readonly value: number;
  readonly color: string;
}

/** A ring split by share, with the total in the middle and a legend below. */
@Component({
  selector: 'sd-donut',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="flex flex-col items-center gap-5">
      <svg viewBox="0 0 120 120" class="size-40" role="img" [attr.aria-label]="label()">
        <circle cx="60" cy="60" r="48" fill="none" class="stroke-line2" stroke-width="14" />
        @for (arc of arcs(); track arc.key) {
          <circle cx="60" cy="60" r="48" fill="none" [attr.stroke]="arc.color" stroke-width="14"
                  [attr.stroke-dasharray]="arc.dash" [attr.stroke-dashoffset]="arc.offset" transform="rotate(-90 60 60)" />
        }
        <text x="60" y="60" text-anchor="middle" class="fill-ink text-[22px] font-semibold">{{ total() }}</text>
        <text x="60" y="76" text-anchor="middle" class="fill-muted text-[9px]">{{ unit() }}</text>
      </svg>
      <dl class="grid w-full grid-cols-2 gap-x-6 gap-y-1.5">
        @for (slice of slices(); track slice.key) {
          <div class="flex items-center gap-2">
            <span class="size-2 rounded-sm" [style.background]="slice.color" aria-hidden="true"></span>
            <dt class="flex-1 text-muted">{{ slice.label }}</dt>
            <dd>{{ slice.value }}</dd>
          </div>
        }
      </dl>
    </div>
  `,
})
export class Donut {
  readonly slices = input.required<readonly DonutSlice[]>();
  readonly label = input.required<string>();
  readonly unit = input('');

  protected readonly total = computed(() => this.slices().reduce((sum, s) => sum + s.value, 0));

  protected readonly arcs = computed(() => {
    const length = 2 * Math.PI * 48;
    const total = this.total() || 1;
    const gap = this.slices().filter((s) => s.value).length > 1 ? 1.5 : 0;
    let start = 0;
    return this.slices()
      .filter((s) => s.value > 0)
      .map((s) => {
        const part = (s.value / total) * length;
        const arc = { key: s.key, color: s.color, dash: `${Math.max(part - gap, 0.5)} ${length}`, offset: -start };
        start += part;
        return arc;
      });
  });
}
