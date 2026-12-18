# Catalog notification delivery

Catalog commits approach rows and one outbox event with one delivery row per declared subscriber in the same SQLite transaction. The release manifest supplies stable module IDs through `IRecipientPublisher<ApproachesChanged>.Recipients`.

The importer signals a bounded, single-item wake-up channel after commit. It never waits for the recipients. The worker also polls once a second to recover missed signals and retries. The worker reads due rows in a single process, sends each event directly to that subscriber, then records that subscriber's acknowledgement and removes completed events in one transaction. A failed recipient does not block later revisions or other recipients. Failures retry after 3, 6, 12, 24, 48, 96 and 192 seconds. The eighth failed attempt moves that recipient's row to the dead-letter state. Rows remain in SQLite for inspection.

Delivery is **at least once**. If a subscriber completes its work but the acknowledgement is lost, the event is sent again. Consumers must deduplicate by their stable event key and make their side effect idempotent. NEO Watch uses the Catalog revision for Dashboard's replaceable notification. A general stateful subscriber should persist an inbox receipt with its own side effect in one transaction.

The `catalog.outbox` readiness check reports pending rows, dead-lettered rows and the age of the oldest pending event. Read it at `/healthz/modules`. Retry errors are logged with recipient, revision, attempt and error code. Dead-lettered rows require operator review before a manual replay. The current sample does not expose a redrive endpoint.

Schema version 3 upgrades version 1 and version 2 databases automatically. Existing unacknowledged version 2 events are expanded into one delivery per currently declared subscriber. Back up the data directory before release upgrades.

Run `pwsh -File tests/Verify.ps1 -Build .test-outbox` for the migration and delivery recovery tests.
