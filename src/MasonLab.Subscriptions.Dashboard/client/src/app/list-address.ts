import { inject } from '@angular/core';
import { ActivatedRoute, Router } from '@angular/router';

/** Keeps a list's tab, provider, search and page in the address, so a link or a reload shows the same rows. */
export function listAddress() {
  const router = inject(Router);
  const route = inject(ActivatedRoute);
  const go = (params: Record<string, string | number | null>) =>
    void router.navigate([], { relativeTo: route, queryParams: params, queryParamsHandling: 'merge' });
  return {
    tab: (tab: string) => go({ tab, page: null }),
    provider: (provider: string) => go({ provider: provider || null, page: null }),
    search: (q: string) => go({ q: q.trim() || null, page: null }),
    page: (page: number) => go({ page: page > 1 ? page : null }),
    clear: () => void router.navigate([], { relativeTo: route }),
  };
}
