import { Routes } from '@angular/router';
import { InvoicesPage } from './pages/invoices-page';
import { OverviewPage } from './pages/overview-page';
import { PaymentsPage } from './pages/payments-page';
import { ProvidersPage } from './pages/providers-page';
import { SubscriberPage } from './pages/subscriber-page';
import { SubscribersPage } from './pages/subscribers-page';
import { WebhookPage } from './pages/webhook-page';
import { WebhooksPage } from './pages/webhooks-page';
import { PluginPage } from './plugin-page';

export const routes: Routes = [
  { path: '', component: OverviewPage, title: 'Overview · Subscriptions' },
  { path: 'subscribers', component: SubscribersPage, title: 'Subscribers · Subscriptions' },
  { path: 'subscribers/:id', component: SubscriberPage, title: 'Subscriber · Subscriptions' },
  { path: 'invoices', component: InvoicesPage, title: 'Invoices · Subscriptions' },
  { path: 'payments', component: PaymentsPage, title: 'Payments · Subscriptions' },
  { path: 'providers', component: ProvidersPage, title: 'Providers · Subscriptions' },
  { path: 'webhooks', component: WebhooksPage, title: 'Webhooks · Subscriptions' },
  { path: 'webhooks/:id', component: WebhookPage, title: 'Webhook · Subscriptions' },
  { path: 'p/:id', component: PluginPage },
  { path: '**', redirectTo: '' },
];
