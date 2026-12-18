"""Create a minimal, buildable module project from the workspace template."""

from __future__ import annotations

import os
import re
from pathlib import Path

from workspace import Workspace, WorkspaceError


class Scaffolder:
    def __init__(self, workspace: Workspace):
        self.workspace = workspace

    def create_module(self, name: str, module_id: str | None = None) -> Path:
        if not re.fullmatch(r"[A-Z][A-Za-z0-9]*", name):
            raise WorkspaceError("Module name must be PascalCase and contain only letters and digits.")
        module_id = module_id or ("sample." + name.casefold())
        if not re.fullmatch(r"[a-z][a-z0-9.-]*", module_id):
            raise WorkspaceError("Module ID must start with a lowercase letter and use lowercase letters, digits, dots or hyphens.")
        target = self.workspace.modules_dir / name
        if target.exists():
            raise WorkspaceError(f"Target already exists: {target.relative_to(self.workspace.root)}")
        index_path = self.workspace.manifests / "index.json"
        if index_path.is_file():
            try:
                import json
                existing = {entry.get("id") for entry in json.loads(index_path.read_text(encoding="utf-8-sig"))}
            except (OSError, ValueError) as ex:
                raise WorkspaceError(f"Cannot check module ID against public/index.json: {ex}") from ex
            if module_id in existing:
                raise WorkspaceError(f"Module ID already exists: {module_id}")

        template_root = Path(__file__).resolve().parent / "templates" / "ModuleApp"
        cs_template = (template_root / "Module.cs.template").read_text(encoding="utf-8")
        project_template = (template_root / "Module.csproj.template").read_text(encoding="utf-8")
        cs = cs_template.replace("{{MODULE_NAME}}", name).replace("{{MODULE_ID}}", module_id)
        project = project_template.replace("{{MODULE_NAME}}", name)
        sdk = self.workspace.config.get("sdkProject")
        if sdk:
            from xml.sax.saxutils import quoteattr
            relative = Path(os.path.relpath(self.workspace.root / sdk, target)).as_posix()
            project = project.replace('<PackageReference Include="ModuleApps.SDK" Version="0.4.0" />',
                                      f'<ProjectReference Include={quoteattr(relative)} />')
        target.mkdir(parents=True)
        (target / f"{name}Module.cs").write_text(cs, encoding="utf-8")
        (target / f"{name}.csproj").write_text(project, encoding="utf-8")
        (target / "CONTEXT.md").write_text(
            f"# {module_id}\n\n"
            "Describe the module's ownership, operations, persistence and health checks here.\n\n"
            "Keep implementation details local. Add versioned Contracts packages only for messages this module owns or consumes.\n",
            encoding="utf-8",
        )
        return target
