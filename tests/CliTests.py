"""Offline CLI regression tests. Run with: python tests/CliTests.py"""

from __future__ import annotations

import json
import shutil
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path


ROOT = Path(__file__).resolve().parents[1]
CLI = ROOT / "tools" / "ModuleApps.Cli" / "moduleapps.py"
sys.path.insert(0, str(CLI.parent))


def command(*args: str, check: bool = True) -> subprocess.CompletedProcess[str]:
    return subprocess.run([sys.executable, str(CLI), "--root", str(ROOT), *args], cwd=ROOT,
                          capture_output=True, text=True, check=check)


class ModuleAppsCliTests(unittest.TestCase):
    def test_feature_manifest(self):
        from workspace import Workspace, WorkspaceError
        from mcp_server import call_tool
        workspace = Workspace(ROOT / "samples/Stockroom")
        detail = call_tool(workspace, "module_inspect", {"module": "Warehouse/lookup"})
        self.assertIn("stock.lookup@1", detail)
        graph = call_tool(workspace, "module_graph", {"features": True})
        from moduleapps import render_graph
        from xml.etree import ElementTree
        svg = ElementTree.fromstring(render_graph(workspace,"svg",True))
        self.assertIn("stock.lookup@1", list(svg.itertext()))
        self.assertIn("stock.counter/checkstock", graph)
        self.assertIn("stock.warehouse/lookup", graph)
        focused = call_tool(workspace, "module_context", {"module": "Warehouse", "feature": "lookup"})
        self.assertIn("LookupFeature.cs", focused)
        self.assertIn("feature manifest", focused)
        self.assertNotIn("CounterModule.cs", focused)
        with self.assertRaises(WorkspaceError):
            call_tool(workspace, "module_context", {"module": "Warehouse/unknown"})


    def test_validate_accepts_workspace_and_self_adapters(self) -> None:
        result = command("validate")
        self.assertIn("Validated 5 modules", result.stdout)

    def test_validation_reports_missing_provider(self) -> None:
        from workspace import Workspace
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            shutil.copytree(ROOT / "samples/NeoWatch/public", root / "public")
            path = root / "public/neo.catalog/module.json"
            manifest = json.loads(path.read_text(encoding="utf-8-sig"))
            manifest["requires"].append("missing.query@1")
            path.write_text(json.dumps(manifest), encoding="utf-8")
            self.assertTrue(any("unresolved requires missing.query@1" in finding.message
                                for finding in Workspace(root).validate()))

    def test_graph_omits_local_adapters_but_shows_requests_and_events(self) -> None:
        result = command("graph", "--format", "text")
        self.assertIn("neo.dashboard -[request: neo.catalog.get-approaches@1]-> neo.catalog", result.stdout)
        self.assertIn("neo.catalog -[event: neo.catalog.approaches-changed@1]-> neo.dashboard", result.stdout)
        self.assertNotIn("neo.ephemeris -[request", result.stdout)

    def test_context_is_bounded_and_contains_direct_contracts_and_feature_tests(self) -> None:
        result = command("context-benchmark", "Catalog", "--feature", "EnsureCoverage")
        metrics = json.loads(result.stdout)
        self.assertGreater(metrics["baseline_files"], metrics["context_files"])
        self.assertGreater(metrics["baseline_bytes"], metrics["context_bytes"])
        context = command("context", "Catalog", "--feature", "EnsureCoverage").stdout
        self.assertIn("public/contracts/neo.catalog.ensure-coverage/v1.json", context)
        self.assertIn("modules/Catalog/Features/EnsureCoverage/Importer.cs", context)
        self.assertIn("tests/ModuleTests/Program.cs", context)
        self.assertNotIn("modules/Dashboard/index.html", context)
        self.assertIn("modules/Directory.Build.targets", context)
        self.assertNotIn("tests/ModuleTests/TransportConformanceTests.cs", context)

    def test_context_excludes_build_output_and_parent_paths(self) -> None:
        context = command("context", "NasaGateway").stdout
        self.assertIn("modules/NasaGateway/GatewayModule.cs", context)
        self.assertNotIn("modules/NasaGateway/obj/", context)
        self.assertNotIn("modules/NasaGateway/bin/", context)
        self.assertNotEqual(command("context", "Catalog", "--feature", "../../..", check=False).returncode, 0)

    def test_impact_resolves_versions(self) -> None:
        result = command("impact", "neo.catalog.ensure-coverage")
        self.assertIn("neo.dashboard", result.stdout)
        self.assertIn("neo.synchronization", result.stdout)

    def test_stockroom_without_repository_layout(self) -> None:
        from workspace import Workspace
        from context import ContextGenerator
        with tempfile.TemporaryDirectory() as temporary:
            sample = Path(temporary)
            shutil.copytree(ROOT / "samples/Stockroom/public", sample / "metadata")
            shutil.copytree(ROOT / "samples/Stockroom/Warehouse", sample / "src/Warehouse",
                            ignore=shutil.ignore_patterns("bin", "obj"))
            (sample / "moduleapps.json").write_text(json.dumps({
                "schemaVersion": 1, "modules": "src", "manifests": "metadata"
            }))
            workspace = Workspace.discover(sample / "src/Warehouse")
            self.assertEqual(list(workspace.validate())[0].severity, "ok")
            context, _ = ContextGenerator(workspace).build("Warehouse")
            self.assertIn("src/Warehouse/WarehouseModule.cs", context)
            self.assertIn("metadata/stock.warehouse/module.json", context)

    def test_new_module_scaffold(self) -> None:
        from scaffold import Scaffolder
        from workspace import Workspace, WorkspaceError

        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            workspace = Workspace(root)
            target = Scaffolder(workspace).create_module("Billing", "shop.billing")
            source = (target / "BillingModule.cs").read_text(encoding="utf-8")
            self.assertIn('WithIdentity("shop.billing", "1.0.0")', source)
            self.assertTrue((target / "Billing.csproj").is_file())
            with self.assertRaises(WorkspaceError):
                Scaffolder(workspace).create_module("Billing")

    def test_mcp_stdio_discovery(self) -> None:
        messages = [
            {"jsonrpc": "2.0", "id": 1, "method": "initialize", "params": {"protocolVersion": "2025-03-26"}},
            {"jsonrpc": "2.0", "method": "notifications/initialized"},
            {"jsonrpc": "2.0", "id": 2, "method": "tools/call", "params": {"name": "module_list", "arguments": {}}},
        ]
        process = subprocess.run([sys.executable, str(CLI), "--root", str(ROOT), "mcp"],
                                 input="\n".join(json.dumps(message) for message in messages) + "\n",
                                 capture_output=True, text=True, cwd=ROOT, check=True)
        responses = [json.loads(line) for line in process.stdout.splitlines()]
        self.assertEqual([response["id"] for response in responses], [1, 2])
        self.assertIn("neo.catalog", responses[1]["result"]["content"][0]["text"])
        process = subprocess.run([sys.executable, str(CLI), "mcp"], cwd=ROOT / "samples/Stockroom",
                                 input=json.dumps(messages[2]) + chr(10), text=True, capture_output=True, check=True)
        self.assertIn("stock.warehouse", json.loads(process.stdout)["result"]["content"][0]["text"])


if __name__ == "__main__":
    unittest.main()
