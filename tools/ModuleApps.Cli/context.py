"""Generate bounded, auditable context packs for a module or feature."""

from __future__ import annotations

import json
from pathlib import Path

from workspace import Workspace, WorkspaceError


SOURCE_SUFFIXES = {".cs", ".csproj", ".md", ".json", ".py", ".ts", ".html", ".css", ".targets", ".props"}


class ContextGenerator:
    def __init__(self, workspace: Workspace):
        self.workspace = workspace

    @staticmethod
    def _target(module_name: str, feature: str | None) -> tuple[str, str | None]:
        if "/" in module_name:
            if feature is not None:
                raise WorkspaceError("Specify the feature only once")
            module_name, feature = module_name.split("/", 1)
            if not feature:
                raise WorkspaceError("Missing feature ID")
        return module_name, feature

    def build(self, module_name: str, feature: str | None = None) -> tuple[str, list[str]]:
        module_name, feature = self._target(module_name, feature)
        modules = self.workspace.modules()
        module_id = self.workspace.resolve_module(module_name, modules)
        manifest = modules[module_id]
        selected: dict[str, str] = {}
        focused = self.workspace.select_feature(manifest, feature) if feature and manifest.get("features") else None
        public = self.workspace.manifests.relative_to(self.workspace.root).as_posix()
        modules_path = self.workspace.modules_dir.relative_to(self.workspace.root).as_posix()

        def add(relative: str, heading: str | None = None) -> None:
            path = (self.workspace.root / relative).resolve()
            try:
                path.relative_to(self.workspace.root)
            except ValueError as ex:
                raise WorkspaceError("Context path escapes the repository") from ex
            if any(part in {"bin", "obj", "node_modules"} or part.startswith(".test-")
                   for part in path.relative_to(self.workspace.root).parts):
                return
            if not path.is_file() or path.suffix.casefold() not in SOURCE_SUFFIXES:
                return
            try:
                content = path.read_text(encoding="utf-8-sig")
            except UnicodeDecodeError:
                return
            label = path.relative_to(self.workspace.root).as_posix()
            selected[label] = f"## {heading or label}\n\n```{path.suffix.lstrip('.')}\n{content.rstrip()}\n```"

        if focused:
            selected[f"{public}/{module_id}/module.json"] = (
                f"## {module_id} feature manifest\n\n```json\n{json.dumps(focused, indent=2)}\n```")
            manifest = dict(focused, version=manifest["version"])
        else:
            add(f"{public}/{module_id}/CONTEXT.md", f"{module_id} public context")
            add(f"{public}/{module_id}/API.md", f"{module_id} public API")
            add(f"{public}/{module_id}/module.json", f"{module_id} module manifest")
            add(f"{public}/{module_id}/dependencies.json", f"{module_id} dependencies")
        module_dir = self.workspace.source_module_dir(module_id)
        for registration in sorted((self.workspace.modules_dir / module_dir).glob("*Module.cs")):
            add(registration.relative_to(self.workspace.root).as_posix(), f"{module_id} registration")
        add(f"{modules_path}/{module_dir}/{module_dir}.csproj", f"{module_id} project dependencies")
        add(f"{modules_path}/Directory.Build.targets", "Module project boundary rules")

        operation_keys = set(manifest.get("handles", [])) | set(manifest.get("requires", []))
        operation_keys |= set(manifest.get("publishes", [])) | set(manifest.get("subscribes", []))
        providers = self.workspace.operations()
        for operation in sorted(operation_keys):
            contract_name, version = operation.rsplit("@", 1)
            add(f"{public}/contracts/{contract_name}/v{version}.json", f"Contract {operation}")
            owner = providers.get(operation, (None, None))[0]
            if owner and owner != module_id:
                add(f"{public}/{owner}/CONTEXT.md", f"Provider {owner}")

        module_root = self.workspace.modules_dir / module_dir
        if feature:
            feature_root = self._find_feature(module_root, feature)
            if feature_root is None or not feature_root.resolve().is_relative_to(module_root.resolve()):
                raise WorkspaceError(f"Feature '{feature}' was not found in {module_id}")
            for path in sorted(feature_root.rglob("*")):
                if path.is_file():
                    add(path.relative_to(self.workspace.root).as_posix())
            # Include focused tests that refer to the feature or one of its types.
            terms = {feature.casefold(), feature.replace("-", "").casefold()}
            generic_names = {"handler", "query", "command", "request", "response", "model", "service"}
            terms.update(path.stem.casefold() for path in feature_root.glob("*.cs")
                         if path.stem.casefold() not in generic_names)
            for base in (self.workspace.tests, module_root / "Tests", module_root / "tests"):
                if not base.exists():
                    continue
                for path in base.rglob("*"):
                    if path.is_file() and path.suffix in {".cs", ".py"}:
                        if path.name.startswith("CliTests"):
                            continue
                        try:
                            text = path.read_text(encoding="utf-8-sig")
                        except UnicodeDecodeError:
                            continue
                        if any(term in text.casefold() for term in terms):
                            add(path.relative_to(self.workspace.root).as_posix())
        else:
            for path in sorted(module_root.rglob("*")):
                if path.is_file() and path.suffix in SOURCE_SUFFIXES:
                    # Keep generated bundles and package managers out of LLM context.
                    if "node_modules" not in path.parts and path.name not in {"package-lock.json"}:
                        add(path.relative_to(self.workspace.root).as_posix())

        sources = sorted(selected)
        header = [
            f"# Focused context for {module_id}",
            "",
            f"Module version: {manifest.get('version', 'unknown')}",
            f"Feature: {feature or 'whole module'}",
            "",
            "Generated from public manifests, versioned schemas, implementation and focused tests.",
            "The estimated token count is a character-count heuristic and is not an LLM tokenizer measurement.",
            "",
            "## Included files",
            "",
        ]
        header.extend(f"- `{path}`" for path in sources)
        body = "\n".join(header) + "\n\n" + "\n\n".join(selected[path] for path in sources) + "\n"
        return body, sources

    @staticmethod
    def _find_feature(module_root: Path, feature: str) -> Path | None:
        if feature in {".", ".."} or any(char in feature for char in "/\\:"):
            raise WorkspaceError("Feature must be a directory name inside the selected module")
        matches = [path for path in (module_root / "Features").glob("*")
                   if path.is_dir() and path.name.casefold() == feature.casefold()]
        if matches:
            return matches[0]
        # Some modules keep features directly below the module root.
        matches = [path for path in module_root.rglob("*") if path.is_dir() and path.name.casefold() == feature.casefold()]
        return matches[0] if len(matches) == 1 else None

    def benchmark(self, module_name: str, feature: str | None = None) -> dict[str, int | str]:
        module_name, feature = self._target(module_name, feature)
        focused, focused_paths = self.build(module_name, feature)
        # Deterministic source baseline. It measures files/bytes, never model latency or quality.
        baseline_paths = {
            path for directory in (self.workspace.modules_dir, self.workspace.contracts, self.workspace.manifests, self.workspace.tests)
            for path in directory.rglob("*") if path.resolve().is_relative_to(self.workspace.root)
            if path.is_file() and path.suffix in SOURCE_SUFFIXES
            and not any(part in {"node_modules", "bin", "obj"} or part.startswith(".test-") for part in path.parts)
        }
        baseline = sum(path.stat().st_size for path in baseline_paths)
        focused_bytes = len(focused.encode("utf-8"))
        focused_chars = len(focused)
        baseline_chars = sum(len(path.read_text(encoding="utf-8-sig", errors="replace")) for path in baseline_paths)
        return {
            "module": self.workspace.resolve_module(module_name, self.workspace.modules()),
            "feature": feature or "whole module",
            "baseline_files": len(baseline_paths),
            "baseline_bytes": baseline,
            "baseline_chars": baseline_chars,
            "baseline_estimated_tokens_chars_div_4": baseline_chars // 4,
            "context_files": len(focused_paths),
            "context_bytes": focused_bytes,
            "context_chars": focused_chars,
            "context_estimated_tokens_chars_div_4": focused_chars // 4,
            "context_share_percent": round(100 * focused_chars / baseline_chars, 2) if baseline_chars else 0,
        }
