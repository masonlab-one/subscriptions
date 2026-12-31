import { Injectable, resource } from '@angular/core';
import { noteAccess } from './access';
import { DashboardPage } from './dashboard-page';

/** The pages the server lists, loaded once. */
@Injectable({ providedIn: 'root' })
export class DashboardPages {
  readonly list = resource({
    loader: async ({ abortSignal }): Promise<readonly DashboardPage[]> => {
      const response = await fetch('api/pages', { signal: abortSignal, headers: { accept: 'application/json' } });
      noteAccess(response.status);
      if (!response.ok) {
        throw new Error(`The page list answered ${response.status}.`);
      }
      return (await response.json()) as DashboardPage[];
    },
  });

  find(id: string): DashboardPage | undefined {
    return this.list.hasValue() ? this.list.value().find((page) => page.id === id) : undefined;
  }
}
