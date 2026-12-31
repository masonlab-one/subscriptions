import { Injectable, inject, resource } from '@angular/core';
import { Overview } from './api/models';
import { readJson } from './api/read-json';
import { Refresh } from './refresh';

/** The overview's numbers, shared by the overview page and the webhook count in the menu. */
@Injectable({ providedIn: 'root' })
export class OverviewData {
  private readonly refresh = inject(Refresh);

  readonly value = resource({
    params: () => ({ n: this.refresh.count() }),
    loader: ({ abortSignal }) => readJson<Overview>('overview', abortSignal),
  });
}
