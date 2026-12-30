"""Create or repair GoPrevis's private venv using only the installed offline payload."""
import argparse
from contextlib import contextmanager
import hashlib
import json
import msvcrt
import os
from pathlib import Path
import shutil
import stat
import subprocess
import sys
import time


ROOT = Path(__file__).resolve().parent
BASE = ROOT / "base" / "python.exe"
ENVIRONMENT = ROOT / "venv"
PREVIOUS = ROOT / ".venv-previous"
PYTHON = ENVIRONMENT / "Scripts" / "python.exe"


def child_environment():
    env = {k: v for k, v in os.environ.items() if not k.upper().startswith(("PYTHON", "PIP_", "VIRTUAL_ENV", "CONDA"))}
    windows = Path(os.environ["SystemRoot"])
    env["PATH"] = os.pathsep.join(map(str, (BASE.parent, windows / "System32", windows)))
    env["PIP_CONFIG_FILE"] = os.devnull
    return env


@contextmanager
def provision_lock():
    # The OS releases the byte-range lock even if Setup closes unexpectedly.
    with (ROOT / ".provision.lock").open("a+b") as handle:
        until = time.monotonic() + 30
        while True:
            handle.seek(0)
            try:
                msvcrt.locking(handle.fileno(), msvcrt.LK_NBLCK, 1)
                break
            except OSError:
                if time.monotonic() >= until:
                    raise RuntimeError("Another Python environment installation is still running.")
                time.sleep(0.25)
        try:
            yield
        finally:
            handle.seek(0)
            msvcrt.locking(handle.fileno(), msvcrt.LK_UNLCK, 1)


def check(env):
    if not PYTHON.is_file():
        return None
    try:
        result = subprocess.run([PYTHON, "-I", "-B", ROOT / "check_runtime.py"], cwd=ROOT, env=env,
                                capture_output=True, timeout=15)
        if result.returncode == 0:
            report = json.loads(result.stdout)
            if report.get("ready") is True:
                return report
    except (OSError, ValueError, subprocess.TimeoutExpired):
        pass
    return None


def invoke(args, env):
    result = subprocess.run(args, cwd=ROOT, env=env, capture_output=True, timeout=100)
    if result.returncode:
        details = (result.stderr or result.stdout).decode("utf-8", errors="replace").strip()
        raise RuntimeError(details[-1200:] or f"Python exited with code {result.returncode}.")


def repair():
    if Path(sys.executable).resolve() != BASE:
        raise RuntimeError("Launch this installer with GoPrevis's private base/python.exe.")
    env = child_environment()
    with provision_lock():
        # Only these two dedicated child directories ever participate in replacement.
        for directory in (ENVIRONMENT, PREVIOUS):
            if os.path.lexists(directory) and (directory.lstat().st_file_attributes & stat.FILE_ATTRIBUTE_REPARSE_POINT
                                               or not directory.is_dir()):
                raise RuntimeError(f"The private environment path must be a normal directory: {directory}")
        healthy = check(env)
        if healthy:
            if PREVIOUS.exists():
                shutil.rmtree(PREVIOUS)
            return healthy

        manifest = json.loads((ROOT / "runtime.json").read_text(encoding="utf-8"))
        wheels = []
        for package in manifest["wheels"]:
            wheel = ROOT / "wheelhouse" / package["url"].rsplit("/", 1)[-1]
            with wheel.open("rb") as stream:
                if hashlib.file_digest(stream, "sha256").hexdigest() != package["sha256"]:
                    raise RuntimeError(f"Damaged offline package {wheel.name}. Run GoPrevis Setup to repair the files.")
            wheels.append(wheel)

        if ENVIRONMENT.exists():
            if PREVIOUS.exists():
                # After an interrupted build this is the incomplete replacement.
                shutil.rmtree(ENVIRONMENT)
            else:
                ENVIRONMENT.rename(PREVIOUS)
        try:
            # Generate activation scripts and pyvenv.cfg at their final absolute path.
            invoke([BASE, "-I", "-B", "-m", "venv", "--copies", ENVIRONMENT], env)
            invoke([PYTHON, "-I", "-B", "-m", "pip", "--isolated", "--disable-pip-version-check",
                    "install", "--no-index", "--no-deps", "--no-cache-dir", "--no-compile", *wheels], env)
            # The GoPrevis SDK stays readable next to the environment, which finds it from any script.
            (ENVIRONMENT / "Lib" / "site-packages" / "goprevis-sdk.pth").write_text("../../../sdk\n", encoding="ascii")
            healthy = check(env)
            if not healthy:
                raise RuntimeError("The new virtual environment did not pass the NumPy, Pillow and GoPrevis SDK check.")
        except BaseException:
            if ENVIRONMENT.exists():
                shutil.rmtree(ENVIRONMENT)
            if PREVIOUS.exists():
                PREVIOUS.rename(ENVIRONMENT)
            raise
        if PREVIOUS.exists():
            shutil.rmtree(PREVIOUS)
        return healthy


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("action", choices=["install"])
    parser.parse_args()
    try:
        print(json.dumps(repair()))
    except Exception as error:
        print(json.dumps({"ready": False, "error": str(error)}))
        sys.exit(1)
