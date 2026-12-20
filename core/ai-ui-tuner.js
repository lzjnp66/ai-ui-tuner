/*!
 * AI UI Tuner v1.4.0
 * Universal zero-dependency Shadow DOM UI adjustment workbench for AI-generated frontends.
 * Shortcut: Ctrl+Shift+U (toggle) | Ctrl+Shift+F (freeze hover/menu) | Ctrl+Shift+B (compare before/after) | Esc (cancel pick/edit) | Ctrl+Z (undo)
 */
(function (global) {
  "use strict";

  if (!global || !global.document) return;
  var doc = global.document;

  if (global.__AI_UI_TUNER__ && typeof global.__AI_UI_TUNER__.toggle === "function") {
    global.__AI_UI_TUNER__.toggle();
    return;
  }

  var HOST_ID = "ai-ui-tuner-host";
  var VERSION = "1.4.0";

  var QUICK_NOTE_CHIPS = [
    "做大一点",
    "字再醒目点",
    "颜色柔和点",
    "对齐更整齐",
    "间距宽一点",
    "做成毛玻璃风格"
  ];

  var state = {
    open: false,
    picking: true,
    frozen: false,
    comparingOriginal: false,
    simpleMode: true,
    tipDismissed: false,
    quickNoteOpen: false,
    exportView: "diff",       // diff | md
    themeOverride: "auto",    // auto | dark | light
    activeTab: "element", // element | theme | trash | export
    selectedEl: null,
    hoveredEl: null,
    editingEl: null,
    editingOrigText: "",
    textEdits: new Map(),     // el -> { el, selector, framework, orig, next }
    deletedNodes: new Map(),  // el -> { el, selector, framework, label, prevDisplay, prevPriority }
    styleEdits: new Map(),    // el -> { el, selector, framework, props: Map<prop, { orig, next }> }
    noteEdits: new Map(),     // el -> { el, selector, framework, label, text }
    reorders: [],             // { el, selector, framework, fromIndex, toIndex, summary }
    cssVarEdits: new Map(),   // name -> { name, orig, next }
    cssVars: new Map(),       // name -> { name, value, type, source }
    undoStack: [],
    panelPos: null            // { left, top }
  };

  var origThemeSnap = null;
  var wiredIframeDocs = new Set();

  var hostEl = null;
  var shadow = null;
  var ui = {};
  var rafOverlay = 0;

  /* ------------------------------------------------------------------ Utilities */
  function isHostNode(node) {
    if (!node) return false;
    if (node === hostEl || node === doc.documentElement || node === doc.body) {
      return node === hostEl;
    }
    var cur = node;
    var guard = 0;
    while (cur && guard < 120) {
      if (cur === hostEl) return true;
      if (cur.dataset && cur.dataset.aiUiTuner === "true") return true;
      if (cur.parentNode) {
        cur = cur.parentNode;
      } else if (cur.host) {
        cur = cur.host;
      } else if (cur.ownerDocument && cur.ownerDocument !== doc && cur.ownerDocument.defaultView && cur.ownerDocument.defaultView.frameElement) {
        cur = cur.ownerDocument.defaultView.frameElement;
      } else {
        break;
      }
      guard++;
    }
    return false;
  }

  function isHostEvent(e) {
    if (!e) return false;
    if (isHostNode(e.target)) return true;
    if (typeof e.composedPath === "function") {
      try {
        var path = e.composedPath();
        if (path && path.indexOf(hostEl) >= 0) return true;
      } catch (_) {}
    }
    return false;
  }

  function isSelectable(el) {
    if (!el || el.nodeType !== 1) return false;
    if (isHostNode(el)) return false;
    var tag = (el.tagName || "").toUpperCase();
    if (tag === "HTML" || tag === "HEAD" || tag === "SCRIPT" || tag === "STYLE" || tag === "LINK" || tag === "META") {
      return false;
    }
    if (state.deletedNodes.has(el)) return false;
    return true;
  }

  function escHtml(s) {
    return String(s == null ? "" : s).replace(/[&<>"']/g, function (c) {
      return ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" })[c];
    });
  }

  function getElementIndex(el) {
    if (!el || !el.parentElement) return 0;
    var idx = 0;
    var sibs = el.parentElement.children;
    for (var i = 0; i < sibs.length; i++) {
      if (sibs[i] === el) return idx;
      idx++;
    }
    return idx;
  }

  function buildSimpleSegment(cur) {
    if (cur.id && /^[A-Za-z_][\w-]*$/.test(cur.id)) {
      return { text: "#" + cur.id, stop: true };
    }
    var testId = cur.getAttribute ? cur.getAttribute("data-testid") : null;
    if (testId) {
      return { text: '[data-testid="' + testId.replace(/"/g, '\\"') + '"]', stop: true };
    }
    var tag = (cur.tagName || "div").toLowerCase();
    var seg = tag;
    var clsList = [];
    if (cur.classList && cur.classList.length) {
      for (var i = 0; i < cur.classList.length && clsList.length < 2; i++) {
        var cn = cur.classList[i];
        if (cn && !/^(hover|active|focus|selected|open|show|hidden|ng-|css-)/.test(cn) && cn.length < 32) {
          clsList.push(cn);
        }
      }
    }
    if (clsList.length) {
      seg += "." + clsList.join(".");
    } else if (cur.parentElement) {
      var sameTag = 0;
      var nth = 1;
      var ch = cur.parentElement.children;
      for (var j = 0; j < ch.length; j++) {
        if ((ch[j].tagName || "").toLowerCase() === tag) {
          sameTag++;
          if (ch[j] === cur) nth = sameTag;
        }
      }
      if (sameTag > 1) seg += ":nth-of-type(" + nth + ")";
    }
    return { text: seg, stop: false };
  }

  function buildSelectorChain(el) {
    var parts = [];
    var cur = el;
    var depth = 0;
    while (cur && cur.nodeType === 1 && depth < 5) {
      var owner = cur.ownerDocument || doc;
      if (cur === owner.documentElement) break;
      var segInfo = buildSimpleSegment(cur);
      parts.unshift(segInfo.text);
      if (segInfo.stop) break;
      if (cur.parentElement) {
        cur = cur.parentElement;
        depth++;
        continue;
      }
      if (cur.parentNode && cur.parentNode.nodeType === 11 && cur.parentNode.host) {
        var hostSel = buildSelector(cur.parentNode.host);
        if (hostSel) return hostSel + " >>> " + parts.join(" > ");
        break;
      }
      if (owner !== doc && owner.defaultView && owner.defaultView.frameElement) {
        var frameSel = buildSelector(owner.defaultView.frameElement);
        if (frameSel) return frameSel + " >>> " + parts.join(" > ");
        break;
      }
      break;
    }
    return parts.join(" > ");
  }

  function buildSelector(el) {
    if (!el || el.nodeType !== 1) return "";
    var owner = el.ownerDocument || doc;
    var inShadow = false;
    var p = el;
    var guard = 0;
    while (p && guard < 40) {
      if (p.parentNode && p.parentNode.nodeType === 11 && p.parentNode.host) {
        inShadow = true;
        break;
      }
      if (!p.parentElement && p.parentNode && p.parentNode.nodeType !== 1) break;
      p = p.parentElement || p.parentNode;
      guard++;
    }
    if (!inShadow && owner === doc) {
      if (el.id && /^[A-Za-z_][\w-]*$/.test(el.id)) {
        return "#" + el.id;
      }
    }
    return buildSelectorChain(el);
  }

  function getViewportRect(el) {
    if (!el || typeof el.getBoundingClientRect !== "function") {
      return { left: 0, top: 0, width: 0, height: 0 };
    }
    var r = el.getBoundingClientRect();
    var left = r.left || 0;
    var top = r.top || 0;
    var curDoc = el.ownerDocument || doc;
    var hops = 0;
    while (curDoc && curDoc !== doc && hops < 8) {
      var frame = null;
      try {
        frame = curDoc.defaultView ? curDoc.defaultView.frameElement : null;
      } catch (_) {
        break;
      }
      if (!frame || typeof frame.getBoundingClientRect !== "function") break;
      var fr = frame.getBoundingClientRect();
      left += fr.left || 0;
      top += fr.top || 0;
      curDoc = frame.ownerDocument || null;
      hops++;
    }
    return { left: left, top: top, width: r.width || 0, height: r.height || 0 };
  }

  function deepElementFromPoint(clientX, clientY) {
    if (typeof doc.elementFromPoint !== "function") return null;
    var curDoc = doc;
    var x = clientX;
    var y = clientY;
    var hit = null;
    try {
      hit = curDoc.elementFromPoint(x, y);
    } catch (_) {
      return null;
    }
    var hops = 0;
    while (hit && hops < 12) {
      if (isHostNode(hit)) return hit;
      if (hit.shadowRoot && typeof hit.shadowRoot.elementFromPoint === "function") {
        var inner = null;
        try { inner = hit.shadowRoot.elementFromPoint(x, y); } catch (_) { inner = null; }
        if (!inner || inner === hit) break;
        hit = inner;
        hops++;
        continue;
      }
      if ((hit.tagName || "").toUpperCase() === "IFRAME") {
        var fDoc = null;
        try { fDoc = hit.contentDocument; } catch (_) { fDoc = null; }
        if (!fDoc || typeof fDoc.elementFromPoint !== "function") break;
        var fr = hit.getBoundingClientRect();
        x = x - (fr.left || 0);
        y = y - (fr.top || 0);
        var fHit = null;
        try { fHit = fDoc.elementFromPoint(x, y); } catch (_) { fHit = null; }
        if (!fHit) break;
        hit = fHit;
        hops++;
        continue;
      }
      break;
    }
    return hit;
  }

  function resolveEventTarget(e, fallbackEl) {
    if (!e) return fallbackEl || null;
    if (typeof e.clientX === "number" && typeof e.clientY === "number") {
      var owner = (e.target && e.target.ownerDocument) || doc;
      var cx = e.clientX;
      var cy = e.clientY;
      if (owner !== doc && owner.defaultView && owner.defaultView.frameElement) {
        var f = owner.defaultView.frameElement;
        var fr = getViewportRect(f);
        cx += fr.left;
        cy += fr.top;
      }
      var deep = deepElementFromPoint(cx, cy);
      if (deep && !isHostNode(deep)) return deep;
    }
    if (typeof e.composedPath === "function") {
      try {
        var path = e.composedPath();
        if (path && path.length && path[0] && path[0].nodeType === 1 && !isHostNode(path[0])) {
          return path[0];
        }
      } catch (_) {}
    }
    return fallbackEl || e.target || null;
  }

  function probeFramework(el) {
    if (!el) return null;
    try {
      var keys = Object.keys(el);
      for (var i = 0; i < keys.length; i++) {
        var k = keys[i];
        if (k.indexOf("__reactFiber$") === 0 || k.indexOf("__reactInternalInstance$") === 0) {
          var fiber = el[k];
          var hops = 0;
          while (fiber && hops < 18) {
            var t = fiber.type;
            var name = typeof t === "function" ? (t.displayName || t.name) : (t && t.displayName);
            if (name) {
              var src = fiber._debugSource;
              var loc = src && src.fileName ? (src.fileName + (src.lineNumber ? ":" + src.lineNumber : "")) : "";
              return { framework: "React", component: name, source: loc };
            }
            fiber = fiber.return;
            hops++;
          }
        }
        if (k === "__vueParentComponent" && el[k]) {
          var vComp = el[k];
          var vType = vComp.type || {};
          var vName = vType.name || vType.__name || "";
          var vFile = vType.__file || "";
          if (vName || vFile) {
            return { framework: "Vue", component: vName || "Component", source: vFile };
          }
        }
      }
    } catch (_) {}
    return null;
  }

  function formatAnchor(selector, fw) {
    if (fw && fw.component) {
      return "`" + selector + "` (组件: `" + fw.component + "`" + (fw.source ? " @ `" + fw.source + "`" : "") + ")";
    }
    return "`" + selector + "`";
  }

  function getShortLabel(el) {
    if (!el) return "";
    var tag = (el.tagName || "div").toLowerCase();
    var id = el.id ? "#" + el.id : "";
    var cls = el.classList && el.classList.length ? "." + Array.prototype.slice.call(el.classList, 0, 2).join(".") : "";
    return tag + id + cls;
  }

  function getHumanElementName(el) {
    if (!el) return "未知区域";
    var tag = (el.tagName || "DIV").toUpperCase();
    var rawTxt = "";
    try { rawTxt = String(el.textContent || "").replace(/\s+/g, " ").trim(); } catch (_) { rawTxt = ""; }
    var snip = rawTxt ? ("「" + rawTxt.slice(0, 12) + (rawTxt.length > 12 ? "…" : "") + "」") : "";
    if (/^H[1-6]$/.test(tag)) return "标题" + snip;
    if (tag === "BUTTON" || (el.getAttribute && el.getAttribute("role") === "button")) return "按钮" + snip;
    if (tag === "A") return "链接" + snip;
    if (tag === "IMG" || tag === "SVG" || tag === "PICTURE") return "图片";
    if (tag === "INPUT" || tag === "TEXTAREA" || tag === "SELECT") return "输入框" + snip;
    if (tag === "P" || tag === "SPAN" || tag === "LABEL") return "文字" + snip;
    if (tag === "NAV") return "导航栏";
    if (tag === "HEADER") return "顶部栏";
    if (tag === "FOOTER") return "底部栏";
    if (tag === "ASIDE") return "侧边栏";
    if (tag === "ARTICLE" || tag === "SECTION" || (el.classList && el.classList.contains && el.classList.contains("card"))) {
      return "卡片" + snip;
    }
    return "区域" + snip;
  }

  function humanizeCssVar(name) {
    var n = String(name || "").toLowerCase();
    if (/bg|background|surface/.test(n)) {
      if (/card/.test(n)) return "卡片底色";
      if (/panel|side/.test(n)) return "面板底色";
      return "背景颜色";
    }
    if (/accent|primary|brand/.test(n)) return "主强调色";
    if (/secondary/.test(n)) return "辅助强调色";
    if (/text|fg|foreground/.test(n)) {
      if (/muted|sub/.test(n)) return "辅助文字色";
      return "文字颜色";
    }
    if (/border|line|divider/.test(n)) return "边框颜色";
    if (/radius|round/.test(n)) return "圆角大小";
    if (/gap|space|pad/.test(n)) return "排列间距";
    if (/font/.test(n)) return "字体设置";
    return "主题项 " + name;
  }

  function computedStyleOf(el) {
    try {
      if (global.getComputedStyle) return global.getComputedStyle(el);
    } catch (_) {}
    return el.style || {};
  }

  function rgbToHex(val) {
    if (!val) return "#000000";
    var v = String(val).trim();
    if (/^#[0-9a-fA-F]{6}$/.test(v)) return v.toLowerCase();
    if (/^#[0-9a-fA-F]{3}$/.test(v)) {
      return ("#" + v[1] + v[1] + v[2] + v[2] + v[3] + v[3]).toLowerCase();
    }
    var m = v.match(/rgba?\(\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)/i);
    if (!m) return null;
    function hex2(n) {
      var s = Math.max(0, Math.min(255, Number(n))).toString(16);
      return s.length === 1 ? "0" + s : s;
    }
    return "#" + hex2(m[1]) + hex2(m[2]) + hex2(m[3]);
  }

  function parsePx(val, fallback) {
    var m = String(val || "").match(/(-?\d+(?:\.\d+)?)\s*px/);
    return m ? Math.round(parseFloat(m[1])) : (fallback || 0);
  }

  function parseBlurPx(val) {
    var m = String(val || "").match(/blur\(\s*(\d+(?:\.\d+)?)px\s*\)/i);
    return m ? Math.round(parseFloat(m[1])) : 0;
  }

  /* ------------------------------------------------------------------ Tailwind Mapping */
  var TW_SPACE_SCALE = {
    0: "0", 2: "0.5", 4: "1", 6: "1.5", 8: "2", 10: "2.5", 12: "3", 14: "3.5",
    16: "4", 20: "5", 24: "6", 28: "7", 32: "8", 36: "9", 40: "10", 44: "11",
    48: "12", 56: "14", 64: "16", 80: "20", 96: "24"
  };
  var TW_RADIUS_SCALE = {
    0: "none", 2: "sm", 4: "", 6: "md", 8: "lg", 12: "xl", 16: "2xl", 24: "3xl", 9999: "full"
  };
  var TW_TEXT_SCALE = {
    12: "xs", 14: "sm", 16: "base", 18: "lg", 20: "xl", 24: "2xl", 30: "3xl", 36: "4xl", 48: "5xl"
  };
  var TW_BLUR_SCALE = {
    0: "none", 4: "sm", 8: "", 12: "md", 16: "lg", 24: "xl", 40: "2xl", 64: "3xl"
  };
  var TW_CLASS_RE = /^(p|px|py|pt|pb|pl|pr|m|mx|my|mt|mb|ml|mr|gap|w|h|min-w|max-w|text|bg|border|rounded|flex|grid|items|justify|opacity|backdrop-blur|shadow|space-)-/;

  function isTailwindElement(el) {
    if (!el || !el.classList || !el.classList.length) return false;
    var hits = 0;
    for (var i = 0; i < el.classList.length; i++) {
      var cn = el.classList[i];
      if (cn === "flex" || cn === "grid" || cn === "rounded" || cn === "border" || TW_CLASS_RE.test(cn)) {
        hits++;
        if (hits >= 1) return true;
      }
    }
    return false;
  }

  function suggestTailwindClass(prop, val, el) {
    if (!val || val === "(unset)") return "";
    var p = String(prop || "").toLowerCase();
    if (p === "padding" || p === "margin" || p === "gap") {
      var prefix = p === "padding" ? "p" : (p === "margin" ? "m" : "gap");
      var px = parsePx(val, NaN);
      if (isNaN(px)) return "";
      var tok = Object.prototype.hasOwnProperty.call(TW_SPACE_SCALE, px) ? TW_SPACE_SCALE[px] : null;
      return tok != null ? (prefix + "-" + tok) : (prefix + "-[" + px + "px]");
    }
    if (p === "border-radius") {
      var rpx = parsePx(val, NaN);
      if (isNaN(rpx)) return "";
      if (Object.prototype.hasOwnProperty.call(TW_RADIUS_SCALE, rpx)) {
        var rTok = TW_RADIUS_SCALE[rpx];
        return rTok === "" ? "rounded" : ("rounded-" + rTok);
      }
      return "rounded-[" + rpx + "px]";
    }
    if (p === "font-size") {
      var fpx = parsePx(val, NaN);
      if (isNaN(fpx)) return "";
      return Object.prototype.hasOwnProperty.call(TW_TEXT_SCALE, fpx) ? ("text-" + TW_TEXT_SCALE[fpx]) : ("text-[" + fpx + "px]");
    }
    if (p === "opacity") {
      var opNum = parseFloat(val);
      if (isNaN(opNum)) return "";
      var pct = Math.round(opNum * 100);
      if (pct % 5 === 0 && pct >= 0 && pct <= 100) return "opacity-" + pct;
      return "opacity-[" + opNum.toFixed(2) + "]";
    }
    if (p === "backdrop-filter") {
      var bpx = parseBlurPx(val);
      if (Object.prototype.hasOwnProperty.call(TW_BLUR_SCALE, bpx)) {
        var bTok = TW_BLUR_SCALE[bpx];
        return bTok === "" ? "backdrop-blur" : ("backdrop-blur-" + bTok);
      }
      return "backdrop-blur-[" + bpx + "px]";
    }
    if (p === "width" || p === "height") {
      var dpx = parsePx(val, NaN);
      if (isNaN(dpx)) return "";
      return (p === "width" ? "w" : "h") + "-[" + dpx + "px]";
    }
    if (p === "color" || p === "background-color") {
      var hex = rgbToHex(val);
      if (hex) return (p === "color" ? "text" : "bg") + "-[" + hex + "]";
    }
    return "";
  }

  /* ------------------------------------------------------------------ Theme Override & Freeze */
  function captureOrigThemeSnap() {
    if (origThemeSnap || !doc.documentElement) return;
    var rootEl = doc.documentElement;
    origThemeSnap = {
      hadDark: !!(rootEl.classList && rootEl.classList.contains("dark")),
      dataTheme: rootEl.getAttribute ? rootEl.getAttribute("data-theme") : null,
      colorScheme: rootEl.style ? rootEl.style.getPropertyValue("color-scheme") : ""
    };
  }

  function setThemeOverride(mode) {
    if (state.comparingOriginal) setCompareOriginal(false);
    applyThemeOverrideInternal(mode);
  }

  function applyThemeOverrideInternal(mode) {
    var rootEl = doc.documentElement;
    if (!rootEl) return;
    captureOrigThemeSnap();
    var m = (mode === "dark" || mode === "light") ? mode : "auto";
    state.themeOverride = m;
    if (m === "dark") {
      if (rootEl.classList) rootEl.classList.add("dark");
      if (rootEl.setAttribute) rootEl.setAttribute("data-theme", "dark");
      if (rootEl.style) rootEl.style.setProperty("color-scheme", "dark");
    } else if (m === "light") {
      if (rootEl.classList) rootEl.classList.remove("dark");
      if (rootEl.setAttribute) rootEl.setAttribute("data-theme", "light");
      if (rootEl.style) rootEl.style.setProperty("color-scheme", "light");
    } else if (origThemeSnap) {
      if (rootEl.classList) {
        if (origThemeSnap.hadDark) rootEl.classList.add("dark");
        else rootEl.classList.remove("dark");
      }
      if (rootEl.setAttribute && rootEl.removeAttribute) {
        if (origThemeSnap.dataTheme != null) rootEl.setAttribute("data-theme", origThemeSnap.dataTheme);
        else rootEl.removeAttribute("data-theme");
      }
      if (rootEl.style) {
        if (origThemeSnap.colorScheme) rootEl.style.setProperty("color-scheme", origThemeSnap.colorScheme);
        else rootEl.style.removeProperty("color-scheme");
      }
    }
    if (ui.pTheme && !ui.pTheme.classList.contains("hidden")) {
      var sEl = shadow && shadow.querySelector("#varSearch");
      renderThemeTab(sEl ? sEl.value : "");
    }
  }

  function applyRawThemeSnap(snap) {
    var rootEl = doc.documentElement;
    if (!rootEl || !snap) return;
    if (rootEl.classList) {
      if (snap.hadDark) rootEl.classList.add("dark");
      else rootEl.classList.remove("dark");
    }
    if (rootEl.setAttribute && rootEl.removeAttribute) {
      if (snap.dataTheme != null) rootEl.setAttribute("data-theme", snap.dataTheme);
      else rootEl.removeAttribute("data-theme");
    }
    if (rootEl.style) {
      if (snap.colorScheme) rootEl.style.setProperty("color-scheme", snap.colorScheme);
      else rootEl.style.removeProperty("color-scheme");
    }
  }

  function moveChildToIndex(parent, el, targetIdx) {
    if (!parent || !el || !parent.children) return;
    var sibs = parent.children;
    if (targetIdx <= 0) {
      parent.insertBefore(el, sibs[0] || null);
      return;
    }
    if (targetIdx >= sibs.length - 1) {
      parent.appendChild(el);
      return;
    }
    var curIdx = getElementIndex(el);
    var ref = curIdx < targetIdx ? sibs[targetIdx + 1] : sibs[targetIdx];
    parent.insertBefore(el, ref || null);
  }

  function setCompareOriginal(enabled) {
    var next = !!enabled;
    if (next === state.comparingOriginal) return state.comparingOriginal;
    if (next && state.editingEl) commitInlineTextEdit(false);
    state.comparingOriginal = next;

    if (next) {
      state.deletedNodes.forEach(function (info, el) {
        if (info.prevDisplay) el.style.setProperty("display", info.prevDisplay, info.prevPriority || "");
        else el.style.removeProperty("display");
      });
      state.textEdits.forEach(function (t, el) {
        el.textContent = t.orig;
      });
      state.styleEdits.forEach(function (se, el) {
        se.props.forEach(function (pInfo, prop) {
          if (pInfo.origInline) el.style.setProperty(prop, pInfo.origInline);
          else el.style.removeProperty(prop);
        });
      });
      state.cssVarEdits.forEach(function (ce, name) {
        if (ce.origInline) doc.documentElement.style.setProperty(name, ce.origInline);
        else doc.documentElement.style.removeProperty(name);
      });
      for (var i = state.reorders.length - 1; i >= 0; i--) {
        var r = state.reorders[i];
        moveChildToIndex(r.parent || (r.el && r.el.parentElement), r.el, r.fromIndex);
      }
      if (origThemeSnap) applyRawThemeSnap(origThemeSnap);
    } else {
      for (var j = 0; j < state.reorders.length; j++) {
        var r2 = state.reorders[j];
        moveChildToIndex(r2.parent || (r2.el && r2.el.parentElement), r2.el, r2.toIndex);
      }
      state.cssVarEdits.forEach(function (ce, name) {
        doc.documentElement.style.setProperty(name, ce.next);
      });
      state.styleEdits.forEach(function (se, el) {
        se.props.forEach(function (pInfo, prop) {
          el.style.setProperty(prop, pInfo.next);
        });
      });
      state.textEdits.forEach(function (t, el) {
        el.textContent = t.next;
      });
      state.deletedNodes.forEach(function (info, el) {
        el.style.setProperty("display", "none", "important");
      });
      if (state.themeOverride && state.themeOverride !== "auto") {
        applyThemeOverrideInternal(state.themeOverride);
      }
    }

    if (ui.compareBanner) {
      ui.compareBanner.classList.toggle("hidden", !state.comparingOriginal);
    }
    updateButtons();
    scheduleOverlay();
    return state.comparingOriginal;
  }

  function setFrozen(on) {
    state.frozen = !!on;
    updateButtons();
    if (ui.toast) {
      showToast(state.frozen ? "已冻结悬停/菜单状态（可安心点选弹窗）" : "已解除页面状态冻结");
    }
  }

  /* ------------------------------------------------------------------ CSS Variable Scanner */
  function classifyVar(val) {
    var v = String(val || "").trim();
    if (/^(#[0-9a-fA-F]{3,8}|rgba?\(|hsla?\(|oklch\(|oklab\()/i.test(v)) return "color";
    if (/^-?\d+(?:\.\d+)?px$/i.test(v)) return "px";
    if (/^-?\d+(?:\.\d+)?%$/i.test(v)) return "percent";
    return "text";
  }

  function scanCssVariables() {
    var found = new Map();
    var rootStyle = doc.documentElement ? doc.documentElement.style : null;
    var rootComputed = computedStyleOf(doc.documentElement);

    function recordVar(name, rawVal, source) {
      if (!name || name.indexOf("--") !== 0) return;
      if (name.indexOf("--ai-tuner-") === 0) return;
      var val = (rootComputed && typeof rootComputed.getPropertyValue === "function")
        ? (rootComputed.getPropertyValue(name).trim() || String(rawVal || "").trim())
        : String(rawVal || "").trim();
      if (!val) return;
      if (!found.has(name)) {
        found.set(name, { name: name, value: val, type: classifyVar(val), source: source });
      }
    }

    try {
      var sheets = doc.styleSheets || [];
      for (var i = 0; i < sheets.length; i++) {
        var rules = null;
        try { rules = sheets[i].cssRules; } catch (_) { continue; }
        if (!rules) continue;
        for (var j = 0; j < rules.length; j++) {
          var rule = rules[j];
          if (!rule || !rule.style) continue;
          var sel = rule.selectorText || "";
          if (sel === ":root" || sel === "html" || sel.indexOf(":root") >= 0) {
            for (var k = 0; k < rule.style.length; k++) {
              var prop = rule.style[k];
              if (prop && prop.indexOf("--") === 0) {
                recordVar(prop, rule.style.getPropertyValue(prop), "stylesheet");
              }
            }
          }
        }
      }
    } catch (_) {}

    if (rootStyle) {
      for (var m = 0; m < rootStyle.length; m++) {
        var pName = rootStyle[m];
        if (pName && pName.indexOf("--") === 0) {
          recordVar(pName, rootStyle.getPropertyValue(pName), "inline");
        }
      }
    }

    state.cssVars = found;
    return found;
  }

  /* ------------------------------------------------------------------ Undo & Mutations */
  function pushUndo(action) {
    state.undoStack.push(action);
    if (state.undoStack.length > 60) state.undoStack.shift();
    updateButtons();
  }

  function applyStyleProp(el, prop, nextVal, recordUndo) {
    if (!el) return;
    if (state.comparingOriginal) setCompareOriginal(false);
    var entry = state.styleEdits.get(el);
    if (!entry) {
      entry = {
        el: el,
        selector: buildSelector(el),
        framework: probeFramework(el),
        props: new Map()
      };
      state.styleEdits.set(el, entry);
    }
    var prevInline = el.style.getPropertyValue(prop);
    var cs = computedStyleOf(el);
    var origComputed = (cs && typeof cs.getPropertyValue === "function" ? cs.getPropertyValue(prop) : cs[prop]) || prevInline || "";
    if (!entry.props.has(prop)) {
      entry.props.set(prop, { orig: String(origComputed).trim() || "(unset)", origInline: prevInline, next: nextVal });
    } else {
      entry.props.get(prop).next = nextVal;
    }
    el.style.setProperty(prop, nextVal);

    if (recordUndo) {
      pushUndo({
        type: "style",
        el: el,
        prop: prop,
        prevInline: prevInline
      });
    }
    scheduleOverlay();
    refreshExportTab();
  }

  function deleteElement(el) {
    if (state.comparingOriginal) setCompareOriginal(false);
    if (!isSelectable(el)) return;
    var prevDisplay = el.style.getPropertyValue("display");
    var prevPriority = el.style.getPropertyPriority("display");
    var info = {
      el: el,
      selector: buildSelector(el),
      framework: probeFramework(el),
      label: getShortLabel(el),
      prevDisplay: prevDisplay,
      prevPriority: prevPriority
    };
    state.deletedNodes.set(el, info);
    el.style.setProperty("display", "none", "important");
    pushUndo({ type: "delete", el: el });
    if (state.selectedEl === el) {
      state.selectedEl = el.parentElement && isSelectable(el.parentElement) ? el.parentElement : null;
    }
    if (state.hoveredEl === el) state.hoveredEl = null;
    renderAll();
    showToast("已隐藏 " + info.label + "（可在回收站恢复）");
  }

  function restoreElement(el) {
    if (state.comparingOriginal) setCompareOriginal(false);
    var info = state.deletedNodes.get(el);
    if (!info) return;
    if (info.prevDisplay) {
      el.style.setProperty("display", info.prevDisplay, info.prevPriority || "");
    } else {
      el.style.removeProperty("display");
    }
    state.deletedNodes.delete(el);
    state.selectedEl = el;
    renderAll();
    showToast("已恢复 " + info.label);
  }

  function reorderElement(el, dir) {
    if (state.comparingOriginal) setCompareOriginal(false);
    if (!el || !el.parentElement) return;
    var parent = el.parentElement;
    var fromIdx = getElementIndex(el);
    var target = dir < 0 ? el.previousElementSibling : el.nextElementSibling;
    while (target && isHostNode(target)) {
      target = dir < 0 ? target.previousElementSibling : target.nextElementSibling;
    }
    if (!target) {
      showToast(dir < 0 ? "已经是第一个子元素" : "已经是最后一个子元素");
      return;
    }
    if (dir < 0) {
      parent.insertBefore(el, target);
    } else {
      parent.insertBefore(target, el);
    }
    var toIdx = getElementIndex(el);
    state.reorders.push({
      el: el,
      parent: parent,
      selector: buildSelector(el),
      framework: probeFramework(el),
      fromIndex: fromIdx,
      toIndex: toIdx,
      summary: "同级顺序由第 " + (fromIdx + 1) + " 位调整到第 " + (toIdx + 1) + " 位"
    });
    pushUndo({ type: "reorder", el: el, dir: -dir });
    scheduleOverlay();
    refreshExportTab();
    showToast("已将元素调换至第 " + (toIdx + 1) + " 位");
  }

  function startInlineTextEdit(el) {
    if (state.comparingOriginal) setCompareOriginal(false);
    if (!isSelectable(el)) return;
    if (state.editingEl && state.editingEl !== el) commitInlineTextEdit();
    state.editingEl = el;
    state.editingOrigText = el.textContent || "";
    el.setAttribute("contenteditable", "true");
    el.dataset.aiUiTunerEditing = "true";
    try { el.focus(); } catch (_) {}
    updateButtons();
    showToast("原地改字中：Enter 确认，Esc 取消");
  }

  function commitInlineTextEdit(cancel) {
    var el = state.editingEl;
    if (!el) return;
    el.removeAttribute("contenteditable");
    if (el.dataset) delete el.dataset.aiUiTunerEditing;
    var nextText = el.textContent || "";
    var origSnap = state.editingOrigText;
    state.editingEl = null;
    state.editingOrigText = "";

    if (cancel) {
      el.textContent = origSnap;
      updateButtons();
      scheduleOverlay();
      return;
    }

    if (nextText !== origSnap) {
      var existing = state.textEdits.get(el);
      if (!existing) {
        state.textEdits.set(el, {
          el: el,
          selector: buildSelector(el),
          framework: probeFramework(el),
          orig: origSnap,
          next: nextText
        });
      } else {
        existing.next = nextText;
      }
      pushUndo({ type: "text", el: el, prevText: origSnap });
      renderTrashTab();
      refreshExportTab();
      showToast("已记录文案修改");
    }
    updateButtons();
    scheduleOverlay();
  }

  function setCssVar(name, nextVal, recordUndo) {
    if (state.comparingOriginal) setCompareOriginal(false);
    var info = state.cssVars.get(name);
    var origVal = info ? info.value : (computedStyleOf(doc.documentElement).getPropertyValue(name).trim() || nextVal);
    var prevInline = doc.documentElement.style.getPropertyValue(name);
    var edit = state.cssVarEdits.get(name);
    if (!edit) {
      edit = { name: name, orig: origVal, origInline: prevInline, next: nextVal };
      state.cssVarEdits.set(name, edit);
    } else {
      edit.next = nextVal;
    }
    doc.documentElement.style.setProperty(name, nextVal);
    if (recordUndo) {
      pushUndo({ type: "cssvar", name: name, prevInline: prevInline });
    }
    refreshExportTab();
  }

  function setElementNote(el, noteText, recordUndo) {
    if (!el) return;
    if (state.comparingOriginal) setCompareOriginal(false);
    var clean = String(noteText == null ? "" : noteText).trim();
    var prevEntry = state.noteEdits.get(el);
    var prevText = prevEntry ? prevEntry.text : "";
    if (clean === prevText) return;
    if (!clean) {
      state.noteEdits.delete(el);
    } else {
      state.noteEdits.set(el, {
        el: el,
        selector: buildSelector(el),
        framework: probeFramework(el),
        label: getHumanElementName(el),
        text: clean
      });
    }
    if (recordUndo !== false) {
      pushUndo({ type: "note", el: el, prevText: prevText });
    }
    scheduleOverlay();
    refreshExportTab();
  }

  function setSimpleMode(flag) {
    state.simpleMode = !!flag;
    if (ui.tSimpleMode) {
      ui.tSimpleMode.textContent = state.simpleMode ? "简洁" : "专业";
      ui.tSimpleMode.classList.toggle("active", !state.simpleMode);
    }
    renderAll();
    return state.simpleMode;
  }

  function undo() {
    if (state.comparingOriginal) setCompareOriginal(false);
    if (state.editingEl) {
      commitInlineTextEdit(true);
      return;
    }
    var act = state.undoStack.pop();
    if (!act) return;
    if (act.type === "delete") {
      restoreElement(act.el);
      return;
    }
    if (act.type === "note") {
      if (act.prevText) {
        state.noteEdits.set(act.el, {
          el: act.el,
          selector: buildSelector(act.el),
          framework: probeFramework(act.el),
          label: getHumanElementName(act.el),
          text: act.prevText
        });
      } else {
        state.noteEdits.delete(act.el);
      }
    } else if (act.type === "text") {
      var prev = act.prevText;
      act.el.textContent = prev;
      var te = state.textEdits.get(act.el);
      if (te) {
        if (te.orig === prev) state.textEdits.delete(act.el);
        else te.next = prev;
      }
    } else if (act.type === "style") {
      if (act.prevInline) act.el.style.setProperty(act.prop, act.prevInline);
      else act.el.style.removeProperty(act.prop);
      var se = state.styleEdits.get(act.el);
      if (se && se.props.has(act.prop)) {
        se.props.delete(act.prop);
        if (se.props.size === 0) state.styleEdits.delete(act.el);
      }
    } else if (act.type === "cssvar") {
      if (act.prevInline) doc.documentElement.style.setProperty(act.name, act.prevInline);
      else doc.documentElement.style.removeProperty(act.name);
      state.cssVarEdits.delete(act.name);
    } else if (act.type === "reorder") {
      var el = act.el;
      var p = el && el.parentElement;
      if (p) {
        var t = act.dir < 0 ? el.previousElementSibling : el.nextElementSibling;
        if (t && !isHostNode(t)) {
          if (act.dir < 0) p.insertBefore(el, t);
          else p.insertBefore(t, el);
        }
      }
      state.reorders.pop();
    }
    renderAll();
    showToast("已撤销上一步操作");
  }

  function resetAll() {
    if (state.editingEl) commitInlineTextEdit(true);
    state.deletedNodes.forEach(function (info, el) {
      if (info.prevDisplay) el.style.setProperty("display", info.prevDisplay, info.prevPriority || "");
      else el.style.removeProperty("display");
    });
    state.deletedNodes.clear();

    state.textEdits.forEach(function (t, el) {
      el.textContent = t.orig;
    });
    state.textEdits.clear();

    state.styleEdits.forEach(function (se, el) {
      se.props.forEach(function (pInfo, prop) {
        if (pInfo.origInline) el.style.setProperty(prop, pInfo.origInline);
        else el.style.removeProperty(prop);
      });
    });
    state.styleEdits.clear();

    state.cssVarEdits.forEach(function (ce, name) {
      if (ce.origInline) doc.documentElement.style.setProperty(name, ce.origInline);
      else doc.documentElement.style.removeProperty(name);
    });
    state.cssVarEdits.clear();
    state.noteEdits.clear();
    state.quickNoteOpen = false;

    if (origThemeSnap) {
      applyThemeOverrideInternal("auto");
    }
    state.comparingOriginal = false;
    if (ui.compareBanner) ui.compareBanner.classList.add("hidden");
    state.frozen = false;
    state.reorders = [];
    state.undoStack = [];
    renderAll();
    showToast("已还原全部页面修改");
  }

  /* ------------------------------------------------------------------ AI Patch Export */
  function countTotalChanges() {
    var styleCount = 0;
    state.styleEdits.forEach(function (se) { styleCount += se.props.size; });
    return state.deletedNodes.size + state.reorders.length + state.textEdits.size + styleCount + state.cssVarEdits.size + state.noteEdits.size;
  }

  function exportPatch() {
    var total = countTotalChanges();
    var lines = [];
    lines.push("# AI UI Patch 改码单");
    lines.push("> 💡 给 AI 的指令：请严格按照以下修改清单帮我修改对应界面源码，保持原有业务逻辑不变。");
    lines.push("> 页面标题: " + (doc.title || "未命名页面") + " | 变更总计: " + total + " 项");
    lines.push("");

    if (state.deletedNodes.size > 0) {
      lines.push("## 1. 删除 / 隐藏的模块");
      state.deletedNodes.forEach(function (info) {
        lines.push("- 移除 " + formatAnchor(info.selector, info.framework) + "（原元素: `" + info.label + "`）");
      });
      lines.push("");
    }

    if (state.reorders.length > 0) {
      lines.push("## 2. 模块顺序调整");
      state.reorders.forEach(function (r) {
        lines.push("- 移动 " + formatAnchor(r.selector, r.framework) + "：" + r.summary);
      });
      lines.push("");
    }

    if (state.textEdits.size > 0) {
      lines.push("## 3. 文字文案修改");
      state.textEdits.forEach(function (t) {
        lines.push("- " + formatAnchor(t.selector, t.framework) + ": `" + t.orig.trim() + "` -> `" + t.next.trim() + "`");
      });
      lines.push("");
    }

    if (state.styleEdits.size > 0) {
      lines.push("## 4. 元素样式与尺寸微调");
      state.styleEdits.forEach(function (se) {
        var useTw = isTailwindElement(se.el);
        lines.push("- " + formatAnchor(se.selector, se.framework) + ":");
        se.props.forEach(function (pInfo, prop) {
          var twHint = "";
          if (useTw) {
            var twNext = suggestTailwindClass(prop, pInfo.next, se.el);
            var twOrig = suggestTailwindClass(prop, pInfo.orig, se.el);
            if (twNext) {
              twHint = twOrig && twOrig !== twNext
                ? (" (Tailwind 建议: `" + twOrig + "` -> `" + twNext + "`)")
                : (" (Tailwind 建议: `" + twNext + "`)");
            }
          }
          lines.push("  - `" + prop + "`: `" + pInfo.orig + "` -> `" + pInfo.next + "`" + twHint);
        });
      });
      lines.push("");
    }

    if (state.cssVarEdits.size > 0) {
      lines.push("## 5. 全局主题 CSS 变量修改");
      lines.push("```css");
      lines.push(":root {");
      state.cssVarEdits.forEach(function (ce) {
        lines.push("  " + ce.name + ": " + ce.next + "; /* 原: " + ce.orig + " */");
      });
      lines.push("}");
      lines.push("```");
      lines.push("");
    }

    if (state.noteEdits.size > 0) {
      lines.push("## 6. 自然语言修改意见与批注");
      state.noteEdits.forEach(function (ne) {
        lines.push("- " + formatAnchor(ne.selector, ne.framework) + "（" + ne.label + "）：" + ne.text);
      });
      lines.push("");
    }

    if (total === 0) {
      lines.push("当前尚未记录任何改动。请在页面上点选元素进行改字、调样式、删除或调整全局主题变量。");
    }

    return lines.join("\n");
  }

  /* ------------------------------------------------------------------ Shadow DOM Workbench UI */
  function buildShadowUi() {
    hostEl = doc.createElement("div");
    hostEl.id = HOST_ID;
    hostEl.dataset.aiUiTuner = "true";
    hostEl.style.cssText = "all:initial;position:fixed;inset:0;z-index:2147483647;pointer-events:none;";

    shadow = hostEl.attachShadow ? hostEl.attachShadow({ mode: "open" }) : hostEl;

    var style = doc.createElement("style");
    style.textContent = [
      ":host{all:initial;font-family:'Microsoft YaHei UI','Segoe UI',system-ui,sans-serif;font-size:13px;color:#e2e8f0;}",
      "*{box-sizing:border-box;}",
      ".pill{position:fixed;right:16px;bottom:16px;pointer-events:auto;display:flex;align-items:center;gap:8px;padding:8px 14px;border-radius:999px;background:rgba(15,23,42,0.9);color:#f8fafc;border:1px solid rgba(56,189,248,0.55);box-shadow:0 8px 24px rgba(0,0,0,0.45);cursor:pointer;backdrop-filter:blur(12px);font-size:12px;font-weight:600;}",
      ".pill:hover{border-color:#22d3ee;transform:translateY(-1px);}",
      ".pill-dot{width:8px;height:8px;border-radius:50%;background:#22d3ee;box-shadow:0 0 8px #22d3ee;}",
      ".hidden{display:none!important;}",
      ".hover-box,.select-box{position:fixed;pointer-events:none;border-radius:4px;transition:all 0.05s ease-out;}",
      ".hover-box{border:1.5px dashed #38bdf8;background:rgba(56,189,248,0.08);z-index:1;}",
      ".select-box{border:2px solid #22d3ee;background:rgba(34,211,238,0.06);box-shadow:0 0 0 1px rgba(15,23,42,0.8);z-index:2;}",
      ".box-tag{position:absolute;left:0;top:-22px;padding:2px 6px;border-radius:4px;background:#0f172a;color:#38bdf8;border:1px solid rgba(56,189,248,0.5);font-size:11px;white-space:nowrap;font-family:ui-monospace,monospace;}",
      ".resize-handle{position:absolute;right:-6px;bottom:-6px;width:12px;height:12px;border-radius:3px;background:#22d3ee;border:2px solid #0f172a;pointer-events:auto;cursor:nwse-resize;}",
      ".panel{position:fixed;top:16px;right:16px;width:368px;max-width:calc(100vw - 24px);max-height:calc(100vh - 32px);display:flex;flex-direction:column;pointer-events:auto;background:rgba(15,23,42,0.92);color:#e2e8f0;border:1px solid rgba(56,189,248,0.35);border-radius:12px;box-shadow:0 18px 48px rgba(0,0,0,0.6);backdrop-filter:blur(16px);overflow:hidden;z-index:10;}",
      ".hd{display:flex;align-items:center;justify-content:space-between;gap:8px;padding:10px 12px;background:rgba(30,41,59,0.75);border-bottom:1px solid rgba(255,255,255,0.1);cursor:move;user-select:none;}",
      ".hd-title{display:flex;align-items:center;gap:7px;font-weight:700;font-size:13px;color:#f8fafc;}",
      ".hd-ops{display:flex;align-items:center;gap:4px;}",
      ".btn{padding:4px 9px;border-radius:6px;border:1px solid rgba(255,255,255,0.14);background:rgba(255,255,255,0.06);color:#e2e8f0;font-size:12px;cursor:pointer;display:inline-flex;align-items:center;justify-content:center;gap:4px;}",
      ".btn:hover{border-color:rgba(56,189,248,0.6);background:rgba(56,189,248,0.14);}",
      ".btn:disabled{opacity:0.4;cursor:default;}",
      ".btn.primary{background:linear-gradient(135deg,#22d3ee,#6366f1);color:#090d16;border-color:transparent;font-weight:700;}",
      ".btn.danger{color:#fca5a5;border-color:rgba(248,113,113,0.35);}",
      ".btn.danger:hover{background:rgba(239,68,68,0.22);}",
      ".btn.active{background:rgba(34,211,238,0.22);border-color:#22d3ee;color:#fff;}",
      ".tabs{display:grid;grid-template-columns:repeat(4,1fr);border-bottom:1px solid rgba(255,255,255,0.1);background:rgba(15,23,42,0.7);}",
      ".tab{padding:8px 4px;border:0;border-bottom:2px solid transparent;background:transparent;color:#94a3b8;font-size:12px;font-weight:600;cursor:pointer;}",
      ".tab.active{color:#38bdf8;border-bottom-color:#22d3ee;}",
      ".body{padding:12px;overflow-y:auto;flex:1 1 auto;display:flex;flex-direction:column;gap:10px;}",
      ".card{padding:10px;border-radius:8px;background:rgba(30,41,59,0.55);border:1px solid rgba(255,255,255,0.08);display:flex;flex-direction:column;gap:8px;}",
      ".row{display:flex;align-items:center;justify-content:space-between;gap:8px;font-size:12px;}",
      ".grid2{display:grid;grid-template-columns:repeat(2,minmax(0,1fr));gap:6px;}",
      ".label{color:#94a3b8;font-size:11.5px;}",
      ".mono{font-family:ui-monospace,Consolas,monospace;font-size:11.5px;word-break:break-all;}",
      "input[type='range']{width:100%;accent-color:#22d3ee;cursor:pointer;}",
      "input[type='text'],textarea{width:100%;padding:6px 8px;border-radius:6px;border:1px solid rgba(255,255,255,0.14);background:rgba(15,23,42,0.85);color:#f8fafc;font-size:12px;font-family:inherit;outline:none;}",
      "input[type='text']:focus,textarea:focus{border-color:#22d3ee;}",
      "input[type='color']{width:28px;height:24px;border:0;padding:0;background:transparent;cursor:pointer;}",
      ".badge{padding:1px 6px;border-radius:999px;background:rgba(56,189,248,0.18);color:#38bdf8;font-size:11px;font-variant-numeric:tabular-nums;}",
      ".compare-banner{position:fixed;top:14px;left:50%;transform:translateX(-50%);pointer-events:auto;padding:7px 14px;border-radius:999px;background:rgba(245,158,11,0.94);color:#090d16;font-size:12px;font-weight:700;border:1px solid #fde68a;box-shadow:0 8px 24px rgba(0,0,0,0.45);cursor:pointer;z-index:18;}",
      ".seg-tabs{display:grid;grid-template-columns:1fr 1fr;gap:4px;background:rgba(11,15,23,0.7);padding:3px;border-radius:7px;border:1px solid rgba(255,255,255,0.08);}",
      ".diff-card{padding:8px;border-radius:7px;background:rgba(15,23,42,0.85);border:1px solid rgba(255,255,255,0.09);display:flex;flex-direction:column;gap:5px;}",
      ".diff-pair{display:grid;grid-template-columns:1fr auto 1fr;gap:5px;align-items:center;font-family:ui-monospace,Consolas,monospace;font-size:11px;}",
      ".diff-before{padding:3px 6px;border-radius:4px;background:rgba(239,68,68,0.14);color:#fca5a5;text-decoration:line-through;word-break:break-all;}",
      ".diff-after{padding:3px 6px;border-radius:4px;background:rgba(34,211,238,0.14);color:#67e8f9;word-break:break-all;}",
      ".color-dot{display:inline-block;width:9px;height:9px;border-radius:2px;border:1px solid rgba(255,255,255,0.35);margin-right:4px;vertical-align:middle;}",
      ".tip-bar{display:flex;align-items:center;justify-content:space-between;gap:8px;padding:6px 10px;background:rgba(34,211,238,0.1);border-bottom:1px solid rgba(34,211,238,0.22);color:#bae6fd;font-size:11.5px;line-height:1.4;}",
      ".quick-bar{position:fixed;pointer-events:auto;display:flex;flex-direction:column;gap:6px;z-index:15;}",
      ".qb-row{display:flex;align-items:center;gap:4px;padding:4px 6px;border-radius:999px;background:rgba(15,23,42,0.95);border:1px solid rgba(34,211,238,0.55);box-shadow:0 10px 28px rgba(0,0,0,0.55);backdrop-filter:blur(12px);}",
      ".qb-btn{padding:4px 8px;border-radius:999px;border:0;background:transparent;color:#f1f5f9;font-size:11.5px;font-weight:600;cursor:pointer;white-space:nowrap;}",
      ".qb-btn:hover{background:rgba(34,211,238,0.2);color:#fff;}",
      ".qb-btn.danger{color:#fca5a5;}",
      ".qb-note-pop{width:280px;padding:10px;border-radius:10px;background:rgba(15,23,42,0.97);border:1px solid rgba(34,211,238,0.45);box-shadow:0 14px 36px rgba(0,0,0,0.65);display:flex;flex-direction:column;gap:6px;}",
      ".chip-row{display:flex;flex-wrap:wrap;gap:5px;}",
      ".chip-btn{padding:3px 8px;border-radius:999px;border:1px solid rgba(148,163,184,0.3);background:rgba(30,41,59,0.75);color:#cbd5e1;font-size:11px;cursor:pointer;}",
      ".chip-btn:hover{border-color:#22d3ee;color:#fff;}",
      ".chip-btn.active{background:rgba(34,211,238,0.22);border-color:#22d3ee;color:#fff;}",
      ".adv-box{border-top:1px dashed rgba(148,163,184,0.2);padding-top:8px;margin-top:4px;}",
      ".adv-box summary{cursor:pointer;color:#94a3b8;font-size:12px;font-weight:600;margin-bottom:6px;user-select:none;}",
      ".toast{position:fixed;bottom:20px;left:50%;transform:translateX(-50%);padding:7px 14px;border-radius:999px;background:#0f172a;border:1px solid #22d3ee;color:#f8fafc;font-size:12px;box-shadow:0 8px 24px rgba(0,0,0,0.45);opacity:0;pointer-events:none;transition:opacity 0.2s;z-index:20;}"
    ].join("");
    shadow.appendChild(style);

    var wrap = doc.createElement("div");
    wrap.innerHTML = [
      '<div class="hover-box hidden"><span class="box-tag"></span></div>',
      '<div class="select-box hidden"><span class="box-tag"></span><div class="resize-handle" title="拖拽调整宽高"></div></div>',
      '<div class="quick-bar hidden" id="quickBar">',
      '  <div class="qb-row">',
      '    <button type="button" class="qb-btn" id="qbEdit">✏️ 改字</button>',
      '    <button type="button" class="qb-btn" id="qbNote">💬 写意见</button>',
      '    <button type="button" class="qb-btn" id="qbStyle">🎨 调外观</button>',
      '    <button type="button" class="qb-btn danger" id="qbHide">🗑️ 藏起来</button>',
      '    <button type="button" class="qb-btn" id="qbParent">⬆️ 选大一块</button>',
      '  </div>',
      '  <div class="qb-note-pop hidden" id="qbNotePop">',
      '    <input type="text" id="qbNoteInput" placeholder="用大白话写想怎么改，如：做大点…" />',
      '    <div class="chip-row" id="qbChips"></div>',
      '    <div class="row"><button type="button" class="btn" id="qbNoteCancel">取消</button><button type="button" class="btn primary" id="qbNoteSave">记下意见</button></div>',
      '  </div>',
      '</div>',
      '<div class="compare-banner hidden" id="compareBanner">👁 正在查看改前原貌（松手或点击返回改后）</div>',
      '<div class="pill" title="点击打开 AI UI 调参台 (Ctrl+Shift+U)"><span class="pill-dot"></span><span>点我改界面</span></div>',
      '<div class="panel hidden">',
      '  <div class="hd">',
      '    <div class="hd-title"><span class="pill-dot"></span><span>界面调整助手</span></div>',
      '    <div class="hd-ops">',
      '      <button type="button" class="btn active" id="tPick">✏️ 挑东西改</button>',
      '      <button type="button" class="btn" id="tSimpleMode" title="切换简洁或专业视图">简洁</button>',
      '      <button type="button" class="btn" id="tFreeze" title="冻结悬停/下拉弹窗 (Ctrl+Shift+F)">❄️ 冻结</button>',
      '      <button type="button" class="btn" id="tCompare" title="单击切换或按住预览改前原貌 (Ctrl+Shift+B)">👁 看改前</button>',
      '      <button type="button" class="btn" id="tUndo" disabled>撤销</button>',
      '      <button type="button" class="btn" id="tClose" title="收起 (Ctrl+Shift+U)">×</button>',
      '    </div>',
      '  </div>',
      '  <div class="tip-bar" id="tipBar"><span>单击选要改的地方 · 双击直接改字 · 想正常点网页按钮请点上方「挑东西改」切换</span><button type="button" class="btn" id="tipClose" style="padding:1px 6px;font-size:11px;">×</button></div>',
      '  <div class="tabs">',
      '    <button type="button" class="tab active" data-tab="element">改这块</button>',
      '    <button type="button" class="tab" data-tab="theme">配色</button>',
      '    <button type="button" class="tab" data-tab="trash">已藏 <span class="badge" id="bTrash">0</span></button>',
      '    <button type="button" class="tab" data-tab="export">发AI <span class="badge" id="bDiff">0</span></button>',
      '  </div>',
      '  <div class="body">',
      '    <div id="pElement"></div>',
      '    <div id="pTheme" class="hidden"></div>',
      '    <div id="pTrash" class="hidden"></div>',
      '    <div id="pExport" class="hidden"></div>',
      '  </div>',
      '</div>',
      '<div class="toast"></div>'
    ].join("");
    shadow.appendChild(wrap);

    ui.hoverBox = shadow.querySelector(".hover-box");
    ui.hoverTag = ui.hoverBox.querySelector(".box-tag");
    ui.selectBox = shadow.querySelector(".select-box");
    ui.selectTag = ui.selectBox.querySelector(".box-tag");
    ui.resizeHandle = ui.selectBox.querySelector(".resize-handle");
    ui.pill = shadow.querySelector(".pill");
    ui.panel = shadow.querySelector(".panel");
    ui.hd = shadow.querySelector(".hd");
    ui.tPick = shadow.querySelector("#tPick");
    ui.tSimpleMode = shadow.querySelector("#tSimpleMode");
    ui.tFreeze = shadow.querySelector("#tFreeze");
    ui.tCompare = shadow.querySelector("#tCompare");
    ui.compareBanner = shadow.querySelector("#compareBanner");
    ui.tipBar = shadow.querySelector("#tipBar");
    ui.tipClose = shadow.querySelector("#tipClose");
    ui.quickBar = shadow.querySelector("#quickBar");
    ui.qbNotePop = shadow.querySelector("#qbNotePop");
    ui.qbNoteInput = shadow.querySelector("#qbNoteInput");
    ui.qbChips = shadow.querySelector("#qbChips");
    ui.tUndo = shadow.querySelector("#tUndo");
    ui.tClose = shadow.querySelector("#tClose");
    ui.bTrash = shadow.querySelector("#bTrash");
    ui.bDiff = shadow.querySelector("#bDiff");
    ui.pElement = shadow.querySelector("#pElement");
    ui.pTheme = shadow.querySelector("#pTheme");
    ui.pTrash = shadow.querySelector("#pTrash");
    ui.pExport = shadow.querySelector("#pExport");
    ui.toast = shadow.querySelector(".toast");

    (doc.documentElement || doc.body).appendChild(hostEl);
    wirePanelEvents();
  }

  function showToast(msg) {
    if (!ui.toast) return;
    ui.toast.textContent = msg;
    ui.toast.style.opacity = "1";
    clearTimeout(showToast._t);
    showToast._t = setTimeout(function () {
      if (ui.toast) ui.toast.style.opacity = "0";
    }, 2000);
  }

  function updateOverlayBoxes() {
    rafOverlay = 0;
    if (!ui.hoverBox || !ui.selectBox) return;
    if (!state.open || state.comparingOriginal || !state.picking || !state.hoveredEl || state.hoveredEl === state.selectedEl || state.deletedNodes.has(state.hoveredEl)) {
      ui.hoverBox.classList.add("hidden");
    } else {
      try {
        var hr = getViewportRect(state.hoveredEl);
        ui.hoverBox.style.left = hr.left + "px";
        ui.hoverBox.style.top = hr.top + "px";
        ui.hoverBox.style.width = hr.width + "px";
        ui.hoverBox.style.height = hr.height + "px";
        ui.hoverTag.textContent = state.simpleMode
          ? getHumanElementName(state.hoveredEl)
          : (getShortLabel(state.hoveredEl) + " (" + Math.round(hr.width) + "×" + Math.round(hr.height) + ")");
        ui.hoverBox.classList.remove("hidden");
      } catch (_) {
        ui.hoverBox.classList.add("hidden");
      }
    }

    if (!state.open || state.comparingOriginal || !state.selectedEl || state.deletedNodes.has(state.selectedEl)) {
      ui.selectBox.classList.add("hidden");
      if (ui.quickBar) ui.quickBar.classList.add("hidden");
    } else {
      try {
        var sr = getViewportRect(state.selectedEl);
        ui.selectBox.style.left = sr.left + "px";
        ui.selectBox.style.top = sr.top + "px";
        ui.selectBox.style.width = sr.width + "px";
        ui.selectBox.style.height = sr.height + "px";
        var hasNote = state.noteEdits.has(state.selectedEl) ? " 💬" : "";
        ui.selectTag.textContent = (state.simpleMode
          ? getHumanElementName(state.selectedEl)
          : (getShortLabel(state.selectedEl) + " (" + Math.round(sr.width) + "×" + Math.round(sr.height) + ")")) + hasNote;
        ui.selectBox.classList.remove("hidden");
        if (ui.quickBar) {
          if (state.editingEl) {
            ui.quickBar.classList.add("hidden");
          } else {
            var qTop = sr.top >= 48 ? (sr.top - 42) : (sr.top + sr.height + 10);
            var qLeft = Math.max(8, Math.min((global.innerWidth || 1200) - 340, sr.left));
            ui.quickBar.style.top = qTop + "px";
            ui.quickBar.style.left = qLeft + "px";
            ui.quickBar.classList.remove("hidden");
          }
        }
      } catch (_) {
        ui.selectBox.classList.add("hidden");
        if (ui.quickBar) ui.quickBar.classList.add("hidden");
      }
    }
  }

  function scheduleOverlay() {
    if (rafOverlay) return;
    if (typeof global.requestAnimationFrame === "function") {
      rafOverlay = global.requestAnimationFrame(updateOverlayBoxes);
    } else {
      updateOverlayBoxes();
    }
  }

  function updateButtons() {
    if (!ui.tPick) return;
    ui.tPick.classList.toggle("active", state.picking);
    ui.tPick.textContent = state.picking ? "✏️ 挑东西改" : "🖱️ 正常点网页";
    if (ui.tSimpleMode) {
      ui.tSimpleMode.textContent = state.simpleMode ? "简洁" : "专业";
      ui.tSimpleMode.classList.toggle("active", !state.simpleMode);
    }
    if (ui.tipBar) {
      ui.tipBar.classList.toggle("hidden", !!state.tipDismissed);
    }
    if (ui.tFreeze) {
      ui.tFreeze.classList.toggle("active", state.frozen);
      ui.tFreeze.textContent = state.frozen ? "❄️ 已冻结" : "❄️ 冻结";
      ui.tFreeze.classList.toggle("hidden", !!state.simpleMode);
    }
    if (ui.tCompare) {
      ui.tCompare.classList.toggle("active", state.comparingOriginal);
      ui.tCompare.textContent = state.comparingOriginal ? "👁 回改后" : "👁 看改前";
    }
    if (ui.compareBanner) {
      ui.compareBanner.classList.toggle("hidden", !state.comparingOriginal);
    }
    if (ui.qbNotePop) {
      ui.qbNotePop.classList.toggle("hidden", !state.quickNoteOpen);
    }
    ui.tUndo.disabled = state.undoStack.length === 0;
    ui.bTrash.textContent = String(state.deletedNodes.size);
    ui.bDiff.textContent = String(countTotalChanges());
  }

  function toggleChipPhrase(baseText, phrase) {
    var s = String(baseText || "").trim();
    var parts = s ? s.split(/[，,;；]/).map(function (p) { return p.trim(); }).filter(Boolean) : [];
    var idx = parts.indexOf(phrase);
    if (idx >= 0) parts.splice(idx, 1);
    else parts.push(phrase);
    return parts.join("，");
  }

  function renderElementTab() {
    if (!ui.pElement) return;
    var el = state.selectedEl;
    if (!el || !isSelectable(el)) {
      ui.pElement.innerHTML = [
        '<div class="card">',
        '  <div style="font-weight:700;color:#f8fafc;">点一下页面里想改的地方</div>',
        '  <div class="label" style="line-height:1.6;">• 单击选中按钮、标题或卡片<br>• 双击直接改文字内容<br>• 选中后可以写一句大白话意见，或拖滑块调整大小和颜色<br>• 想正常点击网页按钮？点顶部「挑东西改」切换为「正常点网页」</div>',
        '</div>'
      ].join("");
      return;
    }

    var sel = buildSelector(el);
    var fw = probeFramework(el);
    var cs = computedStyleOf(el);
    var rect = typeof el.getBoundingClientRect === "function" ? el.getBoundingClientRect() : { width: 0, height: 0 };
    var wVal = parsePx(cs.width, Math.round(rect.width));
    var hVal = parsePx(cs.height, Math.round(rect.height));
    var padVal = parsePx(cs.paddingTop, 0);
    var marVal = parsePx(cs.marginTop, 0);
    var gapVal = parsePx(cs.gap, 0);
    var radVal = parsePx(cs.borderTopLeftRadius || cs.borderRadius, 0);
    var fsVal = parsePx(cs.fontSize, 14);
    var opVal = cs.opacity != null && cs.opacity !== "" ? Math.round(parseFloat(cs.opacity) * 100) : 100;
    var blurVal = parseBlurPx(cs.backdropFilter || cs.webkitBackdropFilter);
    var fgHex = rgbToHex(cs.color) || "#e2e8f0";
    var bgHex = rgbToHex(cs.backgroundColor) || "#14181d";
    var humanName = getHumanElementName(el);
    var curNote = state.noteEdits.has(el) ? state.noteEdits.get(el).text : "";
    var chipsHtml = QUICK_NOTE_CHIPS.map(function (c) {
      var active = curNote.indexOf(c) >= 0 ? " active" : "";
      return '<button type="button" class="chip-btn' + active + '" data-note-chip="' + escHtml(c) + '">' + escHtml(c) + '</button>';
    }).join("");

    ui.pElement.innerHTML = [
      '<div class="card">',
      '  <div class="row"><strong style="color:#f8fafc;">' + escHtml(humanName) + '</strong>' + (state.simpleMode ? '' : ('<span class="badge">' + escHtml(getShortLabel(el)) + '</span>')) + '</div>',
      '  <div class="grid2">',
      '    <button type="button" class="btn" id="eEditText">✏️ 直接改文字</button>',
      '    <button type="button" class="btn danger" id="eDelete">🗑️ 藏起来</button>',
      '    <button type="button" class="btn" id="eParent">⬆️ 选大一块</button>',
      '    <button type="button" class="btn" id="eChild">⬇️ 选里面小块</button>',
      '    <button type="button" class="btn" id="eMovePrev">← 往前移</button>',
      '    <button type="button" class="btn" id="eMoveNext">→ 往后移</button>',
      '  </div>',
      '</div>',
      '<div class="card">',
      '  <strong style="color:#f8fafc;">💬 写句大白话告诉 AI 怎么改</strong>',
      '  <textarea id="eNoteInput" rows="2" placeholder="例如：按钮再大气点、颜色柔和点、和上面对齐…">' + escHtml(curNote) + '</textarea>',
      '  <div class="chip-row">' + chipsHtml + '</div>',
      '</div>',
      '<div class="card">',
      '  <div class="row"><strong style="color:#f8fafc;">调整大小和外观</strong><span class="label">或直接拖蓝框右下角</span></div>',
      '  <div><div class="row"><span>字号大小</span><span class="mono" id="vFs">' + fsVal + 'px</span></div><input type="range" id="rFs" min="10" max="48" value="' + fsVal + '"></div>',
      '  <div class="grid2" style="padding-top:2px;">',
      '    <label class="row"><span>文字颜色</span><input type="color" id="cFg" value="' + fgHex + '"></label>',
      '    <label class="row"><span>背景颜色</span><input type="color" id="cBg" value="' + bgHex + '"></label>',
      '  </div>',
      '  <div><div class="row"><span>圆角大小</span><span class="mono" id="vRad">' + radVal + 'px</span></div><input type="range" id="rRad" min="0" max="40" value="' + radVal + '"></div>',
      '  <div><div class="row"><span>内部留白</span><span class="mono" id="vPad">' + padVal + 'px</span></div><input type="range" id="rPad" min="0" max="64" value="' + padVal + '"></div>',
      '  <div><div class="row"><span>宽度</span><span class="mono" id="vW">' + wVal + 'px</span></div><input type="range" id="rW" min="20" max="1600" value="' + wVal + '"></div>',
      '  <div><div class="row"><span>高度</span><span class="mono" id="vH">' + hVal + 'px</span></div><input type="range" id="rH" min="16" max="1000" value="' + hVal + '"></div>',
      '  <div><div class="row"><span>透明度</span><span class="mono" id="vOp">' + opVal + '%</span></div><input type="range" id="rOp" min="10" max="100" value="' + opVal + '"></div>',
      '  <details class="adv-box"' + (state.simpleMode ? '' : ' open') + '>',
      '    <summary>更多精细参数（专业）</summary>',
      '    <div style="display:flex;flex-direction:column;gap:8px;">',
      '      <div class="mono label">' + escHtml(sel) + '</div>',
      fw ? ('      <div class="label">组件：<span class="mono" style="color:#38bdf8;">' + escHtml(fw.component + (fw.source ? " (" + fw.source + ")" : "")) + '</span></div>') : "",
      '      <div><div class="row"><span>外部间距 (margin)</span><span class="mono" id="vMar">' + marVal + 'px</span></div><input type="range" id="rMar" min="0" max="64" value="' + marVal + '"></div>',
      '      <div><div class="row"><span>排列间隔 (gap)</span><span class="mono" id="vGap">' + gapVal + 'px</span></div><input type="range" id="rGap" min="0" max="48" value="' + gapVal + '"></div>',
      '      <div><div class="row"><span>模糊玻璃 (blur)</span><span class="mono" id="vBlur">' + blurVal + 'px</span></div><input type="range" id="rBlur" min="0" max="40" value="' + blurVal + '"></div>',
      '    </div>',
      '  </details>',
      '</div>'
    ].join("");

    shadow.querySelector("#eParent").onclick = function () {
      if (el.parentElement && isSelectable(el.parentElement)) {
        state.selectedEl = el.parentElement;
        state.quickNoteOpen = false;
        renderAll();
      } else showToast("已经是最外层了");
    };
    shadow.querySelector("#eChild").onclick = function () {
      var ch = el.firstElementChild;
      if (ch && isSelectable(ch)) {
        state.selectedEl = ch;
        state.quickNoteOpen = false;
        renderAll();
      } else showToast("里面没有更小的元素了");
    };
    shadow.querySelector("#eEditText").onclick = function () { startInlineTextEdit(el); };
    shadow.querySelector("#eDelete").onclick = function () { deleteElement(el); };
    shadow.querySelector("#eMovePrev").onclick = function () { reorderElement(el, -1); };
    shadow.querySelector("#eMoveNext").onclick = function () { reorderElement(el, 1); };

    var noteInp = shadow.querySelector("#eNoteInput");
    if (noteInp) {
      noteInp.oninput = function () {
        setElementNote(el, noteInp.value, false);
      };
      noteInp.onchange = function () {
        setElementNote(el, noteInp.value, true);
      };
    }
    ui.pElement.querySelectorAll("[data-note-chip]").forEach(function (chip) {
      chip.onclick = function () {
        var phrase = chip.getAttribute("data-note-chip");
        var nextText = toggleChipPhrase(noteInp ? noteInp.value : curNote, phrase);
        if (noteInp) noteInp.value = nextText;
        setElementNote(el, nextText, true);
        renderElementTab();
      };
    });

    function bindRange(id, labelId, prop, fmt) {
      var input = shadow.querySelector("#" + id);
      var lbl = shadow.querySelector("#" + labelId);
      if (!input) return;
      input.oninput = function () {
        var valStr = fmt(input.value);
        if (lbl) lbl.textContent = valStr;
        applyStyleProp(el, prop, valStr, false);
      };
      input.onchange = function () {
        applyStyleProp(el, prop, fmt(input.value), true);
      };
    }

    bindRange("rW", "vW", "width", function (v) { return v + "px"; });
    bindRange("rH", "vH", "height", function (v) { return v + "px"; });
    bindRange("rPad", "vPad", "padding", function (v) { return v + "px"; });
    bindRange("rMar", "vMar", "margin", function (v) { return v + "px"; });
    bindRange("rGap", "vGap", "gap", function (v) { return v + "px"; });
    bindRange("rRad", "vRad", "border-radius", function (v) { return v + "px"; });
    bindRange("rFs", "vFs", "font-size", function (v) { return v + "px"; });
    bindRange("rOp", "vOp", "opacity", function (v) { return (Number(v) / 100).toFixed(2); });
    bindRange("rBlur", "vBlur", "backdrop-filter", function (v) { return "blur(" + v + "px)"; });

    shadow.querySelector("#cFg").oninput = function (e) { applyStyleProp(el, "color", e.target.value, true); };
    shadow.querySelector("#cBg").oninput = function (e) { applyStyleProp(el, "background-color", e.target.value, true); };
  }

  function renderThemeTab(filterText) {
    if (!ui.pTheme) return;
    if (state.cssVars.size === 0) scanCssVariables();
    var q = String(filterText || "").trim().toLowerCase();
    var vars = [];
    state.cssVars.forEach(function (info) {
      if (!q || info.name.toLowerCase().indexOf(q) >= 0 || info.value.toLowerCase().indexOf(q) >= 0) {
        vars.push(info);
      }
    });

    var listHtml = vars.slice(0, 60).map(function (v) {
      var curVal = state.cssVarEdits.has(v.name) ? state.cssVarEdits.get(v.name).next : v.value;
      var ctrl = "";
      if (v.type === "color") {
        var hex = rgbToHex(curVal) || "#22d3ee";
        ctrl = '<div style="display:flex;align-items:center;gap:6px;"><input type="color" data-var-color="' + escHtml(v.name) + '" value="' + hex + '"><input type="text" data-var-text="' + escHtml(v.name) + '" value="' + escHtml(curVal) + '" style="width:94px;"></div>';
      } else if (v.type === "px") {
        var px = parsePx(curVal, 10);
        ctrl = '<div style="display:flex;align-items:center;gap:6px;"><input type="range" min="0" max="80" value="' + px + '" data-var-px="' + escHtml(v.name) + '" style="width:92px;"><span class="mono" style="min-width:38px;text-align:right;">' + escHtml(curVal) + '</span></div>';
      } else {
        ctrl = '<input type="text" data-var-text="' + escHtml(v.name) + '" value="' + escHtml(curVal) + '" style="width:130px;">';
      }
      var varLabel = state.simpleMode ? humanizeCssVar(v.name) : v.name;
      return '<div class="row" style="padding:5px 0;border-bottom:1px solid rgba(255,255,255,0.05);" title="' + escHtml(v.name) + '"><span style="color:#cbd5e1;font-size:12px;">' + escHtml(varLabel) + '</span>' + ctrl + '</div>';
    }).join("");

    ui.pTheme.innerHTML = [
      '<div class="card">',
      '  <div class="row"><strong style="color:#f8fafc;">明暗风格预览</strong><span class="badge">' + escHtml(state.themeOverride === "dark" ? "深色" : (state.themeOverride === "light" ? "浅色" : "原样")) + '</span></div>',
      '  <div style="display:grid;grid-template-columns:repeat(3,1fr);gap:6px;">',
      '    <button type="button" class="btn' + (state.themeOverride === "auto" ? " active" : "") + '" data-theme-mode="auto">跟随原页</button>',
      '    <button type="button" class="btn' + (state.themeOverride === "dark" ? " active" : "") + '" data-theme-mode="dark">🌙 深色</button>',
      '    <button type="button" class="btn' + (state.themeOverride === "light" ? " active" : "") + '" data-theme-mode="light">☀️ 浅色</button>',
      '  </div>',
      '</div>',
      '<div class="card">',
      '  <div class="row"><strong style="color:#f8fafc;">' + (state.simpleMode ? "整体配色与圆角" : "自动识别主题 CSS 变量") + '</strong><span class="badge">' + state.cssVars.size + ' 个</span></div>',
      '  <div style="display:flex;gap:6px;"><input type="text" id="varSearch" placeholder="搜索颜色、圆角或间距…" value="' + escHtml(filterText || "") + '"><button type="button" class="btn" id="rescanVars">重扫</button></div>',
      '  <div>' + (listHtml || '<div class="label" style="padding:8px 0;">未找到可统一调整的主题项（仍可在「改这块」里单独调整任意元素）。</div>') + '</div>',
      '</div>'
    ].join("");

    ui.pTheme.querySelectorAll("[data-theme-mode]").forEach(function (btn) {
      btn.onclick = function () {
        setThemeOverride(btn.getAttribute("data-theme-mode"));
      };
    });

    shadow.querySelector("#rescanVars").onclick = function () {
      scanCssVariables();
      renderThemeTab(shadow.querySelector("#varSearch").value);
      showToast("已重新扫描页面 CSS 变量");
    };
    var searchEl = shadow.querySelector("#varSearch");
    searchEl.oninput = function () {
      var val = searchEl.value;
      renderThemeTab(val);
      var newSearch = shadow.querySelector("#varSearch");
      if (newSearch) {
        newSearch.focus();
        newSearch.setSelectionRange(val.length, val.length);
      }
    };
    ui.pTheme.querySelectorAll("[data-var-color]").forEach(function (inp) {
      inp.oninput = function () {
        var name = inp.getAttribute("data-var-color");
        setCssVar(name, inp.value, true);
        var txt = ui.pTheme.querySelector('[data-var-text="' + name + '"]');
        if (txt) txt.value = inp.value;
      };
    });
    ui.pTheme.querySelectorAll("[data-var-px]").forEach(function (inp) {
      inp.oninput = function () {
        var name = inp.getAttribute("data-var-px");
        var v = inp.value + "px";
        setCssVar(name, v, true);
        if (inp.nextElementSibling) inp.nextElementSibling.textContent = v;
      };
    });
    ui.pTheme.querySelectorAll("[data-var-text]").forEach(function (inp) {
      inp.onchange = function () {
        setCssVar(inp.getAttribute("data-var-text"), inp.value, true);
      };
    });
  }

  function renderTrashTab() {
    if (!ui.pTrash) return;
    var delHtml = "";
    state.deletedNodes.forEach(function (info, el) {
      delHtml += '<div class="row" style="padding:6px 0;border-bottom:1px solid rgba(255,255,255,0.06);">' +
        '<div style="min-width:0;flex:1;"><div class="mono" style="color:#f8fafc;">' + escHtml(info.label) + '</div><div class="label mono">' + escHtml(info.selector) + '</div></div>' +
        '<button type="button" class="btn primary" data-restore-idx>恢复</button>' +
      '</div>';
    });

    ui.pTrash.innerHTML = [
      '<div class="card">',
      '  <div class="row"><strong style="color:#f8fafc;">已删除 / 隐藏模块</strong><button type="button" class="btn danger" id="btnResetAll">全部重置</button></div>',
      delHtml || '<div class="label">暂无隐藏模块。在页面上选定元素点「删除 / 隐藏」即可收入此处。</div>',
      '</div>'
    ].join("");

    var idx = 0;
    var restoredList = Array.from(state.deletedNodes.keys());
    ui.pTrash.querySelectorAll("[data-restore-idx]").forEach(function (btn) {
      var targetEl = restoredList[idx++];
      btn.onclick = function () { restoreElement(targetEl); };
    });
    shadow.querySelector("#btnResetAll").onclick = resetAll;
  }

  function renderDiffCardsHtml() {
    var cards = [];
    function swatch(val) {
      var s = String(val || "").trim();
      if (/^(#[0-9a-fA-F]{3,8}|rgba?\(|hsla?\()/i.test(s)) {
        return '<span class="color-dot" style="background:' + escHtml(s) + ';"></span>';
      }
      return "";
    }
    state.deletedNodes.forEach(function (info) {
      cards.push(
        '<div class="diff-card">' +
        '<div class="mono" style="color:#fca5a5;">删除/隐藏 · ' + escHtml(info.selector) + '</div>' +
        '<div class="diff-pair"><span class="diff-before">' + escHtml(info.label) + '</span><span>→</span><span class="diff-after">display: none</span></div>' +
        '</div>'
      );
    });
    state.reorders.forEach(function (r) {
      cards.push(
        '<div class="diff-card">' +
        '<div class="mono" style="color:#cbd5e1;">调序 · ' + escHtml(r.selector) + '</div>' +
        '<div class="diff-pair"><span class="diff-before">第 ' + (r.fromIndex + 1) + ' 位</span><span>→</span><span class="diff-after">第 ' + (r.toIndex + 1) + ' 位</span></div>' +
        '</div>'
      );
    });
    state.textEdits.forEach(function (t) {
      cards.push(
        '<div class="diff-card">' +
        '<div class="mono" style="color:#cbd5e1;">文案 · ' + escHtml(t.selector) + '</div>' +
        '<div class="diff-pair"><span class="diff-before">' + escHtml(t.orig.trim() || "(空)") + '</span><span>→</span><span class="diff-after">' + escHtml(t.next.trim() || "(空)") + '</span></div>' +
        '</div>'
      );
    });
    state.styleEdits.forEach(function (se) {
      se.props.forEach(function (pInfo, prop) {
        cards.push(
          '<div class="diff-card">' +
          '<div class="mono" style="color:#cbd5e1;">' + escHtml(se.selector) + ' · <span style="color:#38bdf8;">' + escHtml(prop) + '</span></div>' +
          '<div class="diff-pair"><span class="diff-before">' + swatch(pInfo.orig) + escHtml(pInfo.orig) + '</span><span>→</span><span class="diff-after">' + swatch(pInfo.next) + escHtml(pInfo.next) + '</span></div>' +
          '</div>'
        );
      });
    });
    state.cssVarEdits.forEach(function (ce) {
      cards.push(
        '<div class="diff-card">' +
        '<div class="mono" style="color:#38bdf8;">' + escHtml(state.simpleMode ? humanizeCssVar(ce.name) : ce.name) + '</div>' +
        '<div class="diff-pair"><span class="diff-before">' + swatch(ce.orig) + escHtml(ce.orig) + '</span><span>→</span><span class="diff-after">' + swatch(ce.next) + escHtml(ce.next) + '</span></div>' +
        '</div>'
      );
    });
    state.noteEdits.forEach(function (ne) {
      cards.push(
        '<div class="diff-card">' +
        '<div class="label" style="color:#fde68a;">💬 意见 · ' + escHtml(state.simpleMode ? ne.label : ne.selector) + '</div>' +
        '<div style="color:#f8fafc;font-size:12px;">' + escHtml(ne.text) + '</div>' +
        '</div>'
      );
    });
    return cards.join("") || '<div class="label">还没有修改记录。点画面改字、写句意见或拖滑块后，这里会自动列出来。</div>';
  }

  function refreshExportTab() {
    updateButtons();
    if (!ui.pExport) return;
    var text = exportPatch();
    var total = countTotalChanges();
    var view = state.exportView === "md" ? "md" : "diff";

    ui.pExport.innerHTML = [
      '<div class="card">',
      '  <div class="row"><strong style="color:#f8fafc;">发给 AI 的修改清单</strong><span class="badge">' + total + ' 项</span></div>',
      '  <div class="seg-tabs">',
      '    <button type="button" class="btn' + (view === "diff" ? " active" : "") + '" id="btnExpDiff">改动清单</button>',
      '    <button type="button" class="btn' + (view === "md" ? " active" : "") + '" id="btnExpMd">完整指令原文</button>',
      '  </div>',
      view === "diff"
        ? ('  <div style="display:flex;flex-direction:column;gap:6px;max-height:310px;overflow-y:auto;">' + renderDiffCardsHtml() + '</div>')
        : ('  <textarea id="exportText" rows="13" readonly>' + escHtml(text) + '</textarea>'),
      '  <div class="grid2">',
      '    <button type="button" class="btn primary" id="btnCopyPatch">一键复制给 AI</button>',
      '    <button type="button" class="btn" id="btnDownloadPatch">存成 .md 文件</button>',
      '  </div>',
      '</div>'
    ].join("");

    var btnDiff = shadow.querySelector("#btnExpDiff");
    var btnMd = shadow.querySelector("#btnExpMd");
    if (btnDiff) btnDiff.onclick = function () { state.exportView = "diff"; refreshExportTab(); };
    if (btnMd) btnMd.onclick = function () { state.exportView = "md"; refreshExportTab(); };

    shadow.querySelector("#btnCopyPatch").onclick = function () {
      var content = exportPatch();
      if (global.navigator && global.navigator.clipboard && global.navigator.clipboard.writeText) {
        global.navigator.clipboard.writeText(content).then(function () {
          showToast("已复制 AI 改码单到剪贴板");
        }, fallback);
      } else fallback();
      function fallback() {
        var area = shadow.querySelector("#exportText");
        if (area) {
          area.select();
          try { doc.execCommand("copy"); showToast("已复制 AI 改码单"); } catch (_) { showToast("请手动全选复制"); }
        }
      }
    };

    shadow.querySelector("#btnDownloadPatch").onclick = function () {
      try {
        var blob = new global.Blob([exportPatch()], { type: "text/markdown;charset=utf-8" });
        var url = global.URL.createObjectURL(blob);
        var a = doc.createElement("a");
        a.href = url;
        a.download = "ui-patch.md";
        a.click();
        setTimeout(function () { global.URL.revokeObjectURL(url); }, 1000);
        showToast("已导出 ui-patch.md");
      } catch (_) {
        showToast("当前环境不支持直接下载，请点「复制给 AI」");
      }
    };
  }

  function renderAll() {
    updateButtons();
    renderElementTab();
    renderThemeTab(shadow && shadow.querySelector("#varSearch") ? shadow.querySelector("#varSearch").value : "");
    renderTrashTab();
    refreshExportTab();
    scheduleOverlay();
  }

  function switchTab(tab) {
    state.activeTab = tab;
    shadow.querySelectorAll(".tab").forEach(function (t) {
      t.classList.toggle("active", t.getAttribute("data-tab") === tab);
    });
    ui.pElement.classList.toggle("hidden", tab !== "element");
    ui.pTheme.classList.toggle("hidden", tab !== "theme");
    ui.pTrash.classList.toggle("hidden", tab !== "trash");
    ui.pExport.classList.toggle("hidden", tab !== "export");
    if (tab === "theme") renderThemeTab("");
    if (tab === "trash") renderTrashTab();
    if (tab === "export") refreshExportTab();
  }

  /* ------------------------------------------------------------------ Events */
  function wirePanelEvents() {
    ui.pill.onclick = open;
    ui.tClose.onclick = close;
    ui.tUndo.onclick = undo;
    ui.tPick.onclick = function () {
      state.picking = !state.picking;
      if (!state.picking) { state.hoveredEl = null; state.quickNoteOpen = false; }
      updateButtons();
      scheduleOverlay();
    };
    if (ui.tSimpleMode) {
      ui.tSimpleMode.onclick = function () { setSimpleMode(!state.simpleMode); };
    }
    if (ui.tipClose) {
      ui.tipClose.onclick = function () { state.tipDismissed = true; updateButtons(); };
    }
    if (ui.quickBar) {
      var qbEdit = shadow.querySelector("#qbEdit");
      var qbNote = shadow.querySelector("#qbNote");
      var qbStyle = shadow.querySelector("#qbStyle");
      var qbHide = shadow.querySelector("#qbHide");
      var qbParent = shadow.querySelector("#qbParent");
      var qbSave = shadow.querySelector("#qbNoteSave");
      var qbCancel = shadow.querySelector("#qbNoteCancel");
      if (qbEdit) qbEdit.onclick = function () { if (state.selectedEl) startInlineTextEdit(state.selectedEl); };
      if (qbStyle) qbStyle.onclick = function () { switchTab("element"); open(); };
      if (qbHide) qbHide.onclick = function () { if (state.selectedEl) deleteElement(state.selectedEl); };
      if (qbParent) qbParent.onclick = function () {
        var el = state.selectedEl;
        if (el && el.parentElement && isSelectable(el.parentElement)) {
          state.selectedEl = el.parentElement;
          state.quickNoteOpen = false;
          renderAll();
        }
      };
      if (qbNote) qbNote.onclick = function () {
        var el = state.selectedEl;
        if (!el) return;
        state.quickNoteOpen = !state.quickNoteOpen;
        if (state.quickNoteOpen && ui.qbNoteInput) {
          var existing = state.noteEdits.get(el);
          ui.qbNoteInput.value = existing ? existing.text : "";
          if (ui.qbChips) {
            ui.qbChips.innerHTML = QUICK_NOTE_CHIPS.map(function (c) {
              var on = ui.qbNoteInput.value.indexOf(c) >= 0 ? " active" : "";
              return '<button type="button" class="chip-btn' + on + '" data-qb-chip="' + escHtml(c) + '">' + escHtml(c) + '</button>';
            }).join("");
            ui.qbChips.querySelectorAll("[data-qb-chip]").forEach(function (btn) {
              btn.onclick = function () {
                var ph = btn.getAttribute("data-qb-chip");
                ui.qbNoteInput.value = toggleChipPhrase(ui.qbNoteInput.value, ph);
                btn.classList.toggle("active", ui.qbNoteInput.value.indexOf(ph) >= 0);
              };
            });
          }
          try { ui.qbNoteInput.focus(); } catch (_) {}
        }
        updateButtons();
      };
      if (qbCancel) qbCancel.onclick = function () { state.quickNoteOpen = false; updateButtons(); };
      if (qbSave) qbSave.onclick = function () {
        if (state.selectedEl && ui.qbNoteInput) {
          setElementNote(state.selectedEl, ui.qbNoteInput.value, true);
          showToast("已记下修改意见");
        }
        state.quickNoteOpen = false;
        renderAll();
      };
    }
    if (ui.tFreeze) {
      ui.tFreeze.onclick = function () {
        setFrozen(!state.frozen);
      };
    }
    if (ui.tCompare) {
      var peekTimer = 0;
      var didPeek = false;
      ui.tCompare.addEventListener("mousedown", function () {
        didPeek = false;
        if (state.comparingOriginal) return;
        peekTimer = setTimeout(function () {
          didPeek = true;
          setCompareOriginal(true);
        }, 220);
      });
      var endPeek = function () {
        clearTimeout(peekTimer);
        if (didPeek) {
          didPeek = false;
          setCompareOriginal(false);
        }
      };
      ui.tCompare.addEventListener("mouseup", endPeek);
      ui.tCompare.addEventListener("mouseleave", endPeek);
      ui.tCompare.onclick = function () {
        if (didPeek) return;
        clearTimeout(peekTimer);
        setCompareOriginal(!state.comparingOriginal);
      };
    }
    if (ui.compareBanner) {
      ui.compareBanner.onclick = function () {
        setCompareOriginal(false);
      };
    }

    shadow.querySelectorAll(".tab").forEach(function (t) {
      t.onclick = function () { switchTab(t.getAttribute("data-tab")); };
    });

    // Panel dragging
    ui.hd.addEventListener("mousedown", function (e) {
      if (e.target.closest("button")) return;
      var rect = ui.panel.getBoundingClientRect();
      var startX = e.clientX;
      var startY = e.clientY;
      var origLeft = rect.left;
      var origTop = rect.top;
      function onMove(ev) {
        var nx = Math.max(8, Math.min(global.innerWidth - rect.width - 8, origLeft + ev.clientX - startX));
        var ny = Math.max(8, Math.min(global.innerHeight - 60, origTop + ev.clientY - startY));
        ui.panel.style.left = nx + "px";
        ui.panel.style.top = ny + "px";
        ui.panel.style.right = "auto";
      }
      function onUp() {
        doc.removeEventListener("mousemove", onMove, true);
        doc.removeEventListener("mouseup", onUp, true);
      }
      doc.addEventListener("mousemove", onMove, true);
      doc.addEventListener("mouseup", onUp, true);
    });

    // Drag-to-resize selected element
    ui.resizeHandle.addEventListener("mousedown", function (e) {
      var el = state.selectedEl;
      if (!el) return;
      e.preventDefault();
      e.stopPropagation();
      var startX = e.clientX;
      var startY = e.clientY;
      var rect = el.getBoundingClientRect();
      var startW = rect.width;
      var startH = rect.height;
      function onMove(ev) {
        var nw = Math.max(20, Math.round(startW + ev.clientX - startX));
        var nh = Math.max(16, Math.round(startH + ev.clientY - startY));
        applyStyleProp(el, "width", nw + "px", false);
        applyStyleProp(el, "height", nh + "px", false);
      }
      function onUp(ev) {
        doc.removeEventListener("mousemove", onMove, true);
        doc.removeEventListener("mouseup", onUp, true);
        var nw = Math.max(20, Math.round(startW + ev.clientX - startX));
        var nh = Math.max(16, Math.round(startH + ev.clientY - startY));
        applyStyleProp(el, "width", nw + "px", true);
        applyStyleProp(el, "height", nh + "px", true);
        renderElementTab();
      }
      doc.addEventListener("mousemove", onMove, true);
      doc.addEventListener("mouseup", onUp, true);
    });
  }

  function wireDocumentEvents(targetDoc) {
    if (!targetDoc || typeof targetDoc.addEventListener !== "function") return;
    if (wiredIframeDocs.has(targetDoc)) return;
    wiredIframeDocs.add(targetDoc);

    var freezeEvents = ["mouseleave", "mouseout", "pointerleave", "pointerout", "focusout", "blur"];
    for (var fi = 0; fi < freezeEvents.length; fi++) {
      targetDoc.addEventListener(freezeEvents[fi], function (e) {
        if (!state.open || !state.frozen) return;
        if (isHostEvent(e)) return;
        if (e && typeof e.stopImmediatePropagation === "function") e.stopImmediatePropagation();
        else if (e && typeof e.stopPropagation === "function") e.stopPropagation();
      }, true);
    }

    targetDoc.addEventListener("mousemove", function (e) {
      if (!state.open || !state.picking || state.editingEl) return;
      if (isHostEvent(e)) {
        if (state.hoveredEl) { state.hoveredEl = null; scheduleOverlay(); }
        return;
      }
      var target = resolveEventTarget(e, e.target);
      if (isSelectable(target) && target !== state.hoveredEl) {
        state.hoveredEl = target;
        scheduleOverlay();
      }
    }, true);

    targetDoc.addEventListener("click", function (e) {
      if (!state.open || !state.picking) return;
      if (isHostEvent(e)) return;
      if (e.altKey) return;
      var target = resolveEventTarget(e, e.target);
      if (state.editingEl) {
        if (target === state.editingEl || (state.editingEl.contains && state.editingEl.contains(target))) return;
        commitInlineTextEdit(false);
      }
      if (!isSelectable(target)) return;
      e.preventDefault();
      e.stopPropagation();
      state.selectedEl = target;
      switchTab("element");
      renderAll();
    }, true);

    targetDoc.addEventListener("dblclick", function (e) {
      if (!state.open || !state.picking) return;
      if (isHostEvent(e)) return;
      if (e.altKey) return;
      var target = resolveEventTarget(e, e.target);
      if (!isSelectable(target)) return;
      e.preventDefault();
      e.stopPropagation();
      state.selectedEl = target;
      startInlineTextEdit(target);
    }, true);

    targetDoc.addEventListener("keydown", function (e) {
      if ((e.ctrlKey || e.metaKey) && e.shiftKey && String(e.key).toLowerCase() === "u") {
        e.preventDefault();
        toggle();
        return;
      }
      if ((e.ctrlKey || e.metaKey) && e.shiftKey && String(e.key).toLowerCase() === "f") {
        e.preventDefault();
        if (!state.open) open();
        setFrozen(!state.frozen);
        return;
      }
      if ((e.ctrlKey || e.metaKey) && e.shiftKey && String(e.key).toLowerCase() === "b") {
        e.preventDefault();
        if (!state.open) open();
        setCompareOriginal(!state.comparingOriginal);
        return;
      }
      if (!state.open) return;
      if (state.editingEl) {
        if (e.key === "Enter" && !e.shiftKey) {
          e.preventDefault();
          commitInlineTextEdit(false);
        } else if (e.key === "Escape") {
          e.preventDefault();
          commitInlineTextEdit(true);
        }
        return;
      }
      if (e.key === "Escape") {
        if (state.picking) {
          state.picking = false;
          state.hoveredEl = null;
          updateButtons();
          scheduleOverlay();
        } else {
          close();
        }
        return;
      }
      if ((e.ctrlKey || e.metaKey) && !e.shiftKey && String(e.key).toLowerCase() === "z") {
        var ae = targetDoc.activeElement;
        var inField = ae && (ae.tagName === "INPUT" || ae.tagName === "TEXTAREA" || ae.isContentEditable);
        if (!inField) {
          e.preventDefault();
          undo();
        }
      }
    }, true);
  }

  function wireSameOriginIframes() {
    if (typeof doc.querySelectorAll !== "function") return;
    try {
      var frames = doc.querySelectorAll("iframe");
      for (var i = 0; i < frames.length; i++) {
        try {
          var fDoc = frames[i].contentDocument;
          if (fDoc) wireDocumentEvents(fDoc);
        } catch (_) {}
      }
    } catch (_) {}
  }

  function wirePageEvents() {
    wireDocumentEvents(doc);
    wireSameOriginIframes();
    global.addEventListener("scroll", scheduleOverlay, true);
    global.addEventListener("resize", scheduleOverlay, true);
  }

  /* ------------------------------------------------------------------ Public API */
  function open() {
    if (!hostEl) buildShadowUi();
    state.open = true;
    wireSameOriginIframes();
    scanCssVariables();
    ui.panel.classList.remove("hidden");
    ui.pill.classList.add("hidden");
    renderAll();
  }

  function close() {
    if (state.comparingOriginal) setCompareOriginal(false);
    if (state.editingEl) commitInlineTextEdit(false);
    state.open = false;
    state.hoveredEl = null;
    if (ui.panel) ui.panel.classList.add("hidden");
    if (ui.pill) ui.pill.classList.remove("hidden");
    scheduleOverlay();
  }

  function toggle() {
    if (state.open) close();
    else open();
    return state.open;
  }

  function destroy() {
    if (state.editingEl) commitInlineTextEdit(true);
    resetAll();
    if (hostEl && hostEl.parentNode) hostEl.parentNode.removeChild(hostEl);
    hostEl = null;
    shadow = null;
    ui = {};
    delete global.__AI_UI_TUNER__;
  }

  global.__AI_UI_TUNER__ = {
    version: VERSION,
    open: open,
    close: close,
    toggle: toggle,
    isOpen: function () { return !!state.open; },
    exportPatch: exportPatch,
    resetAll: resetAll,
    undo: undo,
    destroy: destroy,
    setFrozen: setFrozen,
    setCompareOriginal: setCompareOriginal,
    isComparingOriginal: function () { return !!state.comparingOriginal; },
    setThemeOverride: setThemeOverride,
    setSimpleMode: setSimpleMode,
    isSimpleMode: function () { return !!state.simpleMode; },
    setElementNote: setElementNote,
    getHumanElementName: getHumanElementName,
    getChangeCount: countTotalChanges,
    buildSelector: buildSelector,
    suggestTailwindClass: suggestTailwindClass,
    _state: state
  };

  function boot() {
    buildShadowUi();
    wirePageEvents();
    if (global.__AI_UI_TUNER_AUTO_OPEN__) open();
  }

  if (doc.readyState === "loading") {
    doc.addEventListener("DOMContentLoaded", boot);
  } else {
    boot();
  }
})(typeof window !== "undefined" ? window : globalThis);
