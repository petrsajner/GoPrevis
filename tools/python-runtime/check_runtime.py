"""GoPrevis Setup and the editor run this with the private venv's python.exe -I -B."""
import io
import json
import platform
import struct
import sys
from pathlib import Path


def check():
    root = Path(__file__).resolve().parent
    expected = json.loads((root / "runtime.json").read_text(encoding="utf-8"))
    venv = root / "venv"
    if (Path(sys.executable).resolve() != venv / "Scripts/python.exe"
            or Path(sys.prefix).resolve() != venv or Path(sys.base_prefix).resolve() != root / "base"):
        raise RuntimeError("The virtual environment does not belong to this GoPrevis installation.")
    if sys.platform != "win32" or platform.machine().casefold() not in ("amd64", "x86_64") or struct.calcsize("P") != 8:
        raise RuntimeError("GoPrevis requires a Windows x64 Python runtime.")
    if any(not Path(entry).resolve().is_relative_to(root) for entry in sys.path):
        raise RuntimeError("Python found a package search path outside this GoPrevis installation.")

    import numpy
    import PIL
    from PIL import Image, _imaging
    from numpy._core import _multiarray_umath

    packages = venv / "Lib/site-packages"
    for module in (numpy, PIL, _multiarray_umath, _imaging):
        if not Path(module.__file__).resolve().is_relative_to(packages):
            raise RuntimeError(f"{module.__name__} was loaded outside the private environment.")
    versions = {"python": platform.python_version(), "numpy": numpy.__version__, "pillow": PIL.__version__}
    for key, version in versions.items():
        if version != expected[key]:
            raise RuntimeError(f"Expected {key} {expected[key]}, found {version}.")

    # Exercise the compiled math and imaging libraries, including the bundled OpenBLAS.
    matrix = numpy.array([[2.0, 3.0], [1.0, 4.0]])
    if not numpy.isclose(numpy.linalg.det(matrix), 5.0):
        raise RuntimeError("The NumPy linear algebra check failed.")
    with io.BytesIO() as stream:
        with Image.new("RGB", (2, 2), (3, 14, 10)) as sample:
            sample.save(stream, "PNG")
        stream.seek(0)
        with Image.open(stream) as decoded:
            if decoded.getpixel((1, 1)) != (3, 14, 10):
                raise RuntimeError("The Pillow PNG check failed.")

    import goprevis
    if Path(goprevis.__file__).resolve().parent != root / "sdk" / "goprevis":
        raise RuntimeError("The GoPrevis SDK was loaded from outside this GoPrevis installation.")

    return {"ready": True, **versions, "sdk": goprevis.__version__, "architecture": "x64", "executable": sys.executable,
            "prefix": sys.prefix, "basePrefix": sys.base_prefix}


if __name__ == "__main__":
    try:
        print(json.dumps(check()))
    except Exception as error:
        print(json.dumps({"ready": False, "error": str(error)}))
        sys.exit(1)
