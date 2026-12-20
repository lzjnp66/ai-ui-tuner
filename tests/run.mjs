import assert from "node:assert/strict";
import crypto from "node:crypto";
import fs from "node:fs";
import path from "node:path";
import test from "node:test";
import vm from "node:vm";
import { fileURLToPath } from "node:url";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const root = path.resolve(__dirname, "..");

function createFakeDom() {
  const listeners = new Map();

  function makeStyle(initial = {}) {
    const map = new Map(Object.entries(initial));
    return new Proxy(
      {
        cssText: "",
        get length() {
          return map.size;
        },
        getPropertyValue(k) {
          return map.get(k) || "";
        },
        getPropertyPriority() {
          return "";
        },
        setProperty(k, v) {
          map.set(k, String(v));
        },
        removeProperty(k) {
          map.delete(k);
        }
      },
      {
        get(target, prop) {
          if (prop in target) return target[prop];
          if (typeof prop === "string" && /^\d+$/.test(prop)) {
            return Array.from(map.keys())[Number(prop)];
          }
          return map.get(prop) || "";
        },
        set(target, prop, val) {
          if (prop === "cssText") {
            target.cssText = val;
            return true;
          }
          map.set(prop, String(val));
          return true;
        }
      }
    );
  }

  class FakeClassList {
    constructor(el) {
      this.el = el;
      this.set = new Set();
    }
    get length() {
      return this.set.size;
    }
    add(...cls) {
      cls.forEach((c) => c && this.set.add(c));
      this._sync();
    }
    remove(...cls) {
      cls.forEach((c) => this.set.delete(c));
      this._sync();
    }
    toggle(c, force) {
      const has = this.set.has(c);
      const next = force === undefined ? !has : !!force;
      if (next) this.set.add(c);
      else this.set.delete(c);
      this._sync();
      return next;
    }
    contains(c) {
      return this.set.has(c);
    }
    _sync() {
      const arr = Array.from(this.set);
      arr.forEach((v, i) => {
        this[i] = v;
      });
    }
  }

  function parseTinyHtml(html, target) {
    target.children = [];
    const stack = [target];
    const tokenRe = /<\/([a-zA-Z0-9-]+)>|<([a-zA-Z0-9-]+)([^>]*)>|([^<]+)/g;
    const voidTags = new Set(["input", "br", "hr", "img", "meta", "link"]);
    let m;
    while ((m = tokenRe.exec(html))) {
      if (m[1]) {
        if (stack.length > 1) stack.pop();
      } else if (m[2]) {
        const tag = m[2].toLowerCase();
        const attrStr = m[3] || "";
        const attrs = {};
        let id = "";
        let classes = [];
        let value = "";
        const attrRe = /([a-zA-Z0-9_:-]+)(?:\s*=\s*(?:"([^"]*)"|'([^']*)'|([^\s>]+)))?/g;
        let am;
        while ((am = attrRe.exec(attrStr))) {
          const k = am[1];
          const v = am[2] ?? am[3] ?? am[4] ?? "";
          if (k === "id") id = v;
          else if (k === "class") classes = v.split(/\s+/).filter(Boolean);
          else if (k === "value") value = v;
          else attrs[k] = v;
        }
        const el = new FakeElement(tag, { id, classes, attrs, value });
        stack[stack.length - 1].appendChild(el);
        if (!voidTags.has(tag) && !attrStr.trim().endsWith("/")) {
          stack.push(el);
        }
      } else if (m[4]) {
        const parent = stack[stack.length - 1];
        if (parent) parent._textContent += m[4];
      }
    }
  }

  class FakeElement {
    constructor(tagName, opts = {}) {
      this.nodeType = 1;
      this.tagName = tagName.toUpperCase();
      this.id = opts.id || "";
      this.dataset = opts.dataset || {};
      this.attrs = new Map(Object.entries(opts.attrs || {}));
      this.style = makeStyle(opts.style || {});
      this.classList = new FakeClassList(this);
      if (opts.classes) this.classList.add(...opts.classes);
      this.children = [];
      this.parentNode = null;
      this.parentElement = null;
      this._textContent = opts.textContent || "";
      this._innerHTML = "";
      this.value = opts.value || "";
      this.shadowRoot = null;
    }
    get textContent() {
      return this._textContent;
    }
    set textContent(v) {
      this._textContent = String(v);
    }
    get innerHTML() {
      return this._innerHTML;
    }
    set innerHTML(v) {
      this._innerHTML = String(v);
      parseTinyHtml(this._innerHTML, this);
    }
    get firstElementChild() {
      return this.children[0] || null;
    }
    get previousElementSibling() {
      if (!this.parentElement) return null;
      const idx = this.parentElement.children.indexOf(this);
      return idx > 0 ? this.parentElement.children[idx - 1] : null;
    }
    get nextElementSibling() {
      if (!this.parentElement) return null;
      const idx = this.parentElement.children.indexOf(this);
      return idx >= 0 && idx < this.parentElement.children.length - 1 ? this.parentElement.children[idx + 1] : null;
    }
    appendChild(child) {
      if (child.parentNode && child.parentNode.children) {
        const i = child.parentNode.children.indexOf(child);
        if (i >= 0) child.parentNode.children.splice(i, 1);
      }
      child.parentNode = this;
      child.parentElement = this;
      this.children.push(child);
      return child;
    }
    removeChild(child) {
      const i = this.children.indexOf(child);
      if (i >= 0) this.children.splice(i, 1);
      child.parentNode = null;
      child.parentElement = null;
      return child;
    }
    insertBefore(newNode, refNode) {
      if (newNode.parentElement) {
        const oldIdx = newNode.parentElement.children.indexOf(newNode);
        if (oldIdx >= 0) newNode.parentElement.children.splice(oldIdx, 1);
      }
      newNode.parentNode = this;
      newNode.parentElement = this;
      const idx = refNode ? this.children.indexOf(refNode) : -1;
      if (idx >= 0) this.children.splice(idx, 0, newNode);
      else this.children.push(newNode);
      return newNode;
    }
    attachShadow() {
      const rootEl = new FakeElement("shadow-root");
      rootEl.querySelector = (sel) => fakeQuery(rootEl, sel);
      rootEl.querySelectorAll = (sel) => fakeQueryAll(rootEl, sel);
      this.shadowRoot = rootEl;
      return rootEl;
    }
    getAttribute(k) {
      if (k === "id") return this.id || null;
      return this.attrs.has(k) ? this.attrs.get(k) : null;
    }
    setAttribute(k, v) {
      this.attrs.set(k, String(v));
    }
    removeAttribute(k) {
      this.attrs.delete(k);
    }
    contains(other) {
      let cur = other;
      while (cur) {
        if (cur === this) return true;
        cur = cur.parentNode;
      }
      return false;
    }
    getBoundingClientRect() {
      return { left: 10, top: 20, width: 200, height: 80 };
    }
    addEventListener() {}
    removeEventListener() {}
    focus() {}
    blur() {}
    closest() {
      return null;
    }
    querySelector(sel) {
      return fakeQuery(this, sel);
    }
    querySelectorAll(sel) {
      return fakeQueryAll(this, sel);
    }
  }

  function fakeQueryAll(rootEl, sel) {
    const out = [];
    const walk = (node) => {
      for (const ch of node.children) {
        if (sel.startsWith("#") && ch.id === sel.slice(1)) out.push(ch);
        else if (sel.startsWith(".") && ch.classList.contains(sel.slice(1))) out.push(ch);
        else if (sel.startsWith("[") && sel.endsWith("]")) {
          const inner = sel.slice(1, -1);
          const eqIdx = inner.indexOf("=");
          if (eqIdx < 0) {
            if (ch.attrs.has(inner)) out.push(ch);
          } else {
            const k = inner.slice(0, eqIdx);
            const v = inner.slice(eqIdx + 1).replace(/^["']|["']$/g, "");
            if (ch.attrs.get(k) === v) out.push(ch);
          }
        }
        walk(ch);
      }
    };
    walk(rootEl);
    return out;
  }

  function fakeQuery(rootEl, sel) {
    const parts = sel.trim().split(/\s+/);
    if (parts.length > 1) {
      let cur = rootEl;
      for (const p of parts) {
        cur = fakeQuery(cur, p);
        if (!cur) return null;
      }
      return cur;
    }
    return fakeQueryAll(rootEl, sel)[0] || null;
  }

  const htmlEl = new FakeElement("html", { style: { "--accent-primary": "#22d3ee", "--gap-grid": "16px" } });
  const bodyEl = new FakeElement("body");
  htmlEl.appendChild(bodyEl);

  const container = new FakeElement("div", { classes: ["cards"] });
  const card1 = new FakeElement("article", {
    classes: ["card"],
    attrs: { "data-testid": "card-one" },
    textContent: "旧标题",
    style: { padding: "12px", color: "rgb(255, 255, 255)" }
  });
  card1.__reactFiber$test = {
    type: Object.assign(function HeroCard() {}, { displayName: "HeroCard" }),
    _debugSource: { fileName: "src/components/HeroCard.tsx", lineNumber: 42 },
    return: null
  };
  const card2 = new FakeElement("article", {
    classes: ["card"],
    attrs: { "data-testid": "card-two" },
    textContent: "第二张卡片"
  });
  container.appendChild(card1);
  container.appendChild(card2);
  bodyEl.appendChild(container);

  const documentObj = {
    title: "Test Page",
    readyState: "complete",
    documentElement: htmlEl,
    body: bodyEl,
    activeElement: null,
    styleSheets: [
      {
        cssRules: [
          {
            selectorText: ":root",
            style: makeStyle({ "--accent-primary": "#22d3ee", "--gap-grid": "16px" })
          }
        ]
      }
    ],
    createElement(tag) {
      return new FakeElement(tag);
    },
    addEventListener(ev, fn) {
      if (!listeners.has(ev)) listeners.set(ev, []);
      listeners.get(ev).push(fn);
    },
    removeEventListener() {},
    _emit(ev, payload) {
      (listeners.get(ev) || []).forEach((fn) => fn(payload));
    }
  };

  const windowObj = {
    document: documentObj,
    innerWidth: 1280,
    innerHeight: 800,
    getComputedStyle(el) {
      return el.style;
    },
    addEventListener() {}
  };
  windowObj.window = windowObj;

  return { windowObj, documentObj, htmlEl, container, card1, card2 };
}

test("1. core/ai-ui-tuner.js syntax is valid and matches extension/ai-ui-tuner.js", () => {
  const corePath = path.join(root, "core", "ai-ui-tuner.js");
  const extPath = path.join(root, "extension", "ai-ui-tuner.js");
  const coreSrc = fs.readFileSync(corePath, "utf8");
  const extSrc = fs.readFileSync(extPath, "utf8");

  assert.doesNotThrow(() => new Function(coreSrc));
  const shaCore = crypto.createHash("sha256").update(coreSrc).digest("hex");
  const shaExt = crypto.createHash("sha256").update(extSrc).digest("hex");
  assert.equal(shaCore, shaExt, "core/ai-ui-tuner.js and extension/ai-ui-tuner.js must match");
});

test("2. Shadow DOM workbench mounts, toggles idempotently, edits text/styles/CSS vars, deletes/restores, reorders, and exports AI Patch", () => {
  const src = fs.readFileSync(path.join(root, "core", "ai-ui-tuner.js"), "utf8");
  const { windowObj, card1, card2, container } = createFakeDom();

  const ctx = vm.createContext({
    window: windowObj,
    document: windowObj.document,
    globalThis: windowObj,
    Map,
    Set,
    Array,
    Object,
    String,
    Number,
    Math,
    setTimeout,
    clearTimeout
  });

  vm.runInContext(src, ctx);
  const api = windowObj.__AI_UI_TUNER__;
  assert.ok(api, "__AI_UI_TUNER__ should be exposed");
  assert.equal(api.isOpen(), false);

  // Re-injecting script should toggle open
  vm.runInContext(src, ctx);
  assert.equal(api.isOpen(), true);

  // Verify CSS variable discovery
  assert.equal(api._state.cssVars.has("--accent-primary"), true);
  assert.equal(api._state.cssVars.has("--gap-grid"), true);

  // Select card1, trigger inline text edit & commit
  api._state.selectedEl = card1;
  windowObj.document.querySelector = () => null;
  const host = windowObj.document.documentElement.children.find((c) => c.id === "ai-ui-tuner-host");
  assert.ok(host, "Shadow DOM host should mount on documentElement");
  assert.equal(host.dataset.aiUiTuner, "true");

  // Re-render element panel and simulate actions via shadow UI
  api.open();
  const editBtn = host.shadowRoot.querySelector("#eEditText");
  assert.ok(editBtn, "Edit text button should render when card1 selected");
  editBtn.onclick();
  card1.textContent = "新标题文案";
  windowObj.document._emit("keydown", { key: "Enter", shiftKey: false, preventDefault() {} });

  // Trigger style edit via range slider
  const padInput = host.shadowRoot.querySelector("#rPad");
  padInput.value = "24";
  padInput.onchange();
  assert.equal(card1.style.getPropertyValue("padding"), "24px");

  // Edit CSS variable in Theme tab
  const accentPicker = host.shadowRoot.querySelector('[data-var-color="--accent-primary"]');
  assert.ok(accentPicker, "Theme tab should render --accent-primary color picker");
  accentPicker.value = "#ff5500";
  accentPicker.oninput();
  assert.equal(windowObj.document.documentElement.style.getPropertyValue("--accent-primary"), "#ff5500");

  // Reorder card2 before card1
  api._state.selectedEl = card2;
  api.open();
  host.shadowRoot.querySelector("#eMovePrev").onclick();
  assert.equal(container.children[0], card2);

  // Delete card2, then check export, then undo
  host.shadowRoot.querySelector("#eDelete").onclick();
  assert.equal(card2.style.getPropertyValue("display"), "none");

  const patch = api.exportPatch();
  assert.match(patch, /# AI UI Patch 改码单/);
  assert.match(patch, /## 1\. 删除 \/ 隐藏的模块/);
  assert.match(patch, /card-two/);
  assert.match(patch, /## 2\. 模块顺序调整/);
  assert.match(patch, /## 3\. 文字文案修改/);
  assert.match(patch, /旧标题.*新标题文案/);
  assert.match(patch, /## 4\. 元素样式与尺寸微调/);
  assert.match(patch, /## 5\. 全局主题 CSS 变量修改/);
  assert.match(patch, /--accent-primary: #ff5500/);
  assert.match(patch, /HeroCard/);
  assert.match(patch, /src\/components\/HeroCard\.tsx:42/);

  // Undo deletion restores card2
  api.undo();
  assert.notEqual(card2.style.getPropertyValue("display"), "none");

  // Reset restores everything
  api.resetAll();
  assert.equal(api.exportPatch().includes("当前尚未记录任何改动"), true);
});

test("3. Extension MV3 manifest, background service worker, and PNG icon dimensions are valid", () => {
  const manifestPath = path.join(root, "extension", "manifest.json");
  const manifest = JSON.parse(fs.readFileSync(manifestPath, "utf8"));

  assert.equal(manifest.manifest_version, 3);
  assert.ok(manifest.action, "action key must exist");
  assert.equal(manifest.action.default_popup, undefined, "no default_popup when using action.onClicked");
  assert.deepEqual(manifest.permissions, ["activeTab", "scripting"]);

  const bg = fs.readFileSync(path.join(root, "extension", "background.js"), "utf8");
  assert.match(bg, /async\s+function\s+injectOrToggle/);
  assert.equal(/\.then\s*\(/.test(bg), false, "background.js must use async/await, not .then() chains");

  for (const sz of [16, 48, 128]) {
    const iconPath = path.join(root, "extension", "icons", `icon-${sz}.png`);
    const buf = fs.readFileSync(iconPath);
    assert.equal(buf.subarray(0, 8).toString("hex"), "89504e470d0a1a0a", `icon-${sz}.png must have PNG magic bytes`);
    const w = buf.readUInt32BE(16);
    const h = buf.readUInt32BE(20);
    assert.equal(w, sz);
    assert.equal(h, sz);
  }
});

test("4. Demo, README, and global Antigravity Skill files are present and aligned", () => {
  const demo = fs.readFileSync(path.join(root, "demo", "index.html"), "utf8");
  assert.match(demo, /\.\.\/core\/ai-ui-tuner\.js/);

  const repoSkill = fs.readFileSync(path.join(root, "skill", "SKILL.md"), "utf8");
  const globalSkill = fs.readFileSync("C:/Users/11520/.gemini/config/skills/ai-ui-tuner/SKILL.md", "utf8");
  assert.equal(repoSkill, globalSkill, "Repo skill and global skill copy must match");
  assert.match(repoSkill, /v1\.4\.0/);
  assert.match(repoSkill, /WinForms/);
  assert.match(repoSkill, /WinUI 3/);
  assert.match(repoSkill, /挂载向导/);
  assert.match(repoSkill, /改前\/改后对比/);

  const readme = fs.readFileSync(path.join(root, "README.md"), "utf8");
  assert.match(readme, /Ctrl\+Shift\+U/);
  assert.match(readme, /Manifest V3/);
});

test("5. v1.1.0 Shadow DOM / iframe selector piercing, Tailwind suggestions, freeze toggle, and dark/light override", () => {
  const src = fs.readFileSync(path.join(root, "core", "ai-ui-tuner.js"), "utf8");
  const { windowObj, htmlEl, card1 } = createFakeDom();

  // Give card1 Tailwind classes and modify padding + border-radius
  card1.classList.add("p-3", "rounded-md", "flex");

  const ctx = vm.createContext({
    window: windowObj,
    document: windowObj.document,
    globalThis: windowObj,
    Map,
    Set,
    Array,
    Object,
    String,
    Number,
    Math,
    setTimeout,
    clearTimeout
  });

  vm.runInContext(src, ctx);
  const api = windowObj.__AI_UI_TUNER__;
  assert.equal(api.version, "1.4.0");
  api.open();

  // Tailwind suggestion
  api._state.selectedEl = card1;
  api.open();
  const host = htmlEl.children.find((c) => c.id === "ai-ui-tuner-host");
  const padInput = host.shadowRoot.querySelector("#rPad");
  padInput.value = "24";
  padInput.onchange();
  const radInput = host.shadowRoot.querySelector("#rRad");
  radInput.value = "12";
  radInput.onchange();
  const patch = api.exportPatch();
  assert.match(patch, /Tailwind 建议:.*p-6/);
  assert.match(patch, /Tailwind 建议:.*rounded-xl/);

  // Shadow DOM >>> selector piercing
  const customHost = windowObj.document.createElement("gradio-app");
  customHost.id = "my-gradio";
  const fakeShadow = {
    nodeType: 11,
    host: customHost,
    parentNode: null
  };
  const innerBtn = windowObj.document.createElement("button");
  innerBtn.classList.add("primary");
  innerBtn.parentNode = fakeShadow;
  innerBtn.parentElement = null;
  innerBtn.ownerDocument = windowObj.document;
  assert.equal(api.buildSelector(innerBtn), "#my-gradio >>> button.primary");

  // Freeze hover/mouseleave event interception
  api.setFrozen(true);
  assert.equal(api._state.frozen, true);
  let stopped = false;
  windowObj.document._emit("mouseleave", {
    target: card1,
    stopImmediatePropagation() { stopped = true; }
  });
  assert.equal(stopped, true);
  api.setFrozen(false);

  // Dark / Light / Auto theme override
  api.setThemeOverride("dark");
  assert.equal(htmlEl.classList.contains("dark"), true);
  assert.equal(htmlEl.getAttribute("data-theme"), "dark");
  assert.equal(htmlEl.style.getPropertyValue("color-scheme"), "dark");
  api.setThemeOverride("light");
  assert.equal(htmlEl.classList.contains("dark"), false);
  assert.equal(htmlEl.getAttribute("data-theme"), "light");
  api.setThemeOverride("auto");
  assert.equal(htmlEl.getAttribute("data-theme"), null);
  assert.equal(htmlEl.style.getPropertyValue("color-scheme"), "");
});

test("6. native-tuner.html exists, inline script parses cleanly, and exposes native API hooks", () => {
  const nativePath = path.join(root, "desktop", "assets", "native-tuner.html");
  assert.equal(fs.existsSync(nativePath), true, "desktop/assets/native-tuner.html must exist");
  const html = fs.readFileSync(nativePath, "utf8");
  const m = html.match(/<script>([\s\S]*?)<\/script>/);
  assert.ok(m && m[1], "native-tuner.html must contain inline script");
  assert.doesNotThrow(() => new Function(m[1]));
  assert.match(m[1], /__AI_UI_TUNER_NATIVE_MODE__/);
  assert.match(m[1], /exportPatch/);
  assert.match(m[1], /exportAnnotatedPng/);
});

test("7. v1.2.0 live-tuner.html and WPF/Python bridge files exist and parse cleanly", () => {
  const livePath = path.join(root, "desktop", "assets", "live-tuner.html");
  assert.equal(fs.existsSync(livePath), true, "desktop/assets/live-tuner.html must exist");
  const html = fs.readFileSync(livePath, "utf8");
  const m = html.match(/<script>([\s\S]*?)<\/script>/);
  assert.ok(m && m[1], "live-tuner.html must contain inline script");
  assert.doesNotThrow(() => new Function(m[1]));
  assert.match(m[1], /__AI_UI_TUNER_LIVE_MODE__/);
  assert.match(m[1], /exportPatch/);
  assert.match(m[1], /\.\/bridge\/patch/);
  assert.match(m[1], /\.\/bridge\/reset/);

  const wpfBridge = path.join(root, "bridges", "wpf", "AiUiTunerWpfBridge.cs");
  assert.equal(fs.existsSync(wpfBridge), true, "bridges/wpf/AiUiTunerWpfBridge.cs must exist");
  const wpfSrc = fs.readFileSync(wpfBridge, "utf8");
  assert.equal(wpfSrc.includes("System.Web.Extensions"), false, "WPF bridge must not depend on System.Web.Extensions");
  assert.match(wpfSrc, /ai-ui-tuner-live\/1/);

  const pyBridge = path.join(root, "bridges", "python", "ai_ui_tuner_bridge.py");
  assert.equal(fs.existsSync(pyBridge), true, "bridges/python/ai_ui_tuner_bridge.py must exist");
  const pySrc = fs.readFileSync(pyBridge, "utf8");
  assert.match(pySrc, /def attach\(/);
  assert.match(pySrc, /ai-ui-tuner-live\/1/);
});

test("8. v1.3.0 WinForms/WinUI 3 bridges and before/after compare hooks on native/live HTML", () => {
  const wfBridge = path.join(root, "bridges", "winforms", "AiUiTunerWinFormsBridge.cs");
  assert.equal(fs.existsSync(wfBridge), true, "WinForms bridge must exist");
  const wfSrc = fs.readFileSync(wfBridge, "utf8");
  assert.equal(wfSrc.includes("System.Web.Extensions"), false, "WinForms bridge must be zero-dependency");
  assert.match(wfSrc, /"framework\\":\\"winforms\\"/);

  const ui3Bridge = path.join(root, "bridges", "winui3", "AiUiTunerWinUi3Bridge.cs");
  assert.equal(fs.existsSync(ui3Bridge), true, "WinUI 3 bridge must exist");
  const ui3Src = fs.readFileSync(ui3Bridge, "utf8");
  assert.match(ui3Src, /^#nullable disable/);
  assert.match(ui3Src, /"framework\\":\\"winui3\\"/);

  const nativeHtml = fs.readFileSync(path.join(root, "desktop", "assets", "native-tuner.html"), "utf8");
  assert.match(nativeHtml, /id="btnCompare"/);
  assert.match(nativeHtml, /setCompareMode/);

  const liveHtml = fs.readFileSync(path.join(root, "desktop", "assets", "live-tuner.html"), "utf8");
  assert.match(liveHtml, /id="btnCompare"/);
  assert.match(liveHtml, /setCompareOriginal/);
  assert.match(liveHtml, /fw === "winforms"/);
  assert.match(liveHtml, /fw === "winui3"/);
});

test("9. v1.3.0 Web setCompareOriginal losslessly toggles style/text/delete/cssVar/reorder/themeOverride", () => {
  const src = fs.readFileSync(path.join(root, "core", "ai-ui-tuner.js"), "utf8");
  const { windowObj, htmlEl, container, card1, card2 } = createFakeDom();
  const ctx = vm.createContext({
    window: windowObj,
    document: windowObj.document,
    globalThis: windowObj,
    Map,
    Set,
    Array,
    Object,
    String,
    Number,
    Math,
    setTimeout,
    clearTimeout
  });
  vm.runInContext(src, ctx);
  const api = windowObj.__AI_UI_TUNER__;
  api.open();

  const host = htmlEl.children.find((c) => c.id === "ai-ui-tuner-host");
  const origText = card1.textContent;
  const origPad = card1.style.getPropertyValue("padding");
  const origAccent = htmlEl.style.getPropertyValue("--accent-primary");
  const origOrder = container.children.map((c) => c.id);

  // Edit style, text, cssVar, reorder, delete, themeOverride
  api._state.selectedEl = card1;
  api.open();
  const padInput = host.shadowRoot.querySelector("#rPad");
  padInput.value = "32";
  padInput.onchange();

  host.shadowRoot.querySelector("#eEditText").onclick();
  card1.textContent = "改后标题";
  windowObj.document._emit("keydown", { key: "Enter", shiftKey: false, preventDefault() {} });

  const accentPicker = host.shadowRoot.querySelector('[data-var-color="--accent-primary"]');
  accentPicker.value = "#00ff88";
  accentPicker.oninput();

  api._state.selectedEl = card2;
  api.open();
  host.shadowRoot.querySelector("#eMovePrev").onclick();
  assert.deepEqual(container.children.map((c) => c.id), [origOrder[1], origOrder[0]]);

  api._state.selectedEl = card1;
  api.open();
  host.shadowRoot.querySelector("#eDelete").onclick();
  assert.equal(card1.style.getPropertyValue("display"), "none");

  api.setThemeOverride("dark");
  assert.equal(htmlEl.getAttribute("data-theme"), "dark");

  // Toggle to original
  assert.equal(api.setCompareOriginal(true), true);
  assert.equal(card1.textContent, origText);
  assert.equal(card1.style.getPropertyValue("padding"), origPad);
  assert.notEqual(card1.style.getPropertyValue("display"), "none");
  assert.equal(htmlEl.style.getPropertyValue("--accent-primary"), origAccent);
  assert.deepEqual(container.children.map((c) => c.id), origOrder);
  assert.equal(htmlEl.getAttribute("data-theme"), null);

  // Toggle back to edited
  assert.equal(api.setCompareOriginal(false), false);
  assert.equal(card1.textContent, "改后标题");
  assert.equal(card1.style.getPropertyValue("padding"), "32px");
  assert.equal(card1.style.getPropertyValue("display"), "none");
  assert.equal(htmlEl.style.getPropertyValue("--accent-primary"), "#00ff88");
  assert.deepEqual(container.children.map((c) => c.id), [origOrder[1], origOrder[0]]);
  assert.equal(htmlEl.getAttribute("data-theme"), "dark");
});

test("10. v1.4.0 foolproof UX: home.html, natural-language notes + undo, simple/pro toggle, smart native mode, live snapshot backdrop", () => {
  const src = fs.readFileSync(path.join(root, "core", "ai-ui-tuner.js"), "utf8");
  const { windowObj, card1 } = createFakeDom();
  const ctx = vm.createContext({
    window: windowObj,
    document: windowObj.document,
    globalThis: windowObj,
    Map,
    Set,
    Array,
    Object,
    String,
    Number,
    Math,
    setTimeout,
    clearTimeout
  });
  vm.runInContext(src, ctx);
  const api = windowObj.__AI_UI_TUNER__;
  api.open();

  assert.equal(api.isSimpleMode(), true);
  assert.match(api.getHumanElementName(card1), /卡片/);
  api.setSimpleMode(false);
  assert.equal(api.isSimpleMode(), false);
  api.setSimpleMode(true);

  api.setElementNote(card1, "做大一点，颜色柔和点", true);
  assert.equal(api.getChangeCount(), 1);
  const patch = api.exportPatch();
  assert.match(patch, /给 AI 的指令/);
  assert.match(patch, /## 6\. 自然语言修改意见与批注/);
  assert.match(patch, /做大一点，颜色柔和点/);
  api.undo();
  assert.equal(api.getChangeCount(), 0);

  const homePath = path.join(root, "desktop", "assets", "home.html");
  assert.equal(fs.existsSync(homePath), true, "desktop/assets/home.html must exist");
  const homeHtml = fs.readFileSync(homePath, "utf8");
  const hm = homeHtml.match(/<script>([\s\S]*?)<\/script>/);
  assert.ok(hm && hm[1], "home.html must contain inline script");
  assert.doesNotThrow(() => new Function(hm[1]));
  assert.match(homeHtml, /__AI_UI_TUNER_HOME_MODE__/);
  assert.match(homeHtml, /直接点屏幕上的软件/);

  const nativeHtml = fs.readFileSync(path.join(root, "desktop", "assets", "native-tuner.html"), "utf8");
  assert.match(nativeHtml, /mode:\s*"smart"/);
  assert.match(nativeHtml, /data-demand=/);
  assert.match(nativeHtml, /给 AI 的指令/);

  const liveHtml = fs.readFileSync(path.join(root, "desktop", "assets", "live-tuner.html"), "utf8");
  assert.match(liveHtml, /\.\/snapshot\.png/);
  assert.match(liveHtml, /chkOnlyNamed/);
  assert.match(liveHtml, /给 AI 的指令/);
});
