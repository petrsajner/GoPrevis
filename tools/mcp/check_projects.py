"""Verify MCP project opening, revisions and saving using a disposable editor and files."""
import argparse
import json
from pathlib import Path
import tempfile
from check_client import Client


def verify(helper, pid, sample):
    client = Client(str(helper), pid)
    try:
        client.request("initialize", {"protocolVersion":"2025-11-25","capabilities":{},
            "clientInfo":{"name":"project-workflow-check","version":"1"}})
        client.send({"jsonrpc":"2.0","method":"notifications/initialized"})
        first = client.data("get_scene",limit=1)
        assert first["editorPid"] == pid and not first["projectPath"] and not first["unsaved"], first["project"]
        with tempfile.TemporaryDirectory() as unused:
            folder = Path(unused)
            plain = folder / "Edited shot.goprevis"
            archive = folder / "Portable shot.goprevispack"
            opened = client.data("open_project", expectedRevision=first["revision"], path=str(sample))
            assert Path(opened["projectPath"]) == sample
            scene = client.data("get_scene",limit=100)
            created = client.data("apply_edits", expectedRevision=scene["revision"], operations=[
                {"op":"add_object","id":"added-for-copy","assetId":"box","name":"Copy study"}])
            client.call("open_project",{"expectedRevision":created["revision"],"path":str(sample)},fail=True)
            assert client.data("get_scene",query="Copy study")["unsaved"]
            saved = client.data("save_project_as",expectedRevision=created["revision"],path=str(plain))
            assert not saved["unsaved"] and Path(saved["projectPath"]) == plain
            assert len(json.loads(plain.read_text(encoding="utf-8-sig"))["Objects"])==scene["totalObjects"]+1
            data = plain.read_bytes()
            client.call("save_project_as",{"expectedRevision":saved["revision"],"path":str(plain)},fail=True)
            assert plain.read_bytes() == data
            packed = client.data("save_project_as",expectedRevision=saved["revision"],path=str(archive))
            assert archive.is_file() and Path(packed["projectPath"]) == archive
            reopened = client.data("open_project",expectedRevision=packed["revision"],path=str(archive))
            result = client.data("get_scene",query="Copy study")
            assert len(result["objects"]) == 1 and reopened["revision"]==result["revision"]
            client.data("save_project",expectedRevision=reopened["revision"])
            # Detach the temporary working document before its files are cleaned up.
            client.data("open_project",expectedRevision=client.data("get_scene",limit=1)["revision"],path=str(sample))
        print("MCP_PROJECTS_OK open, dirty protection, save as, overwrite protection, archive, reopen, save")
    finally:
        client.close()


if __name__ == "__main__":
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument("helper",type=Path)
    p.add_argument("--pid",required=True,type=int,help="PID of a disposable clean untitled editor")
    p.add_argument("--sample",required=True,type=Path,help="Existing plain scene used as input")
    args=p.parse_args()
    verify(args.helper.resolve(),args.pid,args.sample.resolve())
