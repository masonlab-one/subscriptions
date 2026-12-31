/** The words and colors for each state the engine stores. */

export type Tone = 'good' | 'info' | 'warn' | 'bad' | 'none' | 'accent';

export const stateLabels: Readonly<Record<string, string>> = {
  Active: 'Active',
  Trialing: 'On trial',
  PastDue: 'Past due',
  Grace: 'In grace',
  Locked: 'Locked',
  Incomplete: 'Incomplete',
};

export const stateTones: Readonly<Record<string, Tone>> = {
  Active: 'good',
  Trialing: 'info',
  PastDue: 'warn',
  Grace: 'warn',
  Locked: 'bad',
  Incomplete: 'none',
};

export const statusTones: Readonly<Record<string, Tone>> = {
  Open: 'info',
  Overdue: 'bad',
  Paid: 'good',
  Void: 'none',
  Received: 'good',
  Disputed: 'warn',
  DisputeLost: 'bad',
  Applied: 'good',
  Pending: 'info',
  Ignored: 'none',
  Unmatched: 'warn',
  Failed: 'bad',
};

export const statusLabels: Readonly<Record<string, string>> = {
  DisputeLost: 'Dispute lost',
};

/** The words for what happens when the period ends; a few take the date. */
export function nextLabel(next: string, at: string | null, day: (value: string | null) => string): string {
  switch (next) {
    case 'Renews':
      return 'Renews';
    case 'FirstPayment':
      return 'First payment';
    case 'EndsNotBilled':
      return 'Ends, not billed';
    case 'EndsCanceled':
      return 'Ends, canceled';
    case 'ContractEnds':
      return 'Contract ends';
    case 'PaymentRetrying':
      return 'Payment retrying';
    case 'LocksAt':
      return at ? `Locks ${day(at)}` : 'Locks soon';
    case 'NoAccess':
      return 'No access';
    default:
      return next;
  }
}

export const roleLabels: Readonly<Record<string, string>> = {
  Checkout: 'Checkout',
  CancelAndResume: 'Cancel and resume',
  Portal: 'Customer portal',
  ChangePlan: 'Plan and seat changes',
  Refund: 'Refunds',
};

/** Every role a provider can have, in the order the providers page lists them. */
export const allRoles: readonly string[] = ['Checkout', 'CancelAndResume', 'Portal', 'ChangePlan', 'Refund'];
