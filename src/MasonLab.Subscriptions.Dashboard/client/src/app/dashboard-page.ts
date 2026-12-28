/** A page that a package added to the dashboard, as the server lists it. */
export interface DashboardPage {
  readonly id: string;
  readonly title: string;
  readonly group: string | null;
  readonly order: number;
  /** The custom element the page's script defines. */
  readonly element: string;
  /** The page's script, relative to the dashboard's address. */
  readonly script: string;
}
