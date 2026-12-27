import { Pipe, PipeTransform } from '@angular/core';

const euros = new Intl.NumberFormat('en-IE', { style: 'currency', currency: 'EUR' });

/** The API sends whole cents. This is the only place that turns them into euros. */
@Pipe({ name: 'money' })
export class MoneyPipe implements PipeTransform {
  transform(cents: number): string {
    return euros.format(cents / 100);
  }
}
