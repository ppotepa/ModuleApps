"""Small read-only MCP stdio endpoint using the JSON-RPC line transport."""

from __future__ import annotations

import json
import sys
from typing import Any

from context import ContextGenerator
from moduleapps import render_graph, render_impact, render_inspect
from workspace import Workspace, WorkspaceError


TOOLS = [
    {"name": "module_list", "description": "List modules and versions.", "inputSchema": {"type": "object", "properties": {}, "additionalProperties": False}},
    {"name": "module_inspect", "description": "Read a module or Module/Feature manifest and its operations.", "inputSchema": {"type": "object", "properties": {"module": {"type": "string"}}, "required": ["module"], "additionalProperties": False}},
    {"name": "module_graph", "description": "Return the module or feature graph as Mermaid.", "inputSchema": {"type": "object", "properties": {"features": {"type": "boolean"}}, "additionalProperties": False}},
    {"name": "module_impact", "description": "Find direct and transitive consumers of a versioned operation.", "inputSchema": {"type": "object", "properties": {"operation": {"type": "string"}}, "required": ["operation"], "additionalProperties": False}},
    {"name": "module_context", "description": "Generate a bounded context pack for a module or feature.", "inputSchema": {"type": "object", "properties": {"module": {"type": "string"}, "feature": {"type": "string"}}, "required": ["module"], "additionalProperties": False}},
    {"name": "module_validate", "description": "Check manifests, schemas, dependencies and request cycles.", "inputSchema": {"type": "object", "properties": {}, "additionalProperties": False}},
]


def call_tool(workspace: Workspace, name: str, arguments: dict[str, Any]) -> str:
    if name == "module_list":
        return "\n".join(f"{module_id} {manifest.get('version')}"
                         for module_id, manifest in workspace.modules().items())
    if name == "module_inspect":
        return render_inspect(workspace, arguments["module"])
    if name == "module_graph":
        return render_graph(workspace, "mermaid", arguments.get("features", False))
    if name == "module_impact":
        return render_impact(workspace, arguments["operation"])
    if name == "module_context":
        content, paths = ContextGenerator(workspace).build(arguments["module"], arguments.get("feature"))
        return f"Included {len(paths)} files. Estimated characters: {len(content)}.\n\n{content}"
    if name == "module_validate":
        return "\n".join(f"{item.severity.upper()}: {item.message}" for item in workspace.validate())
    raise WorkspaceError(f"Unknown MCP tool '{name}'")


def serve(workspace: Workspace) -> int:
    """Read and write one JSON-RPC message per stdin/stdout line."""
    for line in sys.stdin:
        message: dict[str, Any] = {}
        try:
            message = json.loads(line)
            method = message.get("method")
            request_id = message.get("id")
            params = message.get("params") or {}
            if method == "notifications/initialized" or method == "notifications/cancelled":
                continue
            if method == "initialize":
                result = {
                    "protocolVersion": params.get("protocolVersion", "2025-03-26"),
                    "capabilities": {"tools": {"listChanged": False}},
                    "serverInfo": {"name": "moduleapps", "version": "0.1.0"},
                }
            elif method == "ping":
                result = {}
            elif method == "tools/list":
                result = {"tools": TOOLS}
            elif method == "tools/call":
                tool_name = params.get("name", "")
                tool_result = call_tool(workspace, tool_name, params.get("arguments") or {})
                failed = tool_name == "module_validate" and any(
                    finding.severity == "error" for finding in workspace.validate())
                result = {"content": [{"type": "text", "text": tool_result}], "isError": failed}
            else:
                if request_id is None:
                    continue
                response = {"jsonrpc": "2.0", "id": request_id,
                            "error": {"code": -32601, "message": f"Method not found: {method}"}}
                sys.stdout.write(json.dumps(response) + "\n")
                sys.stdout.flush()
                continue
            if request_id is not None:
                response = {"jsonrpc": "2.0", "id": request_id, "result": result}
                sys.stdout.write(json.dumps(response) + "\n")
                sys.stdout.flush()
        except Exception as ex:
            request_id = message.get("id") if isinstance(message, dict) else None
            if request_id is not None:
                response = {"jsonrpc": "2.0", "id": request_id,
                            "error": {"code": -32603, "message": str(ex)}}
                sys.stdout.write(json.dumps(response) + "\n")
                sys.stdout.flush()
    return 0
