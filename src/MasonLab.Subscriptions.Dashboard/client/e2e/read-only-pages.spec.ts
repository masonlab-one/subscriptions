import { Page, expect, test } from '@playwright/test';

/** The data rows of the page's lists; a chart's table for screen readers has a heading cell first and is left out. */
const rows = (page: Page) => page.locator('tbody tr:has(> td:first-child)');

// The sample app seeds the same made-up subscribers on every start; these tests read them.

test('the overview shows the states, what needs attention, and links to the lists', async ({ page }) => {
  await page.goto('/subscriptions/');

  await expect(page.getByRole('heading', { name: 'Overview', level: 1 })).toBeVisible();
  await expect(page.getByRole('link', { name: /Past due\s+2/ })).toBeVisible();
  const attention = page.getByRole('region', { name: 'Needs attention' });
  await expect(attention.getByText('Stripe is paused')).toBeVisible();
  await expect(attention.getByText('2 webhooks failed')).toBeVisible();

  await attention.getByRole('link', { name: 'Check' }).click();

  await expect(page).toHaveURL(/\/subscriptions\/webhooks\?tab=Failed$/);
  await expect(rows(page)).toHaveCount(2);
});

test('subscribers filter by state and by name, and open one subscriber', async ({ page }) => {
  await page.goto('/subscriptions/subscribers');

  await page.getByRole('button', { name: /Past due/ }).click();
  await expect(page).toHaveURL(/tab=PastDue/);
  await expect(rows(page)).toHaveCount(2);

  await page.getByRole('button', { name: /^All/ }).click();
  await page.getByPlaceholder('Name or id').fill('Harbor');
  await page.getByPlaceholder('Name or id').press('Enter');
  await expect(rows(page)).toHaveCount(1);

  await rows(page).first().click();

  await expect(page.getByRole('heading', { name: 'Harbor Foods', level: 1 })).toBeVisible();
  await expect(page.getByText('harbor-foods', { exact: true })).toBeVisible();
  await expect(page.getByRole('region', { name: 'Invoices' }).locator('tbody tr')).toHaveCount(3);
  await expect(page.getByRole('region', { name: 'Payments' }).getByText('Disputed')).toBeVisible();
});

test('a search that matches nothing says so and clears', async ({ page }) => {
  await page.goto('/subscriptions/subscribers?q=nobody-has-this');

  await expect(page.getByText('Nothing matches.')).toBeVisible();
  await page.getByRole('button', { name: 'Clear the filters' }).click();

  await expect(page).toHaveURL(/\/subscriptions\/subscribers$/);
  await expect(rows(page)).toHaveCount(25);
});

test('an id that is not stored says not found', async ({ page }) => {
  await page.goto('/subscriptions/subscribers/00000000-0000-0000-0000-000000000000');

  await expect(page.getByRole('alert')).toContainText('Not found.');
});

test('invoices, payments and providers show their states', async ({ page }) => {
  await page.goto('/subscriptions/invoices?tab=Void');
  await expect(rows(page)).toHaveCount(1);

  await page.goto('/subscriptions/payments?tab=Disputed');
  await expect(rows(page)).toHaveCount(1);
  await expect(page.locator('tbody')).toContainText('Harbor Foods');

  await page.goto('/subscriptions/providers');
  await expect(page.getByRole('status')).toContainText('Stripe is paused.');
  await expect(page.getByRole('region', { name: 'Polar' })).toContainText('Answering');
});

test('a webhook opens with its body', async ({ page }) => {
  await page.goto('/subscriptions/webhooks');
  await expect(rows(page)).toHaveCount(5);

  await page.getByRole('link', { name: 'charge.succeeded' }).click();

  await expect(page.getByRole('heading', { name: 'charge.succeeded', level: 1 })).toBeVisible();
  await expect(page.getByRole('region', { name: 'Body' })).toContainText('"type": "charge.succeeded"');
});

test('the find box at the top searches subscribers', async ({ page }) => {
  await page.goto('/subscriptions/');

  await page.getByRole('searchbox', { name: 'Find a subscriber' }).fill('Quill');
  await page.getByRole('searchbox', { name: 'Find a subscriber' }).press('Enter');

  await expect(page).toHaveURL(/\/subscriptions\/subscribers\?q=Quill$/);
  await expect(rows(page)).toHaveCount(1);
});

test('the menu works at phone width', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 });
  await page.goto('/subscriptions/');

  await page.getByRole('button', { name: 'Open menu' }).click();
  await page.getByRole('navigation').getByRole('link', { name: 'Invoices' }).click();

  await expect(page.getByRole('heading', { name: 'Invoices', level: 1 })).toBeVisible();
});

test('the menu shows icons only when collapsed, remembers it, and opens from a button on a phone', async ({ page }) => {
  await page.goto('/subscriptions/');
  const menu = page.getByRole('navigation', { name: 'Dashboard' });
  const invoices = menu.getByRole('link', { name: 'Invoices' });
  const width = async () => (await menu.boundingBox())!.width;
  expect(await width()).toBeGreaterThan(200);

  await page.getByRole('button', { name: 'Show icons only' }).click();

  await expect(invoices).toHaveAttribute('title', 'Invoices');
  expect(await width()).toBeLessThan(80);
  await page.reload();
  await invoices.click();
  await expect(page).toHaveURL(/\/subscriptions\/invoices$/);
  await page.getByRole('button', { name: 'Show menu names' }).click();
  expect(await width()).toBeGreaterThan(200);

  await page.setViewportSize({ width: 390, height: 844 });
  await expect(menu.getByRole('link', { name: 'Payments' })).toBeHidden();
  await page.getByRole('button', { name: 'Open menu' }).click();
  await menu.getByRole('link', { name: 'Payments' }).click();
  await expect(page).toHaveURL(/\/subscriptions\/payments$/);
  await expect(menu.getByRole('link', { name: 'Payments' })).toBeHidden();
});
