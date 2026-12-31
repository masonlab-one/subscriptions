import { Injectable, signal } from '@angular/core';

let freshUntil = 0;

/** True for reads started just after Refresh, which then skip the server's cache of counts. */
export function wantsFresh(): boolean {
  return Date.now() < freshUntil;
}

/** The refresh button: every page reads its data again when this changes. */
@Injectable({ providedIn: 'root' })
export class Refresh {
  readonly count = signal(0);

  now(): void {
    freshUntil = Date.now() + 2000;
    this.count.update((n) => n + 1);
  }
}
