import { Injectable, computed, signal } from '@angular/core';

export type ThemeName = 'light' | 'dark';
export type ThemeChoice = 'auto' | ThemeName;

const storageKey = 'masonlab-subscriptions-theme';

/** Auto, light or dark, kept in the browser and applied to the document. Auto follows the system setting. */
@Injectable({ providedIn: 'root' })
export class Theme {
  readonly choice = signal<ThemeChoice>(Theme.saved());

  private readonly system = signal<ThemeName>('light');

  /** The theme in use now. */
  readonly current = computed<ThemeName>(() => (this.choice() === 'auto' ? this.system() : (this.choice() as ThemeName)));

  constructor() {
    const query = matchMedia('(prefers-color-scheme: dark)');
    this.system.set(query.matches ? 'dark' : 'light');
    query.addEventListener('change', (event) => {
      this.system.set(event.matches ? 'dark' : 'light');
      this.apply();
    });
    this.apply();
  }

  choose(choice: ThemeChoice): void {
    localStorage.setItem(storageKey, choice);
    this.choice.set(choice);
    this.apply();
  }

  private apply(): void {
    document.documentElement.classList.toggle('dark', this.current() === 'dark');
  }

  private static saved(): ThemeChoice {
    const saved = localStorage.getItem(storageKey);
    return saved === 'light' || saved === 'dark' ? saved : 'auto';
  }
}
