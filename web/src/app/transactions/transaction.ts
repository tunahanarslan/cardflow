export type TransactionStatus = 'pending' | 'approved' | 'declined';

export interface Decision {
  /** Missing when the payment was approved. */
  reason?: string;
  detail: string;
  decidedAt: string;
}

export interface Transaction {
  id: string;
  cardId: string;
  maskedNumber: string;
  amountCents: number;
  merchantName: string;
  merchantCategory: string;
  createdAt: string;
  status: TransactionStatus;
  decision?: Decision;
}

export interface TransactionPage {
  items: Transaction[];
  total: number;
  page: number;
  pageSize: number;
}

export interface TransactionFilter {
  status: string;
  reason: string;
  cardId: string;
  page: number;
}

/** The words people read for the reasons the API sends. */
export const REASON_LABELS: Record<string, string | undefined> = {
  blocked_category: 'Blocked shop category',
  duplicate: 'Possible double charge',
  too_many_attempts: 'Too many attempts',
  limit_exceeded: 'Daily limit exceeded',
};
