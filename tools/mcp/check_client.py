"""Exercise the published stdio server. Live edits require --exercise-undo on a diagnostic editor."""
import argparse
import base64
import io
import json
import queue
import struct
import subprocess
import threading
import uuid
from pathlib import Path


class Client:
    def __init__(self, exe, pid, *, env=None):
        command = [exe] + (["--pid", str(pid)] if pid else [])
        self.process = subprocess.Popen(command, stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                                        stderr=subprocess.PIPE, env=env, creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
        self.output = queue.Queue()
        self.serial = 0
        def read():
            for line in self.process.stdout:
                self.output.put(line)
            self.output.put(None)
        threading.Thread(target=read, daemon=True).start()

    def send(self, msg):
        self.process.stdin.write((json.dumps(msg, ensure_ascii=False) + "\n").encode("utf-8"))
        self.process.stdin.flush()

    def request(self, method, params=None):
        self.serial += 1
        self.send({"jsonrpc": "2.0", "id": self.serial, "method": method, "params": params or {}})
        line = self.output.get(timeout=55)
        assert line, "Unexpected EOF while waiting for " + method
        response = json.loads(line)
        assert response["jsonrpc"] == "2.0" and response["id"] == self.serial, response.keys()
        return response

    def call(self, name, args, fail=False):
        response = self.request("tools/call", {"name": name, "arguments": args})
        assert "result" in response, response.get("error")
        result = response["result"]
        assert bool(result.get("isError")) == fail, str(result)[:500]
        return result

    def data(self, name, **args):
        return json.loads(self.call(name, args)["content"][0]["text"])

    def close(self):
        try:
            self.process.stdin.close()
            assert self.process.wait(timeout=8) == 0, self.process.stderr.read()[:500]
            assert not self.process.stderr.read(), "Unexpected helper diagnostics"
        finally:
            if self.process.poll() is None:
                self.process.kill()
                self.process.wait()


def check(exe, pid, writes, expected_project=None, model_file=None, evidence=None):
    client = Client(exe, pid)
    try:
        meta = {"io.modelcontextprotocol/protocolVersion": "2026-07-28",
                "io.modelcontextprotocol/clientCapabilities": {},
                "io.modelcontextprotocol/clientInfo": {"name": "goprevis-check", "version": "1"}}
        discovery = client.request("server/discover", {"_meta": meta})["result"]
        assert discovery["resultType"] == "complete" and "2026-07-28" in discovery["supportedVersions"]
        mismatch = client.request("server/discover", {"_meta": {**meta, "io.modelcontextprotocol/protocolVersion": "2099-01-01"}})
        assert mismatch["error"]["code"] == -32022
        init = client.request("initialize", {"protocolVersion": "2025-11-25", "capabilities": {},
                                            "clientInfo": {"name": "goprevis-check", "version": "1"}})["result"]
        assert init["protocolVersion"] == "2025-11-25" and "tools" in init["capabilities"]
        client.send({"jsonrpc": "2.0", "method": "notifications/initialized"})
        assert client.request("ping")["result"] == {}
        assert client.request("unsupported/test")["error"]["code"] == -32601
        if not pid:
            print("MCP_STDIO_PROTOCOL_OK discovery, version negotiation, initialize, ping, JSON-RPC errors, EOF")
            return
        listed = client.request("tools/list")["result"]["tools"]
        names = {item["name"] for item in listed}
        expected = {"get_scene", "get_properties", "search_library", "apply_edits", "preview_frame",
                    "undo_edit", "select_item", "set_playhead"}
        assert expected <= names and all(item["inputSchema"]["type"] == "object" for item in listed), names
        modern = client.request("tools/list", {"_meta": meta})["result"]
        assert modern["resultType"] == "complete" and names == {item["name"] for item in modern["tools"]}
        scene = client.data("get_scene", limit=200)
        assert isinstance(scene["revision"], str)
        if expected_project is not None:
            assert scene["project"] == expected_project, "Refusing to test a different open project: " + scene["project"]
        results = client.data("search_library", kind="models", query="box")
        assert '"box"' in json.dumps(results).lower(), "Missing real box asset in editor library"
        # Workshop starts with its animated camera on the origin. A later
        # authored sample shows the model and exercises restoration of time.
        preview_time = min(float(scene["duration"]), 2.0) if scene["time"] != 2 else 2.2
        frame = client.call("preview_frame", {"width": 320, "time": preview_time})
        image = next(c for c in frame["content"] if c["type"] == "image")
        png = base64.b64decode(image["data"], validate=True)
        assert image["mimeType"] == "image/png" and png[:8] == b"\x89PNG\r\n\x1a\n"
        assert struct.unpack(">I", png[16:20])[0] == 320
        from PIL import Image
        with Image.open(io.BytesIO(png)) as preview:
            pixel_range = preview.convert("RGB").getextrema()
            assert max(high - low for low, high in pixel_range) >= 12, "Diagnostic scene rendered as a blank frame"
        if evidence:
            evidence.mkdir(parents=True, exist_ok=True)
            (evidence / "mcp-live-preview.png").write_bytes(png)
        restored = client.data("get_scene", limit=1)
        assert abs(restored["time"] - scene["time"]) < 1e-6 and restored["revision"] == scene["revision"]
        print("MCP_LIVE_READ_OK tool discovery, live scene, nonblank PNG preview and restored playhead")
        if not writes:
            return
        # Opt-in fixture only. Keep the recorded initial scene intact even on a failed assertion.
        fixture_id = "fixture-" + uuid.uuid4().hex[:8]
        unique = "MCP verification " + fixture_id
        add = {"op": "add_object", "id": fixture_id, "name": unique, "assetId": "box", "position": [1, 2, 3]}
        key = {"op": "key_property", "id": fixture_id, "path": "Transform.Rotation.Y", "time": 0, "value": 0}
        rollback = {"expectedRevision": scene["revision"], "operations": [add, {**key, "id": "missing-fixture-id"}]}
        client.call("apply_edits", rollback, fail=True)
        clean = client.data("get_scene", query=unique)
        assert not clean["objects"] and clean["revision"] == scene["revision"], clean
        structural = [add]
        prop, camera = fixture_id + "-model", fixture_id + "-camera"
        if model_file:
            structural += [
                {"op": "import_glb", "id": prop, "file": model_file, "name": unique + " imported"},
                {"op": "set_path", "id": prop, "orientToPath": True, "points": [
                    {"time": 0, "position": [-1, 0, 0]}, {"time": 1, "position": [0, 0, -1]},
                    {"time": 2, "position": [2, 0, -1]}]},
                {"op": "add_camera", "id": camera, "name": unique + " orbit", "focalLength": 28},
                {"op": "camera_orbit", "id": camera, "targetId": prop, "radius": 7, "duration": 2,
                 "degrees": 90, "height": 2}
            ]
        batch = {"expectedRevision": clean["revision"], "operations": [*structural, key, {**key, "time": 2, "value": 90}]}
        client.data("apply_edits", **batch)
        edited = client.data("get_scene", query=unique)
        try:
            entry = next(o for o in edited["objects"] if o["name"] == unique)
            assert edited["revision"] != clean["revision"]
            client.call("apply_edits", batch, fail=True)
            after_stale = client.data("get_scene", query=unique)
            assert after_stale["revision"] == edited["revision"] and len(after_stale["objects"]) == (2 if model_file else 1)
            properties = client.data("get_properties", id=entry["id"], query="Transform.Rotation.Y")
            channel = next(p for p in properties["properties"] if p["path"] == "Transform.Rotation.Y")
            assert channel["keys"] == 2 and entry["position"] == [1, 2, 3]
            assert client.data("select_item", id=entry["id"])["selectedId"] == entry["id"]
            assert client.data("set_playhead", time=2)["time"] == 2
            animated = client.data("get_properties", id=entry["id"], query="Transform.Rotation.Y")
            assert abs(animated["properties"][0]["value"] - 90) < 1e-6, animated
            if model_file:
                path_object = client.data("get_scene", query=prop)["objects"][0]
                assert path_object["kind"] == "imported" and path_object["pathPoints"] == 3 and path_object["faceTravel"]
                assert all(abs(x-y) < 1e-3 for x, y in zip(path_object["position"], [2, 0, -1])), path_object
                orbit = client.call("preview_frame", {"cameraId": camera, "time": 1, "width": 320})
                raw = base64.b64decode(orbit["content"][0]["data"], validate=True)
                with Image.open(io.BytesIO(raw)) as preview:
                    assert max(high - low for low, high in preview.convert("RGB").getextrema()) > 12
                if evidence:
                    (evidence / "mcp-live-orbit.png").write_bytes(raw)
                print("MCP_LIVE_SHOT_OK imported GLB, timed path, analytic orbit and camera PNG")
        finally:
            client.data("set_playhead", time=scene["time"])
            latest = client.data("get_scene", limit=1)
            client.data("undo_edit", expectedRevision=latest["revision"])
            if scene.get("selectedId"):
                client.data("select_item", id=scene["selectedId"])
        assert not client.data("get_scene", query=unique)["objects"]
        print("MCP_LIVE_EDIT_OK failed batch rollback, grouped edit and keys, stale revision rejection, Undo")
    finally:
        client.close()


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("helper")
    parser.add_argument("--pid", type=int)
    parser.add_argument("--expected-project", help="Optional exact live project display name to check before any fixture edits.")
    parser.add_argument("--model", help="Optional project-relative self-contained GLB for the fixture edit and orbit check.")
    parser.add_argument("--evidence", type=Path, help="Optional output directory for the verified PNG previews.")
    parser.add_argument("--exercise-undo", action="store_true", help="Apply and undo a temporary batch in a dedicated test scene.")
    options = parser.parse_args()
    if options.exercise_undo and not options.pid:
        parser.error("--exercise-undo requires an explicit diagnostic GoPrevis PID")
    check(options.helper, options.pid, options.exercise_undo, options.expected_project, options.model, options.evidence)
