# ModuleApps CLI

The local developer CLI uses only the Python standard library. Run it from the workspace root with Python 3.10 or later.

```powershell
python tools/ModuleApps.Cli/moduleapps.py list
python tools/ModuleApps.Cli/moduleapps.py inspect Catalog
python tools/ModuleApps.Cli/moduleapps.py graph
python tools/ModuleApps.Cli/moduleapps.py validate
```

The CLI and MCP server discover the nearest `moduleapps.json` in the current directory or its parents. This repository's root file selects `samples/NeoWatch`. An explicit `--root` before the command selects another product. All workspace paths and relative output files resolve from that product.

```powershell
python tools/ModuleApps.Cli/moduleapps.py --root samples/Stockroom inspect Warehouse
python tools/ModuleApps.Cli/moduleapps.py --root samples/Stockroom test Warehouse
python tools/ModuleApps.Cli/moduleapps.py --root samples/Stockroom mcp
```

Use `inspect Warehouse/lookup`, `context Warehouse/lookup` and `test Warehouse/lookup` with the Stockroom root to select one feature. The [features guide](features.md) covers manifest matching and isolated test configuration. Use `graph --features --format svg` for an offline diagram, or supply `features: true` to the MCP `module_graph` tool for Mermaid.

## Workspace configuration

```json
{
  "schemaVersion": 1,
  "name": "Stockroom",
  "solution": "Stockroom.slnx",
  "host": "Stockroom",
  "modules": ".",
  "contracts": "Stock.Contracts",
  "manifests": "public",
  "tests": "tests",
  "testProject": "tests/Stockroom.Tests.csproj",
  "sdkProject": "../../platform/SDK/SDK.csproj"
}
```

The solution and host fields provide registration hints. The module, contract, test and manifest directories must remain inside the workspace. The test command runs the configured executable test project. The optional `sdkProject` selects a local SDK project for scaffolding. Omit it for a NuGet reference. Copy the entire `tools/ModuleApps.Cli` directory, including its templates, to use the tools outside this repository. Export fresh public manifests from your product host with `--Export public` before validation.

## Create a module

```powershell
python tools/ModuleApps.Cli/moduleapps.py new module Billing --id shop.billing
```

This creates the module registration, project file and a short context page in `modules/Billing`. The command does not edit the application composition. Add the project to the solution, register the module in AppHost and add its version to `application.json` when it is ready to join the release.

## Inspect dependencies and changes

```powershell
python tools/ModuleApps.Cli/moduleapps.py graph --format mermaid
python tools/ModuleApps.Cli/moduleapps.py impact neo.catalog.ensure-coverage@1
```

The graph omits self calls. An adapter inside a module can require another operation implemented by the same module. This is a local call, not a process boundary or a module dependency. Contract impact lists direct consumers and transitive request callers. Event edges are visible in the graph and direct consumer list.

## Generate a feature context

```powershell
python tools/ModuleApps.Cli/moduleapps.py context Catalog --feature EnsureCoverage --output .agent-context/catalog-ensure.md
```

The context pack contains the module's public maps, relevant contract schemas, registration and feature code, plus tests that refer to the feature. Without `--feature`, it includes source files from the selected module. It excludes generated JavaScript bundles and `node_modules`.

## Measure the size of the context

```powershell
python tools/ModuleApps.Cli/moduleapps.py context-benchmark Catalog --feature EnsureCoverage
```

The JSON report measures files, UTF-8 bytes, characters and an explicitly rough size estimate (`characters / 4`). Its baseline is source-like files in the configured module, contract, manifest and test directories, excluding build output and dependency directories. It measures context size only. It does not claim tokenizer counts, elapsed-time improvements or LLM quality.

## Run module tests

```powershell
python tools/ModuleApps.Cli/moduleapps.py test Catalog
```

The module argument checks membership before running the product’s shared test executable.

## Read-only MCP tools

Start the local stdio server with:

```powershell
python tools/ModuleApps.Cli/moduleapps.py mcp
```

The server exposes `module_list`, `module_inspect`, `module_graph`, `module_impact`, `module_context` and `module_validate` as read-only MCP tools. It has no network listener and does not change repository files.

## CLI tests

```powershell
python tests/CliTests.py
```
