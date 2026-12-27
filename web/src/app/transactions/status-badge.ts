import { Component, computed, input } from '@angular/core';

import { TransactionStatus } from './transaction';

const LABELS: Record<TransactionStatus, string> = {
  pending: 'Waiting',
  approved: 'Approved',
  declined: 'Declined',
};

@Component({
  selector: 'app-status-badge',
  template: `<span [class]="status()">{{ label() }}</span>`,
  styles: `
    span {
      display: inline-block;
      padding: 1px 10px;
      border-radius: 999px;
      font-size: 14px;
      font-weight: 600;
    }
    .approved {
      background: var(--approved-bg);
      color: var(--approved);
    }
    .declined {
      background: var(--declined-bg);
      color: var(--declined);
    }
    .pending {
      background: var(--pending-bg);
      color: var(--pending);
    }
  `,
})
export class StatusBadge {
  readonly status = input.required<TransactionStatus>();
  protected readonly label = computed(() => LABELS[this.status()]);
}
