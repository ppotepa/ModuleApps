# Stockroom

The second product uses the same Core, Hosting and ModuleHost as NEO Watch. Warehouse owns a stock query and Counter exposes it over HTTP. Each references only the SDK and Stock.Contracts. The sample uses a deterministic inventory so the result can be checked offline.

Run from the repository root with .NET 10.

```powershell
dotnet run --project samples/Stockroom/Stockroom -- --urls=http://127.0.0.1:5094 --Isolate=stock.warehouse
```

Open [the stock query](http://127.0.0.1:5094/stock/A12) for 14 units. Omit `--Isolate` for one process or use `--Isolate=*` for two workers. [Flow diagnostics](http://127.0.0.1:5094/healthz/flows) shows which route was used. No database or credentials are required.

## Feature workers

![Stockroom feature graph](../../docs/images/stockroom-features.svg)

```powershell
$plan = (Resolve-Path samples/Stockroom/features.json).Path
dotnet run --project samples/Stockroom/Stockroom -- --Deployment=$plan --urls=http://127.0.0.1:5094
```

Open the [worker dashboard](http://127.0.0.1:5094/healthz/dashboard). Each request to `/stock/A12` executes on one of two Lookup workers. See [features](../../docs/features.md) for flags and network deployment, and [automation](../../docs/automation.md) to schedule a lookup.
