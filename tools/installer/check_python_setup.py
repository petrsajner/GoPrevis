"""Verify the shipping Python wizard and offline component in an isolated install."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import time
import uuid


def run(program, *args, env=None, code=0):
    result = subprocess.run([str(program), *map(str, args)], cwd=Path(program).parent, env=env,
                            capture_output=True, timeout=180, creationflags=subprocess.CREATE_NO_WINDOW)
    assert result.returncode == code, (program, result.returncode, result.stderr[-2000:], result.stdout[-1000:])
    return result


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def verify(maintenance, payload, compiler, evidence):
    include = Path(__file__).resolve().parent
    flags = ["/VERYSILENT", "/NORESTART", "/SUPPRESSMSGBOXES"]
    manifest = json.loads((payload / "runtime.json").read_text())
    with tempfile.TemporaryDirectory(prefix="GoPrevis offline prostředí ") as scratch:
        root = Path(scratch)
        app = root / "Portable installation"
        runtime = app / "tools/python"
        python = runtime / "venv/Scripts/python.exe"
        kept_setup = app / "tools/runtime-setup/GoPrevis-Python-Setup.exe"
        # These tests use the shipping pages and events, without the application's
        # file associations, shortcuts, MCP state or real uninstall registration.
        registry_id = "GoPrevisPythonFixture" + uuid.uuid4().hex
        (root / "GoPrevis.exe").write_bytes(b"GoPrevis fixture marker")
        fixture = root / "main.iss"
        fixture.write_text(f'''[Setup]
AppId={registry_id}
AppName=GoPrevis python test
AppVersion=1
PrivilegesRequired=lowest
DefaultDirName={app}
DisableDirPage=yes
DisableWelcomePage=yes
DisableProgramGroupPage=yes
OutputDir={root}
OutputBaseFilename=fixture
Compression=none
[Files]
Source: "{root / 'GoPrevis.exe'}"; DestDir: "{{app}}"; Flags: ignoreversion
Source: "{maintenance}"; DestDir: "{{app}}\\tools\\runtime-setup"; Flags: ignoreversion
[Code]
#include "{include / 'PythonEnvironment.iss'}"
#include "{include / 'PythonPage.iss'}"
function PrepareToInstall(var NeedsRestart: Boolean): String;
begin CheckPythonChoice; Result := ''; end;
procedure CurStepChanged(Step: TSetupStep);
begin if Step=ssPostInstall then RunSelectedPythonSetup; end;
procedure CurUninstallStepChanged(Step: TUninstallStep);
begin if Step=usUninstall then RemoveManagedPython; end;
''', encoding="utf-8-sig")
        run(compiler, "/Q", "/DManifestHash="+digest(payload/"runtime.json"),
            "/DCheckHash="+digest(payload/"check_runtime.py"),
            "/DRuntimeLabel=Python "+manifest["python"]+", NumPy "+manifest["numpy"]+", Pillow "+manifest["pillow"], fixture)
        env = {**os.environ, "PATH":str(Path(os.environ["SystemRoot"])/"System32"),
               "PYTHONHOME":str(root/"not a python"), "PYTHONPATH":str(root/"not packages"),
               "PIP_NO_INDEX":"1", "PIP_INDEX_URL":"http://127.0.0.1:1"}
        exe = root/"fixture.exe"
        log = root/"main.log"
        def setup(*args):
            run(exe,*flags,"/LOG="+str(log),*args,env=env)
            return log.read_text(encoding="utf-8-sig")
        def ready():
            return json.loads(run(python,"-I","-B",runtime/"check_runtime.py",env=env).stdout)
        def uninstall():
            remover = app/"unins000.exe"
            if remover.is_file():
                run(remover,*flags,env=env)
                for _ in range(50):
                    if not remover.exists(): break
                    time.sleep(.1)
        try:
            setup("/PYTHONRUNTIME=no")
            assert kept_setup.is_file() and not python.exists()
            setup()
            assert not python.exists(), "An explicitly skipped environment was installed on rerun"
            run(kept_setup,*flags,"/DIR="+str(app),"/LOG="+str(root/"standalone.log"),env=env)
            ready()
            ready_log = setup()
            assert "GoPrevis Python state: Ready" in ready_log
            numpy_dll = next((runtime/"venv/Lib/site-packages/numpy").rglob("_multiarray_umath*.pyd"))
            numpy_dll.unlink()
            repaired = setup()
            assert "GoPrevis Python state: Needs installation or repair" in repaired
            ready()
            uninstall()
            assert not runtime.exists() and not kept_setup.exists()
            fresh = setup()
            assert "GoPrevis Python state: Not installed" in fresh
            ready()
            uninstall()
            assert not runtime.exists() and not kept_setup.exists()
        finally:
            uninstall()
        results = {"defaultOfflineInstall":True,"optionalSkipRetained":True,"maintenanceInstall":True,
                   "healthyUpgrade":True,"missingNumpyNativeRepair":True,"uninstall":True,
                   "unicodePath":True,"noPythonOnPath":True}
        if evidence:
            evidence.write_text(json.dumps(results,indent=2)+"\n")
        print("PYTHON_SETUP_OK", json.dumps(results))


if __name__ == "__main__":
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("maintenance", type=Path)
    p.add_argument("payload", type=Path)
    p.add_argument("--compiler", type=Path, default=Path(os.environ["LOCALAPPDATA"])/"Programs/Inno Setup 6/ISCC.exe")
    p.add_argument("--evidence",type=Path)
    args=p.parse_args()
    verify(args.maintenance.resolve(strict=True),args.payload.resolve(strict=True),args.compiler.resolve(strict=True),args.evidence)
