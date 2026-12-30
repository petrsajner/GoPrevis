"""Sets of parts that a script can write again without losing what people changed by hand."""
from dataclasses import dataclass, field
import hashlib
import json
from pathlib import Path
import re
import tempfile
import unicodedata

import numpy as np

from .client import GoPrevisError, SceneChanged
from .mesh import Mesh, as_place, rotation


@dataclass(frozen=True)
class Material:
    """A named colour shared by parts. Values are sRGB, the way a colour picker shows them."""
    name: str
    color: tuple


@dataclass
class Result:
    """What a build did. printing it gives a readable summary."""
    created: list = field(default_factory=list)
    updated: list = field(default_factory=list)
    removed: list = field(default_factory=list)
    unchanged: list = field(default_factory=list)
    kept: dict = field(default_factory=dict)      # part -> what somebody changed by hand
    problems: dict = field(default_factory=dict)  # part -> sentences
    batches: int = 0

    def __str__(self):
        text = [f"created {len(self.created)}, updated {len(self.updated)}, removed {len(self.removed)}, unchanged {len(self.unchanged)}"]
        text += [f"kept as changed by hand: {part} ({', '.join(what)})" for part, what in self.kept.items()]
        text += [f"{part}: {' '.join(found)}" for part, found in self.problems.items()]
        return "\n".join(text)


@dataclass
class _Part:
    key: str
    id: str
    values: dict
    mesh: Mesh | None = None
    shape: str | None = None


class Build:
    """Parts kept under one name. Use it with `with`; the parts are written when the block ends without an error.

    at, turn     where the whole set stands
    keep_manual  False also overwrites what somebody changed by hand
    """
    BATCH = 60000  # vertices sent at once; a smaller set is one Undo step

    def __init__(self, editor, name, at=(0, 0, 0), turn=0, keep_manual=True):
        self.editor, self.name, self.at, self.turn, self.keep_manual = editor, name, tuple(at), turn, keep_manual
        self.result = None
        self._parts, self._materials, self._problems, self._scene = {}, {}, {}, {}
        self._project = editor.scene(limit=1)["projectPath"]

    def __enter__(self):
        return self

    def __exit__(self, kind, error, trace):
        if kind is None:
            self.apply()

    # ---- Describing the set ----

    def material(self, name, color):
        """A colour from '#rrggbb' or (r, g, b) from 0 to 1. The same name always returns the same material."""
        self._materials[name] = made = Material(name, _color(color))
        return made

    def add(self, key, mesh, material=None, at=(0, 0, 0), turn=0, scale=1, name=None, places=None):
        """A part of the set.

        key     stays the same between runs, it is how the part is found again. It is also the name in the scene.
        turn    around Y, or (X, Y, Z) degrees like in the editor
        places  a separate object on every place, called "key 1", "key 2"… mesh.repeat(places) makes one object instead.
        """
        if not isinstance(mesh, Mesh):
            raise TypeError(f"{key}: add() needs a mesh, for example box(1, 1, 1), not {type(mesh).__name__}.")
        problems = mesh.problems()
        mesh = mesh.clean()
        if not len(mesh.triangles):
            raise ValueError(f"{key}: {problems[0]}")
        if problems:
            self._problems[key] = problems
        shape = mesh.key()
        color = None if material is None else material.color if isinstance(material, Material) else _color(material)
        size = (float(scale),) * 3 if np.isscalar(scale) else tuple(map(float, scale))
        own = (0, turn, 0) if np.isscalar(turn) else tuple(turn)
        for number, place in enumerate([None] if places is None else map(as_place, places), 1):
            position, angles = np.array(at, float), own
            if place is not None:
                position, angles = np.array(place.position, float) + rotation(place.turn) @ position, _turned(own, place.turn)
            self._put(key if place is None else f"{key} {number}", _rounded({
                "name": (name or key) if place is None else f"{name or key} {number}", "position": self._world(position),
                "rotation": _turned(angles, self.turn), "scale": size, "color": color}), mesh, shape)

    def camera(self, key, position, target=None, rotation=None, lens=35, name=None):
        """A shot camera looking at a target, or turned by (X, Y, Z) degrees."""
        position = self._world(position)
        if target is not None:
            ahead = np.array(self._world(target)) - position
            if not np.linalg.norm(ahead) > 0:
                raise ValueError(f"{key}: the camera stands in its target.")
            angles = (np.degrees(np.arctan2(ahead[1], np.hypot(ahead[0], ahead[2]))), np.degrees(np.arctan2(-ahead[0], -ahead[2])), 0)
        else:
            angles = _turned(rotation or (0, 0, 0), self.turn)
        self._put(key, _rounded({"name": name or key, "position": position, "rotation": angles, "focalLength": lens}))

    def ground(self, height=None, visible=None):
        """The editor's ground plane. Put it under a floor that lies on Y = 0, or hide it."""
        if height is not None:
            self._scene["Scene.GroundHeight"] = float(height)
        if visible is not None:
            self._scene["Scene.GroundVisible"] = float(bool(visible))

    def _world(self, point):
        return tuple(np.array(self.at, float) + rotation(self.turn) @ np.array(point, float))

    def _put(self, key, values, mesh=None, shape=None):
        if key in self._parts:
            raise ValueError(f"The part {key!r} is there twice. Give each part its own key.")
        self._parts[key] = _Part(key, f"{_slug(self.name, 40)}.{_slug(key, 54)}", values, mesh, shape)

    # ---- Writing it ----

    def apply(self):
        """Compare the set with the scene and write the difference. Saving the project is a separate step."""
        self.result = result = Result(problems=dict(self._problems))
        record = Record.of(self.editor, self._project)
        own = record.parts(self.name)
        stuck = None
        while True:
            scene = self.editor.scene(includeBase=True)
            if (scene["projectPath"] or None) != (self._project or None):
                raise GoPrevisError(f"The editor switched from {self._project or 'an untitled project'} to {scene['projectPath'] or 'an untitled project'} "
                                    f"while {self.name} was being written. Nothing more was written. Done so far: {result}")
            now = {o["id"]: o for o in scene["objects"]} | {c["id"]: c for c in scene["cameras"]}
            if record.borrowed and not any(p["id"] in now for p in own.values()):
                own.clear()  # The record belongs to another project this editor had open before.
            record.borrowed = False
            steps = self._compare(now, own, len(scene["cameras"])) + self._compare_scene(own)
            record.store()
            batch, weight = [], 0
            for step in steps:
                if batch and weight + step[2] > self.BATCH:
                    break
                batch.append(step)
                weight += step[2]
            if not batch:
                break
            try:
                self.editor.edit(*(o for step in batch for o in step[1]), revision=scene["revision"])
            except SceneChanged:
                continue  # Somebody works in the scene. Look at it again; what they changed stays.
            except GoPrevisError as error:
                if "timed out" in str(error) and stuck != len(steps):
                    stuck = len(steps)
                    continue
                raise GoPrevisError(f"{self.name}: {error}\nDone so far: {result}") from error
            result.batches += 1
            for part, _, _, what in batch:
                listed = getattr(result, what)
                if part not in listed:
                    listed.append(part)
        touched = {*result.created, *result.updated}
        result.unchanged = [k for k in self._parts if k not in touched and k not in result.kept]
        return result

    def _compare(self, now, own, cameras):
        """Steps (part, operations, weight, kind) that are still needed."""
        steps, self.result.kept = [], {}
        for part in self._parts.values():
            there, known = now.get(part.id), own.setdefault(part.key, {"id": part.id})
            if there is None:
                operation = {"op": "add_camera" if part.mesh is None else "create_mesh", "id": part.id,
                             **{k: v for k, v in part.values.items() if v is not None}}
                weight = 10
                if part.mesh is not None:
                    operation["geometry"], weight = part.mesh.geometry(), len(part.mesh.vertices) + 50
                self._note(known, part)
                steps.append((part.key, [operation], weight, "created"))
                continue
            base, operations, change, kept, weight = there["base"], [], {}, [], 10
            for name, wanted in part.values.items():
                if wanted is None:
                    continue
                current = there["name"] if name == "name" else base.get(name)
                if _same(current, wanted):
                    _remember(known, name, wanted)
                elif self.keep_manual and not any(_same(current, old) for old in known.get(name, [])):
                    kept.append({"focalLength": "lens"}.get(name, name))
                else:
                    change[name] = wanted
            if part.mesh is not None:
                models, current = known.setdefault("models", {}), base.get("model")
                if known.pop("writing", None) == part.shape and current:
                    models[part.shape] = current
                if models.get(part.shape) != current or current is None:
                    if self.keep_manual and models and current not in models.values():
                        kept.append("shape")
                    else:
                        operations.append({"op": "replace_model", "id": part.id, "scope": "this", "geometry": part.mesh.geometry()})
                        known["writing"], weight = part.shape, len(part.mesh.vertices) + 50
            if change:
                operations.append({"op": "set_item", "id": part.id, **change})
                for name, value in change.items():
                    _remember(known, name, value)
            if kept:
                self.result.kept[part.key] = kept
            if operations:
                steps.append((part.key, operations, weight, "updated"))
        for key in [k for k in own if k not in self._parts and k != SCENE]:
            known, there = own[key], now.get(own[key]["id"])
            if there is None:
                del own[key]
                continue
            changed = [n for n, old in known.items() if isinstance(old, list)
                       and not any(_same(there["name"] if n == "name" else there["base"].get(n), v) for v in old)]
            if "models" in known and there["base"].get("model") not in known["models"].values():
                changed.append("shape")
            if changed and self.keep_manual:
                self.result.kept[key] = ["no longer in the script", *changed]
            elif "models" in known or cameras > 1:
                steps.append((key, [{"op": "remove_item", "id": known["id"]}], 10, "removed"))
        return steps

    @staticmethod
    def _note(known, part):
        for name, value in part.values.items():
            if value is not None:
                _remember(known, name, value)
        if part.mesh is not None:
            known["writing"] = part.shape

    def _compare_scene(self, own):
        """The ground, as the last step: the editor takes values after new parts."""
        if not self._scene:
            return []
        known = own.setdefault(SCENE, {"id": "scene"})
        current = {p["path"]: p["value"] for p in self.editor.call("get_properties", id="scene", query="Ground")["properties"]}
        operations = []
        for path, wanted in self._scene.items():
            old, value = known.get(path), current.get(path)
            if not _same(value, wanted):
                # The first time the project's own setting gives way; later only a value from here does.
                if self.keep_manual and old and not any(_same(value, v) for v in old):
                    self.result.kept.setdefault(SCENE, []).append(path)
                    continue
                operations.append({"op": "set_property", "id": "scene", "path": path, "value": wanted})
                _remember(known, path, value)  # Undo brings it back.
            _remember(known, path, wanted)
        return [(SCENE, operations, 0, "updated")] if operations else []


SCENE = "(scene)"


class Record:
    """Every value that builds wrote, next to the project as <project>.build.json.

    A value in the scene that is not among them was changed by hand. Undo brings back a value that is.
    """

    def __init__(self, editor, project):
        self.editor, self.project, self.data, self.borrowed = editor, project, {}, False

    @property
    def _session(self):
        return Path(tempfile.gettempdir()) / "goprevis-builds" / f"editor-{self.editor.pid}.json"

    @staticmethod
    def of(editor, project):
        record = Record(editor, project)
        # An untitled project has its record in the temporary folder until it gets a file.
        for file in [f for f in (record._beside(project), record._session) if f]:
            try:
                record.data = json.loads(file.read_text(encoding="utf-8"))
                record.borrowed = file == record._session
                break
            except (OSError, ValueError):
                continue
        return record

    @staticmethod
    def _beside(project):
        return Path(f"{Path(project).with_suffix('')}.build.json") if project else None

    def parts(self, build):
        return self.data.setdefault(build, {})

    def store(self, project=None):
        self.project = project or self.project
        text = json.dumps(self.data, ensure_ascii=False, separators=(",", ":"))
        for file in [f for f in (self._session, self._beside(self.project)) if f]:
            try:
                file.parent.mkdir(parents=True, exist_ok=True)
                partial = file.with_name(file.name + ".tmp")
                partial.write_text(text, encoding="utf-8")
                partial.replace(file)
            except OSError as error:
                if file != self._session:
                    raise GoPrevisError(f"The scene is written, but the record of it could not be saved to {file}: {error}. "
                                        "The next run may take its parts for manual changes.") from error


def _remember(known, name, value):
    values = known.setdefault(name, [])
    if not any(_same(value, old) for old in values):
        values.append(value)


def _same(first, second):
    if first is None or second is None or isinstance(first, str) or isinstance(second, str):
        return first == second
    a, b = np.atleast_1d(np.array(first, float)), np.atleast_1d(np.array(second, float))
    return a.shape == b.shape and bool((np.abs(a - b) <= 1e-4 + 1e-6 * np.abs(b)).all())


def _rounded(values):
    clean = lambda v: round(float(v), 6) + 0.0
    return {k: v if v is None or isinstance(v, str) else [clean(x) for x in v] if np.ndim(v) else clean(v) for k, v in values.items()}


def _turned(angles, turn):
    """Turning around Y comes last in the editor's order, so it only adds to Y."""
    return (angles[0], (angles[1] + turn + 180) % 360 - 180, angles[2])


def _color(value):
    if isinstance(value, str):
        digits = value.lstrip("#")
        if not re.fullmatch(r"[0-9a-fA-F]{6}", digits):
            raise ValueError(f"A colour is '#rrggbb' or three numbers from 0 to 1, not {value!r}.")
        return tuple(int(digits[i:i + 2], 16) / 255 for i in (0, 2, 4))
    color = tuple(float(v) for v in value)
    if len(color) != 3 or not all(0 <= v <= 1 for v in color):
        raise ValueError(f"A colour is '#rrggbb' or three numbers from 0 to 1, not {value!r}.")
    return color


def _slug(text, longest):
    """An ID the editor accepts. Different texts give different IDs."""
    plain = unicodedata.normalize("NFKD", text).encode("ascii", "ignore").decode()
    slug = re.sub(r"[^A-Za-z0-9_]+", "-", plain).strip("-")
    if slug.replace("-", " ") != text or not slug[:1].isalnum() or len(slug) > longest:
        slug = f"{slug[:longest - 7].lstrip('_-') or 'part'}-{hashlib.sha256(text.encode()).hexdigest()[:6]}"
    return slug
