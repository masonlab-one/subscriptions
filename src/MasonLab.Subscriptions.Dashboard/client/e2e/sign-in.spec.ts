import { expect, Page, test } from '@playwright/test';
import { signInPort } from '../playwright.config';

// The sample run as an API-only app: the dashboard has a cookie sign-in of its own and a staff-only policy.
test.use({ baseURL: `http://127.0.0.1:${signInPort}` });

async function signIn(page: Page, user: string): Promise<void> {
  await page.getByLabel('Account').fill(user);
  await page.getByLabel('Password').fill('sample');
  await page.getByRole('button', { name: 'Sign in' }).click();
}

test('opening the dashboard signed out goes to the app sign-in, then back to the page', async ({ page }) => {
  await page.goto('/subscriptions/payments');
  await expect(page).toHaveURL(/\/dashboard-sign-in\?ReturnUrl=%2Fsubscriptions%2Fpayments/);

  await signIn(page, 'staff');

  await expect(page).toHaveURL(/\/subscriptions\/payments$/);
  await expect(page.getByRole('heading', { name: 'Payments' })).toBeVisible();
});

test('an account without the staff role gets the app no-access page', async ({ page }) => {
  await page.goto('/subscriptions/');
  await signIn(page, 'viewer');

  await expect(page).toHaveURL(/\/dashboard-no-access/);
  await expect(page.getByText('This account may not read the subscriptions dashboard.')).toBeVisible();
});

test('when the sign-in ends the dashboard asks to sign in again and comes back', async ({ page, context }) => {
  await page.goto('/subscriptions/subscribers');
  await signIn(page, 'staff');
  await expect(page.getByRole('heading', { name: 'Subscribers' })).toBeVisible();

  await context.clearCookies();
  await page.getByRole('button', { name: 'Refresh' }).click();

  await expect(page.getByRole('heading', { name: 'Sign in again' })).toBeVisible();
  await expect(page.getByRole('table')).toHaveCount(0);
  await page.getByRole('link', { name: 'Sign in' }).click();
  await signIn(page, 'staff');
  await expect(page).toHaveURL(/\/subscriptions\/subscribers$/);
  await expect(page.getByRole('table')).toBeVisible();
});

test('a read refused with 403 shows no data and offers another account', async ({ page }) => {
  await page.goto('/subscriptions/invoices');
  await signIn(page, 'staff');
  await expect(page.getByRole('table')).toBeVisible();

  await page.route('**/subscriptions/api/**', (route) => route.fulfill({ status: 403 }));
  await page.getByRole('button', { name: 'Refresh' }).click();

  await expect(page.getByRole('heading', { name: "You don't have access" })).toBeVisible();
  await expect(page.getByRole('table')).toHaveCount(0);
  await expect(page.getByRole('link', { name: 'Sign in with another account' })).toHaveAttribute(
    'href', '/dashboard-sign-in?ReturnUrl=%2Fsubscriptions%2Finvoices');
});

test('refresh reads the cached numbers again and lists say when their counts are from', async ({ page }) => {
  await page.goto('/subscriptions/subscribers');
  await signIn(page, 'staff');
  await expect(page.getByText(/^Counts as of /)).toBeVisible();

  const fresh = page.waitForRequest((request) => request.url().includes('/api/subscribers') && request.url().includes('fresh=1'));
  await page.getByRole('button', { name: 'Refresh' }).click();
  await fresh;
});
