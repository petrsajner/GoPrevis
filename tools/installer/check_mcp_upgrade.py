"""Exercise Inno's MCP publication against real running helpers inside a disposable test installation."""
import argparse
import ctypes
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import time
import uuid


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def run_helper(path):
    p = subprocess.Popen([str(path)], stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                         stderr=subprocess.DEVNULL, creationflags=subprocess.CREATE_NO_WINDOW)
    p.stdin.write(b'{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-11-25","capabilities":{},"clientInfo":{"name":"setup-check","version":"1"}}}\n')
    p.stdin.flush()
    assert json.loads(p.stdout.readline())["result"]["serverInfo"]["name"] == "goprevis"
    return p


def stop(p):
    if p.poll() is None:
        p.stdin.close()
        p.wait(timeout=8)


def verify(legacy, replacement, compiler, evidence):
    if os.name != "nt":
        raise SystemExit("Windows is required.")
    legacy, replacement = legacy.resolve(strict=True), replacement.resolve(strict=True)
    old_hash, new_hash = digest(legacy), digest(replacement)
    assert old_hash != new_hash, "Supply two distinct helper builds"
    include = Path(__file__).with_name("McpCommand.iss").resolve(strict=True)
    with tempfile.TemporaryDirectory(prefix="GoPrevis locked helper ") as temp:
        root = Path(temp)
        install = root/"Test app"
        bindir = install/"tools"/"mcp"
        bindir.mkdir(parents=True)
        canonical, alias = (bindir/n for n in ("GoPrevis.Mcp.exe", "goprevis-mcp.exe"))
        other = root/"sibling-goprevis-mcp.exe"
        shutil.copy2(legacy, other)
        payload = root/"source"/"GoPrevis.Mcp.exe"
        payload.parent.mkdir()
        shutil.copy2(replacement,payload)
        (root/"probe.txt").write_text("payload present")
        # This source runs exactly the MCP events in the application installer. A unique
        # AppId and no association/PATH declarations isolate the user's installation.
        setup = root/"setup.iss"
        setup.write_text(f"""[Setup]
AppId=GoPrevisMcpCheck{uuid.uuid4().hex}
AppName=GoPrevis MCP fixture
AppVersion=1.0
PrivilegesRequired=lowest
DefaultDirName={install}
Uninstallable=yes
DisableProgramGroupPage=yes
OutputDir={root}
OutputBaseFilename=fixture
Compression=zip/1
[Files]
Source: "{payload}"; Flags: dontcopy
Source: "{root/'probe.txt'}"; DestDir: "{{app}}"; Flags: ignoreversion
[UninstallDelete]
Type: files; Name: "{{app}}\\tools\\mcp\\GoPrevis.Mcp.exe"
Type: files; Name: "{{app}}\\tools\\mcp\\goprevis-mcp.exe"
Type: dirifempty; Name: "{{app}}\\tools\\mcp"
[Code]
#include "{include}"
function PrepareToInstall(var NeedsRestart: Boolean): String;
begin Result := PrepareMcpCommands; end;
procedure CurStepChanged(Step: TSetupStep);
begin if Step = ssDone then FinishMcpCommands; end;
procedure DeinitializeSetup;
begin RollbackMcpCommands; end;
procedure CurUninstallStepChanged(Step: TUninstallStep);
begin if Step = usUninstall then RetireInstalledMcpCommands; end;
""",encoding="utf-8-sig")
        def cmd(args, check=True):
            return subprocess.run(list(map(str,args)), check=check,timeout=100,
                                  capture_output=True, creationflags=subprocess.CREATE_NO_WINDOW)
        compile_run=cmd([compiler,setup],False)
        if compile_run.returncode:
            raise RuntimeError(compile_run.stderr.decode(errors="replace")+compile_run.stdout.decode(errors="replace")[-1500:])
        flags=["/VERYSILENT","/SUPPRESSMSGBOXES","/NORESTART","/NOCLOSEAPPLICATIONS"]
        def upgrade(check=True):
            return cmd([root/"fixture.exe",*flags,"/LOG="+str(root/"setup.log")],check)
        processes=[]
        try:
            shutil.copy2(legacy, canonical)
            shutil.copy2(legacy,alias)
            processes.extend(run_helper(exe) for exe in (canonical,alias,other))
            # A true share-denial must leave the previous pair intact and fail before
            # any normal [Files] payload is modified. Open the alias independently here
            # since schema 0.25 could leave two different images at the two paths.
            guard = ctypes.WinDLL("kernel32",use_last_error=True)
            guard.CreateFileW.argtypes=[ctypes.c_wchar_p,ctypes.c_uint32,ctypes.c_uint32,ctypes.c_void_p,ctypes.c_uint32,ctypes.c_uint32,ctypes.c_void_p]
            guard.CreateFileW.restype=ctypes.c_void_p
            guard.CloseHandle.argtypes=[ctypes.c_void_p]
            # A simple unrelated open handle denies FILE_SHARE_DELETE but allows
            # readers (including loader) for this retained legacy process.
            handle=guard.CreateFileW(str(alias),0x80000000,3,None,3,0,None)
            if handle==ctypes.c_void_p(-1).value:raise ctypes.WinError(ctypes.get_last_error())
            try:
                failed=upgrade(False)
                assert failed.returncode!=0 and not (install/"probe.txt").exists()
                assert digest(canonical)==old_hash and digest(alias)==old_hash
            finally:
                guard.CloseHandle(handle)
            # Restore an actual hard-linked pair and verify upgrading *both* while
            # their outgoing images remain actively mapped under the stable names.
            for p in processes[:2]:stop(p)
            canonical.unlink()
            os.link(alias,canonical)
            processes.extend(run_helper(exe) for exe in (canonical,alias))
            upgrade()
            assert digest(canonical)==digest(alias)==new_hash
            assert all(p.poll() is None for p in processes[2:]), "Update affected an existing client"
            for path in (alias,canonical):stop(run_helper(path))
            # Keep a new 0.25.1 instance resident during repair (host may restart it).
            processes.append(run_helper(alias))
            upgrade()
            assert digest(canonical)==digest(alias)==new_hash and processes[-1].poll() is None
            # Also repair a mixed install where only the canonical executable is new.
            for p in processes:stop(p)
            shutil.copyfile(legacy,alias)
            processes.extend(run_helper(exe) for exe in (canonical,alias))
            upgrade()
            assert digest(canonical)==digest(alias)==new_hash and all(p.poll() is None for p in processes[-2:])
            # Retained images are removed on the next maintenance pass after exit.
            for p in processes:stop(p)
            upgrade()
            assert {f.name for f in bindir.iterdir()}=={canonical.name,alias.name}
            results={"lockedHardLinkUpgrade":True,"occupiedCanonicalAndAlias":True,
                     "mixedVersionRepair":True,"activeNewHelperRepair":True,
                     "unrelatedHelperPreserved":True,"shareDenialRollback":True,
                     "deferredCleanup":True,"replacementSha256":new_hash}
        finally:
            for p in processes:stop(p)
            if (install/"unins000.exe").exists():
                cmd([install/"unins000.exe",*flags])
                for _ in range(60):
                    if not (install/"unins000.exe").exists():break
                    time.sleep(.1)
        assert not alias.exists() and not canonical.exists()
        results["uninstalled"]=True
        if evidence: evidence.write_text(json.dumps(results,indent=2)+"\n")
        print("MCP_INSTALLER_UPGRADE_OK",json.dumps(results))


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("legacy",type=Path)
    parser.add_argument("replacement",type=Path)
    parser.add_argument("--compiler",type=Path,default=Path(os.environ["LOCALAPPDATA"])/"Programs/Inno Setup 6/ISCC.exe")
    parser.add_argument("--evidence",type=Path)
    opts=parser.parse_args()
    verify(opts.legacy,opts.replacement,opts.compiler,opts.evidence)
