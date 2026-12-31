import { noteAccess } from '../access';
import { wantsFresh } from '../refresh';
import { ListQuery } from './models';

/** Thrown when a read answers 404, so a page can say "not found" rather than "could not load". */
export class NotFound extends Error {}

/** Reads one of the dashboard's endpoints, relative to the dashboard's own address. */
export async function readJson<T>(path: string, signal: AbortSignal, query?: ListQuery): Promise<T> {
  const params = new URLSearchParams();
  for (const key of ['tab', 'provider', 'q', 'page'] as const) {
    const value = query?.[key];
    if (value !== null && value !== undefined && value !== '' && !(key === 'page' && value === 1)) {
      params.set(key, String(value));
    }
  }
  if (wantsFresh()) {
    params.set('fresh', '1');
  }
  const search = params.size ? `?${params}` : '';
  const response = await fetch(`api/${path}${search}`, { signal, headers: { accept: 'application/json' } });
  noteAccess(response.status);
  if (response.status === 404) {
    throw new NotFound(path);
  }
  if (!response.ok) {
    throw new Error(`The dashboard answered ${response.status}.`);
  }
  return (await response.json()) as T;
}
