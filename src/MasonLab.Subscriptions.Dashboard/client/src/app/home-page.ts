import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { DashboardPages } from './dashboard-pages';

@Component({
  selector: 'sd-home-page',
  imports: [RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h1 class="mb-4 text-2xl font-semibold">Subscriptions</h1>
    @if (pages.list.isLoading()) {
      <p>Loading pages…</p>
    } @else if (pages.list.error()) {
      <p role="alert">The page list could not be loaded.</p>
    } @else {
      <ul class="space-y-2">
        @for (page of pages.list.value() ?? []; track page.id) {
          <li><a [routerLink]="['p', page.id]" class="underline">{{ page.title }}</a></li>
        } @empty {
          <li>No pages are registered.</li>
        }
      </ul>
    }
  `,
})
export class HomePage {
  protected readonly pages = inject(DashboardPages);
}
