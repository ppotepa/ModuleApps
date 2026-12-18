# neo.synchronization 1.0.0

Use only these public operations. See ../contracts for JSON examples, schemas and errors.

- requires [neo.catalog.ensure-coverage@1](../contracts/neo.catalog.ensure-coverage/v1.json) Fill missing or stale UTC days. Concurrent calls reuse committed days. Returns the current revision.
