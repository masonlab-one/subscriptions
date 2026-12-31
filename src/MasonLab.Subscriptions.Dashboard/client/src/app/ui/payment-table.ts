import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { PaymentRow } from '../api/models';
import { day, money } from '../format';
import { statusLabels, statusTones } from '../labels';
import { Badge } from './badge';
import { SubscriberCell } from './subscriber-cell';

/** Payments as rows, with the tax a customer withheld beside the amount received. */
@Component({
  selector: 'sd-payment-table',
  imports: [Badge, SubscriberCell],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="overflow-x-auto">
      <table class="w-full text-left">
        <thead class="text-xs text-muted">
          <tr class="border-b border-line">
            <th scope="col" class="px-5 py-2.5 font-medium">Received</th>
            @if (showSubscriber()) {
              <th scope="col" class="px-3 py-2.5 font-medium">Subscriber</th>
            }
            <th scope="col" class="px-3 py-2.5 font-medium">Invoice</th>
            <th scope="col" class="px-3 py-2.5 font-medium">Status</th>
            <th scope="col" class="px-3 py-2.5 font-medium">Provider</th>
            <th scope="col" class="px-3 py-2.5 font-medium">Reference</th>
            <th scope="col" class="px-3 py-2.5 text-right font-medium">Tax withheld</th>
            <th scope="col" class="px-5 py-2.5 text-right font-medium">Amount</th>
          </tr>
        </thead>
        <tbody>
          @for (row of rows(); track row.id) {
            <tr class="border-b border-line2 last:border-b-0">
              <td class="px-5 py-2.5 whitespace-nowrap">{{ day(row.receivedAt) }}</td>
              @if (showSubscriber()) {
                <td class="px-3 py-2.5"><sd-subscriber-cell [name]="row.name" [id]="row.subscriberId" /></td>
              }
              <td class="px-3 py-2.5 font-mono text-xs whitespace-nowrap">{{ row.invoiceNumber ?? '' }}</td>
              <td class="px-3 py-2.5"><sd-badge [label]="labels[row.status] ?? row.status" [tone]="tones[row.status] ?? 'none'" /></td>
              <td class="px-3 py-2.5">{{ row.provider }}</td>
              <td class="px-3 py-2.5 font-mono text-xs">{{ row.reference }}</td>
              <td class="px-3 py-2.5 text-right whitespace-nowrap" [class.text-muted]="!row.withheld">{{ row.withheld ? money(row.withheld, row.currency) : 'None' }}</td>
              <td class="px-5 py-2.5 text-right whitespace-nowrap">{{ money(row.amount, row.currency) }}</td>
            </tr>
          }
        </tbody>
      </table>
    </div>
  `,
})
export class PaymentTable {
  readonly rows = input.required<readonly PaymentRow[]>();
  readonly showSubscriber = input(true);

  protected readonly tones = statusTones;
  protected readonly labels = statusLabels;
  protected readonly day = day;
  protected readonly money = money;
}
