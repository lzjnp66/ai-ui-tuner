"""
Zero-dependency single-file live UI tuning bridge for Python desktop UIs.
Supports PyQt6 / PyQt5 / PySide6 / PySide2 and Tkinter.
Protocol: ai-ui-tuner-live/1 on http://127.0.0.1:45821..45830

Usage:
    from ai_ui_tuner_bridge import attach
    handle = attach(window)  # auto-binds 45821..45830
"""

from __future__ import annotations

import http.server
import json
import os
import queue
import re
import socket
import sys
import threading
from typing import Any, Callable, Dict, List, Optional, Tuple

PROTOCOL_NAME = "ai-ui-tuner-live/1"
DEFAULT_PORT_START = 45821
DEFAULT_PORT_END = 45830

QSS_START = "/* AI_UI_TUNER_START */"
QSS_END = "/* AI_UI_TUNER_END */"
_QSS_BLOCK_RE = re.compile(
    re.escape(QSS_START) + r".*?" + re.escape(QSS_END),
    re.DOTALL,
)


def strip_qss_block(qss: str) -> str:
    """Remove any AI UI Tuner managed QSS block while preserving original QSS."""
    if not qss:
        return ""
    return _QSS_BLOCK_RE.sub("", qss).strip()


def build_qss_block(orig_qss: str, props: Dict[str, str]) -> str:
    """Append an isolated AI UI Tuner QSS block onto original QSS without overwriting user rules."""
    base = strip_qss_block(orig_qss)
    decls: List[str] = []
    for k, v in props.items():
        if v is None or str(v).strip() == "":
            continue
        val = str(v).strip()
        kl = k.lower()
        if kl == "cornerradius":
            px = val.replace("px", "").replace("dip", "").strip()
            decls.append(f"border-radius: {px}px;")
        elif kl == "background":
            decls.append(f"background-color: {val};")
        elif kl == "foreground":
            decls.append(f"color: {val};")
        elif kl == "fontsize":
            px = val.replace("px", "").replace("dip", "").strip()
            decls.append(f"font-size: {px}px;")
        elif kl == "padding":
            parts = [p.strip() for p in val.split(",") if p.strip()]
            if len(parts) == 1:
                decls.append(f"padding: {parts[0]}px;")
            elif len(parts) == 4:
                # WPF L,T,R,B -> CSS T R B L
                decls.append(f"padding: {parts[1]}px {parts[2]}px {parts[3]}px {parts[0]}px;")
            else:
                decls.append(f"padding: {val};")
        elif kl == "margin":
            parts = [p.strip() for p in val.split(",") if p.strip()]
            if len(parts) == 1:
                decls.append(f"margin: {parts[0]}px;")
            elif len(parts) == 4:
                decls.append(f"margin: {parts[1]}px {parts[2]}px {parts[3]}px {parts[0]}px;")
            else:
                decls.append(f"margin: {val};")

    if not decls:
        return base
    block = f"{QSS_START}\n" + "\n".join(decls) + f"\n{QSS_END}"
    return (base + "\n" + block).strip() if base else block


def _parse_float(value: Any, default: float = 0.0) -> float:
    s = str(value).strip().lower().replace("px", "").replace("dip", "").replace("%", "").strip()
    try:
        return float(s)
    except ValueError:
        return default


def _parse_pad_xy(value: Any) -> Tuple[int, int]:
    parts = [p.strip() for p in str(value).split(",") if p.strip()]
    if len(parts) == 1:
        v = max(0, int(round(_parse_float(parts[0]))))
        return v, v
    if len(parts) == 2:
        return max(0, int(round(_parse_float(parts[0])))), max(0, int(round(_parse_float(parts[1]))))
    if len(parts) >= 4:
        px = max(0, int(round(_parse_float(parts[0]))))
        py = max(0, int(round(_parse_float(parts[1]))))
        return px, py
    return 0, 0


class _BaseAdapter:
    framework: str = "unknown"

    def __init__(self, root: Any) -> None:
        self.root = root
        self._node_map: Dict[str, Any] = {}
        self._rev_map: Dict[int, str] = {}
        self._path_map: Dict[str, str] = {}
        self._next_id = 1
        self._originals: Dict[str, Dict[str, Any]] = {}
        self._diffs: Dict[str, Dict[str, Dict[str, str]]] = {}

    def _register(self, widget: Any, path: str) -> str:
        key = id(widget)
        if key not in self._rev_map:
            nid = f"n{self._next_id}"
            self._next_id += 1
            self._rev_map[key] = nid
        nid = self._rev_map[key]
        self._node_map[nid] = widget
        self._path_map[nid] = path
        return nid

    def _record_diff(self, nid: str, wtype: str, name: str, path: str, prop: str, orig: str, nxt: str) -> None:
        bucket = self._diffs.setdefault(nid, {})
        if prop not in bucket:
            bucket[prop] = {
                "id": nid,
                "type": wtype,
                "name": name,
                "path": path,
                "prop": prop,
                "orig": str(orig),
                "next": str(nxt),
            }
        else:
            bucket[prop]["next"] = str(nxt)

    def _save_orig_once(self, nid: str, prop: str, value: Any) -> None:
        bucket = self._originals.setdefault(nid, {})
        if prop not in bucket:
            bucket[prop] = value

    def get_diff(self) -> Dict[str, Any]:
        diffs: List[Dict[str, str]] = []
        for bucket in self._diffs.values():
            diffs.extend(bucket.values())
        return {
            "framework": self.framework,
            "windowTitle": self.get_window_title(),
            "diffs": diffs,
        }

    def get_window_title(self) -> str:
        return ""

    def get_info(self, port: int) -> Dict[str, Any]:
        raise NotImplementedError

    def get_tree(self) -> Dict[str, Any]:
        raise NotImplementedError

    def patch(self, nid: str, prop: str, value: str) -> Dict[str, Any]:
        raise NotImplementedError

    def reset(self, nid: str = "", prop: str = "") -> Dict[str, Any]:
        raise NotImplementedError

    def highlight(self, nid: str) -> Dict[str, Any]:
        raise NotImplementedError

    def start_pump(self, q: "queue.Queue[Tuple[Callable[[], Any], threading.Event, Dict[str, Any]]]", stop_flag: threading.Event) -> None:
        raise NotImplementedError


class QtAdapter(_BaseAdapter):
    framework = "qt"

    def __init__(self, root: Any) -> None:
        super().__init__(root)
        self._qss_props: Dict[str, Dict[str, str]] = {}
        self._base_pos: Dict[str, Tuple[int, int]] = {}
        self._offsets: Dict[str, Tuple[int, int]] = {}
        self._timer: Any = None
        self._qt_core = self._find_qt_module("QtCore")
        self._qt_widgets = self._find_qt_module("QtWidgets")

    @staticmethod
    def _find_qt_module(sub: str) -> Any:
        for pkg in ("PyQt6", "PySide6", "PyQt5", "PySide2"):
            mod = sys.modules.get(f"{pkg}.{sub}")
            if mod is not None:
                return mod
        for pkg in ("PyQt6", "PySide6", "PyQt5", "PySide2"):
            try:
                return __import__(f"{pkg}.{sub}", fromlist=[sub])
            except ImportError:
                continue
        return None

    def get_window_title(self) -> str:
        try:
            return str(self.root.windowTitle() or "")
        except Exception:
            return ""

    def _dpi_scale(self) -> float:
        try:
            if hasattr(self.root, "devicePixelRatioF"):
                return float(self.root.devicePixelRatioF() or 1.0)
            if hasattr(self.root, "devicePixelRatio"):
                return float(self.root.devicePixelRatio() or 1.0)
        except Exception:
            pass
        return 1.0

    def get_info(self, port: int) -> Dict[str, Any]:
        return {
            "protocol": PROTOCOL_NAME,
            "framework": "qt",
            "appName": os.path.basename(sys.argv[0] or "qt-app"),
            "windowTitle": self.get_window_title(),
            "width": int(self.root.width()),
            "height": int(self.root.height()),
            "dpiScale": round(self._dpi_scale(), 3),
            "port": port,
            "pid": os.getpid(),
        }

    def get_tree(self) -> Dict[str, Any]:
        nodes: List[Dict[str, Any]] = []
        dpi = self._dpi_scale()

        def walk(w: Any, parent_id: str, depth: int, parent_path: str) -> None:
            if w is None or depth > 16 or len(nodes) >= 300:
                return
            try:
                if not hasattr(w, "geometry") or not hasattr(w, "metaObject"):
                    return
                cls = str(w.metaObject().className())
                name = str(w.objectName() or "")
                seg = f"{cls}#{name}" if name else cls
                path = f"{parent_path} > {seg}" if parent_path else seg
                nid = self._register(w, path)

                g = w.geometry()
                if w is self.root:
                    rx, ry = 0, 0
                else:
                    try:
                        p = w.mapTo(self.root, w.rect().topLeft())
                        rx, ry = int(p.x()), int(p.y())
                    except Exception:
                        rx, ry = int(g.x()), int(g.y())
                rw, rh = int(g.width()), int(g.height())
                try:
                    gp = w.mapToGlobal(w.rect().topLeft())
                    sx = int(round(gp.x() * dpi))
                    sy = int(round(gp.y() * dpi))
                except Exception:
                    sx, sy = 0, 0
                visible = bool(w.isVisible()) if hasattr(w, "isVisible") else True
                text = ""
                editable = ["width", "height", "margin", "padding", "cornerRadius", "background", "foreground", "fontSize", "visibility", "offsetX", "offsetY"]
                if hasattr(w, "text") and callable(w.text):
                    try:
                        text = str(w.text() or "")
                        editable.append("text")
                    except Exception:
                        pass
                if w is self.root or hasattr(w, "setGraphicsEffect"):
                    editable.append("opacity")
                ox, oy = self._offsets.get(nid, (0, 0))
                nodes.append({
                    "id": nid,
                    "parentId": parent_id,
                    "depth": depth,
                    "type": cls,
                    "name": name,
                    "path": path,
                    "x": rx,
                    "y": ry,
                    "w": rw,
                    "h": rh,
                    "screenX": sx,
                    "screenY": sy,
                    "screenW": int(round(rw * dpi)),
                    "screenH": int(round(rh * dpi)),
                    "visible": visible,
                    "props": {
                        "width": str(rw),
                        "height": str(rh),
                        "margin": "",
                        "padding": "",
                        "cornerRadius": "",
                        "opacity": str(round(float(w.windowOpacity()), 2)) if w is self.root and hasattr(w, "windowOpacity") else "1",
                        "fontSize": str(w.font().pointSize()) if hasattr(w, "font") else "",
                        "background": "",
                        "foreground": "",
                        "text": text,
                        "visibility": "Visible" if visible else "Hidden",
                        "offsetX": str(ox),
                        "offsetY": str(oy),
                    },
                    "editable": editable,
                })
                for ch in w.children():
                    if len(nodes) >= 300:
                        break
                    if hasattr(ch, "isWidgetType") and ch.isWidgetType():
                        walk(ch, nid, depth + 1, path)
            except Exception:
                return

        walk(self.root, "", 0, "")
        return {
            "framework": "qt",
            "windowTitle": self.get_window_title(),
            "width": int(self.root.width()),
            "height": int(self.root.height()),
            "dpiScale": round(dpi, 3),
            "nodes": nodes,
        }

    def patch(self, nid: str, prop: str, value: str) -> Dict[str, Any]:
        w = self._node_map.get(nid)
        if w is None:
            return {"ok": False, "error": f"Node not found: {nid}"}
        p = prop.lower()
        cls = str(w.metaObject().className())
        name = str(w.objectName() or "")
        path = self._path_map.get(nid, cls)
        orig_str = ""
        try:
            if p in ("cornerradius", "background", "foreground", "fontsize", "padding", "margin"):
                self._save_orig_once(nid, "styleSheet", str(w.styleSheet() or ""))
                qmap = self._qss_props.setdefault(nid, {})
                orig_str = qmap.get(p, "")
                qmap[p] = value
                orig_qss = self._originals[nid]["styleSheet"]
                w.setStyleSheet(build_qss_block(orig_qss, qmap))
            elif p == "width":
                orig_str = str(w.width())
                self._save_orig_once(nid, "width", int(w.width()))
                w.setFixedWidth(max(1, int(round(_parse_float(value)))))
            elif p == "height":
                orig_str = str(w.height())
                self._save_orig_once(nid, "height", int(w.height()))
                w.setFixedHeight(max(1, int(round(_parse_float(value)))))
            elif p == "text" and hasattr(w, "setText"):
                orig_str = str(w.text() or "") if hasattr(w, "text") else ""
                self._save_orig_once(nid, "text", orig_str)
                w.setText(str(value))
            elif p == "visibility":
                orig_str = "Visible" if w.isVisible() else "Hidden"
                self._save_orig_once(nid, "visible", bool(w.isVisible()))
                w.setVisible(str(value).lower() == "visible")
            elif p == "opacity":
                op = _parse_float(value, 1.0)
                if op > 1.0 and op <= 100.0:
                    op /= 100.0
                op = max(0.0, min(1.0, op))
                if w is self.root and hasattr(w, "setWindowOpacity"):
                    orig_str = str(round(float(w.windowOpacity()), 2))
                    self._save_orig_once(nid, "windowOpacity", float(w.windowOpacity()))
                    w.setWindowOpacity(op)
                elif self._qt_widgets is not None and hasattr(self._qt_widgets, "QGraphicsOpacityEffect"):
                    self._save_orig_once(nid, "graphicsEffect", w.graphicsEffect())
                    eff = self._qt_widgets.QGraphicsOpacityEffect(w)
                    eff.setOpacity(op)
                    w.setGraphicsEffect(eff)
                    orig_str = "1"
                else:
                    return {"ok": False, "error": "Opacity unsupported on widget"}
            elif p in ("offsetx", "offsety"):
                if nid not in self._base_pos:
                    self._base_pos[nid] = (int(w.x()), int(w.y()))
                    self._save_orig_once(nid, "pos", (int(w.x()), int(w.y())))
                ox, oy = self._offsets.get(nid, (0, 0))
                orig_str = str(ox if p == "offsetx" else oy)
                val_i = int(round(_parse_float(value)))
                if p == "offsetx":
                    ox = val_i
                else:
                    oy = val_i
                self._offsets[nid] = (ox, oy)
                bx, by = self._base_pos[nid]
                w.move(bx + ox, by + oy)
            else:
                return {"ok": False, "error": f"Unsupported property: {prop}"}
        except Exception as exc:
            return {"ok": False, "error": str(exc)}

        self._record_diff(nid, cls, name, path, prop, orig_str, value)
        return {"ok": True, "id": nid, "prop": prop, "orig": orig_str, "value": value}

    def reset(self, nid: str = "", prop: str = "") -> Dict[str, Any]:
        restored = 0
        targets = [nid] if nid else list(self._originals.keys())
        for tid in targets:
            w = self._node_map.get(tid)
            saved = self._originals.get(tid)
            if w is None or not saved:
                continue
            keys = [prop] if prop else list(saved.keys())
            for k in keys:
                if k not in saved:
                    continue
                val = saved[k]
                try:
                    if k == "styleSheet":
                        w.setStyleSheet(val)
                        self._qss_props.pop(tid, None)
                    elif k == "width":
                        w.setMinimumWidth(0)
                        w.setMaximumWidth(16777215)
                        w.resize(int(val), w.height())
                    elif k == "height":
                        w.setMinimumHeight(0)
                        w.setMaximumHeight(16777215)
                        w.resize(w.width(), int(val))
                    elif k == "text" and hasattr(w, "setText"):
                        w.setText(val)
                    elif k == "visible":
                        w.setVisible(bool(val))
                    elif k == "windowOpacity":
                        w.setWindowOpacity(float(val))
                    elif k == "graphicsEffect":
                        w.setGraphicsEffect(val)
                    elif k == "pos":
                        w.move(int(val[0]), int(val[1]))
                        self._offsets.pop(tid, None)
                        self._base_pos.pop(tid, None)
                    restored += 1
                except Exception:
                    pass
                if prop:
                    saved.pop(k, None)
                    if tid in self._diffs:
                        self._diffs[tid].pop(k, None)
            if not prop:
                self._originals.pop(tid, None)
                self._diffs.pop(tid, None)
        return {"ok": True, "restored": restored}

    def highlight(self, nid: str) -> Dict[str, Any]:
        if not nid:
            return {"ok": True, "screenRect": None}
        w = self._node_map.get(nid)
        if w is None or (hasattr(w, "isVisible") and not w.isVisible()):
            return {"ok": True, "screenRect": None}
        try:
            dpi = self._dpi_scale()
            gp = w.mapToGlobal(w.rect().topLeft())
            return {
                "ok": True,
                "screenRect": {
                    "x": int(round(gp.x() * dpi)),
                    "y": int(round(gp.y() * dpi)),
                    "w": max(1, int(round(w.width() * dpi))),
                    "h": max(1, int(round(w.height() * dpi))),
                },
            }
        except Exception:
            return {"ok": True, "screenRect": None}

    def start_pump(self, q: "queue.Queue[Any]", stop_flag: threading.Event) -> None:
        if self._qt_core is None:
            return
        timer = self._qt_core.QTimer(self.root)
        timer.setInterval(25)

        def on_tick() -> None:
            if stop_flag.is_set():
                timer.stop()
                return
            for _ in range(16):
                try:
                    fn, done, box = q.get_nowait()
                except queue.Empty:
                    break
                try:
                    box["result"] = fn()
                except Exception as exc:
                    box["error"] = exc
                finally:
                    done.set()

        timer.timeout.connect(on_tick)
        timer.start()
        self._timer = timer


class TkinterAdapter(_BaseAdapter):
    framework = "tkinter"

    def __init__(self, root: Any) -> None:
        super().__init__(root)
        self._geom_stash: Dict[str, Tuple[str, Dict[str, Any]]] = {}
        self._font_mod: Any = None
        try:
            import tkinter.font as tkfont  # type: ignore

            self._font_mod = tkfont
        except Exception:
            pass

    def get_window_title(self) -> str:
        try:
            return str(self.root.title() if hasattr(self.root, "title") else "")
        except Exception:
            return ""

    def get_info(self, port: int) -> Dict[str, Any]:
        return {
            "protocol": PROTOCOL_NAME,
            "framework": "tkinter",
            "appName": os.path.basename(sys.argv[0] or "tk-app"),
            "windowTitle": self.get_window_title(),
            "width": int(self.root.winfo_width()),
            "height": int(self.root.winfo_height()),
            "dpiScale": 1.0,
            "port": port,
            "pid": os.getpid(),
        }

    def _safe_cget(self, w: Any, key: str) -> str:
        try:
            return str(w.cget(key))
        except Exception:
            return ""

    def get_tree(self) -> Dict[str, Any]:
        nodes: List[Dict[str, Any]] = []
        root_x = int(self.root.winfo_rootx())
        root_y = int(self.root.winfo_rooty())

        def walk(w: Any, parent_id: str, depth: int, parent_path: str) -> None:
            if w is None or depth > 16 or len(nodes) >= 300:
                return
            try:
                cls = str(w.winfo_class())
                name = str(w.winfo_name())
                seg = f"{cls}#{name}" if name else cls
                path = f"{parent_path} > {seg}" if parent_path else seg
                nid = self._register(w, path)

                sx = int(w.winfo_rootx())
                sy = int(w.winfo_rooty())
                rw = int(w.winfo_width())
                rh = int(w.winfo_height())
                rx = 0 if w is self.root else (sx - root_x)
                ry = 0 if w is self.root else (sy - root_y)
                visible = nid not in self._geom_stash and bool(w.winfo_ismapped() or w is self.root)

                keys = set()
                try:
                    keys = set(w.keys())
                except Exception:
                    pass
                editable = ["visibility"]
                if "text" in keys:
                    editable.append("text")
                if "bg" in keys or "background" in keys:
                    editable.append("background")
                if "fg" in keys or "foreground" in keys:
                    editable.append("foreground")
                if "padx" in keys or "pady" in keys:
                    editable.append("padding")
                if "font" in keys:
                    editable.append("fontSize")
                if "width" in keys:
                    editable.append("width")
                if "height" in keys:
                    editable.append("height")

                font_sz = ""
                if "font" in keys and self._font_mod is not None:
                    try:
                        f = self._font_mod.Font(font=w.cget("font"))
                        font_sz = str(abs(int(f.cget("size"))))
                    except Exception:
                        pass

                padx = self._safe_cget(w, "padx") if "padx" in keys else ""
                pady = self._safe_cget(w, "pady") if "pady" in keys else ""
                pad_str = f"{padx},{pady}" if (padx or pady) else ""

                nodes.append({
                    "id": nid,
                    "parentId": parent_id,
                    "depth": depth,
                    "type": cls,
                    "name": name,
                    "path": path,
                    "x": rx,
                    "y": ry,
                    "w": rw,
                    "h": rh,
                    "screenX": sx,
                    "screenY": sy,
                    "screenW": rw,
                    "screenH": rh,
                    "visible": visible,
                    "props": {
                        "width": self._safe_cget(w, "width") if "width" in keys else str(rw),
                        "height": self._safe_cget(w, "height") if "height" in keys else str(rh),
                        "margin": "",
                        "padding": pad_str,
                        "cornerRadius": "",
                        "opacity": "1",
                        "fontSize": font_sz,
                        "background": self._safe_cget(w, "bg") if "bg" in keys else "",
                        "foreground": self._safe_cget(w, "fg") if "fg" in keys else "",
                        "text": self._safe_cget(w, "text") if "text" in keys else "",
                        "visibility": "Visible" if visible else "Hidden",
                        "offsetX": "0",
                        "offsetY": "0",
                    },
                    "editable": editable,
                })
                for ch in w.winfo_children():
                    if len(nodes) >= 300:
                        break
                    walk(ch, nid, depth + 1, path)
            except Exception:
                return

        walk(self.root, "", 0, "")
        return {
            "framework": "tkinter",
            "windowTitle": self.get_window_title(),
            "width": int(self.root.winfo_width()),
            "height": int(self.root.winfo_height()),
            "dpiScale": 1.0,
            "nodes": nodes,
        }

    def patch(self, nid: str, prop: str, value: str) -> Dict[str, Any]:
        w = self._node_map.get(nid)
        if w is None:
            return {"ok": False, "error": f"Node not found: {nid}"}
        p = prop.lower()
        cls = str(w.winfo_class())
        name = str(w.winfo_name())
        path = self._path_map.get(nid, cls)
        orig_str = ""
        try:
            if p == "text":
                orig_str = self._safe_cget(w, "text")
                self._save_orig_once(nid, "text", orig_str)
                w.configure(text=str(value))
            elif p == "background":
                orig_str = self._safe_cget(w, "bg")
                self._save_orig_once(nid, "bg", orig_str)
                w.configure(bg=str(value))
            elif p == "foreground":
                orig_str = self._safe_cget(w, "fg")
                self._save_orig_once(nid, "fg", orig_str)
                w.configure(fg=str(value))
            elif p == "padding":
                ox = self._safe_cget(w, "padx")
                oy = self._safe_cget(w, "pady")
                orig_str = f"{ox},{oy}"
                self._save_orig_once(nid, "padding", (ox, oy))
                px, py = _parse_pad_xy(value)
                w.configure(padx=px, pady=py)
            elif p == "fontsize":
                if self._font_mod is None:
                    return {"ok": False, "error": "tkinter.font unavailable"}
                orig_font = w.cget("font")
                f = self._font_mod.Font(font=orig_font)
                orig_str = str(abs(int(f.cget("size"))))
                self._save_orig_once(nid, "font", orig_font)
                f.configure(size=max(6, int(round(_parse_float(value, 12)))))
                w.configure(font=f)
            elif p == "width":
                orig_str = self._safe_cget(w, "width")
                self._save_orig_once(nid, "width", orig_str)
                w.configure(width=max(1, int(round(_parse_float(value)))))
            elif p == "height":
                orig_str = self._safe_cget(w, "height")
                self._save_orig_once(nid, "height", orig_str)
                w.configure(height=max(1, int(round(_parse_float(value)))))
            elif p == "visibility":
                is_vis = nid not in self._geom_stash
                orig_str = "Visible" if is_vis else "Hidden"
                want_vis = str(value).lower() == "visible"
                if not want_vis and is_vis:
                    mgr = str(w.winfo_manager() or "")
                    info: Dict[str, Any] = {}
                    if mgr == "pack":
                        info = dict(w.pack_info())
                        w.pack_forget()
                    elif mgr == "grid":
                        info = dict(w.grid_info())
                        w.grid_forget()
                    elif mgr == "place":
                        info = dict(w.place_info())
                        w.place_forget()
                    if mgr:
                        self._geom_stash[nid] = (mgr, info)
                        self._save_orig_once(nid, "visibility", True)
                elif want_vis and not is_vis:
                    mgr, info = self._geom_stash.pop(nid)
                    self._restore_geom(w, mgr, info)
            else:
                return {"ok": False, "error": f"Unsupported property: {prop}"}
        except Exception as exc:
            return {"ok": False, "error": str(exc)}

        self._record_diff(nid, cls, name, path, prop, orig_str, value)
        return {"ok": True, "id": nid, "prop": prop, "orig": orig_str, "value": value}

    @staticmethod
    def _restore_geom(w: Any, mgr: str, info: Dict[str, Any]) -> None:
        if mgr == "pack":
            w.pack(**info)
        elif mgr == "grid":
            w.grid(**info)
        elif mgr == "place":
            w.place(**info)

    def reset(self, nid: str = "", prop: str = "") -> Dict[str, Any]:
        restored = 0
        targets = [nid] if nid else list(self._originals.keys())
        for tid in targets:
            w = self._node_map.get(tid)
            saved = self._originals.get(tid)
            if w is None or not saved:
                continue
            keys = [prop] if prop else list(saved.keys())
            for k in keys:
                if k not in saved:
                    continue
                val = saved[k]
                try:
                    if k == "text":
                        w.configure(text=val)
                    elif k == "bg":
                        w.configure(bg=val)
                    elif k == "fg":
                        w.configure(fg=val)
                    elif k == "padding":
                        w.configure(padx=val[0], pady=val[1])
                    elif k == "font":
                        w.configure(font=val)
                    elif k == "width":
                        w.configure(width=val)
                    elif k == "height":
                        w.configure(height=val)
                    elif k == "visibility" and tid in self._geom_stash:
                        mgr, info = self._geom_stash.pop(tid)
                        self._restore_geom(w, mgr, info)
                    restored += 1
                except Exception:
                    pass
                if prop:
                    saved.pop(k, None)
                    if tid in self._diffs:
                        self._diffs[tid].pop(k, None)
            if not prop:
                self._originals.pop(tid, None)
                self._diffs.pop(tid, None)
        return {"ok": True, "restored": restored}

    def highlight(self, nid: str) -> Dict[str, Any]:
        if not nid or nid in self._geom_stash:
            return {"ok": True, "screenRect": None}
        w = self._node_map.get(nid)
        if w is None:
            return {"ok": True, "screenRect": None}
        try:
            return {
                "ok": True,
                "screenRect": {
                    "x": int(w.winfo_rootx()),
                    "y": int(w.winfo_rooty()),
                    "w": max(1, int(w.winfo_width())),
                    "h": max(1, int(w.winfo_height())),
                },
            }
        except Exception:
            return {"ok": True, "screenRect": None}

    def start_pump(self, q: "queue.Queue[Any]", stop_flag: threading.Event) -> None:
        def poll() -> None:
            if stop_flag.is_set():
                return
            for _ in range(16):
                try:
                    fn, done, box = q.get_nowait()
                except queue.Empty:
                    break
                try:
                    box["result"] = fn()
                except Exception as exc:
                    box["error"] = exc
                finally:
                    done.set()
            try:
                if not stop_flag.is_set():
                    self.root.after(20, poll)
            except Exception:
                pass

        self.root.after(20, poll)


class BridgeHandle:
    def __init__(self, adapter: _BaseAdapter, server: http.server.ThreadingHTTPServer, port: int, stop_flag: threading.Event) -> None:
        self.adapter = adapter
        self._server = server
        self.port = port
        self.url = f"http://127.0.0.1:{port}"
        self.framework = adapter.framework
        self._stop_flag = stop_flag

    def stop(self) -> None:
        self._stop_flag.set()
        try:
            self._server.shutdown()
        except Exception:
            pass
        try:
            self._server.server_close()
        except Exception:
            pass


def _bind_server(handler_cls: Any, port: int) -> Tuple[http.server.ThreadingHTTPServer, int]:
    if port and port > 0:
        srv = http.server.ThreadingHTTPServer(("127.0.0.1", port), handler_cls)
        return srv, srv.server_address[1]
    last_err: Optional[Exception] = None
    for p in range(DEFAULT_PORT_START, DEFAULT_PORT_END + 1):
        try:
            srv = http.server.ThreadingHTTPServer(("127.0.0.1", p), handler_cls)
            return srv, p
        except OSError as exc:
            last_err = exc
    srv = http.server.ThreadingHTTPServer(("127.0.0.1", 0), handler_cls)
    return srv, srv.server_address[1]


def attach(root_widget: Any, port: int = 0) -> BridgeHandle:
    """Attach the live tuning bridge to a PyQt/PySide or Tkinter root window."""
    if hasattr(root_widget, "metaObject") and hasattr(root_widget, "children"):
        adapter: _BaseAdapter = QtAdapter(root_widget)
    elif hasattr(root_widget, "winfo_children") and hasattr(root_widget, "after"):
        adapter = TkinterAdapter(root_widget)
    else:
        raise TypeError("Unsupported root_widget: expected a PyQt/PySide QWidget or Tkinter Tk/Toplevel window.")

    task_q: "queue.Queue[Tuple[Callable[[], Any], threading.Event, Dict[str, Any]]]" = queue.Queue()
    stop_flag = threading.Event()
    bound_port_holder = [0]

    def run_on_ui(fn: Callable[[], Any], timeout: float = 3.0) -> Any:
        if stop_flag.is_set():
            return {"ok": False, "error": "Bridge stopped"}
        done = threading.Event()
        box: Dict[str, Any] = {}
        task_q.put((fn, done, box))
        if not done.wait(timeout):
            return {"ok": False, "error": "UI thread timeout"}
        if "error" in box:
            return {"ok": False, "error": str(box["error"])}
        return box.get("result", {"ok": True})

    class Handler(http.server.BaseHTTPRequestHandler):
        def log_message(self, fmt: str, *args: Any) -> None:
            return

        def _send_json(self, code: int, payload: Dict[str, Any]) -> None:
            raw = json.dumps(payload, ensure_ascii=False).encode("utf-8")
            self.send_response(code)
            self.send_header("Content-Type", "application/json; charset=utf-8")
            self.send_header("Content-Length", str(len(raw)))
            self.send_header("Cache-Control", "no-store")
            self.send_header("Access-Control-Allow-Origin", "*")
            self.send_header("Connection", "close")
            self.end_headers()
            self.wfile.write(raw)

        def _read_json(self) -> Dict[str, Any]:
            try:
                length = int(self.headers.get("Content-Length", "0"))
            except ValueError:
                length = 0
            if length <= 0:
                return {}
            body = self.rfile.read(length).decode("utf-8", errors="replace")
            try:
                data = json.loads(body)
                return data if isinstance(data, dict) else {}
            except Exception:
                return {}

        def do_OPTIONS(self) -> None:
            self._send_json(200, {"ok": True})

        def do_GET(self) -> None:
            path = self.path.split("?", 1)[0]
            if path == "/__tuner/info":
                self._send_json(200, run_on_ui(lambda: adapter.get_info(bound_port_holder[0])))
            elif path == "/__tuner/tree":
                self._send_json(200, run_on_ui(adapter.get_tree))
            elif path == "/__tuner/diff":
                self._send_json(200, run_on_ui(adapter.get_diff))
            else:
                self._send_json(404, {"ok": False, "error": "Not found"})

        def do_POST(self) -> None:
            path = self.path.split("?", 1)[0]
            data = self._read_json()
            if path == "/__tuner/patch":
                nid = str(data.get("id", ""))
                prop = str(data.get("prop", ""))
                val = str(data.get("value", ""))
                self._send_json(200, run_on_ui(lambda: adapter.patch(nid, prop, val)))
            elif path == "/__tuner/reset":
                nid = str(data.get("id", ""))
                prop = str(data.get("prop", ""))
                self._send_json(200, run_on_ui(lambda: adapter.reset(nid, prop)))
            elif path == "/__tuner/highlight":
                nid = str(data.get("id", ""))
                self._send_json(200, run_on_ui(lambda: adapter.highlight(nid)))
            else:
                self._send_json(404, {"ok": False, "error": "Not found"})

    server, bound_port = _bind_server(Handler, port)
    bound_port_holder[0] = bound_port
    adapter.start_pump(task_q, stop_flag)

    t = threading.Thread(target=server.serve_forever, daemon=True, name=f"AiUiTunerPyBridge-{bound_port}")
    t.start()
    return BridgeHandle(adapter, server, bound_port, stop_flag)
