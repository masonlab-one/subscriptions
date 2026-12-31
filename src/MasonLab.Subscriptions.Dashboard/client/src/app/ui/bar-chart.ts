import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { DayCount } from '../api/models';
import { day } from '../format';

/** Bars by day, with the numbers also in a table for screen readers. The last bar can be marked as still counting. */
@Component({
  selector: 'sd-bar-chart',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <figure class="flex gap-2" [attr.aria-label]="label()">
      <div class="relative flex h-44 w-7 flex-col justify-between text-right text-[11px] text-muted" aria-hidden="true">
        @for (tick of ticks(); track tick) {
          <span class="-my-2 leading-4">{{ tick }}</span>
        }
      </div>
      <div class="flex-1">
        <div class="relative h-44" aria-hidden="true">
          <div class="absolute inset-0 flex flex-col justify-between">
            @for (tick of ticks(); track tick) {
              <div class="border-t border-line2"></div>
            }
          </div>
          <div class="absolute inset-0 flex items-end">
            @for (bar of bars(); track bar.day) {
              <div class="flex h-full min-w-0 flex-1 items-end justify-center px-[3px] sm:px-2" [title]="bar.title">
                <div class="w-full max-w-10 rounded-t-sm bg-(--c1)" [class.opacity-45]="bar.partial" [style.height.%]="bar.height"></div>
              </div>
            }
          </div>
        </div>
        <div class="mt-1.5 flex text-[11px] text-muted" aria-hidden="true">
          @for (bar of bars(); track bar.day) {
            <span class="flex-1 text-center whitespace-nowrap" [class.invisible]="!bar.showLabel">{{ bar.label }}</span>
          }
        </div>
      </div>
      <table class="sr-only">
        <caption>{{ label() }}</caption>
        <tbody>
          @for (bar of bars(); track bar.day) {
            <tr><th scope="row">{{ bar.label }}</th><td>{{ bar.count }}</td></tr>
          }
        </tbody>
      </table>
    </figure>
  `,
})
export class BarChart {
  readonly days = input.required<readonly DayCount[]>();
  readonly label = input.required<string>();
  readonly lastIsPartial = input(false);

  /** Four even steps of a round size, so the axis reads 0, 2, 4, 6, 8 rather than 0, 1, 1, 2. */
  private readonly max = computed(() => {
    const highest = Math.max(1, ...this.days().map((d) => d.count));
    const raw = highest / 4;
    const power = Math.pow(10, Math.floor(Math.log10(raw)));
    const step = Math.max(1, [1, 2, 2.5, 5, 10].map((m) => m * power).find((s) => s >= raw) ?? 10 * power);
    return step * 4;
  });

  protected readonly ticks = computed(() => [4, 3, 2, 1, 0].map((i) => Math.round((this.max() * i) / 4)));

  protected readonly bars = computed(() => {
    const days = this.days();
    const every = days.length > 10 ? 2 : 1;
    return days.map((d, i) => ({
      day: d.day,
      count: d.count,
      label: day(d.day),
      title: `${day(d.day)}: ${d.count}`,
      height: (d.count / this.max()) * 100,
      partial: this.lastIsPartial() && i === days.length - 1,
      showLabel: i % every === 0,
    }));
  });
}
