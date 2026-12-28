import { ChangeDetectionStrategy, Component, ElementRef, effect, inject, input, signal, viewChild } from '@angular/core';
import { Title } from '@angular/platform-browser';
import { DashboardPages } from './dashboard-pages';
import { Theme } from './theme';

/**
 * Shows a page that a package added: loads its script once, then places its custom element here and hands it the
 * dashboard's address (apiBase) and the theme.
 */
@Component({
  selector: 'sd-plugin-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (problem(); as message) {
      <p role="alert">{{ message }}</p>
    }
    <div #host></div>
  `,
})
export class PluginPage {
  readonly id = input.required<string>();

  protected readonly problem = signal<string | null>(null);

  private readonly host = viewChild.required<ElementRef<HTMLElement>>('host');
  private readonly pages = inject(DashboardPages);
  private readonly theme = inject(Theme);
  private readonly title = inject(Title);
  private element: HTMLElement | null = null;

  constructor() {
    effect(() => {
      const id = this.id();
      if (!this.pages.list.hasValue()) {
        return;
      }
      const page = this.pages.find(id);
      if (!page) {
        this.show(null, 'This page is not registered.');
        return;
      }
      this.title.setTitle(`${page.title} · Subscriptions`);
      void this.load(page.script, page.element);
    });

    effect(() => {
      const theme = this.theme.current();
      this.element?.setAttribute('theme', theme);
    });
  }

  private async load(script: string, tag: string): Promise<void> {
    try {
      await import(/* @vite-ignore */ new URL(script, document.baseURI).href);
      await customElements.whenDefined(tag);
    } catch {
      this.show(null, 'This page could not be loaded.');
      return;
    }
    const element = document.createElement(tag) as HTMLElement & { apiBase?: string };
    element.apiBase = document.baseURI;
    element.setAttribute('theme', this.theme.current());
    this.show(element, null);
  }

  private show(element: HTMLElement | null, problem: string | null): void {
    this.host().nativeElement.replaceChildren(...(element ? [element] : []));
    this.element = element;
    this.problem.set(problem);
  }
}
