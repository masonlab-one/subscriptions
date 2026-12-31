import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { InvoiceRow } from '../api/models';
import { day, money } from '../format';
import { statusTones } from '../labels';
import { Badge } from './badge';
import { SubscriberCell } from './subscriber-cell';

/** Invoices as rows; the subscriber column links to the subscription. */
@Component({
  selector: 'sd-invoice-table',
  imports: [RouterLink, Badge, SubscriberCell],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="overflow-x-auto">
      <table class="w-full text-left">
        <thead class="text-xs text-muted">
          <tr class="border-b border-line">
            <th scope="col" class="px-5 py-2.5 font-medium">Invoice</th>
            @if (showSubscriber()) {
              <th scope="col" class="px-3 py-2.5 font-medium">Subscriber</th>
            }
            <th scope="col" class="px-3 py-2.5 font-medium">Status</th>
            <th scope="col" class="px-3 py-2.5 font-medium">Provider</th>
            <th scope="col" class="px-3 py-2.5 font-medium">Issued</th>
            <th scope="col" class="px-3 py-2.5 font-medium">Due</th>
            <th scope="col" class="px-5 py-2.5 text-right font-medium">Total</th>
          </tr>
        </thead>
        <tbody>
          @for (row of rows(); track row.id) {
            <tr class="border-b border-line2 last:border-b-0">
              <td class="px-5 py-2.5 font-mono text-xs whitespace-nowrap">{{ row.number ?? 'Not numbered' }}</td>
              @if (showSubscriber()) {
                <td class="px-3 py-2.5">
                  @if (row.subscriptionId) {
                    <a [routerLink]="['/subscribers', row.subscriptionId]" class="hover:underline"><sd-subscriber-cell [name]="row.name" [id]="row.subscriberId" /></a>
                  } @else {
                    <sd-subscriber-cell [name]="row.name" [id]="row.subscriberId" />
                  }
                </td>
              }
              <td class="px-3 py-2.5"><sd-badge [label]="row.status" [tone]="tones[row.status] ?? 'none'" /></td>
              <td class="px-3 py-2.5">{{ row.provider ?? '' }}</td>
              <td class="px-3 py-2.5 whitespace-nowrap">{{ day(row.issuedAt) }}</td>
              <td class="px-3 py-2.5 whitespace-nowrap">{{ day(row.dueAt) }}</td>
              <td class="px-5 py-2.5 text-right whitespace-nowrap">{{ money(row.total, row.currency) }}</td>
            </tr>
          }
        </tbody>
      </table>
    </div>
  `,
})
export class InvoiceTable {
  readonly rows = input.required<readonly InvoiceRow[]>();
  readonly showSubscriber = input(true);

  protected readonly tones = statusTones;
  protected readonly day = day;
  protected readonly money = money;
}
