"""Read and validate the generated public ModuleApps workspace manifests."""

from __future__ import annotations

import json
from dataclasses import dataclass
from pathlib import Path
from typing import Any


class WorkspaceError(RuntimeError):
    pass


@dataclass(frozen=True)
class Finding:
    severity: str
    message: str


class Workspace:
    def __init__(self, root: Path):
        self.root = root.resolve()
        self.config = self._config()
        if "defaultWorkspace" in self.config:
            self.root = self.path(self.config["defaultWorkspace"])
            self.config = self._config()
            if not self.config:
                raise WorkspaceError("Missing default workspace configuration")
        if self.config.get("schemaVersion", 1) != 1:
            raise WorkspaceError("Unsupported moduleapps.json schemaVersion")
        self.modules_dir = self.path(self.config.get("modules", "modules"))
        self.manifests = self.path(self.config.get("manifests", "public"))
        self.tests = self.path(self.config.get("tests", "tests"))
        self.contracts = self.path(self.config.get("contracts", "contracts"))

    def _config(self):
        file = self.root / "moduleapps.json"
        if not file.exists():
            return {}
        try:
            result = json.loads(file.read_text(encoding="utf-8-sig"))
        except (ValueError, OSError) as exc:
            raise WorkspaceError(f"Invalid {file}: {exc}") from exc
        if not isinstance(result, dict):
            raise WorkspaceError("Expected a JSON object in moduleapps.json")
        return result

    def path(self, relative: str) -> Path:
        if not isinstance(relative, str) or not relative.strip():
            raise WorkspaceError("Expected a non-empty workspace path")
        path = (self.root / relative).resolve()
        if not path.is_relative_to(self.root):
            raise WorkspaceError(f"Path outside the workspace: {relative}")
        return path

    @classmethod
    def discover(cls, start: Path | None = None) -> "Workspace":
        current = (start or Path.cwd()).resolve()
        for candidate in (current, *current.parents):
            if (candidate / "moduleapps.json").is_file():
                return cls(candidate)
        raise WorkspaceError("Could not find a ModuleApps workspace. Run this command from the repository.")

    def json(self, relative: str) -> Any:
        path = self.path(str(self.manifests / relative.removeprefix("public/")))
        try:
            return json.loads(path.read_text(encoding="utf-8-sig"))
        except FileNotFoundError as ex:
            raise WorkspaceError(f"Missing workspace file: {relative}") from ex
        except json.JSONDecodeError as ex:
            raise WorkspaceError(f"Invalid JSON in {relative}: {ex}") from ex

    def modules(self) -> dict[str, dict[str, Any]]:
        index = self.json("public/index.json")
        result: dict[str, dict[str, Any]] = {}
        for item in index:
            module_id = item["id"]
            manifest = self.json("public/" + item["manifest"])
            result[module_id] = manifest
        return result

    def manifest(self, module: str) -> dict[str, Any]:
        modules = self.modules()
        key = self.resolve_module(module, modules)
        return modules[key]

    @staticmethod
    def resolve_module(name: str, modules: dict[str, Any]) -> str:
        if name in modules:
            return name
        matches = [key for key in modules if key.rsplit(".", 1)[-1].replace("-", "").casefold() == name.replace("-", "").casefold()]
        if len(matches) == 1:
            return matches[0]
        if not matches:
            raise WorkspaceError(f"Unknown module '{name}'. Available modules: {', '.join(sorted(modules))}")
        raise WorkspaceError(f"Ambiguous module '{name}': {', '.join(matches)}")

    def operations(self) -> dict[str, tuple[str, str]]:
        """Map operation key to (owner, registration kind)."""
        result: dict[str, tuple[str, str]] = {}
        for module_id, manifest in self.modules().items():
            for kind in ("handles", "publishes"):
                for operation in manifest.get(kind, []):
                    result[operation] = (module_id, kind)
        return result

    def graph(self, features: bool = False) -> list[tuple[str, str, str, str]]:
        """Return source, target, operation, and request/event relationship."""
        modules = self.modules()
        providers = self.operations()
        def endpoints(module, role, operation):
            if features:
                names = [module + "/" + item["id"] for item in modules[module].get("features", [])
                         if operation in item.get(role, [])]
                if names:
                    return names
            return [module]

        edges: list[tuple[str, str, str, str]] = []
        for consumer, manifest in modules.items():
            for kind in ("requires", "subscribes"):
                for operation in manifest.get(kind, []):
                    if operation not in providers:
                        raise WorkspaceError(f"{consumer}: unresolved {kind} {operation}")
                    owner, _ = providers[operation]
                    # A module may require its own operation when adapting a legacy API.
                    # Core dispatches this call in the same container, so it is not an
                    # inter-module graph edge and cannot form a process-level deadlock.
                    request = kind == "requires"
                    for provider in endpoints(owner, "handles" if request else "publishes", operation):
                        for client in endpoints(consumer, kind, operation):
                            if client == provider:
                                continue
                            source, target = (client, provider) if request else (provider, client)
                            edges.append((source, target, operation, "request" if request else "event"))
        return edges

    @staticmethod
    def select_feature(manifest: dict, feature: str) -> dict:
        entries = [item for item in manifest.get("features", []) if item["id"].casefold() == feature.casefold()]
        if len(entries) != 1:
            raise WorkspaceError(f"Unknown or ambiguous feature '{feature}' in {manifest['id']}")
        return entries[0]

    def validate(self) -> list[Finding]:
        findings: list[Finding] = []
        try:
            index = self.json("public/index.json")
            modules = self.modules()
            providers = self.operations()
        except (WorkspaceError, KeyError, TypeError) as ex:
            return [Finding("error", str(ex))]

        ids = [item.get("id") for item in index]
        if len(ids) != len(set(ids)):
            findings.append(Finding("error", "public/index.json contains duplicate module IDs"))

        provider_counts: dict[str, int] = {}
        for manifest in modules.values():
            for operation in manifest.get("handles", []) + manifest.get("publishes", []):
                provider_counts[operation] = provider_counts.get(operation, 0) + 1
        for operation, count in provider_counts.items():
            if count != 1:
                findings.append(Finding("error", f"{operation} has {count} providers; expected exactly one"))

        for item in index:
            manifest = modules.get(item.get("id"), {})
            actual_provides = sorted(set(manifest.get("handles", []) + manifest.get("publishes", [])))
            if sorted(item.get("provides", [])) != actual_provides:
                findings.append(Finding("error", f"{item.get('id')}: index provides do not match its manifest"))

        try:
            release = self.json("public/release.json")
            release_modules = {item["id"]: item for item in release.get("modules", [])}
            if set(release_modules) != set(modules):
                findings.append(Finding("error", "public/release.json module set does not match public/index.json"))
            for module_id, manifest in modules.items():
                entry = release_modules.get(module_id)
                if entry and (entry.get("version") != manifest.get("version") or
                              entry.get("required", True) != manifest.get("required", True)):
                    findings.append(Finding("error", f"{module_id}: release inventory disagrees with module manifest"))
        except (WorkspaceError, KeyError, TypeError) as ex:
            findings.append(Finding("error", f"invalid release inventory: {ex}"))

        for module_id, manifest in modules.items():
            seen = set()
            entries = manifest.get("features", [])
            if not isinstance(entries, list):
                findings.append(Finding("error", f"{module_id}: invalid features"))
                entries = []
            for entry in entries:
                name = entry.get("id") if isinstance(entry, dict) else None
                if not isinstance(name, str) or not name or name.casefold() in seen:
                    findings.append(Finding("error", f"{module_id}: invalid or duplicate feature ID"))
                    continue
                seen.add(name.casefold())
                for kind in ("handles", "requires", "publishes", "subscribes"):
                    keys = entry.get(kind)
                    if not isinstance(keys, list) or any(key not in manifest.get(kind, []) for key in keys):
                        findings.append(Finding("error", f"{module_id}/{name}: inconsistent {kind}"))
            if manifest.get("id") != module_id:
                findings.append(Finding("error", f"{module_id}: module manifest ID does not match index"))
            dependencies_path = self.path(str(self.manifests / module_id / "dependencies.json"))
            try:
                dependencies = json.loads(dependencies_path.read_text(encoding="utf-8-sig"))
            except (OSError, json.JSONDecodeError) as ex:
                findings.append(Finding("error", f"{module_id}: invalid dependencies.json ({ex})"))
                continue
            declared = {(item.get("operation"), item.get("provider")) for item in dependencies}
            expected: set[tuple[str, str]] = set()
            for kind in ("requires", "subscribes"):
                for operation in manifest.get(kind, []):
                    if operation not in providers:
                        findings.append(Finding("error", f"{module_id}: unresolved {kind} {operation}"))
                        continue
                    provider, provided_as = providers[operation]
                    if provided_as != ("handles" if kind == "requires" else "publishes"):
                        findings.append(Finding("error", f"{module_id}: wrong provider kind for {operation}"))
                    expected.add((operation, provider))
            if declared != expected:
                findings.append(Finding("error", f"{module_id}: dependencies.json does not match module registrations"))

            for operation in manifest.get("handles", []) + manifest.get("publishes", []):
                name, separator, version = operation.rpartition("@")
                if not name or not separator or not version.isdecimal() or any(c in name for c in "/\\:"):
                    findings.append(Finding("error", f"{module_id}: invalid operation key {operation}"))
                    continue
                path = self.manifests / "contracts" / name / f"v{version}.json"
                if not path.is_file():
                    findings.append(Finding("error", f"{module_id}: missing schema for {operation}"))
                    continue
                try:
                    schema = json.loads(path.read_text(encoding="utf-8-sig"))
                    if schema.get("key") != operation:
                        findings.append(Finding("error", f"{module_id}: schema key mismatch for {operation}"))
                except (OSError, json.JSONDecodeError) as ex:
                    findings.append(Finding("error", f"{module_id}: invalid schema for {operation} ({ex})"))

        if findings:
            return findings

        # Synchronous request cycles are deadlock risks. Event edges are deliberately excluded.
        request_edges = [(source, target) for source, target, _, kind in self.graph() if kind == "request"]
        adjacency: dict[str, list[str]] = {module_id: [] for module_id in modules}
        for source, target in request_edges:
            adjacency[source].append(target)
        visiting: set[str] = set()
        visited: set[str] = set()

        def visit(node: str, path: list[str]) -> None:
            if node in visiting:
                cycle = path[path.index(node):] + [node]
                findings.append(Finding("error", "request dependency cycle: " + " -> ".join(cycle)))
                return
            if node in visited:
                return
            visiting.add(node)
            for target in adjacency.get(node, []):
                visit(target, path + [target])
            visiting.remove(node)
            visited.add(node)

        for module_id in modules:
            visit(module_id, [module_id])

        if not findings:
            findings.append(Finding("ok", f"Validated {len(modules)} modules and {len(providers)} provided operations"))
        return findings

    def dependency_closure(self, roots: list[str]) -> set[str]:
        modules = self.modules()
        providers = self.operations()
        closure: set[str] = set()
        pending = [self.resolve_module(root, modules) for root in roots]
        while pending:
            current = pending.pop()
            if current in closure:
                continue
            closure.add(current)
            manifest = modules[current]
            for operation in manifest.get("requires", []):
                provider = providers.get(operation)
                if provider:
                    pending.append(provider[0])
        return closure

    def source_module_dir(self, module_id: str) -> str:
        short = module_id.rsplit(".", 1)[-1]
        normalize = lambda value: "".join(character.casefold() for character in value if character.isalnum())
        root = self.modules_dir
        if root.is_dir():
            matches = [path.name for path in root.iterdir() if path.is_dir() and normalize(path.name) == normalize(short)]
            if len(matches) == 1:
                return matches[0]
        return short[:1].upper() + short[1:]

    def consumers(self, operation: str) -> list[str]:
        modules = self.modules()
        key = self.resolve_operation(operation)
        return sorted(module_id for module_id, manifest in modules.items()
                      if key in manifest.get("requires", []) or key in manifest.get("subscribes", []))

    def resolve_operation(self, name: str) -> str:
        available = self.operations()
        if name in available:
            return name
        matches = [key for key in available if key == name or key.rsplit("@", 1)[0] == name]
        if len(matches) == 1:
            return matches[0]
        if not matches:
            raise WorkspaceError(f"Unknown operation '{name}'.")
        raise WorkspaceError(f"Operation '{name}' has versions: {', '.join(matches)}. Specify one explicitly.")
