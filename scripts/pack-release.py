import hashlib
import os
import zipfile


VERSION = "v1.4.0"


def add_dir(zf: zipfile.ZipFile, src_dir: str, arc_prefix: str) -> int:
    count = 0
    for dirpath, dirnames, filenames in os.walk(src_dir):
        dirnames[:] = [d for d in sorted(dirnames) if d != "webview2-data"]
        for fn in sorted(filenames):
            full = os.path.join(dirpath, fn)
            rel = os.path.relpath(full, src_dir)
            arc = os.path.join(arc_prefix, rel).replace("\\", "/")
            zf.write(full, arc)
            count += 1
    return count


def main() -> None:
    root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    bin_dir = os.path.join(root, "desktop", "bin")
    exe_path = os.path.join(bin_dir, "AI-UI-Tuner.exe")
    if not os.path.isfile(exe_path):
        raise FileNotFoundError(f"Missing {exe_path}; run desktop/build.cmd first.")
    home_html = os.path.join(bin_dir, "home.html")
    if not os.path.isfile(home_html):
        raise FileNotFoundError(f"Missing {home_html}; ensure desktop/build.cmd copied home.html.")
    native_html = os.path.join(bin_dir, "native-tuner.html")
    if not os.path.isfile(native_html):
        raise FileNotFoundError(f"Missing {native_html}; ensure desktop/build.cmd copied native-tuner.html.")
    live_html = os.path.join(bin_dir, "live-tuner.html")
    if not os.path.isfile(live_html):
        raise FileNotFoundError(f"Missing {live_html}; ensure desktop/build.cmd copied live-tuner.html.")
    wpf_bridge = os.path.join(bin_dir, "bridges", "wpf", "AiUiTunerWpfBridge.cs")
    if not os.path.isfile(wpf_bridge):
        raise FileNotFoundError(f"Missing {wpf_bridge}; ensure desktop/build.cmd copied bridges/.")
    wf_bridge = os.path.join(bin_dir, "bridges", "winforms", "AiUiTunerWinFormsBridge.cs")
    if not os.path.isfile(wf_bridge):
        raise FileNotFoundError(f"Missing {wf_bridge}; ensure desktop/build.cmd copied bridges/.")
    ui3_bridge = os.path.join(bin_dir, "bridges", "winui3", "AiUiTunerWinUi3Bridge.cs")
    if not os.path.isfile(ui3_bridge):
        raise FileNotFoundError(f"Missing {ui3_bridge}; ensure desktop/build.cmd copied bridges/.")
    py_bridge = os.path.join(bin_dir, "bridges", "python", "ai_ui_tuner_bridge.py")
    if not os.path.isfile(py_bridge):
        raise FileNotFoundError(f"Missing {py_bridge}; ensure desktop/build.cmd copied bridges/.")

    release_dir = os.path.join(root, "release")
    os.makedirs(release_dir, exist_ok=True)
    zip_path = os.path.join(release_dir, f"AI-UI-Tuner-{VERSION}-win-x64.zip")

    total = 0
    with zipfile.ZipFile(zip_path, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=9) as zf:
        total += add_dir(zf, bin_dir, "AI-UI-Tuner")
        total += add_dir(zf, os.path.join(root, "extension"), "AI-UI-Tuner/extension")
        total += add_dir(zf, os.path.join(root, "skill"), "AI-UI-Tuner/skill")
        readme = os.path.join(root, "README.md")
        if os.path.isfile(readme):
            zf.write(readme, "AI-UI-Tuner/README.md")
            total += 1

    size = os.path.getsize(zip_path)
    with open(zip_path, "rb") as f:
        sha256 = hashlib.sha256(f.read()).hexdigest()

    print(f"PACKED {zip_path}")
    print(f"Entries: {total} | Size: {size} bytes | SHA256: {sha256}")


if __name__ == "__main__":
    main()
