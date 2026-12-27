import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter, withComponentInputBinding } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';

import { routes } from '../app.routes';
import { Transaction, TransactionPage } from './transaction';

const approved: Transaction = {
  id: '0194661c-7f00-7000-8000-000000000001',
  cardId: 'card_0001',
  maskedNumber: '**** 0001',
  amountCents: 123450,
  merchantName: 'Corner Grocery',
  merchantCategory: '5411',
  createdAt: '2026-01-15T12:00:00Z',
  status: 'approved',
  decision: { detail: 'No rule objected.', decidedAt: '2026-01-15T12:00:01Z' },
};

const declined: Transaction = {
  ...approved,
  id: '0194661c-7f00-7000-8000-000000000002',
  merchantName: 'Lucky Casino',
  status: 'declined',
  decision: { ...approved.decision!, reason: 'blocked_category' },
};

const page = (items: Transaction[], total = items.length): TransactionPage => ({
  items,
  total,
  page: 1,
  pageSize: 20,
});

describe('TransactionList', () => {
  let http: HttpTestingController;
  let harness: RouterTestingHarness;

  beforeEach(async () => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter(routes, withComponentInputBinding()),
      ],
    });
    http = TestBed.inject(HttpTestingController);
    harness = await RouterTestingHarness.create();
  });

  afterEach(() => http.verify());

  const element = () => harness.routeNativeElement!;
  const find = <T extends HTMLElement>(testId: string) =>
    element().querySelector<T>(`[data-testid="${testId}"]`)!;

  async function open(url: string, expectedRequest: string, body: TransactionPage): Promise<void> {
    await harness.navigateByUrl(url);
    await answer(expectedRequest, body);
  }

  async function answer(expectedRequest: string, body: TransactionPage): Promise<void> {
    // The page is not "stable" while a request is open, so wait for the request itself.
    const request = await vi.waitFor(() => {
      harness.detectChanges();
      return http.expectOne(expectedRequest);
    });
    request.flush(body);
    await harness.fixture.whenStable();
  }

  it('shows amount, masked card and the reason in words', async () => {
    await open('/', '/api/transactions?page=1', page([approved, declined]));

    const rows = [...element().querySelectorAll('tbody tr')].map((row) => row.textContent);
    expect(rows).toHaveLength(2);
    expect(rows[0]).toContain('€1,234.50');
    expect(rows[0]).toContain('**** 0001');
    expect(rows[0]).toContain('Approved');
    expect(rows[1]).toContain('Declined');
    expect(rows[1]).toContain('Blocked shop category');
  });

  it('reads the filters from the address', async () => {
    await open(
      '/?status=declined&reason=duplicate&cardId=card_0007&page=2',
      '/api/transactions?page=2&status=declined&reason=duplicate&cardId=card_0007',
      page([declined], 21),
    );

    expect(find<HTMLSelectElement>('status').value).toBe('declined');
    expect(find<HTMLSelectElement>('reason').value).toBe('duplicate');
    expect(find<HTMLInputElement>('card').value).toBe('card_0007');
    expect(find('page').textContent).toBe('Page 2 of 2, 21 transactions');
  });

  it('goes back to the first page when a filter changes', async () => {
    await open('/?page=3', '/api/transactions?page=3', page([approved], 60));

    const reason = find<HTMLSelectElement>('reason');
    reason.value = 'limit_exceeded';
    reason.dispatchEvent(new Event('change'));

    // Choosing a reason also selects "declined", because only declined payments have one.
    await answer('/api/transactions?page=1&status=declined&reason=limit_exceeded', page([]));
    expect(element().textContent).toContain('No transactions match these filters.');
  });

  it('says so when the API does not answer', async () => {
    await harness.navigateByUrl('/');
    harness.detectChanges();
    http.expectOne('/api/transactions?page=1').error(new ProgressEvent('error'));
    await harness.fixture.whenStable();

    expect(element().querySelector('[role="alert"]')?.textContent).toContain('could not be loaded');
  });
});
