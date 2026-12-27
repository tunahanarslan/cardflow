import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

import { Transaction, TransactionFilter, TransactionPage } from './transaction';

@Injectable({ providedIn: 'root' })
export class TransactionsApi {
  private readonly http = inject(HttpClient);

  list(filter: TransactionFilter): Observable<TransactionPage> {
    let params = new HttpParams().set('page', filter.page);
    if (filter.status) params = params.set('status', filter.status);
    if (filter.reason) params = params.set('reason', filter.reason);
    if (filter.cardId) params = params.set('cardId', filter.cardId);
    return this.http.get<TransactionPage>('/api/transactions', { params });
  }

  get(id: string): Observable<Transaction> {
    return this.http.get<Transaction>(`/api/transactions/${encodeURIComponent(id)}`);
  }
}
