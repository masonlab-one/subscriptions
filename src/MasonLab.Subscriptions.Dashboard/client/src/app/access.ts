import { Injectable, signal } from '@angular/core';

/** Whether the dashboard's reads are let in: signed out (401) and no access (403) replace every page. */
export type AccessState = 'ok' | 'signed-out' | 'no-access';

const state = signal<AccessState>('ok');

/** Called by every read with the status it got back. */
export function noteAccess(status: number): void {
  state.set(status === 401 ? 'signed-out' : status === 403 ? 'no-access' : 'ok');
}

/** The reader's access, and where the app signs readers in (set by the app with SignInPath). */
@Injectable({ providedIn: 'root' })
export class Access {
  readonly state = state.asReadonly();

  readonly signIn: string | null =
    document.querySelector<HTMLMetaElement>('meta[name="masonlab-dashboard-sign-in"]')?.content || null;

  /** The sign-in address with the page the reader is on, so the app can send them back. */
  signInHere(): string | null {
    if (!this.signIn) {
      return null;
    }
    const back = encodeURIComponent(location.pathname + location.search);
    return `${this.signIn}${this.signIn.includes('?') ? '&' : '?'}ReturnUrl=${back}`;
  }
}
