import { DatePipe, Location } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, inject, input } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';

import { MoneyPipe } from './money.pipe';
import { StatusBadge } from './status-badge';
import { REASON_LABELS } from './transaction';
import { TransactionsApi } from './transactions-api';

@Component({
  selector: 'app-transaction-detail',
  imports: [DatePipe, MoneyPipe, StatusBadge],
  templateUrl: './transaction-detail.html',
  styleUrl: './transaction-detail.css',
})
export class TransactionDetail {
  private readonly api = inject(TransactionsApi);
  private readonly location = inject(Location);

  /** From the route, /transactions/:id. */
  readonly id = input.required<string>();

  protected readonly transaction = rxResource({
    params: () => this.id(),
    stream: ({ params }) => this.api.get(params),
  });

  protected readonly notFound = computed(() => {
    const error = this.transaction.error();
    return error instanceof HttpErrorResponse && error.status === 404;
  });

  /** One sentence that answers "why?" before the details. */
  protected readonly headline = computed(() => {
    if (!this.transaction.hasValue()) return '';
    const { status, decision } = this.transaction.value();
    switch (status) {
      case 'approved':
        return 'Approved because no rule objected';
      case 'declined':
        return `Declined: ${(REASON_LABELS[decision?.reason ?? ''] ?? 'unknown reason').toLowerCase()}`;
      default:
        return 'Waiting for a decision';
    }
  });

  protected back(): void {
    this.location.back();
  }
}
