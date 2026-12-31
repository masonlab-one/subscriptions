import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { Access } from './access';
import { DashboardPages } from './dashboard-pages';
import { OverviewData } from './overview-data';
import { Refresh } from './refresh';
import { Menu } from './menu';
import { Theme, ThemeChoice } from './theme';
import { AccessScreen } from './ui/access-screen';
import { Icon } from './ui/icon';
import { IconName } from './ui/icons';

interface NavLink {
  readonly path: string;
  readonly label: string;
  readonly icon: IconName;
  readonly exact?: boolean;
}

/** The frame around every page: the menu (full, icons only, or a phone menu), the search box, refresh and the theme switch. */
@Component({
  selector: 'sd-root',
  imports: [RouterOutlet, RouterLink, RouterLinkActive, AccessScreen, Icon],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="flex min-h-screen flex-col md:flex-row">
      <nav id="menu" aria-label="Dashboard"
           class="border-b border-line bg-side md:shrink-0 md:border-r md:border-b-0"
           [class.md:w-60]="!menu.collapsed()" [class.md:w-16]="menu.collapsed()">
        <div class="flex flex-col md:sticky md:top-0 md:h-screen">
          <div class="flex items-center gap-2 px-4 pt-3 pb-3 md:pt-4" [class.md:px-3]="menu.collapsed()" [class.md:flex-col]="menu.collapsed()">
            <a routerLink="" class="flex min-w-0 flex-1 items-center gap-2.5" title="Subscriptions" (click)="menu.open.set(false)">
              <span class="grid size-8 shrink-0 place-items-center rounded-lg bg-accent text-sm font-bold text-white" aria-hidden="true">S</span>
              <span class="text-[15px] font-semibold" [class.md:sr-only]="menu.collapsed()">Subscriptions</span>
            </a>
            <button type="button" class="hidden size-8 place-items-center rounded-md text-muted hover:bg-hover hover:text-ink md:grid"
                    (click)="menu.toggleCollapsed()" [attr.aria-expanded]="!menu.collapsed()" aria-controls="menu"
                    [attr.aria-label]="menu.collapsed() ? 'Show menu names' : 'Show icons only'"
                    [attr.title]="menu.collapsed() ? 'Show menu names' : 'Show icons only'">
              <sd-icon [name]="menu.collapsed() ? 'expand' : 'collapse'" [size]="18" />
            </button>
            <button type="button" class="grid size-9 place-items-center rounded-md border border-line hover:bg-hover md:hidden"
                    (click)="menu.open.set(!menu.open())" [attr.aria-expanded]="menu.open()" aria-controls="menu-links"
                    [attr.aria-label]="menu.open() ? 'Close menu' : 'Open menu'">
              <sd-icon [name]="menu.open() ? 'close' : 'menu'" [size]="18" />
            </button>
          </div>
          <div id="menu-links" class="flex-col px-3 pb-3 md:flex md:flex-1 md:overflow-y-auto" [class.flex]="menu.open()" [class.hidden]="!menu.open()">
            @for (group of groups(); track group.title) {
              <div class="mb-3">
                @if (group.title) {
                  <p class="px-2.5 pt-2 pb-1 text-xs font-medium text-muted" [class.md:sr-only]="menu.collapsed()">{{ group.title }}</p>
                }
                <ul class="flex flex-col gap-0.5">
                  @for (link of group.links; track link.path) {
                    <li>
                      <a [routerLink]="link.path" routerLinkActive="bg-accent-bg text-accent-ink" [routerLinkActiveOptions]="{ exact: !!link.exact }"
                         (click)="menu.open.set(false)" [attr.title]="menu.collapsed() ? link.label : null"
                         class="relative flex min-h-9 items-center gap-2.5 rounded-md px-2.5 whitespace-nowrap hover:bg-hover"
                         [class.md:justify-center]="menu.collapsed()">
                        <sd-icon [name]="link.icon" [size]="18" />
                        <span class="flex-1" [class.md:sr-only]="menu.collapsed()">{{ link.label }}</span>
                        @if (link.path === 'webhooks' && toCheck()) {
                          <span class="rounded-full bg-bad-bg px-1.5 text-xs text-bad" [attr.aria-label]="toCheck() + ' to check'"
                                [class.md:absolute]="menu.collapsed()" [class.md:-top-1]="menu.collapsed()" [class.md:right-0]="menu.collapsed()">{{ toCheck() }}</span>
                        }
                      </a>
                    </li>
                  }
                </ul>
              </div>
            }
          </div>
          <div class="hidden p-3 md:block">
            <div class="flex rounded-lg border border-line p-0.5" [class.flex-col]="menu.collapsed()" role="group" aria-label="Theme">
              @for (option of themes; track option.value) {
                <button type="button" (click)="theme.choose(option.value)" [attr.aria-pressed]="theme.choice() === option.value"
                        [attr.title]="option.label" [attr.aria-label]="menu.collapsed() ? option.label : null"
                        class="flex min-h-8 flex-1 items-center justify-center gap-1.5 rounded-md text-xs text-muted aria-pressed:bg-hover aria-pressed:text-ink">
                  <sd-icon [name]="option.value" [size]="14" />
                  @if (!menu.collapsed()) {
                    <span>{{ option.label }}</span>
                  }
                </button>
              }
            </div>
          </div>
        </div>
      </nav>
      <div class="flex min-w-0 flex-1 flex-col">
        <header class="flex items-center gap-2 border-b border-line bg-card px-4 py-2.5 md:px-6">
          <form class="relative flex-1 md:order-1 md:ml-auto md:max-w-xs" role="search" (submit)="find($event, $any(search).value)">
            <label class="sr-only" for="find">Find a subscriber</label>
            <sd-icon name="search" class="pointer-events-none absolute top-1/2 left-2.5 -translate-y-1/2 text-muted" />
            <input #search id="find" type="search" placeholder="Find a subscriber"
                   class="min-h-9 w-full rounded-md border border-line bg-page pr-3 pl-8 placeholder:text-muted focus:border-accent focus:outline-none" />
          </form>
          <button type="button" (click)="refresh.now()" title="Refresh" aria-label="Refresh"
                  class="order-2 flex min-h-9 min-w-9 items-center justify-center gap-1.5 rounded-md border border-line px-2 hover:bg-hover md:px-3">
            <sd-icon name="refresh" />
            <span class="hidden md:inline" aria-hidden="true">Refresh</span>
          </button>
          <div class="order-3 flex rounded-lg border border-line p-0.5 md:hidden" role="group" aria-label="Theme">
            @for (option of themes; track option.value) {
              <button type="button" (click)="theme.choose(option.value)" [attr.aria-pressed]="theme.choice() === option.value"
                      [attr.aria-label]="option.label" [attr.title]="option.label"
                      class="grid min-h-8 min-w-8 place-items-center rounded-md text-muted aria-pressed:bg-hover aria-pressed:text-ink">
                <sd-icon [name]="option.value" />
              </button>
            }
          </div>
        </header>
        <main class="mx-auto w-full max-w-7xl flex-1 p-4 md:p-6">
          @if (access.state(); as state) {
            @if (state === 'ok') {
              <router-outlet />
            } @else {
              <sd-access-screen [state]="state" />
            }
          }
        </main>
      </div>
    </div>
  `,
})
export class App {
  protected readonly theme = inject(Theme);
  protected readonly refresh = inject(Refresh);
  protected readonly menu = inject(Menu);
  protected readonly access = inject(Access);
  private readonly pages = inject(DashboardPages);
  private readonly overview = inject(OverviewData);
  private readonly router = inject(Router);

  protected readonly themes: readonly { value: ThemeChoice; label: string }[] = [
    { value: 'auto', label: 'Auto' },
    { value: 'light', label: 'Light' },
    { value: 'dark', label: 'Dark' },
  ];

  protected readonly toCheck = computed(() => {
    const o = this.overview.value.hasValue() ? this.overview.value.value() : null;
    return o ? o.webhooksFailed + o.webhooksUnmatched : 0;
  });

  protected readonly groups = computed(() => {
    const groups: { title: string; links: NavLink[] }[] = [
      { title: '', links: [{ path: '', label: 'Overview', icon: 'overview', exact: true }] },
      { title: 'Customers', links: [{ path: 'subscribers', label: 'Subscribers', icon: 'subscribers' }] },
      {
        title: 'Money',
        links: [
          { path: 'invoices', label: 'Invoices', icon: 'invoices' },
          { path: 'payments', label: 'Payments', icon: 'payments' },
        ],
      },
      {
        title: 'Connections',
        links: [
          { path: 'providers', label: 'Providers', icon: 'providers' },
          { path: 'webhooks', label: 'Webhooks', icon: 'webhooks' },
        ],
      },
    ];
    const added = this.pages.list.hasValue() ? [...this.pages.list.value()] : [];
    added.sort((a, b) => a.order - b.order || a.title.localeCompare(b.title));
    for (const page of added) {
      const title = page.group ?? 'More';
      let group = groups.find((g) => g.title === title);
      if (!group) {
        group = { title, links: [] };
        groups.push(group);
      }
      group.links.push({ path: `p/${page.id}`, label: page.title, icon: 'page' });
    }
    return groups;
  });

  protected find(event: Event, text: string): void {
    event.preventDefault();
    this.menu.open.set(false);
    void this.router.navigate(['subscribers'], { queryParams: { q: text.trim() || null } });
  }
}
