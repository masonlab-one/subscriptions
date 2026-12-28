import { Injectable, signal } from '@angular/core';

export type ThemeName = 'light' | 'dark';

const storageKey = 'masonlab-subscriptions-theme';

/** Light or dark, kept in the browser and applied to the document. */
@Injectable({ providedIn: 'root' })
export class Theme {
  readonly current = signal<ThemeName>(Theme.initial());

  constructor() {
    this.apply(this.current());
  }

  toggle(): void {
    const next: ThemeName = this.current() === 'dark' ? 'light' : 'dark';
    localStorage.setItem(storageKey, next);
    this.current.set(next);
    this.apply(next);
  }

  private apply(name: ThemeName): void {
    document.documentElement.classList.toggle('dark', name === 'dark');
  }

  private static initial(): ThemeName {
    const saved = localStorage.getItem(storageKey);
    if (saved === 'light' || saved === 'dark') {
      return saved;
    }
    return matchMedia('(prefers-color-scheme: dark)').matches ? 'dark' : 'light';
  }
}
