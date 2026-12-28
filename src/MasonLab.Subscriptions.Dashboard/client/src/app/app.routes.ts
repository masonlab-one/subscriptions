import { Routes } from '@angular/router';
import { HomePage } from './home-page';
import { PluginPage } from './plugin-page';

export const routes: Routes = [
  { path: '', component: HomePage, title: 'Subscriptions' },
  { path: 'p/:id', component: PluginPage },
  { path: '**', redirectTo: '' },
];
