# ModuleApps CLI

The local developer CLI uses only the Python standard library. Run it from the workspace root with Python 3.

```powershell
python tools/ModuleApps.Cli/moduleapps.py list
python tools/ModuleApps.Cli/moduleapps.py inspect Catalog
python tools/ModuleApps.Cli/moduleapps.py graph
python tools/ModuleApps.Cli/moduleapps.py validate
```

Add `--root D:\Git\modules-apps` to run a command from a different directory.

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

The JSON report measures files, UTF-8 bytes, characters and an explicitly rough size estimate (`characters / 4`). Its baseline is source-like files under `modules`, `platform`, `contracts`, `public` and `tests`, excluding build output and dependency directories. It measures context size only. It does not claim tokenizer counts, elapsed-time improvements or LLM quality.

## Run module tests

```powershell
python tools/ModuleApps.Cli/moduleapps.py test Catalog
```

This checkout has one shared module-test executable, so the command runs the common suite. A module-specific test project will be selected automatically once the workspace gives it a dedicated convention.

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
