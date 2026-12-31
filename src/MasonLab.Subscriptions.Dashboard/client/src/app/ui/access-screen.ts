import { ChangeDetectionStrategy, Component, inject, input } from '@angular/core';
import { Access, AccessState } from '../access';
import { Icon } from './icon';

/** Shown in place of every page when the reader's sign-in has ended (401) or their account may not read it (403). */
@Component({
  selector: 'sd-access-screen',
  imports: [Icon],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section class="mx-auto mt-10 max-w-md rounded-xl border border-line bg-card px-6 py-10 text-center" role="alert">
      <span class="mx-auto grid size-12 place-items-center rounded-full bg-hover text-muted">
        <sd-icon [name]="state() === 'signed-out' ? 'signIn' : 'locked'" [size]="22" />
      </span>
      @if (state() === 'signed-out') {
        <h1 class="mt-4 text-xl font-semibold">Sign in again</h1>
        <p class="mt-2 text-muted">Your sign-in has ended, so the dashboard can't read anything. Sign in again to carry on.</p>
        @if (access.signInHere(); as address) {
          <a [href]="address" class="mt-5 inline-flex min-h-9 items-center gap-1.5 rounded-md bg-accent px-4 font-medium text-white hover:opacity-90">
            <sd-icon name="signIn" />Sign in
          </a>
        } @else {
          <button type="button" (click)="reload()"
                  class="mt-5 inline-flex min-h-9 items-center gap-1.5 rounded-md bg-accent px-4 font-medium text-white hover:opacity-90">
            <sd-icon name="refresh" />Reload the page
          </button>
        }
      } @else {
        <h1 class="mt-4 text-xl font-semibold">You don't have access</h1>
        <p class="mt-2 text-muted">This account may not read the subscriptions dashboard. Ask whoever runs this app for access.</p>
        @if (access.signInHere(); as address) {
          <a [href]="address" class="mt-5 inline-flex min-h-9 items-center gap-1.5 rounded-md border border-line bg-card px-4 hover:bg-hover">
            <sd-icon name="signIn" />Sign in with another account
          </a>
        }
      }
    </section>
  `,
})
export class AccessScreen {
  protected readonly access = inject(Access);
  readonly state = input.required<Exclude<AccessState, 'ok'>>();

  protected reload(): void {
    location.reload();
  }
}
