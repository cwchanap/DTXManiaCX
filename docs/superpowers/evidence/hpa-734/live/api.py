"""Shared JSON-RPC helpers for the HPA-734 live run (stdlib only).

Reads HPA734_API_URL (default http://localhost:4693/jsonrpc) and
HPA734_API_KEY from the environment.
"""
import base64
import json
import os
import time
import urllib.request

URL = os.environ.get("HPA734_API_URL", "http://localhost:4693/jsonrpc")
KEY = os.environ["HPA734_API_KEY"].strip()

_id = [0]


def rpc(method, params=None, timeout=10):
    _id[0] += 1
    body = json.dumps({"jsonrpc": "2.0", "id": _id[0], "method": method, "params": params}).encode()
    req = urllib.request.Request(
        URL, data=body,
        headers={"Content-Type": "application/json", "X-Api-Key": KEY})
    with urllib.request.urlopen(req, timeout=timeout) as r:
        resp = json.loads(r.read())
    if resp.get("error") is not None:
        raise RuntimeError(f"{method} error: {resp['error']}")
    return resp["result"]


def state():
    st = rpc("getGameState")
    tel = (st.get("customData") or {}).get("telemetry") or {}
    merged = dict(st)
    merged.update(tel)
    return merged


def press(key):
    rpc("sendInput", {"type": 2, "data": key})
    rpc("sendInput", {"type": 3, "data": key})


PNG_SIG = bytes([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A])
IEND = bytes([0x00, 0x00, 0x00, 0x00, 0x49, 0x45, 0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82])


def png_complete(path):
    try:
        b = open(path, "rb").read()
    except OSError:
        return False
    return len(b) >= len(PNG_SIG) + len(IEND) and b.startswith(PNG_SIG) and b.endswith(IEND)


def result_screenshots(root="/tmp/hpa-734-live/Screenshots"):
    try:
        return sorted(f for f in os.listdir(root) if f.startswith("result-") and f.endswith(".png"))
    except OSError:
        return []


def wait_result_png(before_count, timeout=90):
    """Poll until one new complete result-*.png exists; returns its path."""
    deadline = time.time() + timeout
    while time.time() < deadline:
        files = result_screenshots()
        if len(files) > before_count:
            for f in files[before_count:]:
                p = os.path.join("/tmp/hpa-734-live/Screenshots", f)
                if png_complete(p):
                    return p
        time.sleep(0.25)
    raise TimeoutError(f"no new complete result PNG after {timeout}s (before={before_count})")


def screenshot_to(path):
    """takeScreenshot -> decode base64 PNG to path. Returns the path."""
    res = rpc("takeScreenshot")
    data = res.get("imageData") if isinstance(res, dict) else res
    with open(path, "wb") as f:
        f.write(base64.b64decode(data))
    return path
