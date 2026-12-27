import { of, throwError } from 'rxjs';
import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';

import { Transaction } from './transaction';
import { TransactionDetail } from './transaction-detail';
import { TransactionsApi } from './transactions-api';

const waiting: Transaction = {
  id: '0194661c-7f00-7000-8000-000000000001',
  cardId: 'card_0001',
  maskedNumber: '**** 0001',
  amountCents: 60000,
  merchantName: 'Laptop Shop',
  merchantCategory: '5732',
  createdAt: '2026-01-15T12:00:00Z',
  status: 'pending',
};

describe('TransactionDetail', () => {
  const get = vi.fn();

  async function show(): Promise<ComponentFixture<TransactionDetail>> {
    TestBed.configureTestingModule({
      providers: [{ provide: TransactionsApi, useValue: { get } }],
    });
    const fixture = TestBed.createComponent(TransactionDetail);
    fixture.componentRef.setInput('id', waiting.id);
    await fixture.whenStable();
    return fixture;
  }

  const text = (fixture: ComponentFixture<unknown>, testId: string) =>
    fixture.nativeElement.querySelector(`[data-testid="${testId}"]`)?.textContent;

  beforeEach(() => get.mockReset());

  it('says in plain words why a payment was declined', async () => {
    const detail = 'The card had already spent €600.00 today.';
    get.mockReturnValue(
      of({
        ...waiting,
        status: 'declined',
        decision: { reason: 'limit_exceeded', detail, decidedAt: '2026-01-15T12:00:01Z' },
      }),
    );

    const fixture = await show();

    expect(get).toHaveBeenCalledWith(waiting.id);
    expect(text(fixture, 'headline')).toBe('Declined: daily limit exceeded');
    expect(text(fixture, 'detail')).toBe(detail);
  });

  it('says why a payment was approved', async () => {
    get.mockReturnValue(
      of({
        ...waiting,
        status: 'approved',
        decision: { detail: 'No rule objected.', decidedAt: '2026-01-15T12:00:01Z' },
      }),
    );

    expect(text(await show(), 'headline')).toBe('Approved because no rule objected');
  });

  it('can check again while the payment is waiting', async () => {
    get.mockReturnValueOnce(of(waiting));
    const fixture = await show();
    expect(text(fixture, 'headline')).toBe('Waiting for a decision');

    get.mockReturnValueOnce(
      of({
        ...waiting,
        status: 'approved',
        decision: { detail: 'Fine.', decidedAt: waiting.createdAt },
      }),
    );
    const again = [...fixture.nativeElement.querySelectorAll('button')].find(
      (button: HTMLButtonElement) => button.textContent === 'Check again',
    );
    again.click();
    await fixture.whenStable();

    expect(text(fixture, 'detail')).toBe('Fine.');
  });

  it('tells an unknown id apart from a broken API', async () => {
    get.mockReturnValue(throwError(() => new HttpErrorResponse({ status: 404 })));

    const fixture = await show();

    expect(fixture.nativeElement.textContent).toContain('There is no transaction with this id.');
  });
});
