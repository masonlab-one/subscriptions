import { Injectable, signal } from '@angular/core';

const storageKey = 'masonlab-subscriptions-menu';

/** Whether the side menu shows icons only (kept in the browser), and whether the phone menu is open. */
@Injectable({ providedIn: 'root' })
export class Menu {
  readonly collapsed = signal(localStorage.getItem(storageKey) === 'icons');
  readonly open = signal(false);

  toggleCollapsed(): void {
    const collapsed = !this.collapsed();
    localStorage.setItem(storageKey, collapsed ? 'icons' : 'full');
    this.collapsed.set(collapsed);
  }
}
