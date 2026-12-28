import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { DashboardPages } from './dashboard-pages';
import { Theme } from './theme';

@Component({
  selector: 'sd-root',
  imports: [RouterOutlet, RouterLink, RouterLinkActive],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="flex min-h-screen flex-col md:flex-row">
      <nav class="border-b border-slate-200 p-4 md:w-60 md:border-r md:border-b-0 dark:border-slate-800" aria-label="Dashboard">
        <a routerLink="" class="mb-4 block text-lg font-semibold">Subscriptions</a>
        <ul class="flex flex-wrap gap-1 md:flex-col">
          @for (page of pages.list.value() ?? []; track page.id) {
            <li>
              <a [routerLink]="['p', page.id]" routerLinkActive="bg-slate-100 dark:bg-slate-800"
                 class="block rounded px-3 py-2 hover:bg-slate-100 dark:hover:bg-slate-800">{{ page.title }}</a>
            </li>
          }
        </ul>
        <button type="button" (click)="theme.toggle()"
                class="mt-4 min-h-11 rounded border border-slate-300 px-3 text-sm dark:border-slate-700">
          {{ theme.current() === 'dark' ? 'Light theme' : 'Dark theme' }}
        </button>
      </nav>
      <main class="flex-1 p-6">
        <router-outlet />
      </main>
    </div>
  `,
})
export class App {
  protected readonly pages = inject(DashboardPages);
  protected readonly theme = inject(Theme);
}
