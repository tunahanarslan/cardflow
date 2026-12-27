// Sends a batch of invented payments to the API, waits until all of them are decided
// and compares the result with what the rules should say.
//
//   node scripts/send-batch.mjs [--count 1000] [--concurrency 20] [--first-card 1] [--api http://localhost:8096] [--backlog]
//
// --backlog freezes the workers while the payments are sent and then measures how fast they catch up.
//
// Every card plays one small scenario, so the expected number of approvals and declines is known up front.
import { execFileSync } from 'node:child_process';
import { randomUUID } from 'node:crypto';
import { parseArgs } from 'node:util';

const { values } = parseArgs({
  options: {
    count: { type: 'string', default: '1000' },
    concurrency: { type: 'string', default: '20' },
    'first-card': { type: 'string', default: '1' },
    api: { type: 'string', default: 'http://localhost:8096' },
    backlog: { type: 'boolean', default: false },
  },
});
const count = Number(values.count);
const url = `${values.api}/api/transactions`;
const cardName = (n) => `card_${String(n).padStart(4, '0')}`;

const pay = (amountCents, merchantName, merchantCategory, expected) => ({
  amountCents,
  merchantName,
  merchantCategory,
  expected,
});

const scenarios = {
  normal: () => [pay(1250, 'Coffee Bar', '5812', 'approved'), pay(4399, 'Corner Grocery', '5411', 'approved')],
  overLimit: () => [
    pay(70000, 'Laptop Shop', '5732', 'approved'),
    pay(70000, 'Phone Shop', '5732', 'limit_exceeded'),
  ],
  doubleCharge: () => [
    pay(3600, 'Pizza Place', '5812', 'approved'),
    pay(3600, 'Pizza Place', '5812', 'duplicate'),
  ],
  burst: () =>
    Array.from({ length: 7 }, (_, i) =>
      pay(100 + i, 'Ticket Machine', '4111', i < 5 ? 'approved' : 'too_many_attempts'),
    ),
  blocked: () => [pay(5000, 'Lucky Casino', '7995', 'blocked_category')],
};
const order = [
  'normal', 'burst', 'normal', 'normal', 'doubleCharge', 'normal', 'overLimit', 'normal', 'blocked', 'normal',
];

function plan() {
  const cards = [];
  let total = 0;
  for (let i = 0; total < count; i++) {
    const payments = scenarios[order[i % order.length]]().slice(0, count - total);
    cards.push({ cardId: cardName(Number(values['first-card']) + i), payments });
    total += payments.length;
  }
  return cards;
}

async function send(cardId, { amountCents, merchantName, merchantCategory }) {
  const response = await fetch(url, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', 'Idempotency-Key': randomUUID() },
    body: JSON.stringify({ cardId, amountCents, merchantName, merchantCategory }),
  });
  if (response.status !== 202) {
    throw new Error(`Expected 202 for ${cardId}, got ${response.status}: ${await response.text()}`);
  }
}

async function total(query) {
  const response = await fetch(`${url}?pageSize=1&${query}`);
  if (!response.ok) throw new Error(`GET ${query} answered ${response.status}`);
  return (await response.json()).total;
}

const results = ['approved', 'blocked_category', 'duplicate', 'too_many_attempts', 'limit_exceeded'];
const countResults = async () =>
  Object.fromEntries(
    await Promise.all(
      results.map(async (r) => [r, await total(r === 'approved' ? 'status=approved' : `reason=${r}`)]),
    ),
  );

const cards = plan();
const first = cards[0].cardId;
const last = cards.at(-1).cardId;
if (Number(last.slice(5)) > 9999) {
  throw new Error('There are only 9999 cards. Use a smaller --count or --first-card.');
}
if ((await total(`cardId=${first}`)) > 0 || (await total(`cardId=${last}`)) > 0) {
  throw new Error(
    `Some cards from ${first} to ${last} already have payments, so the result cannot be predicted. ` +
      'Choose another --first-card or start with an empty database: docker compose down -v',
  );
}

const compose = (...args) => execFileSync('docker', ['compose', ...args], { stdio: 'pipe' });
const seconds = (since) => (performance.now() - since) / 1000;

// While the database is away the API answers with an error. Keep asking: the worker keeps trying too.
const pending = () => total('status=pending').catch(() => Infinity);
async function untilAllDecided() {
  const since = performance.now();
  while ((await pending()) > 0) {
    if (seconds(since) > 300) throw new Error('Still waiting for decisions after 5 minutes.');
    await new Promise((resolve) => setTimeout(resolve, 100));
  }
}

// Payments that somebody else sent just before must not end up in this comparison.
await untilAllDecided();
const before = await countResults();
if (values.backlog) compose('pause', 'worker');
const started = performance.now();

// Different cards run side by side. The payments of one card go one after the other, like in a shop.
const queue = [...cards];
const customer = async () => {
  for (let card = queue.shift(); card; card = queue.shift()) {
    for (const payment of card.payments) await send(card.cardId, payment);
  }
};
let decidingSince = started;
try {
  await Promise.all(Array.from({ length: Number(values.concurrency) }, customer));
  console.log(`${count} payments on ${cards.length} cards accepted in ${seconds(started).toFixed(1)} s`);
} finally {
  if (values.backlog) {
    compose('unpause', 'worker');
    decidingSince = performance.now();
  }
}

await untilAllDecided();
const needed = seconds(decidingSince);
console.log(`all decided in ${needed.toFixed(1)} s (${Math.round(count / needed)} per second)`);

const after = await countResults();
const table = results.map((result) => ({
  result,
  expected: cards.flatMap((c) => c.payments).filter((p) => p.expected === result).length,
  actual: after[result] - before[result],
}));
console.table(table);
if (table.some((row) => row.expected !== row.actual)) {
  console.error('The result is not what the rules should give.');
  process.exit(1);
}
