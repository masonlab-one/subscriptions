import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { Icon } from './icon';

export type ListStateKind = 'loading' | 'error' | 'empty' | 'no-match' | 'not-found';

/** What a list or page shows when it has no rows to show: still loading, failed, empty, or nothing matches. */
@Component({
  selector: 'sd-list-state',
  imports: [Icon],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @switch (kind()) {
      @case ('loading') {
        <div class="space-y-3 p-5" aria-busy="true" aria-live="polite">
          <span class="sr-only">Loading…</span>
          @for (row of rows; track row) {
            <div class="h-9 animate-pulse rounded-md bg-hover"></div>
          }
        </div>
      }
      @case ('error') {
        <div class="px-5 py-12 text-center" role="alert">
          <p class="font-medium">This could not be loaded.</p>
          <p class="mt-1 text-muted">The dashboard did not answer. Nothing was changed.</p>
          <button type="button" (click)="retry.emit()"
                  class="mt-4 inline-flex min-h-9 items-center gap-1.5 rounded-md border border-line bg-card px-3 hover:bg-hover"><sd-icon name="refresh" />Try again</button>
        </div>
      }
      @case ('not-found') {
        <div class="px-5 py-12 text-center" role="alert">
          <p class="font-medium">Not found.</p>
          <p class="mt-1 text-muted">Nothing has this id. It may be from another database.</p>
        </div>
      }
      @case ('no-match') {
        <div class="px-5 py-12 text-center">
          <p class="font-medium">Nothing matches.</p>
          <p class="mt-1 text-muted">No row fits this filter and search.</p>
          <button type="button" (click)="clear.emit()"
                  class="mt-4 min-h-9 rounded-md border border-line bg-card px-3 hover:bg-hover">Clear the filters</button>
        </div>
      }
      @default {
        <div class="px-5 py-12 text-center">
          <p class="font-medium">{{ emptyTitle() }}</p>
          <p class="mt-1 text-muted">{{ emptyText() }}</p>
        </div>
      }
    }
  `,
})
export class ListState {
  readonly kind = input.required<ListStateKind>();
  readonly emptyTitle = input('Nothing yet.');
  readonly emptyText = input('Rows show here once the app stores them.');
  readonly retry = output();
  readonly clear = output();

  protected readonly rows = [1, 2, 3, 4, 5];
}
