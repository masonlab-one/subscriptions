import { expect, test } from '@playwright/test';

test('a page another package adds shows in the menu and loads in the shell', async ({ page }) => {
  await page.goto('/subscriptions/');

  await page.getByRole('navigation').getByRole('link', { name: 'Sample page' }).click();

  await expect(page).toHaveURL(/\/subscriptions\/p\/sample$/);
  await expect(page.locator('sample-dashboard-page .sample-title')).toHaveText('Sample page');
  await expect(page.locator('sample-dashboard-page .sample-count')).toHaveText('The dashboard lists 1 page(s).');
});

test('an added page opens directly by its address and follows the theme', async ({ page }) => {
  await page.emulateMedia({ colorScheme: 'light' });
  await page.goto('/subscriptions/p/sample');

  const theme = page.locator('sample-dashboard-page .sample-theme');
  await expect(theme).toHaveText('Theme: light');

  await page.getByRole('group', { name: 'Theme' }).getByRole('button', { name: 'Dark' }).click();

  await expect(theme).toHaveText('Theme: dark');
  await expect(page.locator('html')).toHaveClass(/dark/);
});

test('an address that names no page says so', async ({ page }) => {
  await page.goto('/subscriptions/p/missing');

  await expect(page.getByRole('alert')).toHaveText('This page is not registered.');
});
