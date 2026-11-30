"""Exercise the native Windows stdio bridge in a private export copy, keeping every client stdin open."""
import argparse
import ctypes
from ctypes import wintypes
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import time

from check_client import Client


def executable_for(pid):
    kernel = ctypes.WinDLL("kernel32", use_last_error=True)
    kernel.OpenProcess.argtypes = [wintypes.DWORD, wintypes.BOOL, wintypes.DWORD]
    kernel.OpenProcess.restype = wintypes.HANDLE
    kernel.QueryFullProcessImageNameW.argtypes = [wintypes.HANDLE, wintypes.DWORD, wintypes.LPWSTR,
                                                  ctypes.POINTER(wintypes.DWORD)]
    kernel.CloseHandle.argtypes = [wintypes.HANDLE]
    handle = kernel.OpenProcess(0x1000, False, pid)
    if not handle:
        return None
    try:
        length = wintypes.DWORD(32768)
        value = ctypes.create_unicode_buffer(length.value)
        return Path(value.value).resolve() if kernel.QueryFullProcessImageNameW(
            handle, 0, value, ctypes.byref(length)) else None
    finally:
        kernel.CloseHandle(handle)


def editors(session_directories):
    active = {}
    for directory in session_directories:
        for marker in directory.glob("*.v2.session"):
            first = marker.name.split("-", 1)[0]
            if first.isdecimal():
                pid = int(first)
                exe = executable_for(pid)
                if exe:
                    active[pid] = exe
    return active


def close_editor(pid, expected_exe):
    # Only our uniquely staged binary is eligible for a normal WM_CLOSE.
    if executable_for(pid) != expected_exe:
        raise RuntimeError(f"Refusing to close a process outside the test workspace (PID {pid}).")
    code = (
        "$p=Get-Process -Id ([int]$env:GOPREVIS_CHECK_PID) -ErrorAction Stop;"
        "if($p.Path -ne $env:GOPREVIS_CHECK_EXE){throw 'Unexpected executable'};"
        "if(!$p.CloseMainWindow() -or !$p.WaitForExit(10000)){throw 'Application did not close normally'}"
    )
    env = dict(os.environ, GOPREVIS_CHECK_PID=str(pid), GOPREVIS_CHECK_EXE=str(expected_exe))
    subprocess.run(["powershell.exe","-NoProfile","-NonInteractive","-Command",code], env=env,
                   capture_output=True, check=True, timeout=17, creationflags=subprocess.CREATE_NO_WINDOW)


def stage_file(source, target):
    target.parent.mkdir(parents=True, exist_ok=True)
    try:
        os.link(source, target)
    except OSError:
        shutil.copy2(source, target)


def verify(export, helper_override=None):
    if os.name != "nt":
        raise SystemExit("This native Windows lifecycle check requires Windows.")
    export = export.resolve(strict=True)
    original_sessions = Path(os.environ["LOCALAPPDATA"]) / "GoPrevis/mcp/sessions"
    if editors([original_sessions]) or (original_sessions.parent / "disabled").exists():
        raise SystemExit("Close live GoPrevis windows and enable local MCP before this diagnostic.")
    with tempfile.TemporaryDirectory(prefix="GoPrevis lifetime ") as tmp:
        work = Path(tmp).resolve()
        root = work / "Disposable build"
        app = root / "GoPrevis.exe"
        helper = root / "tools/mcp/GoPrevis.Mcp.exe"
        for name in ("GoPrevis.exe","GoPrevis.pck"):
            stage_file(export/name, root/name)
        for source in (export/"data_GoPrevis_windows_x86_64").rglob("*"):
            if source.is_file():
                stage_file(source, root/source.relative_to(export))
        helper.parent.mkdir(parents=True)
        shutil.copy2(helper_override or export/"tools/mcp/GoPrevis.Mcp.exe",helper)
        fixture = work / "Second window.goprevis"
        shutil.copy2(export/"examples/lights.goprevis",fixture)
        env = os.environ.copy()
        for variable in ("APPDATA","LOCALAPPDATA","XDG_DATA_HOME","XDG_CONFIG_HOME"):
            scoped = work / variable
            scoped.mkdir()
            env[variable] = str(scoped)
        directories = [original_sessions,Path(env["LOCALAPPDATA"])/"GoPrevis/mcp/sessions"]
        clients = []
        owned = set()
        def client(pid=None):
            c = Client(str(helper),pid,env=env)
            clients.append(c)
            hello = c.request("initialize",{"protocolVersion":"2025-11-25","capabilities":{},
                "clientInfo":{"name":"stdio-lifetime-check","version":"1"}})
            assert "instructions" in hello["result"]
            c.send({"jsonrpc":"2.0","method":"notifications/initialized"})
            return c
        def scene(c):
            data = c.data("get_scene",limit=1)
            pid = data["editorPid"]
            if executable_for(pid)!=app or data["unsaved"]:
                raise RuntimeError("The selected window is outside the clean diagnostic fixture.")
            owned.add(pid)
            return data
        def close(pid):
            close_editor(pid,app)
            owned.remove(pid)
        def exited_by_itself(c):
            assert not c.process.stdin.closed, "The client input must stay open across editor shutdown."
            try:
                rc = c.process.wait(timeout=6)
            except subprocess.TimeoutExpired as error:
                raise RuntimeError("The helper is still running after its editor closed with stdin open.") from error
            assert rc == 0, ("Unexpected exit code",rc)
            assert c.output.get(timeout=3) is None,"Expected end of the stdio response stream."
        try:
            offline = client()
            assert "get_program_guide" in {t["name"] for t in offline.request("tools/list")["result"]["tools"]}
            assert offline.data("get_program_guide")["topics"] and not editors(directories)
            print("OFFLINE_KNOWLEDGE_WITHOUT_EDITOR_OK", flush=True)

            a = client()
            pid_a = scene(a)["editorPid"]  # The normal unpinned bridge cold-starts the staged editor.
            pinned_a = client(pid_a)
            assert scene(pinned_a)["editorPid"] == pid_a
            during = client()
            assert during.request("resources/list")["result"]["resources"]
            bproc = subprocess.Popen([str(app),"--","--open="+str(fixture),"--enable-mcp","--lifetime-fixture-test"],
                cwd=root,env=env,stdin=subprocess.DEVNULL,stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL)
            assert executable_for(bproc.pid) == app
            owned.add(bproc.pid)
            until = time.monotonic()+20
            while bproc.pid not in editors(directories):
                if bproc.poll() is not None or time.monotonic()>=until:
                    raise RuntimeError("Second editor did not register its endpoint.")
                time.sleep(.10)
            pinned_b = client(bproc.pid)
            assert scene(pinned_b)["project"] == fixture.stem
            assert scene(a)["editorPid"] == pid_a
            close(pid_a)
            exited_by_itself(a)
            exited_by_itself(pinned_a)
            assert scene(pinned_b)["editorPid"]==bproc.pid
            assert during.process.poll() is None and offline.process.poll() is None
            print("BOUND_STDIO_EXIT_WHILE_ANOTHER_EDITOR_REMAINS_OK",flush=True)

            close(bproc.pid)
            bproc.wait(timeout=3)
            for c in (pinned_b,offline,during):
                exited_by_itself(c)
            assert not editors(directories)
            print("LAST_WINDOW_CLOSE_RELEASES_DISCOVERY_AND_BOUND_STDIO_OK",flush=True)

            fresh = client()
            assert fresh.data("search_program_help",query="motion") and not editors(directories)
            replacement = scene(fresh)["editorPid"]
            assert replacement not in (pid_a,bproc.pid)
            close(replacement)
            exited_by_itself(fresh)
            assert not editors(directories)
            print("FRESH_STDIO_COLD_LAUNCH_AND_GRACEFUL_EXIT_OK",flush=True)
        finally:
            for pid in owned:
                if executable_for(pid)==app:
                    close_editor(pid,app)
            for c in clients:
                c.close()


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("export",type=Path,help="Complete exported Windows directory with the editor and stdio bridge.")
    parser.add_argument("--helper",type=Path,help="Optional rebuilt helper to overlay in the private test copy.")
    args=parser.parse_args()
    verify(args.export,args.helper)
