# Cardflow

[![ci](https://github.com/tunahanarslan/cardflow/actions/workflows/ci.yml/badge.svg)](https://github.com/tunahanarslan/cardflow/actions/workflows/ci.yml)

A small demo of card payment processing. An API takes payments, a worker decides each one exactly once, and a web page
says in plain words why a payment was approved or declined.

This is a personal project to practise .NET, Kafka and Angular. All cards, shops and payments are invented. It has never
handled a real payment and it is not meant to.

![List of payments with status and reason](docs/img/web-list.png)

## How it works

```
browser ──► web (Angular, nginx) ──/api──► api (ASP.NET Core) ──► Kafka ──► worker (.NET) ──► dead letter topic
                                              │                                │
                                              └────────► PostgreSQL ◄──────────┘

Prometheus reads /metrics from api and worker. Grafana shows them.
```

1. The API stores the payment under its `Idempotency-Key` and publishes it to Kafka. It answers `202 Accepted`.
2. The worker reads the payment, loads the recent history of the card and runs four rules in this order:
   blocked shop category, possible double charge, too many attempts in a minute, daily limit.
3. The decision goes to PostgreSQL with a sentence that explains it, for example
   "The card had already spent €700.00 today. With this payment of €700.00 it would go over its daily limit of €1,000.00."

| Part | Built with |
|---|---|
| `src/Cardflow.Api`, `src/Cardflow.Worker` | C#, .NET 10, ASP.NET Core minimal APIs, EF Core, Confluent.Kafka |
| `web` | Angular 21, TypeScript, RxJS |
| Data and messages | PostgreSQL 18, Apache Kafka 4.4 (one KRaft node) |
| Monitoring | Prometheus, Grafana (dashboard included) |
| Tests | xUnit, Testcontainers, Vitest |

## Run it

You need Docker, and Node 22 for the script that sends payments. The containers used about 1.1 GB of memory here. Together
they are limited to 2.3 GB.

```
docker compose up -d --build --wait
node scripts/send-batch.mjs
```

The script sends 1000 payments, waits for the decisions and compares them with what the rules should say.

| Page | Address |
|---|---|
| Web app | http://localhost:8097 |
| Grafana dashboard | http://localhost:3005 |
| Prometheus | http://localhost:9095 |
| API | http://localhost:8096/api/transactions |

`docker compose down -v` stops everything and deletes the data.

![Grafana dashboard with three workers after several batches](docs/img/grafana.png)

## API

| Request | Answer |
|---|---|
| `POST /api/transactions` with an `Idempotency-Key` header | `202` new payment, `200` same key and body again, `422` same key with another body, `400` invalid input, `503` Kafka is away, try again with the same key |
| `GET /api/transactions?status=&reason=&cardId=&page=&pageSize=` | One page of payments, newest first |
| `GET /api/transactions/{id}` | One payment with its decision, or `404` |

```
curl -X POST http://localhost:8096/api/transactions \
  -H "Content-Type: application/json" -H "Idempotency-Key: my-first-payment" \
  -d '{"cardId":"card_0001","amountCents":1250,"merchantName":"Coffee Bar","merchantCategory":"5812"}'
```

Amounts are whole cents. The only currency is the euro.

## Tests

| What | Command | Tests |
|---|---|---|
| Rules and message format | `dotnet test --project tests/Cardflow.UnitTests/Cardflow.UnitTests.csproj` | 28 |
| API, worker, Kafka and PostgreSQL together | `dotnet test --project tests/Cardflow.IntegrationTests/Cardflow.IntegrationTests.csproj` | 26 |
| Angular components | `npm ci`, then `npm test` in `web` | 11 |

The integration tests start a real Kafka and a real PostgreSQL in Docker. Without the .NET 10 SDK, use
`.\scripts\dotnet.ps1 test --project ...` in PowerShell. It runs the same command inside the SDK image.

CI runs all of them. Then it starts the whole system with docker compose, sends 480 payments and compares every result. It
also checks that Prometheus counted 480 decisions and that Grafana has the dashboard.

## What happens when something breaks

There is a test for each of these cases. For the killed worker, the test delivers the same message a second time. Each case
was also tried on the running system.

| Problem | Result |
|---|---|
| The worker is killed in the middle of a batch of 600 | Kafka delivered 121 decided payments again. The worker skipped all 121, and every payment ended with one decision |
| PostgreSQL is away for a few seconds | The worker keeps the message and tries again. Nothing is lost |
| Kafka is away | The API answers `503`. Sending the same request again later finishes the payment without a second charge |
| A message is not valid JSON | It moves to `card-transactions.dlq` with the reason in a header, and the next payment goes on |

## Numbers

Measured on a desktop with a 6 core Intel i5-9400F and 16 GB of memory, Docker Desktop on Windows 10, while other
programs were running.

| Setup | Decisions per second |
|---|---|
| One worker | 81 to 153, median 119 (6 rounds) |
| Three workers | 306 to 420, median 378 (5 rounds) |

One round is `node scripts/send-batch.mjs --count 1500 --backlog --first-card N`, after one round to warm up. The payments
are sent while the workers are frozen, then the time to catch up is measured. For three workers, start with
`docker compose up -d --scale worker=3`. The topic has three partitions, so a fourth worker would have nothing to do.

A worker decides one payment per database transaction. Waiting for the disk is only a part of the time: with
`synchronous_commit` off, one worker went from 129 and 153 decisions per second to 191 and 195 (1000 payments per round).

## Choices

- **The card id is the message key.** Payments of one card land in one partition and are decided in the order they
  arrived.
- **A row lock on the card** covers the short moment after a rebalance when two workers can hold messages of the same card.
  Without it, both could approve a payment although the daily limit only has room for one.
- **At least once, made safe.** The Kafka offset is stored only after the decision is in the database. A message can come
  twice, so the worker checks for an existing decision, and the primary key of `decisions` would refuse a second one.
- **Rules use the time of the payment,** not the time the worker reads it. A backlog does not change any decision.
- **Rules are plain classes without a database.** The worker loads the history and the rules only look at it.

## Known limits

- The API writes to PostgreSQL first and to Kafka second. If Kafka is away and the client never tries again, the payment
  stays on "waiting". An outbox table with a small publisher would close this gap.
- Nobody reads the dead letter topic automatically. The dashboard shows how many messages are there.
- The consumer lag comes from the worker itself, so it disappears when no worker is running.
- When a worker is killed, Kafka waits 45 seconds before its partitions move on. A batch of 1000 took 55 seconds that way.
  After a normal restart it took 12 seconds, because the worker leaves the group before it stops.
- There is no login. All ports are bound to `127.0.0.1`.
