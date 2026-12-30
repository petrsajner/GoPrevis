"""Sets of parts that a script can write again without losing what people changed by hand."""
from contextlib import contextmanager
from dataclasses import dataclass, field
import hashlib
import re
import unicodedata

import numpy as np

from .client import GoPrevisError, SceneChanged
from .mesh import Mesh, as_place, rotation
from .shapes import Shape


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
    label: str
    values: dict
    form: Mesh | Shape | None = None  # None is a group or a camera
    mesh: str | None = None           # what the shape is called; the same text is the same shape
    camera: bool = False
    follows: dict = field(default_factory=dict)  # axis -> the point it comes from


@dataclass
class _Step:
    label: str
    operations: list
    weight: int = 10
    kind: str | None = None  # created, updated, removed; None only notes what is there


WHOLE, SCENE, OWN = "(whole set)", "(scene)", "own model"


class Build:
    """Parts kept under one name. Use it with `with`; the parts are written when the block ends without an error.

    Everything lies in one group, so the whole set can be moved in the editor. What was written is noted in the
    project next to each part; a value that differs from the note was changed by hand and stays.

    at, turn     where the whole set stands
    keep_manual  False also overwrites what somebody changed by hand
    """
    BATCH = 60000  # vertices sent at once; a smaller set is one Undo step

    def __init__(self, editor, name, at=(0, 0, 0), turn=0, keep_manual=True):
        self.editor, self.name, self.at, self.turn, self.keep_manual = editor, name, tuple(at), turn, keep_manual
        self.result = None
        self._parts, self._materials, self._problems, self._scene = {}, {}, {}, {}
        self._followed = set()  # values taken over from the scene; they stay manual
        self._project = editor.scene(limit=1)["projectPath"]
        self._root = _Part("", _slug(name, 40), WHOLE, _rounded({"name": name, "position": at, "rotation": (0, _half(turn), 0), "scale": (1, 1, 1)}))
        self._parent = self._root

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

    @contextmanager
    def group(self, name, at=(0, 0, 0), turn=0):
        """Parts added inside `with b.group("Roof"):` belong to a group with this name. Their places are inside the group."""
        above, key = self._parent, f"{name} (group)"
        self._put(key, {"name": name, "position": at, "rotation": (0, _half(turn), 0), "scale": (1, 1, 1)}, id=f"{self._root.id}:{_slug(name, 54)}")
        self._parent = self._parts[key]
        try:
            yield self
        finally:
            self._parent = above

    def add(self, key, mesh, material=None, at=(0, 0, 0), turn=0, scale=1, name=None, places=None):
        """A part of the set.

        key     stays the same between runs, it is how the part is found again. It is also the name in the scene.
        mesh    a mesh, or dome(...), whose values stay editable in the editor
        turn    around Y, or (X, Y, Z) degrees like in the editor
        places  a separate object on every place, called "key 1", "key 2"… They share one model; change() gives one of
                them another. mesh.repeat(places) makes one object instead.
        """
        form, shape = self._form(key, mesh)
        color = None if material is None else material.color if isinstance(material, Material) else _color(material)
        own = (0, turn, 0) if np.isscalar(turn) else tuple(turn)
        for number, place in enumerate([None] if places is None else map(as_place, places), 1):
            position, angles = np.array(at, float), own
            if place is not None:
                position, angles = np.array(place.position, float) + rotation(place.turn) @ position, _turned(own, place.turn)
            self._put(key if place is None else f"{key} {number}", {
                "name": (name or key) if place is None else f"{name or key} {number}", "position": position,
                "rotation": angles, "scale": _size(scale), "color": color}, form, shape)

    def change(self, key, mesh=None, material=None, at=None, turn=None, scale=None, name=None):
        """Changes one part that add() made, for example one of several places: change("Column 2", broken_column)."""
        if key not in self._parts:
            raise KeyError(f"There is no part {key!r}. Parts: {', '.join(self._parts)}.")
        part = self._parts[key]
        if mesh is not None:
            part.form, part.mesh = self._form(key, mesh)
        given = {"color": None if material is None else material.color if isinstance(material, Material) else _color(material), "position": at,
                 "rotation": None if turn is None else (0, turn, 0) if np.isscalar(turn) else tuple(turn), "scale": None if scale is None else _size(scale), "name": name}
        part.values.update(_rounded({k: v for k, v in given.items() if v is not None}))

    def follow(self, key, source, point="top", offset=0.0, axis="y"):
        """Takes one part of the position of a part from a point of another one: follow("Finial", "Dome", offset=-0.04).

        The editor works it out by itself, so the finial also moves when somebody drags the height of the dome there.
        For that axis the `at` of the part does not count.

        source  a part with named points; dome() has "top"
        offset  metres added to the point, in the group of the part
        """
        for name in (key, source):
            if name not in self._parts:
                raise KeyError(f"There is no part {name!r}. Parts: {', '.join(self._parts)}.")
        if (axis := axis.upper()) not in ("X", "Y", "Z"):
            raise ValueError(f"The axis is 'x', 'y' or 'z', not {axis!r}.")
        if self._parts[key].camera:
            raise ValueError(f"{key} is a camera. Only objects follow a point.")
        self._parts[key].follows[axis] = {"sourceId": self._parts[source].id, "point": point, "offset": round(float(offset), 6)}

    def by_hand(self, key, value, otherwise):
        """What somebody set by hand on a part of this set, else `otherwise`. Lets other parts follow, for example a finial
        on a dome whose height was dragged: by_hand("Dome", "height", 1.5). value is also position, rotation, scale or color."""
        there = next((o for o in self.editor.scene(includeBase=True)["objects"] if o["id"] == f"{self._root.id}.{_slug(key, 54)}"), None)
        note = _note(there, self.name, key) if there else None
        if note is None or not self.keep_manual:
            return otherwise
        numbers = (there["base"].get("shape") or {}).get("values") or {}
        if value not in note["changed"] and not (there["base"].get("ownModel") and value in numbers and not _same(numbers[value], otherwise)):
            return otherwise
        self._followed.add((key, value))
        return numbers.get(value, there["base"].get(value, otherwise))

    def camera(self, key, position, target=None, rotation=None, lens=35, name=None):
        """A shot camera looking at a target, or turned by (X, Y, Z) degrees.

        Cameras are in no group: they stay where they are when somebody moves the set by hand.
        """
        position = self._world(position)
        if target is not None:
            ahead = np.array(self._world(target)) - position
            if not np.linalg.norm(ahead) > 0:
                raise ValueError(f"{key}: the camera stands in its target.")
            angles = (np.degrees(np.arctan2(ahead[1], np.hypot(ahead[0], ahead[2]))), np.degrees(np.arctan2(-ahead[0], -ahead[2])), 0)
        else:
            angles = _turned(rotation or (0, 0, 0), self.turn)
        self._put(key, {"name": name or key, "position": position, "rotation": angles, "focalLength": lens}, camera=True)

    def ground(self, height=None, visible=None):
        """The editor's ground plane. Put it under a floor that lies on Y = 0, or hide it."""
        if height is not None:
            self._scene["Scene.GroundHeight"] = float(height)
        if visible is not None:
            self._scene["Scene.GroundVisible"] = float(bool(visible))

    def light(self, studio=None, brightness=None, background=None):
        """The light and the background of the scene: studio turns on a key light with shadows, brightness 1 is the usual one,
        background is a colour."""
        if studio is not None:
            self._scene["Scene.StudioKeyEnabled"] = float(bool(studio))
        if brightness is not None:
            self._scene["Scene.Brightness"] = float(brightness)
        if background is not None:
            self._scene |= {f"Scene.BackgroundColor.{c}": float(v) for c, v in zip("RGB", _color(background))}

    def _world(self, point):
        return tuple(np.array(self.at, float) + rotation(self.turn) @ np.array(point, float))

    def _form(self, key, mesh):
        if isinstance(mesh, Shape):
            return mesh, None
        if not isinstance(mesh, Mesh):
            raise TypeError(f"{key}: a part needs a mesh, for example box(1, 1, 1), not {type(mesh).__name__}.")
        problems = mesh.problems()
        mesh = mesh.clean()
        if not len(mesh.triangles):
            raise ValueError(f"{key}: {problems[0]}")
        self._problems.pop(key, None)
        if problems:
            self._problems[key] = problems
        return mesh, mesh.key()

    def _put(self, key, values, form=None, mesh=None, camera=False, id=None):
        there = self._parts.get(key)
        if there and there.camera != camera and there.key == key:
            # A camera may have the name of what it looks at. Whichever comes first, the camera gets the longer key.
            if camera:
                key += " camera"
            else:
                there.key = there.label = f"{key} camera"
                there.id = f"{self._root.id}.{_slug(there.key, 54)}"
                self._parts = {part.key: part for part in self._parts.values()}
        if key in self._parts:
            raise ValueError(f"The part {key!r} is there twice. Give each part its own key.")
        if not camera:
            values["parent"] = self._parent.id
        self._parts[key] = _Part(key, id or f"{self._root.id}.{_slug(key, 54)}", key, _rounded(values), form, mesh, camera)

    # ---- Writing it ----

    def apply(self):
        """Compare the set with the scene and write the difference. Saving the project is a separate step."""
        self.result = result = Result(problems=dict(self._problems))
        stuck = None
        while True:
            scene = self.editor.scene(includeBase=True)
            if (scene["projectPath"] or None) != (self._project or None):
                raise GoPrevisError(f"The editor switched from {self._project or 'an untitled project'} to {scene['projectPath'] or 'an untitled project'} "
                                    f"while {self.name} was being written. Nothing more was written. Done so far: {result}")
            steps = self._compare(scene)
            batch, weight = [], 0
            for step in steps:
                if batch and weight + step.weight > self.BATCH:
                    break
                batch.append(step)
                weight += step.weight
            if not batch:
                break
            try:
                self.editor.edit(*_together([o for step in batch for o in step.operations]), revision=scene["revision"])
            except SceneChanged:
                continue  # Somebody works in the scene. Look at it again; what they changed stays.
            except GoPrevisError as error:
                if "timed out" in str(error) and stuck != len(steps):
                    stuck = len(steps)
                    continue
                raise GoPrevisError(f"{self.name}: {error}\nDone so far: {result}") from error
            result.batches += 1
            for step in batch:
                if step.kind and step.label not in getattr(result, step.kind):
                    getattr(result, step.kind).append(step.label)
        own = {p.id for p in self._parts.values()}
        for found in self.editor.check("ground", ids=[self._root.id])["problems"] if self._root.id in {o["id"] for o in scene["objects"]} else []:
            result.problems.setdefault(next(p.key for p in self._parts.values() if p.id == found["ids"][0]) if found["ids"][0] in own else found["names"][0], []).append(found["text"])
        touched = {*result.created, *result.updated}
        result.unchanged = [k for k in self._parts if k not in touched and k not in result.kept]
        return result

    def _compare(self, scene):
        """The steps that are still needed, in the order the editor takes them."""
        now = {o["id"]: o for o in scene["objects"]} | {c["id"]: c for c in scene["cameras"]}
        root = now.get(self._root.id)
        noted = (_note(root, self.name) or {}) if root else {}
        steps, self.result.kept, self._shown = [], {}, {}
        for part in (self._root, *self._parts.values()):
            there = now.get(part.id)
            if there is not None:
                steps.append(self._update(part, there))
            elif self.keep_manual and part.key in (noted.get("parts") or []):
                self.result.kept[part.label] = ["deleted"]
            else:
                steps.append(self._create(part))
        steps = [s for s in steps if s]
        self._bring_back_groups(steps, now)
        made = {o["id"] for step in steps for o in step.operations}
        steps += [step for part in self._parts.values() if part.follows and (step := self._follow(part, now, made))]

        wanted = {self._root.id, *(p.id for p in self._parts.values())}
        cameras = len(scene["cameras"])
        for id, there in now.items():
            note = _note(there, self.name)
            if note is None or id in wanted:
                continue
            if note["changed"] and self.keep_manual:
                self.result.kept[note["key"]] = ["no longer in the script", *map(_label, note["changed"])]
            elif "kind" in there or cameras > 1:
                cameras -= "kind" not in there
                steps.append(_Step(note["key"], [{"op": "remove_item", "id": id, "build": self._mark(note["key"])}], kind="removed"))
        return steps + self._compare_scene(noted.get("scene") or {})

    def _mark(self, key, mesh=None):
        return {"name": self.name, "key": key, **({"mesh": mesh} if mesh else {})}

    def _create(self, part):
        values = {k: v for k, v in part.values.items() if v is not None}
        operation, weight = {"id": part.id, **values, "build": self._mark(part.key, part.mesh)}, 10
        if part.camera:
            operation["op"] = "add_camera"
        elif part.form is None:
            operation["op"] = "create_group"
        elif isinstance(part.form, Shape):
            operation |= {"op": "create_shape", "type": part.form.type, "shape": part.form.values}
        elif (first := self._shown.get(part.mesh)) and (part.values["color"] or not first.values["color"]):
            operation |= {"op": "copy_object", "sourceId": first.id}  # The geometry travels once.
        else:
            operation |= {"op": "create_mesh", "geometry": part.form.geometry()}
            weight = len(part.form.vertices) + 50
            self._shown[part.mesh] = part
        return _Step(part.label, [operation], weight, "created" if part.key else None)

    def _update(self, part, there):
        """Writes the values that differ, except those that somebody changed."""
        base, note = there["base"], _note(there, self.name, part.key)
        by_hand, change, noticed, kept = set(note["changed"]) if note else set(), {}, {}, []
        own = self.keep_manual and base.get("ownModel")  # Somebody made it independent: its geometry stays.
        following, said = _follows(there), _follows(note)
        released = [axis for axis in said if axis not in part.follows and (not self.keep_manual or axis not in following or _same_follow(following[axis], said[axis]))]
        kept += [f"follow {axis}" for axis in said if axis not in part.follows and axis not in released]
        led = ["XYZ".index(axis) for axis in following if axis not in released]
        for name, wanted in part.values.items():
            if wanted is None:
                continue
            current = there["name"] if name == "name" else (base.get("parent") or "") if name == "parent" else base.get(name)
            written, same = note and note.get(name), _same_turn if name == "rotation" else _same
            if name == "position" and led:  # What follows a point is no business of `at`.
                wanted, written = _with(wanted, current, led), written and _with(written, current, led)
            if same(current, wanted):
                if (part.key, name) in self._followed:
                    kept.append(_label(name))
                elif not same(written, wanted):
                    noticed[name] = wanted
            elif self.keep_manual and (name in by_hand or written is None and current is not None or "parent" in by_hand and name in ("position", "rotation", "scale")):
                kept.append(_label(name))
            else:
                change[name] = wanted
        if "parent" in change:  # The place is written in the new group.
            change |= {k: part.values[k] for k in ("position", "rotation", "scale") if _label(k) not in kept}
        operations, weight, mark = [], 10, self._mark(part.key, part.mesh)
        operations += [{"op": "unfollow_point", "id": part.id, "axis": axis, "build": mark} for axis in released]

        if isinstance(part.form, Shape):
            shape, written = base.get("shape"), note and note.get("shape")
            if shape and shape["type"] == part.form.type:
                values = {}
                for name, wanted in part.form.values.items():
                    if _same(shape["values"].get(name), wanted):
                        if (part.key, name) in self._followed:
                            kept.append(name)
                        elif not _same((written or {}).get(name), wanted):
                            values[name] = wanted
                            noticed.setdefault("shape", values)
                    elif self.keep_manual and (name in by_hand or written is None):
                        kept.append(name)
                    elif own:
                        kept += [OWN] if OWN not in kept else []
                    else:
                        values[name] = wanted
                        change.setdefault("shape", values)
            elif self.keep_manual and (note is None or "shape" in by_hand):
                kept.append("shape")
            elif own:
                kept.append(OWN)
            else:
                change |= {"type": part.form.type, "shape": part.form.values}
        elif part.form is not None and (note is None or note.get("mesh") != part.mesh or "shape" in by_hand):
            if self.keep_manual and (note is None or "shape" in by_hand):
                kept.append("shape")
            elif own:
                kept.append(OWN)
            else:
                operations.append({"op": "replace_model", "id": part.id, "scope": "this", "geometry": part.form.geometry(), "build": mark})
                weight = len(part.form.vertices) + 50
        if kept:
            self.result.kept[part.label] = kept
        if change or noticed:
            operations.append({"op": "set_item", "id": part.id, **noticed, **change, "build": mark})
        return _Step(part.label, operations, weight, "updated" if change or weight > 10 or set(released) & set(following) else None) if operations else None

    def _follow(self, part, now, made):
        """Lets a part follow its points, except where somebody chose otherwise."""
        there, operations, kept, differs = now.get(part.id), [], self.result.kept.get(part.label, []), False
        if there is None and part.id not in made:
            return None
        following, said = _follows(there), _follows(there and _note(there, self.name, part.key))
        for axis, wanted in part.follows.items():
            source = next(p for p in self._parts.values() if p.id == wanted["sourceId"])
            current, written = following.get(axis), said.get(axis)
            if _same_follow(current, wanted):
                if _same_follow(written, wanted):
                    continue
            elif {"deleted", "shape"} & set(self.result.kept.get(source.label, [])) or self.keep_manual and (
                    not _same_follow(current, written) or there and axis in (there["base"].get("positionKeys") or [])):
                kept.append(f"follow {axis}")
                continue
            else:
                differs = True
            operations.append({"op": "follow_point", "id": part.id, "axis": axis, **wanted, "overwrite": True, "build": self._mark(part.key, part.mesh)})
        if kept:
            self.result.kept[part.label] = kept
        return _Step(part.label, operations, kind="updated" if there and differs else None) if operations else None

    def _bring_back_groups(self, steps, now):
        """A group that somebody deleted is needed again when something new goes into it."""
        made = {o["id"] for step in steps for o in step.operations}
        groups = {p.id: p for p in self._parts.values() if p.form is None and not p.camera}
        for step in list(steps):
            missing = [o["parent"] for o in step.operations if o.get("parent") and o["parent"] not in now and o["parent"] not in made]
            while missing:
                part = groups[missing.pop()]
                self.result.kept.pop(part.label, None)
                steps.insert(1 if steps[0].label == WHOLE else 0, self._create(part))
                made.add(part.id)
                if part.values["parent"] not in now and part.values["parent"] not in made:
                    missing.append(part.values["parent"])

    def _compare_scene(self, noted):
        """The ground and the light, as the last step: the editor takes values after new parts."""
        if not self._scene:
            return []
        current = {p["path"]: p["value"] for p in self.editor.call("get_properties", id="scene")["properties"]}
        operations, differs = [], False
        for path, wanted in self._scene.items():
            written, value = noted.get(path), current.get(path)
            # The first time the project's own setting gives way; later only a value from here does.
            if self.keep_manual and written is not None and not _same(value, written) and not _same(value, wanted):
                self.result.kept.setdefault(SCENE, []).append(path)
            elif not (_same(value, wanted) and _same(written, wanted)):
                differs = differs or not _same(value, wanted)
                operations.append({"op": "set_property", "id": "scene", "path": path, "value": wanted, "build": self._mark("")})
        return [_Step(SCENE, operations, 0, "updated" if differs else None)] if operations else []


def _note(there, build, key=None):
    """What the editor keeps about a part that this set wrote."""
    note = there["base"].get("built")
    return note if note and note["build"] == build and key in (None, note["key"]) else None


def _follows(item):
    return {f["axis"]: f for f in (item or {}).get("follows") or []}


def _same_follow(first, second):
    if first is None or second is None:
        return first is second
    return first["sourceId"] == second["sourceId"] and first["point"] == second["point"] and _same(first["offset"], second["offset"])


def _with(position, current, axes):
    return [current[i] if i in axes else v for i, v in enumerate(position)]


def _together(operations):
    """Parts that get the same new shape get it in one operation, so the geometry travels once."""
    first, kept = {}, []
    for operation in operations:
        if operation["op"] == "replace_model":
            leader = first.setdefault(operation["build"]["mesh"], operation)
            if leader is not operation:
                leader.setdefault("alsoIds", []).append(operation["id"])
                continue
        kept.append(operation)
    return kept


def _label(name):
    return {"focalLength": "lens", "parent": "group"}.get(name, name)


def _size(scale):
    return (float(scale),) * 3 if np.isscalar(scale) else tuple(map(float, scale))


def _half(angle):
    return (angle + 180) % 360 - 180


def _same(first, second):
    if first is None or second is None or isinstance(first, str) or isinstance(second, str):
        return first == second
    a, b = np.atleast_1d(np.array(first, float)), np.atleast_1d(np.array(second, float))
    return a.shape == b.shape and bool((np.abs(a - b) <= 1e-4 + 1e-6 * np.abs(b)).all())


def _same_turn(first, second):
    if first is None or second is None:
        return first is second
    return all(abs(_half(a - b)) <= 1e-3 for a, b in zip(first, second))


def _rounded(values):
    clean = lambda v: round(float(v), 6) + 0.0
    return {k: v if v is None or isinstance(v, str) else [clean(x) for x in v] if np.ndim(v) else clean(v) for k, v in values.items()}


def _turned(angles, turn):
    """Turning around Y comes last in the editor's order, so it only adds to Y."""
    return (angles[0], _half(angles[1] + turn), angles[2])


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
