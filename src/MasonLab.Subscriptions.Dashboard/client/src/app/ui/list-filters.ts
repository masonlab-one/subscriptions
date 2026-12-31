import { ChangeDetectionStrategy, Component, inject, input, output } from '@angular/core';
import { ProviderNames } from '../provider-names';

/** The search box and the provider filter at the top right of a list. */
@Component({
  selector: 'sd-list-filters',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="flex w-full gap-2 sm:w-auto">
      <label class="relative min-w-0 flex-1 sm:flex-none">
        <span class="sr-only">{{ placeholder() }}</span>
        <input type="search" [value]="search()" [placeholder]="placeholder()"
               (keydown.enter)="searched.emit($any($event.target).value)" (search)="searched.emit($any($event.target).value)"
               class="min-h-9 w-full rounded-md sm:w-56 border border-line bg-card px-3 placeholder:text-muted focus:border-accent focus:outline-none" />
      </label>
      @if (showProvider()) {
        <label>
          <span class="sr-only">Provider</span>
          <select [value]="provider()" (change)="providerChosen.emit($any($event.target).value)"
                  class="min-h-9 rounded-md border border-line bg-card px-3">
            <option value="">Any provider</option>
            @for (name of providers.names(); track name) {
              <option [value]="name" [selected]="name === provider()">{{ name }}</option>
            }
          </select>
        </label>
      }
    </div>
  `,
})
export class ListFilters {
  readonly search = input('');
  readonly provider = input('');
  readonly placeholder = input('Name or id');
  readonly showProvider = input(true);
  readonly searched = output<string>();
  readonly providerChosen = output<string>();

  protected readonly providers = inject(ProviderNames);
}
