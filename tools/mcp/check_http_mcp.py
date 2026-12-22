"""Live verification of GoPrevis's embedded Streamable HTTP MCP server (/mcp + /health)."""
import argparse
import base64
import http.client
import json
import socket
import sys


def request(host, port, method, path, body=None, headers=None):
    conn = http.client.HTTPConnection(host, port, timeout=20)
    try:
        hdrs = dict(headers or {})
        payload = None
        if body is not None:
            payload = body.encode("utf-8") if isinstance(body, str) else json.dumps(body).encode("utf-8")
            hdrs.setdefault("Content-Type", "application/json")
            hdrs.setdefault("Accept", "application/json, text/event-stream")
        conn.request(method, path, body=payload, headers=hdrs)
        resp = conn.getresponse()
        raw = resp.read()
        return resp.status, {k.lower(): v for k, v in resp.getheaders()}, raw
    finally:
        conn.close()


def check(port=43900, expect_version=None, expect_python=None, check_preview=True):
    host = "127.0.0.1"

    # 1. GET /health
    status, _, raw = request(host, port, "GET", "/health")
    assert status == 200, (status, raw)
    health = json.loads(raw)
    assert health["ok"] is True and health["service"] == "goprevis-mcp", health
    assert health["port"] == port and health["mcpUrl"] == f"http://127.0.0.1:{port}/mcp", health
    if expect_version:
        assert health["version"] == expect_version, health

    # 2. initialize
    status, headers, raw = request(
        host, port, "POST", "/mcp",
        {"jsonrpc": "2.0", "id": 1, "method": "initialize",
         "params": {"protocolVersion": "2025-11-25", "capabilities": {}, "clientInfo": {"name": "live-http-check", "version": "1"}}}
    )
    assert status == 200, (status, raw)
    sid = headers.get("mcp-session-id")
    assert sid, headers
    init = json.loads(raw)["result"]
    assert init["serverInfo"]["name"] == "goprevis", init
    if expect_version:
        assert init["serverInfo"]["version"] == expect_version, init
    assert "get_program_guide" in init["instructions"], init

    session_headers = {"Mcp-Session-Id": sid}

    # 3. notifications/initialized -> 202
    status, _, raw = request(host, port, "POST", "/mcp", {"jsonrpc": "2.0", "method": "notifications/initialized"}, session_headers)
    assert status == 202 and raw == b"", (status, raw)

    # 4. tools/list -> 26 tools
    status, _, raw = request(host, port, "POST", "/mcp", {"jsonrpc": "2.0", "id": 2, "method": "tools/list", "params": {}}, session_headers)
    assert status == 200, (status, raw)
    tools = {t["name"] for t in json.loads(raw)["result"]["tools"]}
    assert len(tools) == 26, (len(tools), sorted(tools))
    for required in ("get_scene", "apply_edits", "render_batch", "sample_scene", "query_visibility",
                     "get_program_guide", "search_program_help", "read_program_help", "get_python_environment"):
        assert required in tools, required

    # 5. resources/list & resources/read
    status, _, raw = request(host, port, "POST", "/mcp", {"jsonrpc": "2.0", "id": 3, "method": "resources/list", "params": {}}, session_headers)
    assert status == 200, (status, raw)
    resources = json.loads(raw)["result"]["resources"]
    assert len(resources) >= 30, len(resources)

    status, _, raw = request(host, port, "POST", "/mcp",
                             {"jsonrpc": "2.0", "id": 4, "method": "resources/read", "params": {"uri": "goprevis://help/current/connection"}},
                             session_headers)
    assert status == 200, (status, raw)
    doc_text = json.loads(raw)["result"]["contents"][0]["text"]
    assert "43900" in doc_text or len(doc_text) > 100

    # 6. get_program_guide
    status, _, raw = request(host, port, "POST", "/mcp",
                             {"jsonrpc": "2.0", "id": 5, "method": "tools/call", "params": {"name": "get_program_guide", "arguments": {}}},
                             session_headers)
    assert status == 200, (status, raw)
    guide = json.loads(json.loads(raw)["result"]["content"][0]["text"])
    assert len(guide["topics"]) == len(resources) and len(guide["liveTools"]) == 22

    # 7. get_python_environment
    status, _, raw = request(host, port, "POST", "/mcp",
                             {"jsonrpc": "2.0", "id": 6, "method": "tools/call", "params": {"name": "get_python_environment", "arguments": {}}},
                             session_headers)
    assert status == 200, (status, raw)
    py_env = json.loads(json.loads(raw)["result"]["content"][0]["text"])
    if expect_python:
        assert py_env["status"] == expect_python, py_env

    # 8. get_scene
    status, _, raw = request(host, port, "POST", "/mcp",
                             {"jsonrpc": "2.0", "id": 7, "method": "tools/call", "params": {"name": "get_scene", "arguments": {}}},
                             session_headers)
    assert status == 200, (status, raw)
    scene = json.loads(json.loads(raw)["result"]["content"][0]["text"])
    assert scene["mcpUrl"] == f"http://127.0.0.1:{port}/mcp", scene
    if expect_version:
        assert scene["version"] == expect_version, scene

    # 9. preview_frame (PNG)
    if check_preview:
        status, _, raw = request(host, port, "POST", "/mcp",
                                 {"jsonrpc": "2.0", "id": 8, "method": "tools/call", "params": {"name": "preview_frame", "arguments": {"width": 320}}},
                                 session_headers)
        assert status == 200, (status, raw)
        res = json.loads(raw)["result"]
        assert not res.get("isError"), res
        img = next(p for p in res["content"] if p["type"] == "image")
        png = base64.b64decode(img["data"])
        assert png[:8] == b"\x89PNG\r\n\x1a\n", len(png)

    # 10. GET /mcp -> 405
    status, _, _ = request(host, port, "GET", "/mcp")
    assert status == 405, status

    # 11. Unknown session -> 404
    status, _, _ = request(host, port, "POST", "/mcp", {"jsonrpc": "2.0", "id": 9, "method": "ping", "params": {}},
                           {"Mcp-Session-Id": "unknown-session-check"})
    assert status == 404, status

    # 12. Foreign Origin -> 403
    status, _, _ = request(host, port, "POST", "/mcp", {"jsonrpc": "2.0", "id": 10, "method": "ping", "params": {}},
                           {"Mcp-Session-Id": sid, "Origin": "https://evil.example"})
    assert status == 403, status

    # 13. Spoofed Host -> 403
    with socket.create_connection((host, port), timeout=10) as s:
        s.sendall(b"GET /health HTTP/1.1\r\nHost: evil.example\r\nConnection: close\r\n\r\n")
        first_line = s.recv(1024).split(b"\r\n", 1)[0].decode("ascii", "replace")
        assert "403" in first_line, first_line

    # 14. DELETE /mcp -> 204, then reuse -> 404
    status, _, _ = request(host, port, "DELETE", "/mcp", headers=session_headers)
    assert status == 204, status
    status, _, _ = request(host, port, "POST", "/mcp", {"jsonrpc": "2.0", "id": 11, "method": "ping", "params": {}}, session_headers)
    assert status == 404, status

    print(f"MCP_HTTP_LIVE_OK port={port} version={health['version']} tools={len(tools)} resources={len(resources)} python={py_env['status']}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--port", type=int, default=43900)
    parser.add_argument("--expect-version", default=None)
    parser.add_argument("--expect-python", default=None)
    parser.add_argument("--no-preview", action="store_true")
    args = parser.parse_args()
    check(args.port, args.expect_version, args.expect_python, check_preview=not args.no_preview)
