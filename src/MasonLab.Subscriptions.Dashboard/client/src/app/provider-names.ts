import { Injectable, computed, resource } from '@angular/core';
import { ProviderView } from './api/models';
import { readJson } from './api/read-json';

/** The installed providers, read once for the provider filters. */
@Injectable({ providedIn: 'root' })
export class ProviderNames {
  private readonly list = resource({ loader: ({ abortSignal }) => readJson<ProviderView[]>('providers', abortSignal) });

  readonly names = computed(() => (this.list.hasValue() ? this.list.value().map((p) => p.name) : []));
}
