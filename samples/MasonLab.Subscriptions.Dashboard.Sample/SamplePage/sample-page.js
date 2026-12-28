// A page added to the dashboard. The dashboard sets apiBase (its own address) and the theme attribute.
class SampleDashboardPage extends HTMLElement {
  static observedAttributes = ['theme'];

  apiBase = '';

  async connectedCallback() {
    this.innerHTML = '<h1 class="sample-title">Sample page</h1><p class="sample-count">Loading…</p><p class="sample-theme"></p>';
    this.showTheme();
    const response = await fetch(new URL('api/pages', this.apiBase));
    const pages = await response.json();
    this.querySelector('.sample-count').textContent = `The dashboard lists ${pages.length} page(s).`;
  }

  attributeChangedCallback() {
    this.showTheme();
  }

  showTheme() {
    const line = this.querySelector('.sample-theme');
    if (line) {
      line.textContent = `Theme: ${this.getAttribute('theme')}`;
    }
  }
}

customElements.define('sample-dashboard-page', SampleDashboardPage);
