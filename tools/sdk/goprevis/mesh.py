"""Triangle meshes in metres, Y up, faces counterclockwise seen from outside."""
from dataclasses import dataclass, field, replace
import hashlib

import numpy as np


@dataclass(frozen=True)
class Place:
    """Where a repeated part stands: a position and a turn around Y in degrees."""
    position: tuple
    turn: float = 0


def rotation(degrees):
    """The matrix of an editor rotation (X, Y, Z in degrees, applied in the order Y, X, Z). A number turns around Y."""
    x, y, z = np.radians((0, degrees, 0) if np.isscalar(degrees) else degrees)
    cx, sx, cy, sy, cz, sz = np.cos(x), np.sin(x), np.cos(y), np.sin(y), np.cos(z), np.sin(z)
    return (np.array([[cy, 0, sy], [0, 1, 0], [-sy, 0, cy]]) @ np.array([[1, 0, 0], [0, cx, -sx], [0, sx, cx]])
            @ np.array([[cz, -sz, 0], [sz, cz, 0], [0, 0, 1]]))


@dataclass(frozen=True, eq=False)
class Mesh:
    """Shapes return meshes. Every method returns a new one.

    smooth  faces meeting at a smaller angle in degrees look like one curved surface; 0 keeps them flat
    sharp   pairs of vertex indices whose edge stays sharp whatever its angle
    """
    vertices: np.ndarray
    triangles: np.ndarray
    uvs: np.ndarray | None = None
    smooth: float = 40
    sharp: np.ndarray = field(default_factory=lambda: np.zeros((0, 2), int))

    def __post_init__(self):
        put = lambda name, value, kind, width: object.__setattr__(self, name, np.asarray(value, kind).reshape(-1, width))
        put("vertices", self.vertices, float, 3)
        put("triangles", self.triangles, int, 3)
        put("sharp", self.sharp, int, 2)
        if self.uvs is not None:
            put("uvs", self.uvs, float, 2)
            if len(self.uvs) != len(self.vertices):
                raise ValueError(f"{len(self.uvs)} UVs for {len(self.vertices)} vertices. Give one pair per vertex.")
        if not np.isfinite(self.vertices).all():
            raise ValueError("A vertex is not a finite number. Check the sizes given to the shape.")
        for name, rows in (("Triangle", self.triangles), ("Sharp edge", self.sharp)):
            wrong = np.flatnonzero(((rows < 0) | (rows >= len(self.vertices))).any(1))
            if len(wrong):
                raise ValueError(f"{name} {wrong[0]} uses a vertex outside 0-{len(self.vertices) - 1}: {rows[wrong[0]].tolist()}.")

    # ---- Placing ----

    def moved(self, x=0, y=0, z=0):
        """By three numbers, or by one (x, y, z)."""
        if not np.isscalar(x):
            x, y, z = x
        return replace(self, vertices=self.vertices + (x, y, z))

    def turned(self, degrees):
        """Around Y by a number, or by (X, Y, Z) like the editor's rotation."""
        return replace(self, vertices=self.vertices @ rotation(degrees).T)

    def scaled(self, x, y=None, z=None):
        """By one number, by three, or by one (x, y, z)."""
        if not np.isscalar(x):
            x, y, z = x
        size = (x, x, x) if y is None and z is None else (x, 1 if y is None else y, 1 if z is None else z)
        result = replace(self, vertices=self.vertices * size)
        return result.flipped() if np.prod(size) < 0 else result

    def centered(self):
        """Origin in the middle of the shape instead of under it."""
        return self.moved(*-(self.vertices.min(0) + self.vertices.max(0)) / 2)

    def flipped(self):
        """Faces seen from the other side, for example a room or a vault from inside."""
        return replace(self, triangles=self.triangles[:, ::-1])

    def with_smooth(self, degrees):
        return replace(self, smooth=degrees)

    def repeat(self, places):
        """One mesh with a copy on every place. See around() and in_line()."""
        return join(self.turned(p.turn).moved(*p.position) for p in map(as_place, places))

    def __add__(self, other):
        return join((self, other))

    # ---- Checking ----

    @property
    def size(self):
        return self.vertices.max(0) - self.vertices.min(0)

    def clean(self):
        """Without triangles that have no area and vertices that nothing uses. Six decimals, like the editor receives it."""
        points = np.round(self.vertices, 6).astype(np.float32).astype(float)
        a, b, c = (points[self.triangles[:, i]] for i in range(3))
        cross = np.cross(b - a, c - a)
        keep = (cross ** 2).sum(1) > 1e-11 * ((b - a) ** 2).sum(1) * ((c - a) ** 2).sum(1)
        triangles = self.triangles[keep]
        used = np.unique(triangles)
        index = np.full(len(points), -1)
        index[used] = np.arange(len(used))
        sharp = index[self.sharp] if len(self.sharp) else self.sharp
        return replace(self, vertices=np.round(self.vertices[used], 6), triangles=index[triangles],
                       uvs=None if self.uvs is None else self.uvs[used], sharp=sharp[(sharp >= 0).all(1)])

    def problems(self):
        """What will look wrong, as sentences. Empty for a sound mesh."""
        found = []
        mesh = self.clean()
        if not len(mesh.triangles):
            return ["The mesh has no triangle with an area."]
        lost = len(self.triangles) - len(mesh.triangles)
        if lost:
            found.append(f"{lost} triangles have no area and are left out.")
        place = _places(mesh.vertices)
        edges = place[mesh.triangles[:, [0, 1, 1, 2, 2, 0]].reshape(-1, 2)]
        _, times = np.unique(edges, axis=0, return_counts=True)
        if (times > 1).any():
            found.append(f"Along {int((times > 1).sum())} edges neighbouring faces point to opposite sides, or a face is there twice.")
        return found

    def key(self):
        """Changes when the shape does."""
        digest = hashlib.sha256(repr((float(self.smooth), self.vertices.shape, self.triangles.shape)).encode())
        for part in (np.round(self.vertices, 5) + 0.0, self.triangles, self.sharp, np.zeros(0) if self.uvs is None else np.round(self.uvs, 4) + 0.0):
            digest.update(part.tobytes())
        return digest.hexdigest()[:24]

    def geometry(self):
        """The geometry of create_mesh and replace_model."""
        data = {"vertices": self.vertices.tolist(), "triangles": self.triangles.ravel().tolist(), "smoothAngle": float(self.smooth)}
        if self.uvs is not None:
            data["uvs"] = np.round(self.uvs, 5).tolist()
        if len(self.sharp):
            data["sharpEdges"] = self.sharp.tolist()
        return data

    def _keeping_edges(self, smooth):
        """The same look under a larger smoothing angle: edges that were sharp are marked."""
        if smooth <= self.smooth or not len(self.triangles):
            return replace(self, smooth=smooth)
        a, b, c = (self.vertices[self.triangles[:, i]] for i in range(3))
        cross = np.cross(b - a, c - a)
        length = np.linalg.norm(cross, axis=1, keepdims=True)
        normals = np.divide(cross, length, out=np.zeros_like(cross), where=length > 0)
        edges = self.triangles[:, [0, 1, 1, 2, 2, 0]].reshape(-1, 2)
        keys = np.sort(_places(self.vertices)[edges], axis=1)
        order = np.lexsort(keys.T)
        same = (keys[order][1:] == keys[order][:-1]).all(1)
        first, second = order[:-1][same], order[1:][same]
        angle = np.einsum("ij,ij->i", normals[first // 3], normals[second // 3])
        return replace(self, smooth=smooth, sharp=np.vstack((self.sharp, edges[first[angle < np.cos(np.radians(self.smooth)) - 1e-6]])))


def _places(points):
    """One number for all vertices in the same place."""
    return np.unique(np.round(points, 5) + 0.0, axis=0, return_inverse=True)[1].reshape(-1)


def as_place(value):
    return value if isinstance(value, Place) else Place(tuple(value))


def join(meshes):
    """Several meshes as one part."""
    meshes = list(meshes)
    if not meshes:
        raise ValueError("There is nothing to join.")
    smooth = max(m.smooth for m in meshes)
    meshes = [m._keeping_edges(smooth) for m in meshes]
    first = np.cumsum([0] + [len(m.vertices) for m in meshes])
    return Mesh(np.vstack([m.vertices for m in meshes]), np.vstack([m.triangles + n for m, n in zip(meshes, first)]),
                np.vstack([m.uvs for m in meshes]) if all(m.uvs is not None for m in meshes) else None, smooth,
                np.vstack([m.sharp + n for m, n in zip(meshes, first)]))
