import hashlib
import os
import zipfile


VERSION = "v1.0.1"


def add_dir(zf: zipfile.ZipFile, src_dir: str, arc_prefix: str) -> int:
    count = 0
    for dirpath, _, filenames in os.walk(src_dir):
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
