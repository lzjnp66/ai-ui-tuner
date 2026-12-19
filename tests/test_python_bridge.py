import json
import os
import sys
import threading
import tkinter as tk
import urllib.request

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, os.path.join(ROOT, "bridges", "python"))

import ai_ui_tuner_bridge as bridge  # noqa: E402


def http_get(url: str) -> dict:
    opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))
    with opener.open(url, timeout=5) as resp:
        return json.loads(resp.read().decode("utf-8"))


def http_post(url: str, payload: dict) -> dict:
    opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))
    data = json.dumps(payload).encode("utf-8")
    req = urllib.request.Request(
        url,
        data=data,
        method="POST",
        headers={"Content-Type": "application/json"},
    )
    with opener.open(req, timeout=5) as resp:
        return json.loads(resp.read().decode("utf-8"))


def test_qss_helpers() -> None:
    orig = "QPushButton { font-weight: bold; }"
    merged = bridge.build_qss_block(orig, {"cornerRadius": "12", "background": "#22d3ee"})
    assert "font-weight: bold" in merged
    assert "border-radius: 12px;" in merged
    assert "background-color: #22d3ee;" in merged
    assert bridge.QSS_START in merged and bridge.QSS_END in merged

    updated = bridge.build_qss_block(merged, {"cornerRadius": "20"})
    assert updated.count(bridge.QSS_START) == 1
    assert "border-radius: 20px;" in updated
    assert "font-weight: bold" in updated

    stripped = bridge.strip_qss_block(updated)
    assert stripped == orig, f"Expected exact restore '{orig}', got '{stripped}'"


def test_tkinter_bridge_e2e() -> None:
    root = tk.Tk()
    root.title("TkBridgeTest")
    root.withdraw()
    frame = tk.Frame(root, bg="#112233", padx=6, pady=6)
    frame.pack()
    lbl = tk.Label(frame, text="旧标签", bg="#112233", fg="#ffffff")
    lbl.pack()
    btn = tk.Button(frame, text="旧按钮")
    btn.pack()
    root.update_idletasks()

    handle = bridge.attach(root, port=0)
    errors = []

    def worker() -> None:
        try:
            base = handle.url
            info = http_get(f"{base}/__tuner/info")
            assert info["protocol"] == "ai-ui-tuner-live/1"
            assert info["framework"] == "tkinter"

            tree = http_get(f"{base}/__tuner/tree")
            nodes = tree["nodes"]
            lbl_node = next(n for n in nodes if n["type"] == "Label")
            btn_node = next(n for n in nodes if n["type"] == "Button")

            r1 = http_post(f"{base}/__tuner/patch", {"id": lbl_node["id"], "prop": "text", "value": "新标签"})
            r2 = http_post(f"{base}/__tuner/patch", {"id": lbl_node["id"], "prop": "background", "value": "#334455"})
            r3 = http_post(f"{base}/__tuner/patch", {"id": btn_node["id"], "prop": "visibility", "value": "Hidden"})
            assert r1["ok"] and r2["ok"] and r3["ok"]

            assert lbl.cget("text") == "新标签"
            assert lbl.cget("bg") == "#334455"
            assert btn.winfo_manager() == ""

            diff = http_get(f"{base}/__tuner/diff")
            assert len(diff["diffs"]) == 3

            rst = http_post(f"{base}/__tuner/reset", {})
            assert rst["ok"]
            assert lbl.cget("text") == "旧标签"
            assert lbl.cget("bg") == "#112233"
            assert btn.winfo_manager() == "pack"

            diff_after = http_get(f"{base}/__tuner/diff")
            assert len(diff_after["diffs"]) == 0
        except Exception as exc:
            errors.append(exc)
        finally:
            handle.stop()
            try:
                root.after(0, root.destroy)
            except Exception:
                pass

    t = threading.Thread(target=worker, daemon=True)
    t.start()
    root.mainloop()
    t.join(timeout=3)

    if errors:
        raise errors[0]


def main() -> None:
    test_qss_helpers()
    test_tkinter_bridge_e2e()
    print("PYTHON_BRIDGE_TEST_OK")


if __name__ == "__main__":
    main()
