import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { Icon } from './icon';

/** "1 to 25 of 229" with Previous and Next. */
@Component({
  selector: 'sd-pager',
  imports: [Icon],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="flex items-center justify-between gap-3 border-t border-line px-5 py-3 text-muted">
      <span>{{ range() }}</span>
      <div class="flex gap-2">
        <button type="button" [disabled]="page() <= 1" (click)="go.emit(page() - 1)"
                class="flex min-h-8 items-center gap-1 rounded-md border border-line pr-3 pl-2 text-ink hover:bg-hover disabled:opacity-40"><sd-icon name="previous" />Previous</button>
        <button type="button" [disabled]="page() >= pages()" (click)="go.emit(page() + 1)"
                class="flex min-h-8 items-center gap-1 rounded-md border border-line pr-2 pl-3 text-ink hover:bg-hover disabled:opacity-40">Next<sd-icon name="next" /></button>
      </div>
    </div>
  `,
})
export class Pager {
  readonly page = input.required<number>();
  readonly total = input.required<number>();
  readonly size = input(25);
  readonly go = output<number>();

  protected readonly pages = computed(() => Math.max(1, Math.ceil(this.total() / this.size())));
  protected readonly range = computed(() => {
    const first = (this.page() - 1) * this.size() + 1;
    const last = Math.min(this.page() * this.size(), this.total());
    return `${first} to ${last} of ${this.total()}`;
  });
}
