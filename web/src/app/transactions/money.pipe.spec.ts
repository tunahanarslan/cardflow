import { MoneyPipe } from './money.pipe';

describe('MoneyPipe', () => {
  it.each([
    [1, '€0.01'],
    [100000, '€1,000.00'],
    [123456789, '€1,234,567.89'],
  ])('shows %i cents as %s', (cents, expected) => {
    expect(new MoneyPipe().transform(cents)).toBe(expected);
  });
});
