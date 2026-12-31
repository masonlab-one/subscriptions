import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { dateTime } from '../format';

export interface TabItem {
  readonly key: string;
  readonly label: string;
  readonly count?: number | null;
}

/** The row of filters above a list: each one says how many rows it holds, and when, if the counts were cached. */
@Component({
  selector: 'sd-tab-bar',
  host: { class: 'block min-w-0 max-w-full' },
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="flex max-w-full gap-0.5 overflow-x-auto rounded-lg bg-hover p-0.5" role="group" [attr.aria-label]="label()">
      @for (tab of tabs(); track tab.key) {
        <button type="button" (click)="selected.emit(tab.key)" [attr.aria-pressed]="tab.key === current()"
                class="flex min-h-8 items-center gap-1.5 rounded-md px-2.5 text-[13px] whitespace-nowrap text-muted hover:text-ink aria-pressed:bg-card aria-pressed:text-ink aria-pressed:shadow-sm">
          {{ tab.label }}
          @if (tab.count !== undefined && tab.count !== null) {
            <span class="text-xs text-muted">{{ tab.count }}</span>
          }
        </button>
      }
    </div>
    @if (countedAt()) {
      <p class="mt-1 px-1 text-xs text-muted">Counts as of {{ time() }}. Refresh counts again.</p>
    }
  `,
})
export class TabBar {
  readonly tabs = input.required<readonly TabItem[]>();
  readonly current = input.required<string>();
  readonly label = input('Show');
  readonly countedAt = input<string | null | undefined>(null);
  readonly selected = output<string>();

  protected time(): string {
    return dateTime(this.countedAt());
  }
}
