#!/usr/bin/env python3
"""Local ModuleApps developer CLI. Requires only the Python standard library."""

from __future__ import annotations

import argparse
import json
import re
import subprocess
import sys
from pathlib import Path

from context import ContextGenerator
from scaffold import Scaffolder
from workspace import Workspace, WorkspaceError


def build_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(prog="moduleapps", description="Inspect, validate and work with ModuleApps manifests.")
    parser.add_argument("--root", type=Path, help="Workspace root. Defaults to the current directory or a parent workspace.")
    commands = parser.add_subparsers(dest="command", required=True)

    commands.add_parser("list", help="List modules and their versions")
    new = commands.add_parser("new", help="Create a module project from the workspace template")
    new_commands = new.add_subparsers(dest="new_kind", required=True)
    new_module = new_commands.add_parser("module", help="Create a module project")
    new_module.add_argument("name")
    new_module.add_argument("--id", dest="module_id")

    inspect = commands.add_parser("inspect", help="Inspect a module's manifest and operations")
    inspect.add_argument("module")
    graph = commands.add_parser("graph", help="Show request and event dependencies")
    graph.add_argument("--features", action="store_true", help="Expand feature endpoints")
    graph.add_argument("--format", choices=("mermaid", "text", "svg"), default="mermaid")
    validate = commands.add_parser("validate", help="Validate generated manifests, schemas and dependency edges")
    validate.add_argument("--json", action="store_true", help="Emit machine-readable validation results")
    impact = commands.add_parser("impact", help="Find modules affected by a contract operation")
    impact.add_argument("operation")
    context = commands.add_parser("context", help="Generate a focused module context pack")
    context.add_argument("module")
    context.add_argument("--feature", help="Feature folder within the selected module")
    context.add_argument("--output", type=Path, help="Write the generated context to this path")
    benchmark = commands.add_parser("context-benchmark", help="Compare focused context size with source-repository size")
    benchmark.add_argument("module")
    benchmark.add_argument("--feature")
    test = commands.add_parser("test", help="Run the module integration test suite")
    test.add_argument("module", nargs="?", help="Module to inspect before running the shared module test suite")
    test.add_argument("--no-build", action="store_true", help="Do not build before running tests")
    commands.add_parser("mcp", help="Serve read-only ModuleApps discovery tools over MCP stdio")
    return parser


def render_inspect(workspace: Workspace, name: str) -> str:
    modules = workspace.modules()
    name, separator, feature = name.partition("/")
    module_id = workspace.resolve_module(name, modules)
    manifest = modules[module_id]
    dependencies = workspace.json(str(workspace.manifests / module_id / "dependencies.json"))
    lines = [f"{module_id} {manifest.get('version', '?')}", f"required: {manifest.get('required', True)}", ""]
    if separator:
        manifest = workspace.select_feature(manifest, feature)
        lines.append(f"{manifest['id']}  {manifest['description']}")
    else:
        lines.extend(f"feature {f['id']}  {f['description']}" for f in manifest.get("features", []))
    for kind in ("handles", "requires", "publishes", "subscribes"):
        operations = manifest.get(kind, [])
        lines.append(kind + (":" if operations else ": none"))
        for operation in operations:
            dependency = next((item["provider"] for item in dependencies if item["operation"] == operation), None)
            suffix = f"  [{dependency}]" if dependency else ""
            lines.append(f"  {operation}{suffix}")
    if manifest.get("checks"):
        lines.append("checks:")
        lines.extend(f"  {item['phase']}: {item['id']}" for item in manifest["checks"])
    lines += ["", f"source: {(workspace.modules_dir / workspace.source_module_dir(module_id)).relative_to(workspace.root)}"]
    return "\n".join(lines)


def render_graph(workspace: Workspace, output_format: str, features: bool = False) -> str:
    edges = workspace.graph(features)
    if output_format == "svg":
        from graph_svg import render
        return render(edges, features)
    if output_format == "text":
        return "\n".join(f"{source} -[{relationship}: {operation}]-> {target}"
                         for source, target, operation, relationship in edges) or "No inter-module operations."
    lines = ["flowchart LR"]
    nodes: set[str] = set()
    for source, target, operation, relationship in edges:
        source_id = "module_" + re.sub(r"[^A-Za-z0-9_]", "_", source)
        target_id = "module_" + re.sub(r"[^A-Za-z0-9_]", "_", target)
        for module_id, node_id in ((source, source_id), (target, target_id)):
            if node_id not in nodes:
                lines.append(f'  {node_id}["{module_id}"]')
                nodes.add(node_id)
        lines.append(f'  {source_id} -->|{relationship}: {operation}| {target_id}')
    return "\n".join(lines)


def render_impact(workspace: Workspace, operation: str) -> str:
    key = workspace.resolve_operation(operation)
    providers = workspace.operations()
    owner = providers[key][0]
    direct = workspace.consumers(key)
    lines = [f"Impact for {key}", f"owner: {owner}", "direct consumers: " + (", ".join(direct) if direct else "none")]
    # Changes to a provider may also affect callers of the direct consumers' operations.
    modules = workspace.modules()
    affected = sorted(f"{module}/{entry['id']}" for module, data in modules.items()
                      for entry in data.get("features", [])
                      if any(key in entry.get(role, []) for role in ("requires", "publishes", "handles", "subscribes")))
    if affected:
        lines.append("features: " + ", ".join(affected))
    downstream: set[str] = set(direct)
    changed = True
    while changed:
        changed = False
        for consumer, manifest in modules.items():
            if consumer not in downstream and any(providers.get(dep, (None, None))[0] in downstream
                                                  for dep in manifest.get("requires", [])):
                downstream.add(consumer)
                changed = True
    indirect = sorted(downstream - set(direct))
    lines.append("transitive request consumers: " + (", ".join(indirect) if indirect else "none"))
    return "\n".join(lines)


def run_test(workspace: Workspace, module: str | None, no_build: bool) -> int:
    target = None
    if module:
        name, separator, feature = module.partition("/")
        manifest = workspace.manifest(name)
        if separator:
            selected = workspace.select_feature(manifest, feature)
            target = f"{manifest['id']}/{selected['id']}"
            if target not in workspace.config.get("featureTests", []):
                raise WorkspaceError(f"No isolated test entry configured for {target}")
    project = workspace.path(workspace.config.get("testProject", ""))
    if not project.is_file():
        raise WorkspaceError(f"Test project missing: {project}")
    command = ["dotnet", "run", "--project", str(project), "--configuration", "Release"]
    if no_build:
        command.append("--no-build")
    if target:
        command.extend(["--", "--feature", target])
    print("$ " + " ".join(command))
    try:
        return subprocess.run(command, cwd=workspace.root, check=False).returncode
    except FileNotFoundError:
        print("dotnet was not found. Install the .NET 10 SDK.", file=sys.stderr)
        return 2


def main(argv: list[str] | None = None) -> int:
    args = build_parser().parse_args(argv)
    if args.command == "mcp":
        try:
            from mcp_server import serve
            workspace = Workspace(args.root) if args.root else Workspace.discover()
            return serve(workspace)
        except WorkspaceError as ex:
            print(str(ex), file=sys.stderr)
            return 2
    try:
        workspace = Workspace(args.root) if args.root else Workspace.discover()
        if args.command == "list":
            for module_id, manifest in workspace.modules().items():
                required = "required" if manifest.get("required", True) else "optional"
                print(f"{module_id:<25} {manifest.get('version', '?'):<10} {required}")
        elif args.command == "new":
            target = Scaffolder(workspace).create_module(args.name, args.module_id)
            print(f"Created {target.relative_to(workspace.root)}")
            print("Register the module in", workspace.config.get("host", "your host"), "and add it to", workspace.config.get("solution", "the solution"))
        elif args.command == "inspect":
            print(render_inspect(workspace, args.module))
        elif args.command == "graph":
            print(render_graph(workspace, args.format, args.features))
        elif args.command == "validate":
            findings = workspace.validate()
            if args.json:
                print(json.dumps([finding.__dict__ for finding in findings], indent=2))
            else:
                for finding in findings:
                    print(f"{finding.severity.upper()}: {finding.message}")
            return 1 if any(finding.severity == "error" for finding in findings) else 0
        elif args.command == "impact":
            print(render_impact(workspace, args.operation))
        elif args.command == "context":
            body, paths = ContextGenerator(workspace).build(args.module, args.feature)
            if args.output:
                destination = args.output if args.output.is_absolute() else workspace.root / args.output
                destination.parent.mkdir(parents=True, exist_ok=True)
                destination.write_text(body, encoding="utf-8")
                try:
                    display_path = destination.relative_to(workspace.root)
                except ValueError:
                    display_path = destination
                print(f"Wrote {display_path} ({len(paths)} files, {len(body.encode('utf-8'))} bytes)")
            else:
                sys.stdout.write(body)
        elif args.command == "context-benchmark":
            result = ContextGenerator(workspace).benchmark(args.module, args.feature)
            print(json.dumps(result, indent=2))
        elif args.command == "test":
            return run_test(workspace, args.module, args.no_build)
        return 0
    except WorkspaceError as ex:
        print(f"error: {ex}", file=sys.stderr)
        return 2


if __name__ == "__main__":
    raise SystemExit(main())
