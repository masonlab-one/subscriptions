/** How the dashboard writes dates, money and names. Every time shows in UTC, which the page says. */

const months = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
const shortDay = { format: (d: Date) => `${d.getUTCDate()} ${months[d.getUTCMonth()]}` };
const longDay = { format: (d: Date) => `${shortDay.format(d)} ${d.getUTCFullYear()}` };
const halfYear = 182 * 24 * 60 * 60 * 1000;
const clock = new Intl.DateTimeFormat('en-GB', { hour: '2-digit', minute: '2-digit', hourCycle: 'h23', timeZone: 'UTC' });

/** "29 Dec", or "29 Dec 2027" when the date is more than half a year away. */
export function day(value: string | null | undefined): string {
  if (!value) {
    return '';
  }
  const date = new Date(value);
  return Math.abs(date.getTime() - Date.now()) < halfYear ? shortDay.format(date) : longDay.format(date);
}

/** "29 Dec 2026, 10:20 UTC". */
export function dateTime(value: string | null | undefined): string {
  if (!value) {
    return '';
  }
  const date = new Date(value);
  return `${longDay.format(date)}, ${clock.format(date)} UTC`;
}

/** "10:20 UTC" today, otherwise "29 Dec, 10:20 UTC". */
export function when(value: string | null | undefined): string {
  if (!value) {
    return '';
  }
  const date = new Date(value);
  const today = new Date().toISOString().slice(0, 10) === value.slice(0, 10);
  return today ? `${clock.format(date)} UTC` : `${shortDay.format(date)}, ${clock.format(date)} UTC`;
}

/** "$149.00", or the amount with its code when the browser does not know the currency. */
export function money(amount: number | null | undefined, currency: string | null | undefined): string {
  if (amount === null || amount === undefined || !currency) {
    return '';
  }
  try {
    return new Intl.NumberFormat('en-US', { style: 'currency', currency }).format(amount);
  } catch {
    return `${amount.toFixed(2)} ${currency}`;
  }
}

/** Two letters for the avatar: the name's first letters, or the id's. */
export function initials(name: string | null, id: string): string {
  const words = (name ?? id).split(/[\s_\-.]+/).filter(Boolean);
  const letters = words.length > 1 ? words[0][0] + words[1][0] : (words[0] ?? '?').slice(0, 2);
  return letters.toUpperCase();
}
