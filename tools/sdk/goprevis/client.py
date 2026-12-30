"""Connection to a running GoPrevis editor over its local MCP endpoint."""
import base64
from concurrent.futures import ThreadPoolExecutor
import http.client
import json
from pathlib import Path
import time


PORTS = range(43900, 43910)
_BUSY = ("editor is busy", "Too many in-flight")


class GoPrevisError(Exception):
    """GoPrevis could not do what was asked. The text says what and why."""


class SceneChanged(GoPrevisError):
    """The scene changed between reading it and writing to it."""


def editors():
    """Running editors: a list of dicts with port, pid and version."""
    # Windows takes two seconds to say that nothing listens on a port, so all are asked at once.
    with ThreadPoolExecutor(len(PORTS)) as pool:
        return [found for found in pool.map(_health, PORTS) if found]


def _health(port):
    link = http.client.HTTPConnection("127.0.0.1", port, timeout=0.5)
    try:
        link.connect()
        link.sock.settimeout(5)
        link.request("GET", "/health")
        health = json.loads(link.getresponse().read())
        if health.get("service") == "goprevis-mcp":
            return {"port": port, "pid": health.get("pid"), "version": health.get("version")}
    except (OSError, ValueError, http.client.HTTPException):
        pass
    finally:
        link.close()
    return None


def _same_file(first, second):
    return bool(first) and bool(second) and Path(first).resolve() == Path(second).resolve()


def connect(project=None, *, pid=None, wait=0):
    """Connect to an editor.

    project  the .goprevis file the editor has open. Without it there must be only one editor.
    pid      process of the editor, when several are running.
    wait     seconds to wait for an editor that is still starting.
    """
    until = time.monotonic() + wait
    while True:
        running = [e for e in editors() if pid in (None, e["pid"])]
        matches = []
        for found in running:
            editor = Editor(found["port"], found["pid"])
            path = editor.scene(limit=1)["projectPath"]
            if project is None or _same_file(path, project):
                matches.append((editor, path))
        if len(matches) == 1:
            return matches[0][0]
        if len(matches) > 1:
            raise GoPrevisError("Several editors are running. Say which one with project= or pid=: " +
                                "; ".join(f"pid {e.pid}: {p or 'untitled'}" for e, p in matches))
        if time.monotonic() >= until:
            break
        time.sleep(0.5)
    others = editors() if pid is not None and not running else []
    if others:
        raise GoPrevisError(f"No editor has process {pid}. Running now: {', '.join(str(e['pid']) for e in others)}.")
    if not running:
        raise GoPrevisError("No running GoPrevis was found. Start the program and check that its MCP access is on.")
    open_now = [Editor(e["port"], e["pid"]).scene(limit=1)["projectPath"] or "untitled" for e in running]
    raise GoPrevisError(f"No editor has {project} open. Open now: {'; '.join(open_now)}. Use connect().open(path) to switch.")


class Editor:
    """One running editor. Every MCP tool is available through call()."""

    def __init__(self, port, pid=None):
        self.port, self.pid = port, pid
        self.patience = 30  # seconds to wait while somebody drags or types in the editor
        self._session, self._id = None, 0
        self._rpc("initialize", {"protocolVersion": "2025-11-25", "capabilities": {},
                                 "clientInfo": {"name": "goprevis-python", "version": "1"}})

    def _rpc(self, method, params):
        self._id += 1
        headers = {"Content-Type": "application/json", "Accept": "application/json, text/event-stream"}
        if self._session:
            headers["Mcp-Session-Id"] = self._session
        link = http.client.HTTPConnection("127.0.0.1", self.port, timeout=120)
        try:
            link.request("POST", "/mcp", json.dumps({"jsonrpc": "2.0", "id": self._id, "method": method, "params": params}), headers)
            answer = link.getresponse()
            self._session = answer.getheader("Mcp-Session-Id") or self._session
            text = answer.read().decode("utf-8")
            status = answer.status
        except (OSError, http.client.HTTPException) as error:
            raise GoPrevisError(f"GoPrevis on port {self.port} does not answer ({error}). It may have been closed.") from error
        finally:
            link.close()
        try:
            reply = json.loads(text)
        except ValueError:
            raise GoPrevisError(f"GoPrevis answered {status}: {text[:300]}") from None
        if "error" in reply:
            raise GoPrevisError(reply["error"].get("message", str(reply["error"])))
        return reply["result"]

    def _tool(self, name, arguments):
        until = time.monotonic() + self.patience
        while True:
            try:
                result = self._rpc("tools/call", {"name": name, "arguments": {k: v for k, v in arguments.items() if v is not None}})
                message = result["content"][0].get("text", "") if result.get("isError") else None
            except GoPrevisError as error:
                message, result = str(error), None
            if message is None:
                return result
            if not any(text in message for text in _BUSY) or time.monotonic() >= until:
                raise (SceneChanged if "scene changed" in message.lower() else GoPrevisError)(message)
            time.sleep(0.2)

    def call(self, name, **arguments):
        """Any MCP tool by name. Returns its data, or PNG bytes for a picture."""
        content = self._tool(name, arguments)["content"]
        for part in content:
            if part["type"] == "image":
                return base64.b64decode(part["data"])
        text = content[0]["text"]
        try:
            return json.loads(text)
        except ValueError:
            return text

    # ---- Scene ----

    def scene(self, **arguments):
        """get_scene. Without limit all objects are returned, however many pages that takes."""
        if "limit" in arguments:
            return self.call("get_scene", **arguments)
        while True:
            whole = page = self.call("get_scene", limit=200, **arguments)
            while len(whole["objects"]) < whole["totalObjects"] and page["objects"]:
                page = self.call("get_scene", limit=200, offset=len(whole["objects"]), **arguments)
                if page["revision"] != whole["revision"]:
                    break
                whole["objects"] += page["objects"]
            if page["revision"] == whole["revision"]:
                return whole

    def edit(self, *operations, revision=None):
        """apply_edits: one Undo step. Without a revision the scene is taken as it is now."""
        operations = [dict(o) for o in operations]
        if revision:
            return self.call("apply_edits", expectedRevision=revision, operations=operations)
        return self._fresh("apply_edits", operations=operations)

    def follow(self, target, source, point="top", axis="y", offset=None, overwrite=False):
        """Takes one part of the position of an object from a named point of another one. Both are IDs.

        Without an offset the object stays where it is, or keeps the offset when it follows that point already.
        overwrite=True also replaces keys or another point on that axis. scene()["objects"][i]["follows"] reads it.
        """
        return self.edit({"op": "follow_point", "id": target, "sourceId": source, "point": point, "axis": axis.upper(), "overwrite": overwrite, **({} if offset is None else {"offset": float(offset)})})

    def unfollow(self, target, axis=None):
        """Ends following a point, on one axis or on all. The object stays where it is."""
        return self.edit({"op": "unfollow_point", "id": target, **({} if axis is None else {"axis": axis.upper()})})

    def reach(self, person, time, target=None, at=None, hand=None, bone=None, start=None, until=None, back=None, lean=True):
        """A hand of a person comes to an object or a place at a time; the shoulder and the elbow follow from that.

        target is an ID. at is a point in the space of the target, or in the world without one. What the hand holds comes
        there instead of the fingers. until keeps the hand there, back is when the arm is in its own motion again.
        Returns what happened: reached, point, moveBy and note tell how to move the figure when the place is too far.
        """
        given = {"targetId": target, "position": None if at is None else [float(v) for v in at], "hand": hand, "bone": bone, "from": start, "until": until, "back": back}
        return self.edit({"op": "reach", "id": person, "time": time, "lean": lean, **{k: v for k, v in given.items() if v is not None}})["results"][0]

    def _fresh(self, name, **arguments):
        while True:
            revision = self.scene(limit=1)["revision"]
            try:
                return self.call(name, expectedRevision=revision, **arguments)
            except SceneChanged:
                time.sleep(0.05)

    # ---- Project ----

    @property
    def project(self):
        """Path of the open project, or None when it has not been saved yet."""
        path = self.scene(limit=1)["projectPath"]
        return Path(path) if path else None

    def open(self, path):
        self._fresh("open_project", path=str(Path(path).resolve()))
        return self

    def new(self, path):
        """Start an empty project in a new file and open it. Unsaved work in the editor has to be saved first."""
        path = Path(path).resolve()
        path.parent.mkdir(parents=True, exist_ok=True)
        try:
            with path.open("x", encoding="utf-8") as file:
                json.dump({"Version": 14, "Objects": [], "Cameras": []}, file)
        except FileExistsError:
            raise GoPrevisError(f"{path} already exists. Open it with open(), or choose another name.") from None
        try:
            return self.open(path)
        except GoPrevisError:
            path.unlink()
            raise

    def save(self, path=None):
        """Write the project to disk. A path saves it under a new name; builds never save by themselves."""
        before = self.project
        if path is None and before is None:
            raise GoPrevisError("The project has no file yet. Use save('folder/name.goprevis').")
        if path is None or _same_file(before, path):
            self._fresh("save_project")
        else:
            path = Path(path).resolve()
            path.parent.mkdir(parents=True, exist_ok=True)
            self._fresh("save_project_as", path=str(path))
        return self.project

    def build(self, name, at=(0, 0, 0), turn=0, keep_manual=True):
        """A set of parts kept under a name. See goprevis.build.Build."""
        from .build import Build
        return Build(self, name, at, turn, keep_manual)

    # ---- Checks ----

    def check(self, *checks, **arguments):
        """check_scene: "ground", "meshes", "intersections", "support", or "clearance" with route=.

        Without a name: ground, meshes and support, intersections with ids=, clearance with route=.

        Returns the report. Every entry of its "problems" has a text, ids, names and the place `at`.
        """
        given = {k: [list(map(float, p)) for p in v] if k == "route" else [v] if k in ("ids", "against", "ignore") and isinstance(v, str) else v for k, v in arguments.items()}
        return self.call("check_scene", checks=list(checks) or None, **given)

    # ---- Pictures ----

    def shot(self, width=None, height=None, fps=None, duration=None):
        """The format of the project, which gives pictures their shape, its frame rate and its length in seconds."""
        self.edit({"op": "set_shot", "id": "scene"} | {k: v for k, v in dict(width=width, height=height, fps=fps, duration=duration).items() if v is not None})

    def preview(self, file=None, camera=None, time=None, width=960):
        """The picture of a shot camera, given by its name or ID, as high as the format of shot() says. Returns the file when one is given, otherwise PNG bytes."""
        if camera is not None:
            cameras = self.scene(limit=1)["cameras"]
            if camera not in [c["id"] for c in cameras]:
                named = [c["id"] for c in cameras if c["name"] == camera]
                if not named:
                    raise GoPrevisError(f"There is no camera {camera!r}. Cameras: {', '.join(repr(c['name']) for c in cameras)}.")
                camera = named[0]
        return _picture(file, self.call("preview_frame", cameraId=camera, time=time, width=width))

    def look(self, position, target, file=None, width=960, **arguments):
        """A picture from any place, without adding a camera."""
        return _picture(file, self.call("inspect_view", mode="perspective", position=list(position), target=list(target), width=width, **arguments))


def _picture(file, data):
    if file is None:
        return data
    file = Path(file)
    file.parent.mkdir(parents=True, exist_ok=True)
    file.write_bytes(data)
    return file
