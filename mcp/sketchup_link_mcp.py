#!/usr/bin/env python3
"""
Local stdio MCP server for SketchupLink.

Talks directly to:
  - SketchUp 2023 Ruby Command Bridge (TCP JSON-lines at 127.0.0.1:43125)
  - SketchupLink.Client HTTP API      (REST JSON at http://127.0.0.1:43126)

Zero external dependencies (Python 3.10+ stdlib only). Keeps a reusable bridge
session token in memory for sub-50ms tool execution and auto-reopens the session
if SketchUp restarts or expires the token.
"""

from __future__ import annotations

import json
import os
import socket
import sys
import urllib.error
import urllib.request
from typing import Any

BRIDGE_HOST = os.environ.get("SKETCHUPLINK_BRIDGE_HOST", "127.0.0.1")
BRIDGE_PORT = int(os.environ.get("SKETCHUPLINK_BRIDGE_PORT", "43125"))
API_BASE_URL = os.environ.get("SKETCHUPLINK_API_URL", "http://127.0.0.1:43126").rstrip("/")
SOCKET_TIMEOUT_SEC = float(os.environ.get("SKETCHUPLINK_TIMEOUT_SEC", "10.0"))

SERVER_INFO = {
    "name": "sketchup-link",
    "version": "1.0.0",
}

SERVER_INSTRUCTIONS = (
    "Fast direct interface to SketchUp 2023 (Ruby Bridge 127.0.0.1:43125) and "
    "SketchupLink.Client (127.0.0.1:43126). "
    "Prefer passing target='selected' (or omitting target) when acting on the currently selected "
    "panel/container in SketchUp, or pass the panel/container name or exact ID. "
    "Always use whole integer millimeters for panel dimensions and coordinates "
    "(edge-banding thickness like 0.4 mm is the only fractional exception). "
    "Face numbers: 1=Ш1(-Y), 2=Ш2(+Y), 3=В1(-X), 4=В2(+X), 5=Верх(+Z), 6=Низ(-Z)."
)


class BridgeError(RuntimeError):
    """Raised when the SketchUp Ruby bridge or Client API returns an error."""


class SketchupBridgeClient:
    """Maintains a reusable session_token for SketchUp's TCP JSON-line bridge."""

    def __init__(self, host: str, port: int, timeout: float) -> None:
        self.host = host
        self.port = port
        self.timeout = timeout
        self._token: str | None = None

    def _raw_send(self, payload: dict[str, Any]) -> dict[str, Any]:
        encoded = (json.dumps(payload, ensure_ascii=False, separators=(",", ":")) + "\n").encode("utf-8")
        try:
            with socket.create_connection((self.host, self.port), timeout=self.timeout) as sock:
                sock.settimeout(self.timeout)
                sock.sendall(encoded)
                chunks: list[bytes] = []
                while True:
                    data = sock.recv(65536)
                    if not data:
                        break
                    nl = data.find(b"\n")
                    if nl != -1:
                        chunks.append(data[:nl])
                        break
                    chunks.append(data)
        except OSError as exc:
            raise BridgeError(
                f"SketchUp bridge unavailable at {self.host}:{self.port} ({exc}). "
                "Start SketchUp 2023 with the command bridge enabled."
            ) from exc

        raw_line = b"".join(chunks).decode("utf-8", errors="replace").strip()
        if not raw_line:
            raise BridgeError(f"Empty response from SketchUp bridge for command '{payload.get('command')}'.")

        try:
            resp = json.loads(raw_line)
        except json.JSONDecodeError as exc:
            raise BridgeError(f"Invalid JSON from SketchUp bridge: {raw_line[:200]}") from exc

        if not isinstance(resp, dict):
            raise BridgeError("Unexpected non-object response from SketchUp bridge.")
        return resp

    def _ensure_token(self) -> str:
        if self._token:
            return self._token
        resp = self._raw_send({"command": "open_session"})
        if not resp.get("ok") or not resp.get("session_token"):
            raise BridgeError(f"Failed to open bridge session: {resp.get('error', resp)}")
        self._token = str(resp["session_token"])
        return self._token

    def call(self, command: str, **params: Any) -> dict[str, Any]:
        """Executes a bridge command using a cached session token, auto-retrying once if expired."""
        for attempt in range(2):
            token = self._ensure_token()
            payload: dict[str, Any] = {"command": command, "session_token": token}
            for k, v in params.items():
                payload[k] = v
            resp = self._raw_send(payload)
            if resp.get("ok"):
                return resp

            err = str(resp.get("error") or "Unknown bridge error")
            if attempt == 0 and "session" in err.lower():
                self._token = None
                continue
            raise BridgeError(f"Bridge error ({command}): {err}")

        raise BridgeError(f"Bridge command '{command}' failed after session retry.")

    def is_listening(self) -> bool:
        try:
            with socket.create_connection((self.host, self.port), timeout=0.6):
                return True
        except OSError:
            return False

    def close(self) -> None:
        if not self._token:
            return
        token = self._token
        self._token = None
        try:
            self._raw_send({"command": "close_session", "session_token": token})
        except Exception:
            pass


NO_PROXY_OPENER = urllib.request.build_opener(urllib.request.ProxyHandler({}))


def api_request(method: str, path: str, body: Any = None, timeout: float = 5.0) -> Any:
    url = f"{API_BASE_URL}{path}"
    data = None
    headers = {"Accept": "application/json"}
    if body is not None:
        data = json.dumps(body, ensure_ascii=False).encode("utf-8")
        headers["Content-Type"] = "application/json; charset=utf-8"

    req = urllib.request.Request(url, data=data, headers=headers, method=method)
    try:
        with NO_PROXY_OPENER.open(req, timeout=timeout) as resp:
            raw = resp.read().decode("utf-8", errors="replace").strip()
            return json.loads(raw) if raw else None
    except urllib.error.HTTPError as exc:
        detail = exc.read().decode("utf-8", errors="replace").strip()
        raise BridgeError(f"Client API {method} {path} returned HTTP {exc.code}: {detail[:400]}") from exc
    except OSError as exc:
        raise BridgeError(
            f"SketchupLink.Client API unavailable at {API_BASE_URL} ({exc}). "
            "Start SketchupLink.Client first."
        ) from exc


def api_is_listening() -> bool:
    try:
        with socket.create_connection(("127.0.0.1", int(API_BASE_URL.rsplit(":", 1)[-1].split("/")[0])), timeout=0.6):
            return True
    except Exception:
        return False


def ensure_int_mm(value: Any, field: str) -> int:
    if isinstance(value, bool) or not isinstance(value, (int, float)):
        raise BridgeError(f"{field} must be a whole integer in mm.")
    rounded = int(round(value))
    if abs(value - rounded) > 1e-9:
        raise BridgeError(f"{field} must be a whole integer in mm (got {value}).")
    return rounded


def compact_object(obj: dict[str, Any]) -> dict[str, Any]:
    """Produces a compact, high-signal summary of a Panel or PanelContainer."""
    obj_type = obj.get("object_type")
    if obj_type == "Panel":
        edges: dict[str, Any] = {}
        for face in obj.get("faces") or []:
            if face.get("edge_mm") is not None:
                code = face.get("code") or str(face.get("number"))
                edges[f"{face.get('number')}:{code}"] = face["edge_mm"]
        out: dict[str, Any] = {
            "id": obj.get("id"),
            "type": "Panel",
            "name": obj.get("name"),
            "size_mm": [obj.get("width_mm"), obj.get("height_mm"), obj.get("thickness_mm")],
            "pos_mm": [
                round(float(obj.get("x_mm", 0)), 3),
                round(float(obj.get("y_mm", 0)), 3),
                round(float(obj.get("z_mm", 0)), 3),
            ],
            "container_id": obj.get("container_id"),
        }
        if edges:
            out["edges_mm"] = edges
        return out

    if obj_type == "PanelContainer":
        out = {
            "id": obj.get("id"),
            "type": "PanelContainer",
            "name": obj.get("name"),
            "color": obj.get("color"),
            "project_id": obj.get("project_id"),
            "container_id": obj.get("container_id"),
            "panel_count": len(obj.get("panel_ids") or []),
            "child_container_count": len(obj.get("container_ids") or []),
        }
        if obj.get("panels"):
            out["panels"] = [compact_object(p) for p in obj["panels"]]
        return out

    return obj


def build_faces_payload(edges: dict[str, Any]) -> list[dict[str, Any]]:
    """Converts {'1': 2, '2': 0.4, '3': null} into Ruby bridge faces update array."""
    faces: list[dict[str, Any]] = []
    for key, val in edges.items():
        try:
            num = int(str(key).strip())
        except ValueError as exc:
            raise BridgeError(f"Invalid face number '{key}'. Expected 1..6.") from exc
        if num < 1 or num > 6:
            raise BridgeError(f"Face number must be 1..6 (got {num}).")
        if val is not None and (isinstance(val, bool) or not isinstance(val, (int, float)) or val <= 0):
            raise BridgeError(f"Edge thickness for face {num} must be a positive number or null.")
        faces.append({"number": num, "edge_mm": val})
    return faces


class SketchupLinkMcp:
    def __init__(self) -> None:
        self.bridge = SketchupBridgeClient(BRIDGE_HOST, BRIDGE_PORT, SOCKET_TIMEOUT_SEC)

    def resolve_project(self, selector: str) -> dict[str, str]:
        if not selector or not selector.strip():
            raise BridgeError("project (name or ID) is required.")
        sel = selector.strip()
        items = (api_request("GET", "/api/projects") or {}).get("items") or []

        for item in items:
            if item.get("id") == sel:
                return {"id": item["id"], "name": item["name"]}

        exact = [item for item in items if item.get("name") == sel]
        if len(exact) == 1:
            return {"id": exact[0]["id"], "name": exact[0]["name"]}
        if len(exact) > 1:
            ids = ", ".join(item["id"] for item in exact)
            raise BridgeError(f"Multiple projects named '{sel}' ({ids}). Pass the exact project ID.")

        ci = [item for item in items if (item.get("name") or "").lower() == sel.lower()]
        if len(ci) == 1:
            return {"id": ci[0]["id"], "name": ci[0]["name"]}

        avail = ", ".join(f"{item['name']} ({item['id']})" for item in items)
        raise BridgeError(f"Project '{sel}' not found. Available: {avail or 'none'}.")

    def get_current_selection_id(self) -> str | None:
        try:
            sel = api_request("GET", "/api/sketchup/selection", timeout=2.0)
            if isinstance(sel, dict) and sel.get("object_id"):
                return str(sel["object_id"])
        except Exception:
            pass
        return None

    def resolve_target_id(
        self,
        target: str | None,
        *,
        expected_type: str | None = None,
        allow_sub_id: bool = False,
    ) -> str:
        """
        Resolves target (omitted / 'selected' / ID / object name) to a concrete SketchUp object ID.
        """
        raw = (target or "").strip()

        if not raw or raw.lower() == "selected":
            selected_id = self.get_current_selection_id()
            if selected_id:
                if not allow_sub_id and ":face:" in selected_id:
                    selected_id = selected_id.split(":face:", 1)[0]
                if expected_type == "Panel" and selected_id.startswith("panel-container-"):
                    # If container is selected and caller asked for a panel, fall through to check single panel.
                    pass
                else:
                    return selected_id

            objects = self.bridge.call("list_objects").get("objects") or []
            candidates = (
                [o for o in objects if o.get("object_type") == expected_type]
                if expected_type
                else objects
            )
            if len(candidates) == 1:
                return str(candidates[0]["id"])
            if not candidates:
                raise BridgeError("No matching objects are loaded in SketchUp.")
            summary = ", ".join(f"{o.get('name')} ({o.get('id')})" for o in candidates[:10])
            raise BridgeError(
                f"Nothing selected in SketchUp and {len(candidates)} objects exist: {summary}. "
                "Specify target by name or ID."
            )

        if raw.startswith("panel-") or (allow_sub_id and (":face:" in raw or raw.startswith(("drilling-", "cutout-")))):
            return raw

        objects = self.bridge.call("list_objects").get("objects") or []
        pool = [o for o in objects if o.get("object_type") == expected_type] if expected_type else objects

        # 1. Exact ID match (covers any non-standard ID)
        for o in pool:
            if o.get("id") == raw:
                return str(o["id"])

        # 2. Exact case-insensitive name match
        exact = [o for o in pool if (o.get("name") or "").strip().lower() == raw.lower()]
        if len(exact) == 1:
            return str(exact[0]["id"])
        if len(exact) > 1:
            ids = ", ".join(f"{o.get('name')} ({o.get('id')})" for o in exact)
            raise BridgeError(f"Ambiguous target '{raw}': {ids}. Pass exact ID.")

        # 3. Unique substring match on name
        partial = [o for o in pool if raw.lower() in (o.get("name") or "").lower()]
        if len(partial) == 1:
            return str(partial[0]["id"])
        if len(partial) > 1:
            ids = ", ".join(f"{o.get('name')} ({o.get('id')})" for o in partial)
            raise BridgeError(f"Multiple matches for '{raw}': {ids}. Pass exact ID.")

        avail = ", ".join(f"{o.get('name')} ({o.get('id')})" for o in pool[:10])
        raise BridgeError(f"Object '{raw}' not found in SketchUp. Loaded: {avail or 'none'}.")

    def _load_project_by_id(self, project_id: str) -> dict[str, Any]:
        proj = api_request("GET", f"/api/projects/{project_id}")
        payload = {
            "id": proj["id"],
            "name": proj["name"],
            "panel_containers": proj.get("panel_containers") or [],
            "drillings": proj.get("drillings") or [],
            "cutouts": proj.get("cutouts") or [],
        }
        return self.bridge.call("load_project", project=payload)

    # ---- Tool implementations ------------------------------------------------

    def tool_get_context(self, args: dict[str, Any]) -> dict[str, Any]:
        verbose = bool(args.get("verbose", False))
        bridge_up = False
        api_up = False
        objects: list[dict[str, Any]] = []
        projects: list[dict[str, Any]] = []
        selected_id: str | None = None
        selected_project_id: str | None = None

        try:
            raw_objects = self.bridge.call("list_objects").get("objects") or []
            bridge_up = True
            objects = raw_objects if verbose else [compact_object(o) for o in raw_objects]
        except BridgeError:
            bridge_up = False

        try:
            resp = api_request("GET", "/api/projects", timeout=2.0) or {}
            api_up = True
            projects = [
                {
                    "id": p["id"],
                    "name": p["name"],
                    "containers": p.get("container_count", 0),
                    "panels": p.get("panel_count", 0),
                }
                for p in (resp.get("items") or [])
            ]
            try:
                sel = api_request("GET", "/api/sketchup/selection", timeout=1.0) or {}
                selected_id = sel.get("object_id")
                selected_project_id = sel.get("project_id")
            except Exception:
                pass
        except BridgeError:
            api_up = False

        return {
            "bridge_listening": bridge_up,
            "api_listening": api_up,
            "selected_id": selected_id,
            "selected_project_id": selected_project_id,
            "loaded_objects": objects,
            "projects": projects,
        }

    def tool_list_projects(self, _args: dict[str, Any]) -> dict[str, Any]:
        resp = api_request("GET", "/api/projects") or {}
        return {
            "projects": [
                {
                    "id": p["id"],
                    "name": p["name"],
                    "containers": p.get("container_count", 0),
                    "panels": p.get("panel_count", 0),
                }
                for p in (resp.get("items") or [])
            ]
        }

    def tool_create_project(self, args: dict[str, Any]) -> dict[str, Any]:
        name = str(args.get("name") or "").strip()
        if not name:
            raise BridgeError("name is required.")
        proj = api_request("POST", "/api/projects", body={"name": name})
        return {"id": proj["id"], "name": proj["name"]}

    def tool_load_project(self, args: dict[str, Any]) -> dict[str, Any]:
        proj = self.resolve_project(str(args.get("project") or ""))
        resp = self._load_project_by_id(proj["id"])
        containers = resp.get("objects") or []
        return {
            "ok": True,
            "project_id": proj["id"],
            "project_name": proj["name"],
            "containers": [compact_object(c) for c in containers],
        }

    def tool_unload_project(self, args: dict[str, Any]) -> dict[str, Any]:
        proj = self.resolve_project(str(args.get("project") or ""))
        resp = self.bridge.call("unload_project", project_id=proj["id"], project_name=proj["name"])
        return {
            "ok": True,
            "project_id": proj["id"],
            "project_name": proj["name"],
            "container_count": resp.get("container_count"),
            "panel_count": resp.get("panel_count"),
        }

    def tool_add_container(self, args: dict[str, Any]) -> dict[str, Any]:
        proj = self.resolve_project(str(args.get("project") or ""))
        params: dict[str, Any] = {"project_id": proj["id"], "project_name": proj["name"]}
        if args.get("name"):
            params["name"] = str(args["name"]).strip()
        if args.get("parent_id"):
            params["container_id"] = self.resolve_target_id(str(args["parent_id"]), expected_type="PanelContainer")
        resp = self.bridge.call("create_project_panel_container", **params)
        obj = resp["object"]
        return {"ok": True, "container": obj if args.get("verbose") else compact_object(obj)}

    def tool_add_panel(self, args: dict[str, Any]) -> dict[str, Any]:
        w = ensure_int_mm(args.get("width_mm", 600), "width_mm")
        h = ensure_int_mm(args.get("height_mm", 400), "height_mm")
        t = ensure_int_mm(args.get("thickness_mm", 18), "thickness_mm")
        x = ensure_int_mm(args["x_mm"], "x_mm") if args.get("x_mm") is not None else None
        y = ensure_int_mm(args["y_mm"], "y_mm") if args.get("y_mm") is not None else None
        z = ensure_int_mm(args["z_mm"], "z_mm") if args.get("z_mm") is not None else None
        panel_name = str(args["name"]).strip() if args.get("name") else None
        container_name = str(args["container_name"]).strip() if args.get("container_name") else None
        edges = args.get("edges")
        verbose = bool(args.get("verbose", False))

        project_sel = str(args.get("project") or "").strip()
        container_arg = str(args.get("container_id") or "").strip()

        if project_sel:
            proj = self.resolve_project(project_sel)
            target_container_id = container_arg
            created_container = False
            loaded_project = False

            objects = self.bridge.call("list_objects").get("objects") or []

            if not target_container_id:
                loaded_containers = [
                    o for o in objects
                    if o.get("object_type") == "PanelContainer" and o.get("project_id") == proj["id"]
                ]
                if loaded_containers:
                    target_container_id = str(loaded_containers[0]["id"])
                else:
                    db_proj = api_request("GET", f"/api/projects/{proj['id']}") or {}
                    db_containers = db_proj.get("panel_containers") or []
                    if db_containers:
                        self._load_project_by_id(proj["id"])
                        loaded_project = True
                        target_container_id = str(db_containers[0]["id"])
                    else:
                        c_params: dict[str, Any] = {"project_id": proj["id"], "project_name": proj["name"]}
                        if container_name:
                            c_params["name"] = container_name
                        c_resp = self.bridge.call("create_project_panel_container", **c_params)
                        target_container_id = str(c_resp["object"]["id"])
                        created_container = True
            else:
                if not any(o.get("id") == target_container_id for o in objects):
                    # Try resolving by name among loaded containers first
                    by_name = [
                        o for o in objects
                        if o.get("object_type") == "PanelContainer"
                        and (o.get("name") or "").strip().lower() == target_container_id.lower()
                    ]
                    if len(by_name) == 1:
                        target_container_id = str(by_name[0]["id"])
                    else:
                        self._load_project_by_id(proj["id"])
                        loaded_project = True

            before = self.bridge.call("get_object", id=target_container_id)["object"]
            before_ids = set(before.get("panel_ids") or [])

            add_resp = self.bridge.call(
                "add_project_panel",
                project_id=proj["id"],
                container_id=target_container_id,
                width_mm=w,
                height_mm=h,
                thickness_mm=t,
            )
            panels = add_resp["object"].get("panels") or []
            new_panel = next((p for p in reversed(panels) if p.get("id") not in before_ids), panels[-1] if panels else None)

            extra_props: dict[str, Any] = {}
            if x is not None:
                extra_props["x_mm"] = x
            if y is not None:
                extra_props["y_mm"] = y
            if z is not None:
                extra_props["z_mm"] = z
            if panel_name:
                extra_props["name"] = panel_name
            if isinstance(edges, dict) and edges:
                extra_props["faces"] = build_faces_payload(edges)

            if new_panel and extra_props:
                new_panel = self.bridge.call("update_object", id=new_panel["id"], properties=extra_props)["object"]

            return {
                "ok": True,
                "project_id": proj["id"],
                "project_name": proj["name"],
                "container_id": target_container_id,
                "created_container": created_container,
                "loaded_project": loaded_project,
                "panel": new_panel if verbose or not new_panel else compact_object(new_panel),
            }

        # Direct model-root or container-id add_panel
        params: dict[str, Any] = {"width_mm": w, "height_mm": h, "thickness_mm": t}
        if x is not None:
            params["x_mm"] = x
        if y is not None:
            params["y_mm"] = y
        if z is not None:
            params["z_mm"] = z
        if container_arg:
            params["container_id"] = self.resolve_target_id(container_arg, expected_type="PanelContainer")

        panel = self.bridge.call("add_panel", **params)["object"]
        extra_props = {}
        if panel_name:
            extra_props["name"] = panel_name
        if isinstance(edges, dict) and edges:
            extra_props["faces"] = build_faces_payload(edges)
        if extra_props:
            panel = self.bridge.call("update_object", id=panel["id"], properties=extra_props)["object"]

        return {"ok": True, "panel": panel if verbose else compact_object(panel)}

    def tool_update_object(self, args: dict[str, Any]) -> dict[str, Any]:
        has_panel_prop = any(
            args.get(f) is not None
            for f in ("width_mm", "height_mm", "thickness_mm", "x_mm", "y_mm", "z_mm", "edges")
        )
        has_container_prop = args.get("color") is not None
        inferred_type = "Panel" if has_panel_prop and not has_container_prop else ("PanelContainer" if has_container_prop and not has_panel_prop else None)
        target_id = self.resolve_target_id(args.get("target"), expected_type=inferred_type)
        props: dict[str, Any] = {}

        for field in ("width_mm", "height_mm", "thickness_mm", "x_mm", "y_mm", "z_mm"):
            if args.get(field) is not None:
                props[field] = ensure_int_mm(args[field], field)
        if args.get("name") is not None:
            props["name"] = str(args["name"]).strip()
        if args.get("color") is not None:
            props["color"] = str(args["color"]).strip()
        if args.get("edges") is not None:
            if not isinstance(args["edges"], dict):
                raise BridgeError("edges must be an object mapping face numbers ('1'..'6') to thickness in mm or null.")
            props["faces"] = build_faces_payload(args["edges"])

        if not props:
            raise BridgeError("Provide at least one property to update (width_mm, height_mm, thickness_mm, x_mm, y_mm, z_mm, name, color, edges).")

        obj = self.bridge.call("update_object", id=target_id, properties=props)["object"]
        return {"ok": True, "object": obj if args.get("verbose") else compact_object(obj)}

    def tool_rotate_panel(self, args: dict[str, Any]) -> dict[str, Any]:
        target_id = self.resolve_target_id(args.get("target"), expected_type="Panel")
        axis = str(args.get("axis") or "z").strip().lower()
        if axis not in ("x", "y", "z"):
            raise BridgeError("axis must be 'x', 'y', or 'z'.")
        angle = ensure_int_mm(args.get("angle_deg", 90), "angle_deg")
        resp = self.bridge.call("rotate_panel", id=target_id, axis=axis, angle_deg=angle)
        obj = resp["object"]
        return {"ok": True, "panel": obj if args.get("verbose") else compact_object(obj)}

    def tool_move_to_container(self, args: dict[str, Any]) -> dict[str, Any]:
        target_id = self.resolve_target_id(args.get("target"))
        container_arg = args.get("container_id")
        container_id = (
            self.resolve_target_id(str(container_arg), expected_type="PanelContainer")
            if container_arg
            else None
        )
        resp = self.bridge.call("move_to_container", id=target_id, container_id=container_id)
        obj = resp["object"]
        return {"ok": True, "object": obj if args.get("verbose") else compact_object(obj)}

    def tool_copy_container(self, args: dict[str, Any]) -> dict[str, Any]:
        proj = self.resolve_project(str(args.get("project") or ""))
        container_id = self.resolve_target_id(args.get("container"), expected_type="PanelContainer")
        params: dict[str, Any] = {"project_id": proj["id"], "container_id": container_id}
        if args.get("name"):
            params["name"] = str(args["name"]).strip()
        resp = self.bridge.call("copy_project_panel_container", **params)
        obj = resp["object"]
        return {"ok": True, "container": obj if args.get("verbose") else compact_object(obj)}

    def tool_select_object(self, args: dict[str, Any]) -> dict[str, Any]:
        target_id = self.resolve_target_id(args.get("target"), allow_sub_id=True)
        resp = self.bridge.call("select_object", id=target_id)
        return {"ok": True, "selected_id": resp.get("id", target_id)}

    def tool_set_visibility(self, args: dict[str, Any]) -> dict[str, Any]:
        target_id = self.resolve_target_id(args.get("target"))
        params: dict[str, Any] = {"id": target_id}
        if args.get("visible") is not None:
            params["visible"] = bool(args["visible"])
        resp = self.bridge.call("set_object_visibility", **params)
        return {"ok": True, "id": target_id, "visible": resp.get("visible")}

    def tool_delete_object(self, args: dict[str, Any]) -> dict[str, Any]:
        target_id = self.resolve_target_id(args.get("target"))
        resp = self.bridge.call("delete_object", id=target_id)
        return {"ok": True, "deleted_id": target_id, "result": resp.get("result")}

    def tool_batch_bridge_commands(self, args: dict[str, Any]) -> dict[str, Any]:
        commands = args.get("commands")
        if not isinstance(commands, list) or not commands:
            raise BridgeError("commands must be a non-empty array of bridge command objects.")
        verbose = bool(args.get("verbose", False))
        results: list[Any] = []
        for idx, item in enumerate(commands):
            if not isinstance(item, dict) or not item.get("command"):
                raise BridgeError(f"commands[{idx}] must be an object with a 'command' key.")
            cmd = str(item["command"])
            params = {k: v for k, v in item.items() if k not in ("command", "session_token")}
            resp = self.bridge.call(cmd, **params)
            if not verbose and isinstance(resp.get("object"), dict):
                resp = {"ok": True, "command": cmd, "object": compact_object(resp["object"])}
            results.append(resp)
        return {"ok": True, "count": len(results), "responses": results}

    # ---- MCP Registry --------------------------------------------------------

    def tools_schema(self) -> list[dict[str, Any]]:
        return [
            {
                "name": "get_context",
                "description": (
                    "Inspect current SketchUp state in one call: bridge/API status, "
                    "currently selected object ID, loaded containers & panels (compact), "
                    "and all projects in PostgreSQL."
                ),
                "inputSchema": {
                    "type": "object",
                    "properties": {
                        "verbose": {"type": "boolean", "description": "Return raw SketchUp objects instead of compact summaries."}
                    },
                },
            },
            {
                "name": "list_projects",
                "description": "List all projects stored in PostgreSQL (id, name, container count, panel count).",
                "inputSchema": {"type": "object", "properties": {}},
            },
            {
                "name": "create_project",
                "description": "Create a new empty project in PostgreSQL.",
                "inputSchema": {
                    "type": "object",
                    "properties": {"name": {"type": "string", "description": "Project name."}},
                    "required": ["name"],
                },
            },
            {
                "name": "load_project",
                "description": "Load a project (by name or ID) from PostgreSQL into the active SketchUp model.",
                "inputSchema": {
                    "type": "object",
                    "properties": {"project": {"type": "string", "description": "Project name or ID."}},
                    "required": ["project"],
                },
            },
            {
                "name": "unload_project",
                "description": "Remove a project's objects from SketchUp without deleting it from PostgreSQL.",
                "inputSchema": {
                    "type": "object",
                    "properties": {"project": {"type": "string", "description": "Project name or ID."}},
                    "required": ["project"],
                },
            },
            {
                "name": "add_container",
                "description": "Create a new empty PanelContainer in a project (top-level or nested via parent_id).",
                "inputSchema": {
                    "type": "object",
                    "properties": {
                        "project": {"type": "string", "description": "Project name or ID."},
                        "name": {"type": "string", "description": "Optional container name."},
                        "parent_id": {"type": "string", "description": "Optional parent PanelContainer ID or name."},
                        "verbose": {"type": "boolean"},
                    },
                    "required": ["project"],
                },
            },
            {
                "name": "add_panel",
                "description": (
                    "Add a panel (default 600x400x18 mm, whole integer mm) to a project or container. "
                    "When project is given and container_id is omitted, reuses a loaded container, "
                    "loads the project if needed, or creates a container if the project is empty. "
                    "Optionally sets name, container-local coordinates (x_mm, y_mm, z_mm), and edge banding in the same call."
                ),
                "inputSchema": {
                    "type": "object",
                    "properties": {
                        "project": {"type": "string", "description": "Project name or ID (recommended)."},
                        "container_id": {"type": "string", "description": "Optional target PanelContainer ID or name."},
                        "container_name": {"type": "string", "description": "Optional name if a new container is auto-created."},
                        "name": {"type": "string", "description": "Optional panel name (e.g. 'Боковина Л')."},
                        "width_mm": {"type": "integer", "description": "Width in whole mm (default 600)."},
                        "height_mm": {"type": "integer", "description": "Height in whole mm (default 400)."},
                        "thickness_mm": {"type": "integer", "description": "Thickness in whole mm (default 18)."},
                        "x_mm": {"type": "integer", "description": "Optional X position in whole mm."},
                        "y_mm": {"type": "integer", "description": "Optional Y position in whole mm."},
                        "z_mm": {"type": "integer", "description": "Optional Z position in whole mm."},
                        "edges": {
                            "type": "object",
                            "description": "Optional edge banding map by face number '1'..'4' (1=Ш1, 2=Ш2, 3=В1, 4=В2) to mm (e.g. {'1': 2, '2': 0.4}) or null.",
                        },
                        "verbose": {"type": "boolean"},
                    },
                },
            },
            {
                "name": "update_object",
                "description": (
                    "Update a panel (width_mm, height_mm, thickness_mm, x_mm, y_mm, z_mm, name, edges) "
                    "or PanelContainer (name, color). If target is omitted or 'selected', updates the "
                    "currently selected object in SketchUp (or the sole loaded object)."
                ),
                "inputSchema": {
                    "type": "object",
                    "properties": {
                        "target": {"type": "string", "description": "Object ID, name, or 'selected' (default)."},
                        "width_mm": {"type": "integer"},
                        "height_mm": {"type": "integer"},
                        "thickness_mm": {"type": "integer"},
                        "x_mm": {"type": "integer"},
                        "y_mm": {"type": "integer"},
                        "z_mm": {"type": "integer"},
                        "name": {"type": "string"},
                        "color": {"type": "string", "description": "Hex color for PanelContainer, e.g. '#D99B52'."},
                        "edges": {
                            "type": "object",
                            "description": "Edge banding map by face number '1'..'4' (1=Ш1, 2=Ш2, 3=В1, 4=В2) to mm (e.g. {'1': 2}) or null to remove.",
                        },
                        "verbose": {"type": "boolean"},
                    },
                },
            },
            {
                "name": "rotate_panel",
                "description": "Rotate a panel in place around its center along parent container axis x, y, or z.",
                "inputSchema": {
                    "type": "object",
                    "properties": {
                        "target": {"type": "string", "description": "Panel ID, name, or 'selected' (default)."},
                        "axis": {"type": "string", "enum": ["x", "y", "z"], "description": "Rotation axis (default 'z')."},
                        "angle_deg": {"type": "integer", "description": "Rotation angle in degrees (default 90)."},
                        "verbose": {"type": "boolean"},
                    },
                    "required": ["axis"],
                },
            },
            {
                "name": "move_to_container",
                "description": "Move a panel or PanelContainer into another PanelContainer (or model root when container_id is omitted/null), keeping world placement.",
                "inputSchema": {
                    "type": "object",
                    "properties": {
                        "target": {"type": "string", "description": "Panel or container ID, name, or 'selected'."},
                        "container_id": {"type": ["string", "null"], "description": "Target container ID/name, or null for model root."},
                        "verbose": {"type": "boolean"},
                    },
                    "required": ["target"],
                },
            },
            {
                "name": "copy_container",
                "description": "Deep-copy a PanelContainer (with nested containers and panels) inside a project.",
                "inputSchema": {
                    "type": "object",
                    "properties": {
                        "project": {"type": "string", "description": "Project name or ID."},
                        "container": {"type": "string", "description": "Source container ID, name, or 'selected'."},
                        "name": {"type": "string", "description": "Optional name for the copy."},
                        "verbose": {"type": "boolean"},
                    },
                    "required": ["project"],
                },
            },
            {
                "name": "select_object",
                "description": "Select a Panel, PanelContainer, face, Drilling, or Cutout in SketchUp.",
                "inputSchema": {
                    "type": "object",
                    "properties": {"target": {"type": "string", "description": "Object ID or name."}},
                    "required": ["target"],
                },
            },
            {
                "name": "set_visibility",
                "description": "Show, hide, or toggle (when visible is omitted) a Panel or PanelContainer in SketchUp.",
                "inputSchema": {
                    "type": "object",
                    "properties": {
                        "target": {"type": "string", "description": "Object ID, name, or 'selected'."},
                        "visible": {"type": "boolean", "description": "true=show, false=hide, omit=toggle."},
                    },
                },
            },
            {
                "name": "delete_object",
                "description": "Delete a Panel or PanelContainer (with its contents) from SketchUp and sync deletion to PostgreSQL.",
                "inputSchema": {
                    "type": "object",
                    "properties": {
                        "target": {"type": "string", "description": "Object ID, name, or 'selected'."},
                    },
                },
            },
            {
                "name": "batch_bridge_commands",
                "description": (
                    "Execute multiple raw SketchUp Ruby Bridge commands in a single session "
                    "(e.g. add_panels_batch, sync_panel_drillings, sync_panel_cutouts, save_project). "
                    "session_token is injected automatically."
                ),
                "inputSchema": {
                    "type": "object",
                    "properties": {
                        "commands": {
                            "type": "array",
                            "items": {"type": "object"},
                            "description": "List of bridge request objects, each with a 'command' field.",
                        },
                        "verbose": {"type": "boolean"},
                    },
                    "required": ["commands"],
                },
            },
        ]

    def call_tool(self, name: str, args: dict[str, Any]) -> dict[str, Any]:
        handlers = {
            "get_context": self.tool_get_context,
            "list_projects": self.tool_list_projects,
            "create_project": self.tool_create_project,
            "load_project": self.tool_load_project,
            "unload_project": self.tool_unload_project,
            "add_container": self.tool_add_container,
            "add_panel": self.tool_add_panel,
            "update_object": self.tool_update_object,
            "rotate_panel": self.tool_rotate_panel,
            "move_to_container": self.tool_move_to_container,
            "copy_container": self.tool_copy_container,
            "select_object": self.tool_select_object,
            "set_visibility": self.tool_set_visibility,
            "delete_object": self.tool_delete_object,
            "batch_bridge_commands": self.tool_batch_bridge_commands,
        }
        handler = handlers.get(name)
        if not handler:
            raise BridgeError(f"Unknown tool: {name}")
        return handler(args or {})

    # ---- JSON-RPC 2.0 loop ---------------------------------------------------

    def handle_message(self, msg: dict[str, Any]) -> dict[str, Any] | None:
        method = msg.get("method")
        msg_id = msg.get("id")
        params = msg.get("params") or {}

        # Notifications have no id and must not receive a response.
        if msg_id is None:
            return None

        try:
            if method == "initialize":
                req_version = params.get("protocolVersion") or "2025-03-26"
                result = {
                    "protocolVersion": req_version,
                    "capabilities": {"tools": {"listChanged": False}},
                    "serverInfo": SERVER_INFO,
                    "instructions": SERVER_INSTRUCTIONS,
                }
                return {"jsonrpc": "2.0", "id": msg_id, "result": result}

            if method == "ping":
                return {"jsonrpc": "2.0", "id": msg_id, "result": {}}

            if method == "tools/list":
                return {"jsonrpc": "2.0", "id": msg_id, "result": {"tools": self.tools_schema()}}

            if method == "resources/list":
                return {"jsonrpc": "2.0", "id": msg_id, "result": {"resources": []}}

            if method == "prompts/list":
                return {"jsonrpc": "2.0", "id": msg_id, "result": {"prompts": []}}

            if method == "tools/call":
                tool_name = str(params.get("name") or "")
                tool_args = params.get("arguments") or {}
                try:
                    data = self.call_tool(tool_name, tool_args)
                    text = json.dumps(data, ensure_ascii=False)
                    return {
                        "jsonrpc": "2.0",
                        "id": msg_id,
                        "result": {"content": [{"type": "text", "text": text}], "isError": False},
                    }
                except Exception as exc:
                    return {
                        "jsonrpc": "2.0",
                        "id": msg_id,
                        "result": {
                            "content": [{"type": "text", "text": json.dumps({"ok": False, "error": str(exc)}, ensure_ascii=False)}],
                            "isError": True,
                        },
                    }

            return {
                "jsonrpc": "2.0",
                "id": msg_id,
                "error": {"code": -32601, "message": f"Method not found: {method}"},
            }
        except Exception as exc:
            return {
                "jsonrpc": "2.0",
                "id": msg_id,
                "error": {"code": -32603, "message": str(exc)},
            }

    def run(self) -> None:
        stdin = sys.stdin.buffer
        stdout = sys.stdout.buffer
        try:
            for raw_line in stdin:
                line = raw_line.decode("utf-8", errors="replace").strip()
                if not line:
                    continue
                try:
                    msg = json.loads(line)
                except json.JSONDecodeError as exc:
                    err = {
                        "jsonrpc": "2.0",
                        "id": None,
                        "error": {"code": -32700, "message": f"Parse error: {exc}"},
                    }
                    stdout.write((json.dumps(err, ensure_ascii=False) + "\n").encode("utf-8"))
                    stdout.flush()
                    continue

                if not isinstance(msg, dict):
                    continue

                response = self.handle_message(msg)
                if response is not None:
                    stdout.write((json.dumps(response, ensure_ascii=False) + "\n").encode("utf-8"))
                    stdout.flush()
        finally:
            self.bridge.close()


if __name__ == "__main__":
    SketchupLinkMcp().run()
