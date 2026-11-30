"""Verify published offline GoPrevis help against the actual manual and command schemas."""
import argparse
import re
import xml.etree.ElementTree as ET
from pathlib import Path
from check_client import Client


def check(helper, python_status=None):
    root = Path(__file__).resolve().parents[2]
    manual = ET.parse(root / "docs/manual/guide.xml").getroot()
    # An explicit, unavailable target makes accidental live-editor dependency observable.
    client = Client(helper, 2_147_483_647)
    try:
        init = client.request("initialize", {"protocolVersion": "2025-11-25", "capabilities": {},
                              "clientInfo": {"name": "help-reader", "version": "1"}})["result"]
        assert "resources" in init["capabilities"] and "get_program_guide" in init["instructions"]
        client.send({"jsonrpc": "2.0", "method": "notifications/initialized"})
        tools = {t["name"]: t for t in client.request("tools/list")["result"]["tools"]}
        guide = client.data("get_program_guide")
        topics = {topic["id"]: topic for topic in guide["topics"]}
        resources = {r["uri"] for r in client.request("resources/list")["result"]["resources"]}
        assert resources == {topic["uri"] for topic in topics.values()}
        if python_status:
            environment = client.data("get_python_environment")
            expected = Path(helper).resolve().parents[2] / "tools/python/venv/Scripts/python.exe"
            assert environment["status"] == python_status, environment
            assert Path(environment["expectedExecutable"]) == expected
            if python_status == "ready":
                assert environment["ready"] and Path(environment["executable"]) == expected
                assert all(environment[key] for key in ("python", "numpy", "pillow"))
            else:
                assert not environment["ready"] and environment["executable"] is None
            assert client.call("get_python_environment", {"script": "unexpected"}, fail=True)
            print("MCP_OFFLINE_PYTHON_OK", python_status)
        assert {tool["name"] for tool in guide["liveTools"]} == set(tools) - set(guide["offlineTools"])
        assert guide["coordinates"]["cameraForward"] == "-Z"
        plain = lambda text: re.sub(r"\s+", " ", text).strip()
        for chapter in manual.findall("chapter"):
            topic = topics["manual/" + chapter.attrib["id"]]
            content = client.request("resources/read", {"uri": topic["uri"]})["result"]["contents"][0]
            assert content["mimeType"] == "text/markdown" and content["uri"] == topic["uri"]
            body = plain(content["text"].replace("\\|","|"))
            # Preserve instructions, table cells, notes, section headings and illustration captions.
            for block in chapter.iter():
                if block.tag == "figure":
                    expected = block.attrib["caption"]
                elif block.tag in {"p", "li", "cell", "h2", "note", "example"}:
                    expected = "".join(block.itertext())
                else:
                    continue
                assert plain(expected) in body, (topic["id"], plain(expected)[:70])
        for topic_id in ["current/archive", "current/animated-export", "current/connection", "agent/recipes", "current/installation", "current/animation-editor"]:
            topic = topics[topic_id]
            resource = client.request("resources/read", {"uri": topic["uri"]})["result"]["contents"][0]["text"]
            # Independent pagination must reconstruct the whole resource, including Unicode.
            pages, offset = [], 0
            while offset is not None:
                found = client.data("read_program_help", id=topic_id, offset=offset, maxCharacters=997)
                assert found["offset"] == offset and found["topic"]["uri"] == topic["uri"]
                pages.append(found["text"])
                offset = found["nextOffset"]
            assert "".join(pages) == resource
        for query, expected in [("blend motion clips", "manual/motions"), ("GLB interchange", "current/archive"),
                                ("hinged door", "agent/recipes"), ("keyboard mouse", "manual/shortcuts")]:
            hits = client.data("search_program_help", query=query, limit=8)["results"]
            assert expected in [hit["topic"]["id"] for hit in hits], (query, hits)
        assert client.data("search_program_help", query="xyzzy-unfindable-792")["results"] == []
        assert client.call("read_program_help", {"id":"../outside"}, fail=True)
        assert "error" in client.request("resources/read", {"uri":"file:///outside.txt"})
        assert client.call("read_program_help", {"id":"manual/poses","offset":999999}, fail=True)
        forms = {s["properties"]["op"]["const"]: s for s in tools["apply_edits"]["inputSchema"]["properties"]["operations"]["items"]["oneOf"]}
        assert {s["op"] for s in guide["editOperations"]} == set(forms)
        batches = guide["exampleBatches"]
        assert len(batches) >= 3
        for batch in batches:
            assert batch["tool"] == "apply_edits" and batch["arguments"]["expectedRevision"]
            for operation in batch["arguments"]["operations"]:
                shape = forms[operation["op"]]
                assert set(shape["required"]) <= set(operation) <= set(shape["properties"])
        print(f"MCP_OFFLINE_KNOWLEDGE_OK chapters={len(manual.findall('chapter'))} topics={len(topics)} "
              f"exampleBatches={len(batches)} liveTools={len(guide['liveTools'])} edits={len(forms)}")
    finally:
        client.close()


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("helper")
    parser.add_argument("--python-status", choices=["missing", "needs_repair", "ready", "unsupported"])
    args = parser.parse_args()
    check(args.helper, args.python_status)
