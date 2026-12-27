import { DatePipe, KeyValuePipe } from '@angular/common';
import { Component, computed, inject, input } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { Router, RouterLink } from '@angular/router';

import { MoneyPipe } from './money.pipe';
import { StatusBadge } from './status-badge';
import { REASON_LABELS, TransactionFilter } from './transaction';
import { TransactionsApi } from './transactions-api';

/**
 * The filters live in the address bar, not in the component. A filtered list can be shared as a link,
 * and the back button from the detail page returns to the same list.
 */
@Component({
  selector: 'app-transaction-list',
  imports: [DatePipe, KeyValuePipe, MoneyPipe, RouterLink, StatusBadge],
  templateUrl: './transaction-list.html',
  styleUrl: './transaction-list.css',
})
export class TransactionList {
  private readonly api = inject(TransactionsApi);
  private readonly router = inject(Router);

  // Query parameters, bound by the router.
  readonly status = input<string>();
  readonly reason = input<string>();
  readonly cardId = input<string>();
  readonly page = input<string>();

  protected readonly reasons = REASON_LABELS;

  protected readonly filter = computed<TransactionFilter>(() => ({
    status: this.status() ?? '',
    reason: this.reason() ?? '',
    cardId: this.cardId() ?? '',
    page: Math.max(1, Number(this.page()) || 1),
  }));

  protected readonly transactions = rxResource({
    params: () => this.filter(),
    stream: ({ params }) => this.api.list(params),
  });

  protected readonly pages = computed(() => {
    if (!this.transactions.hasValue()) return 1;
    const { total, pageSize } = this.transactions.value();
    return Math.max(1, Math.ceil(total / pageSize));
  });

  protected setFilter(change: Partial<TransactionFilter>): void {
    // A new filter starts at the first page. Empty values disappear from the address.
    const next = { ...this.filter(), page: 1, ...change };
    void this.router.navigate([], {
      queryParams: {
        status: next.status || null,
        reason: next.reason || null,
        cardId: next.cardId.trim() || null,
        page: next.page > 1 ? next.page : null,
      },
    });
  }

  protected setStatus(status: string): void {
    // Only declined payments have a reason.
    this.setFilter(status === 'declined' ? { status } : { status, reason: '' });
  }

  protected setReason(reason: string): void {
    this.setFilter(reason ? { reason, status: 'declined' } : { reason });
  }
}
