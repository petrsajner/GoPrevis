"""Shapes for previs sets. Metres and degrees; every shape stands on Y = 0 around the Y axis.

Angles around Y start at +Z, towards the camera, and grow to +X, to the right.
"""
from dataclasses import dataclass
import warnings

import numpy as np

from .mesh import Mesh, Place


# ---- Shapes the editor can edit ----

@dataclass(frozen=True)
class Shape:
    """A shape that the editor makes from numbers. They can be changed in Properties and read back from the scene."""
    type: str
    values: dict

    def height_at(self, distance):
        """How high the surface is at this distance from the middle, without ribs. For parts that hang from a dome or stand on it."""
        return self.values["height"] * max(0.0, 1 - (distance / self.values["radius"]) ** 2) ** 0.5


def dome(radius, height, ribs=0, rib_depth=0.03, thickness=0, sides=64, rings=16, smooth=40):
    """A dome on its lower ring, with ribs around it. Its values stay editable in the editor; for a mesh of your own use lathe().

    rib_depth is a part of the radius, thickness 0 is a solid dome with a floor, smooth is an angle in degrees.
    """
    values = dict(radius=radius, height=height, ribs=int(ribs), ribDepth=rib_depth, thickness=thickness, sides=int(sides), rings=int(rings), smooth=smooth)
    return Shape("dome", {k: v if isinstance(v, int) else round(float(v), 6) for k, v in values.items()})


# ---- Solids ----

def box(width, height, depth, bevel=0, segments=3):
    """A box. bevel is the radius of rounded edges; as large as half the shortest side it makes a cushion or a pill."""
    size = _positive(width=width, height=height, depth=depth)
    bevel = _bevel(bevel, size.min() / 2, "half of the shortest side")
    if bevel == 0:
        steps = [np.array([-s / 2, s / 2]) for s in size]
    else:
        # Points that divide the rounded edge evenly by angle.
        edge = bevel * (1 - np.tan(np.radians(np.linspace(45, 0, int(segments) + 1))))
        steps = [np.unique(np.round(np.concatenate((edge - s / 2, s / 2 - edge)), 9)) for s in size]
    vertices, triangles = [], []
    for axis in range(3):
        u, v = (axis + 1) % 3, (axis + 2) % 3
        across, along = np.meshgrid(steps[u], steps[v], indexing="ij")
        for side in (-1, 1):
            face = np.zeros((across.size, 3))
            face[:, axis], face[:, u], face[:, v] = side * size[axis] / 2, across.ravel(), along.ravel()
            triangles.append(_grid(len(steps[u]), len(steps[v]), side > 0) + sum(map(len, vertices)))
            vertices.append(face)
    vertices = np.vstack(vertices)
    if bevel:
        inner = np.clip(vertices, bevel - size / 2, size / 2 - bevel)
        away = vertices - inner
        vertices = inner + away * bevel / np.linalg.norm(away, axis=1, keepdims=True)
    return Mesh(vertices + (0, size[1] / 2, 0), np.vstack(triangles), smooth=50 if bevel else 30)


def cylinder(radius, height, top=None, bevel=0, sides=48, segments=3):
    """A cylinder. top is another radius for the upper end; 0 makes a cone."""
    _positive(height=height)
    top = radius if top is None else top
    bevel = _bevel(bevel, min(height / 2, max(radius, top)), "half of the height or the radius")
    turn = np.radians(np.linspace(0, 90, int(segments) + 1)) if bevel else np.zeros(1)
    low = [(max(radius - bevel, 0) + min(bevel, radius) * np.sin(a), bevel * (1 - np.cos(a))) for a in turn]
    high = [(max(top - bevel, 0) + min(bevel, top) * np.cos(a), height - bevel * (1 - np.sin(a))) for a in turn]
    return lathe([(0, 0), *low, *high, (0, height)], sides=sides, smooth=50 if bevel else 40)


def sphere(radius, sides=48, rings=24):
    """A ball lying on Y = 0. Squash it with scaled(1, 0.4, 1)."""
    _positive(radius=radius)
    angle = np.linspace(-np.pi / 2, np.pi / 2, int(rings) + 1)
    profile = np.column_stack((radius * np.cos(angle), radius + radius * np.sin(angle)))
    profile[[0, -1], 0] = 0
    return lathe(profile, sides=sides)


def stairs(steps, width, rise, run):
    """Steps climbing away from the camera, towards -Z. The front edge of the lowest one is at Z = 0."""
    _positive(steps=steps, width=width, rise=rise, run=run)
    outline = [(0, 0)]
    for i in range(int(steps)):
        outline += [(i * run, (i + 1) * rise), ((i + 1) * run, (i + 1) * rise)]
    return extrude(outline + [(int(steps) * run, 0)], width).turned(90)


def extrude(outline, depth):
    """A flat outline of (x, y) points given a thickness along Z, half of it on each side."""
    _positive(depth=depth)
    points = _outline(outline)
    count = len(points)
    face = _fill(points)
    front = np.column_stack((points, np.full(count, depth / 2)))
    back = front * (1, 1, -1)
    ring = np.vstack((points, points[:1]))
    length = np.concatenate(([0], np.cumsum(np.linalg.norm(np.diff(ring, axis=0), axis=1))))
    wall = np.vstack([np.column_stack((ring, np.full(count + 1, z))) for z in (depth / 2, -depth / 2)])
    wall_uv = np.vstack([np.column_stack((length, np.full(count + 1, v))) for v in (0, depth)])
    return Mesh(np.vstack((front, back, wall)), np.vstack((face, face[:, ::-1] + count, _grid(2, count + 1, True) + 2 * count)),
                np.vstack((points, points * (-1, 1), wall_uv)), smooth=30)


def lathe(profile, sides=48, sweep=360, start=0, ribs=0, rib_depth=0.1, smooth=40):
    """A profile of (radius, height) points turned around the Y axis.

    A profile that starts and ends on the axis, or returns to its first point, is solid; with a smaller sweep it gets its cut faces.
    ribs pleats the surface; rib_depth is a fraction of the radius.
    Faces look away from the profile's inside. For a vault seen from below use flipped().
    """
    points = np.array(profile, float).reshape(-1, 2)
    if len(points) and points[:, 0].min() < 0:
        raise ValueError(f"Point {int(points[:, 0].argmin())} of the profile has a negative radius: {points[:, 0].min():g}.")
    points = points[np.concatenate(([True], np.linalg.norm(np.diff(points, axis=0), axis=1) > 1e-9))] if len(points) else points
    if len(points) < 2:
        raise ValueError("A profile needs at least two different (radius, height) points.")
    loop = len(points) > 3 and np.allclose(points[0], points[-1])
    if loop:
        points[-1] = points[0]
    solid = loop or points[0, 0] < 1e-9 and points[-1, 0] < 1e-9
    full = abs(sweep) >= 360 - 1e-9
    # Going up at the outside is counterclockwise; the axis closes the shape.
    outside = _area(np.vstack((points, [(0, points[-1, 1]), (0, points[0, 1])]) if not loop else points)) >= 0
    sides = max(3 if full else 1, int(sides), int(ribs) * 8)
    angle = np.linspace(0, np.radians(360 if full else sweep), sides + 1)
    wave = 1 + rib_depth * np.cos(ribs * angle) if ribs else np.ones(sides + 1)
    if full:
        wave[-1] = wave[0]
    direction = angle + np.radians(start)
    sin, cos = np.sin(direction), np.cos(direction)
    if full:
        sin[-1], cos[-1] = sin[0], cos[0]
    radius = points[:, :1] * wave
    grid = np.stack((radius * sin, np.repeat(points[:, 1:], sides + 1, 1), radius * cos), -1)
    along = np.concatenate(([0], np.cumsum(np.linalg.norm(np.diff(points, axis=0), axis=1))))
    uvs = np.stack(np.broadcast_arrays(angle * points[:, 0].max(), along[:, None]), -1)
    backwards = outside != (sweep >= 0)
    vertices, uvs, triangles = [grid.reshape(-1, 3)], [uvs.reshape(-1, 2)], [_grid(len(points), sides + 1, backwards)]
    if solid and not full:
        ring = points[:-1] if loop else points
        reverse = _area(ring) < 0
        for column in (0, -1):
            cut = ring[:, :1] * wave[column]
            face = _fill(np.hstack((cut, ring[:, 1:])))
            triangles.append((face if ((column == 0) != (sweep >= 0)) == reverse else face[:, ::-1]) + sum(map(len, vertices)))
            vertices.append(np.hstack((cut * sin[column], ring[:, 1:], cut * cos[column])))
            uvs.append(ring)
    return Mesh(np.vstack(vertices), np.vstack(triangles), np.vstack(uvs), smooth).clean()


# ---- Curves ----

def spline(points, closed=False, steps=12):
    """A smooth curve through points, steps between each two. 3D points give a path, (radius, height) points a rounded profile."""
    if len(points) and all(len(p) == 2 for p in points):
        return spline([(x, y, 0) for x, y in points], closed, steps)[:, :2]
    points = _path(points)
    if closed and np.allclose(points[0], points[-1]):
        points = points[:-1]
    if len(points) < 3:
        return points
    around_ = np.vstack((points[-1], points, points[:2])) if closed else np.vstack((2 * points[0] - points[1], points, 2 * points[-1] - points[-2]))
    result = []
    for a, b, c, d in zip(around_, around_[1:], around_[2:], around_[3:]):
        # Centripetal Catmull-Rom: no loops or overshoot between unevenly spaced points.
        t = np.concatenate(([0], np.cumsum(np.sqrt(np.linalg.norm(np.diff((a, b, c, d), axis=0), axis=1)))))
        u = np.linspace(t[1], t[2], int(steps), endpoint=False)[:, None]
        mix = lambda p, q, i, j: ((t[j] - u) * p + (u - t[i]) * q) / (t[j] - t[i])
        ab, bc, cd = mix(a, b, 0, 1), mix(b, c, 1, 2), mix(c, d, 2, 3)
        result.append(mix(mix(ab, bc, 0, 2), mix(bc, cd, 1, 3), 1, 2))
    return np.vstack((*result, points[:1] if closed else points[-1:]))


def arc(radius, start=0, sweep=180, y=0, sides=48):
    """Points of an arc around the Y axis, a path for sweep() or tube()."""
    angle = np.radians(start + np.linspace(0, sweep, int(sides) + 1))
    points = np.column_stack((radius * np.sin(angle), np.full(len(angle), y), radius * np.cos(angle)))
    if abs(abs(sweep) - 360) < 1e-9:
        points[-1] = points[0]
    return points


def circle(radius, y=0, sides=64):
    """A closed circle around the Y axis, a path for sweep() or tube()."""
    return arc(radius, 0, 360, y, sides)


def oval(radius_x, radius_z=None, y=0, ribs=0, rib_depth=0.1, sides=64, at=(0, 0)):
    """A horizontal ring, a section for loft(). ribs pleats it; at is its middle (x, z)."""
    sides = max(int(sides), int(ribs) * 8)
    radius_z = radius_x if radius_z is None else radius_z
    # Equal steps along the edge, so pleats of a long oval do not crowd at its ends.
    fine = np.linspace(0, 2 * np.pi, 2049)
    edge = np.concatenate(([0], np.cumsum(np.hypot(np.diff(radius_x * np.sin(fine)), np.diff(radius_z * np.cos(fine))))))
    share = np.linspace(0, 1, sides, endpoint=False)
    angle = np.interp(share * edge[-1], edge, fine) if radius_x != radius_z and edge[-1] > 0 else share * 2 * np.pi
    x, z = np.sin(angle), np.cos(angle)
    # A pleat goes straight out from the edge, as deep all the way round.
    out = np.column_stack((radius_z * x, radius_x * z))
    length = np.linalg.norm(out, axis=1, keepdims=True)
    out = np.divide(out, length, out=np.column_stack((x, z)), where=length > 0)
    deep = min(radius_x, radius_z) * rib_depth * np.cos(ribs * share * 2 * np.pi)[:, None] * out if ribs else np.zeros((sides, 2))
    return np.column_stack((at[0] + radius_x * x + deep[:, 0], np.full(sides, y), at[1] + radius_z * z + deep[:, 1]))


# ---- Surfaces along curves ----

def sweep(section, path, scale=1, upright=True, smooth=40):
    """A closed section of (right, up) points led along a path. A path that returns to its first point closes.

    scale    a number, or one for every point of the path
    upright  keep the section level, like a handrail. Vertical paths and upright=False follow the curve without twisting.
    """
    outline, path = _outline(section), _path(path)
    closed = len(path) > 3 and np.allclose(path[0], path[-1])
    if closed:
        path = path[:-1]
    count = len(path)
    ahead = np.roll(path, -1, 0) - path
    if not closed:
        ahead[-1] = ahead[-2]
    ahead /= np.linalg.norm(ahead, axis=1, keepdims=True)
    behind = np.roll(ahead, 1, 0)
    if not closed:
        behind[0] = ahead[0]
    tangent = ahead + behind
    length = np.linalg.norm(tangent, axis=1, keepdims=True)
    tangent = np.where(length > 1e-6, tangent / np.maximum(length, 1e-12), ahead)
    if upright and np.abs(tangent[:, 1]).max() < 0.999:
        right = np.cross(tangent, (0, 1, 0))
        right /= np.linalg.norm(right, axis=1, keepdims=True)
    else:
        right = _untwisted(path, tangent, closed)
    up = np.cross(right, tangent)
    # A mitred corner is longer than the section, so the width holds between corners.
    bend = ahead - behind
    size = np.linalg.norm(bend, axis=1, keepdims=True)
    bend = np.divide(bend, size, out=np.zeros_like(bend), where=size > 1e-9)
    stretch = 1 / np.maximum(np.sqrt(np.maximum(0, 1 - (size / 2) ** 2)), 0.25) - 1
    offset = (outline[None, :, :1] * right[:, None] + outline[None, :, 1:] * up[:, None]) * np.broadcast_to(np.asarray(scale, float).reshape(-1, 1, 1), (count, 1, 1))
    offset += bend[:, None] * (np.einsum("ijk,ik->ij", offset, bend) * stretch)[..., None]
    rings = path[:, None] + offset
    if closed:
        rings = np.concatenate((rings, rings[:1]))
    return _skin(rings, smooth, caps=not closed)


def tube(path, radius, sides=12, scale=1):
    """A round bar, rope or pipe along a path."""
    _positive(radius=radius)
    angle = np.linspace(0, 2 * np.pi, int(sides), endpoint=False)
    return sweep(np.column_stack((radius * np.cos(angle), radius * np.sin(angle))), path, scale, upright=False)


def loft(sections, steps=1, caps=True, smooth=40):
    """A surface over closed sections of 3D points, such as oval(). The first and the last one stay exactly where they are.

    steps  more than 1 rounds the way between sections without bulging past them, for curtains and cushions
    """
    rings = [np.array(s, float).reshape(-1, 3) for s in sections]
    rings = [r[:-1] if len(r) > 3 and np.allclose(r[0], r[-1]) else r for r in rings]
    if len(rings) < 2 or min(map(len, rings)) < 3:
        raise ValueError("A loft needs at least two sections of three or more points.")
    count = max(map(len, rings))
    rings = np.stack([r if len(r) == count else _resampled(r, count) for r in rings])
    return _outward(_skin(_between(rings, int(steps)) if steps > 1 else rings, smooth, caps), rings)


# ---- Repeating ----

def around(count, radius, start=0, sweep=360, y=0, skip=(), face=True):
    """Places on a circle or an arc. A full circle does not repeat its first place; an arc has one at each end.

    skip  numbers of the places to leave out, from 0
    face  turn every copy so that its +Z looks away from the middle
    """
    full = abs(abs(sweep) - 360) < 1e-9
    step = sweep / (count if full else max(count - 1, 1))
    return [Place((radius * float(np.sin(np.radians(a))), y, radius * float(np.cos(np.radians(a)))), a if face else 0)
            for i in range(int(count)) if i not in skip for a in [start + i * step]]


def in_line(count, step, start=(0, 0, 0), turn=0, skip=()):
    """Places in a row. step is the (x, y, z) from one to the next."""
    return [Place(tuple(float(s + i * d) for s, d in zip(start, step)), turn) for i in range(int(count)) if i not in skip]


# ---- Inside ----

def _positive(**values):
    for name, value in values.items():
        if not value > 0:
            raise ValueError(f"{name} must be more than zero, not {value}.")
    return np.array(list(values.values()), float)


def _bevel(bevel, most, limit):
    if bevel > most:
        warnings.warn(f"bevel {bevel:g} is more than {limit}, so {most:g} is used.", stacklevel=3)
    return min(max(bevel, 0), most)


def _path(points):
    points = np.array(points, float)
    if points.size and (points.ndim != 2 or points.shape[1] != 3):
        raise ValueError("A path is a list of (x, y, z) points.")
    points = points[np.concatenate(([True], np.linalg.norm(np.diff(points, axis=0), axis=1) > 1e-9))] if len(points) else points
    if len(points) < 2:
        raise ValueError("A path needs at least two different points.")
    return points


def _area(points):
    x, y = points.T
    return float((x * np.roll(y, -1) - np.roll(x, -1) * y).sum()) / 2


def _outline(points):
    """Counterclockwise, without repeated points."""
    points = np.array(points, float)
    if points.ndim != 2 or points.shape[1] != 2:
        raise ValueError("An outline is a list of points with two numbers.")
    points = points[np.linalg.norm(points - np.roll(points, 1, 0), axis=1) > 1e-9]
    if len(points) < 3 or abs(_area(points)) < 1e-12:
        raise ValueError("An outline needs at least three points that enclose an area.")
    return points if _area(points) > 0 else points[::-1]


def _grid(rows, columns, reverse):
    """Triangles between rows of points. Forward: next column first, then next row."""
    a = (np.arange(rows - 1)[:, None] * columns + np.arange(columns - 1)).ravel()
    b, c, d = a + 1, a + columns + 1, a + columns
    quads = np.stack((a, b, c, a, c, d) if not reverse else (a, c, b, a, d, c), 1)
    return quads.reshape(-1, 3)


def _check_crossing(points):
    ends = np.roll(points, -1, 0)
    side = lambda o, p, q: (p[..., 0] - o[..., 0]) * (q[..., 1] - o[..., 1]) - (p[..., 1] - o[..., 1]) * (q[..., 0] - o[..., 0])
    a, b, c, d = points[:, None], ends[:, None], points[None], ends[None]
    tiny = abs(_area(points)) * 1e-9
    apart = lambda first, second: (first > tiny) & (second < -tiny) | (first < -tiny) & (second > tiny)
    crossed = np.argwhere(apart(side(a, b, c), side(a, b, d)) & apart(side(c, d, a), side(c, d, b)))
    if len(crossed):
        first, second = sorted(crossed[0].tolist())
        raise ValueError(f"The outline crosses itself, so it cannot be filled: the sides after points {first} and {second} meet.")


def _fill(points):
    """Triangles of a simple outline, concave as well. They turn the way the outline does."""
    _check_crossing(points)
    ring = list(range(len(points)))
    turn = 1 if _area(points) >= 0 else -1
    cross = lambda o, p, q: turn * ((p[..., 0] - o[..., 0]) * (q[..., 1] - o[..., 1]) - (p[..., 1] - o[..., 1]) * (q[..., 0] - o[..., 0]))
    tiny = abs(_area(points)) * 1e-10
    triangles = []
    while len(ring) > 3:
        ids = np.array(ring)
        before, here, after = points[np.roll(ids, 1)], points[ids], points[np.roll(ids, -1)]
        corner = cross(before, here, after)
        chosen = None
        for i in np.flatnonzero(corner > tiny):
            a, b, c = before[i], here[i], after[i]
            inside = (cross(a, b, here) >= -tiny) & (cross(b, c, here) >= -tiny) & (cross(c, a, here) >= -tiny)
            touching = (np.abs(here - a).sum(1) < 1e-12) | (np.abs(here - b).sum(1) < 1e-12) | (np.abs(here - c).sum(1) < 1e-12)
            if not (inside & ~touching).any():
                chosen = i
                break
        if chosen is None:
            straight = np.flatnonzero(np.abs(corner) <= tiny)
            if not len(straight):
                raise ValueError("The outline touches or crosses itself, so it cannot be filled.")
            chosen = straight[0]
        else:
            triangles.append((ids[chosen - 1], ids[chosen], ids[(chosen + 1) % len(ids)]))
        del ring[chosen]
    triangles.append(tuple(ring))
    return np.array(triangles)


def _untwisted(path, tangent, closed):
    """Sideways directions that turn no more than the path does (double reflection)."""
    start = np.cross(tangent[0], (0, 1, 0) if abs(tangent[0, 1]) < 0.99 else (0, 0, 1))
    right = [start / np.linalg.norm(start)]
    count = len(path)
    for i in range(count if closed else count - 1):
        j = (i + 1) % count
        first = path[j] - path[i]
        r = right[-1] - 2 / first.dot(first) * first.dot(right[-1]) * first
        t = tangent[i] - 2 / first.dot(first) * first.dot(tangent[i]) * first
        second = tangent[j] - t
        right.append(r if second.dot(second) < 1e-18 else r - 2 / second.dot(second) * second.dot(r) * second)
    if closed:
        # What is left over after one round is spread along the way.
        last, axis = right.pop(), tangent[0]
        miss = np.arctan2(np.cross(last, right[0]).dot(axis), last.dot(right[0]))
        for i, r in enumerate(right):
            a = miss * i / count
            right[i] = r * np.cos(a) + np.cross(tangent[i], r) * np.sin(a)
    return np.array(right)


def _skin(rings, smooth, caps):
    rows, count, _ = rings.shape
    grid = np.concatenate((rings, rings[:, :1]), 1)
    along = np.concatenate(([0], np.cumsum(np.linalg.norm(np.diff(grid, axis=0), axis=2).mean(1))))
    wide = np.linalg.norm(np.diff(grid, axis=1), axis=2).max(0)
    uvs = np.stack(np.broadcast_arrays(np.concatenate(([0], np.cumsum(wide))), along[:, None]), -1)
    vertices, uvs, triangles = [grid.reshape(-1, 3)], [uvs.reshape(-1, 2)], [_grid(rows, count + 1, True)]
    if caps:
        for row, reverse in ((0, False), (-1, True)):
            ring = rings[row]
            if np.ptp(ring, axis=0).max() < 1e-9:
                continue
            middle = ring - ring.mean(0)
            _, _, axes = np.linalg.svd(middle, full_matrices=False)
            flat = middle @ axes[:2].T
            if abs(_area(flat)) < 1e-14:
                continue
            face = _fill(flat)
            # Seen along the path the section turns counterclockwise, so its first cap faces back.
            triangles.append((face[:, ::-1] if reverse else face) + sum(map(len, vertices)))
            vertices.append(ring)
            uvs.append(flat)
    return Mesh(np.vstack(vertices), np.vstack(triangles), np.vstack(uvs), smooth).clean()


def _outward(mesh, rings):
    """Faces away from the middle, whichever way the sections run."""
    volume = lambda a, b, c: float(np.einsum("ij,ij->", a, np.cross(b, c)))
    points = mesh.vertices - rings.reshape(-1, 3).mean(0)
    total = volume(*(points[mesh.triangles[:, i]] for i in range(3)))
    if abs(total) < 1e-12:
        return mesh
    return mesh.flipped() if total < 0 else mesh


def _resampled(ring, count):
    line = np.vstack((ring, ring[:1]))
    length = np.concatenate(([0], np.cumsum(np.linalg.norm(np.diff(line, axis=0), axis=1))))
    at = np.linspace(0, length[-1], count, endpoint=False)
    return np.column_stack([np.interp(at, length, line[:, i]) for i in range(3)])


def _between(rings, steps):
    """Monotone cubic interpolation (PCHIP): smooth, and never past a section."""
    way = np.maximum(np.linalg.norm(np.diff(rings, axis=0), axis=2).mean(1), 1e-9)
    slope = np.diff(rings, axis=0) / way[:, None, None]
    speed = np.empty_like(rings)
    speed[0], speed[-1] = slope[0], slope[-1]
    if len(rings) > 2:
        a, b = slope[:-1], slope[1:]
        w1, w2 = (2 * way[1:] + way[:-1])[:, None, None], (way[1:] + 2 * way[:-1])[:, None, None]
        same = a * b > 0
        safe = lambda v: np.where(same, v, 1)
        speed[1:-1] = np.where(same, (w1 + w2) / (w1 / safe(a) + w2 / safe(b)), 0)
    result = []
    for i in range(len(rings) - 1):
        t = np.linspace(0, 1, steps, endpoint=False)[:, None, None]
        h = way[i]
        result.append((1 + 2 * t) * (1 - t) ** 2 * rings[i] + t * (1 - t) ** 2 * h * speed[i]
                      + t ** 2 * (3 - 2 * t) * rings[i + 1] + t ** 2 * (t - 1) * h * speed[i + 1])
    return np.concatenate((*result, rings[-1:]))
