import { Routes } from '@angular/router';

import { TransactionDetail } from './transactions/transaction-detail';
import { TransactionList } from './transactions/transaction-list';

export const routes: Routes = [
  { path: '', component: TransactionList, title: 'Transactions | Cardflow' },
  { path: 'transactions/:id', component: TransactionDetail, title: 'Transaction | Cardflow' },
  { path: '**', redirectTo: '' },
];
