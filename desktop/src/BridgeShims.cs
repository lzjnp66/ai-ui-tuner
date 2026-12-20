using System;

namespace AiUiTuner
{
    internal enum ShellPreset
    {
        AutoWeb,
        Electron,
        Tauri,
        ChromeExtension,
        MiniProgram
    }

    internal static class BridgeShims
    {
        public static ShellPreset[] AllPresets()
        {
            return new ShellPreset[]
            {
                ShellPreset.AutoWeb,
                ShellPreset.Electron,
                ShellPreset.Tauri,
                ShellPreset.ChromeExtension,
                ShellPreset.MiniProgram
            };
        }

        public static string GetDisplayName(ShellPreset preset)
        {
            switch (preset)
            {
                case ShellPreset.Electron:
                    return "Electron 垫片";
                case ShellPreset.Tauri:
                    return "Tauri 垫片";
                case ShellPreset.ChromeExtension:
                    return "Chrome 扩展";
                case ShellPreset.MiniProgram:
                    return "小程序 H5";
                default:
                    return "自动 Web";
            }
        }

        public static string BuildShimOnly(ShellPreset preset)
        {
            string header =
                "(function(){\n" +
                "  try {\n" +
                "    if (window.location && window.location.pathname && (window.location.pathname.indexOf('/__ai_ui_tuner_native/') === 0 || window.location.pathname.indexOf('/__ai_ui_tuner_live/') === 0 || window.location.pathname.indexOf('/__ai_ui_tuner_home/') === 0)) { return; }\n" +
                "  } catch (_) {}\n" +
                "  try {\n" +
                "    if (window.chrome && window.chrome.webview) {\n" +
                "      try { Object.defineProperty(window.chrome, 'webview', { value: undefined, configurable: true }); } catch (_) {}\n" +
                "      if (window.chrome && window.chrome.webview) {\n" +
                "        var cloned = {};\n" +
                "        var ks = Object.keys(window.chrome);\n" +
                "        for (var i = 0; i < ks.length; i++) { if (ks[i] !== 'webview') cloned[ks[i]] = window.chrome[ks[i]]; }\n" +
                "        try { Object.defineProperty(window, 'chrome', { value: cloned, configurable: true }); } catch (_) { try { window.chrome = cloned; } catch (__) {} }\n" +
                "      }\n" +
                "    }\n" +
                "  } catch (_) {}\n";

            string body = "";
            if (preset == ShellPreset.AutoWeb)
            {
                body =
                    "  try {\n" +
                    "    function recordHint(msg) {\n" +
                    "      if (!msg || window.__AI_UI_TUNER_SHIM_HINT__) return;\n" +
                    "      var s = String(msg);\n" +
                    "      if (/electronAPI|ipcRenderer/i.test(s)) {\n" +
                    "        window.__AI_UI_TUNER_SHIM_HINT__ = '检测到页面调用了 electronAPI / ipcRenderer，可在顶部切换「Electron 垫片」';\n" +
                    "      } else if (/__TAURI__|__TAURI_INTERNALS__|__TAURI_IPC__/i.test(s)) {\n" +
                    "        window.__AI_UI_TUNER_SHIM_HINT__ = '检测到页面调用了 __TAURI__，可在顶部切换「Tauri 垫片」';\n" +
                    "      } else if (/chrome\\.(storage|runtime|tabs)/i.test(s)) {\n" +
                    "        window.__AI_UI_TUNER_SHIM_HINT__ = '检测到页面调用了 chrome.storage/runtime，可在顶部切换「Chrome 扩展」';\n" +
                    "      }\n" +
                    "    }\n" +
                    "    window.addEventListener('error', function(e) { recordHint(e && (e.message || (e.error && e.error.message))); }, true);\n" +
                    "    window.addEventListener('unhandledrejection', function(e) { var r = e && e.reason; recordHint(r && (r.message || r)); });\n" +
                    "  } catch (_) {}\n";
            }
            else if (preset == ShellPreset.Electron)
            {
                body =
                    "  try {\n" +
                    "    function makeSafeProxy(label) {\n" +
                    "      var fn = function() {\n" +
                    "        var p = Promise.resolve(null);\n" +
                    "        p.unsubscribe = function() {};\n" +
                    "        return p;\n" +
                    "      };\n" +
                    "      var handler = {\n" +
                    "        get: function(target, prop) {\n" +
                    "          if (prop === 'then') return undefined;\n" +
                    "          if (prop === Symbol.toPrimitive) return function() { return ''; };\n" +
                    "          if (prop === 'toString') return function() { return '[AiUiTuner ElectronShim:' + label + ']'; };\n" +
                    "          if (prop === 'on' || prop === 'once' || prop === 'addListener' || prop === 'removeListener' || prop === 'off') {\n" +
                    "            return function() { return function() {}; };\n" +
                    "          }\n" +
                    "          if (prop === 'send' || prop === 'sendSync') { return function() { return null; }; }\n" +
                    "          if (prop === 'invoke') { return function() { return Promise.resolve(null); }; }\n" +
                    "          return makeSafeProxy(label + '.' + String(prop));\n" +
                    "        },\n" +
                    "        apply: function() { return Promise.resolve(null); }\n" +
                    "      };\n" +
                    "      return typeof Proxy === 'function' ? new Proxy(fn, handler) : fn;\n" +
                    "    }\n" +
                    "    if (!window.electronAPI) window.electronAPI = makeSafeProxy('electronAPI');\n" +
                    "    if (!window.electron) window.electron = makeSafeProxy('electron');\n" +
                    "    if (!window.ipcRenderer) window.ipcRenderer = makeSafeProxy('ipcRenderer');\n" +
                    "    window.__AI_UI_TUNER_SHELL__ = 'electron';\n" +
                    "  } catch (_) {}\n";
            }
            else if (preset == ShellPreset.Tauri)
            {
                body =
                    "  try {\n" +
                    "    function makeTauriProxy(label) {\n" +
                    "      var fn = function() { return Promise.resolve(null); };\n" +
                    "      var handler = {\n" +
                    "        get: function(target, prop) {\n" +
                    "          if (prop === 'then') return undefined;\n" +
                    "          if (prop === 'convertFileSrc') return function(p) { return p; };\n" +
                    "          if (prop === 'invoke') return function() { return Promise.resolve(null); };\n" +
                    "          if (prop === 'listen') return function() { return Promise.resolve(function() {}); };\n" +
                    "          if (prop === 'emit') return function() { return Promise.resolve(); };\n" +
                    "          if (prop === 'metadata') return { currentWindow: { label: 'main' }, currentWebview: { label: 'main' } };\n" +
                    "          if (prop === 'toString') return function() { return '[AiUiTuner TauriShim:' + label + ']'; };\n" +
                    "          return makeTauriProxy(label + '.' + String(prop));\n" +
                    "        },\n" +
                    "        apply: function() { return Promise.resolve(null); }\n" +
                    "      };\n" +
                    "      return typeof Proxy === 'function' ? new Proxy(fn, handler) : fn;\n" +
                    "    }\n" +
                    "    if (!window.__TAURI__) window.__TAURI__ = makeTauriProxy('__TAURI__');\n" +
                    "    if (!window.__TAURI_INTERNALS__) window.__TAURI_INTERNALS__ = makeTauriProxy('__TAURI_INTERNALS__');\n" +
                    "    if (!window.__TAURI_IPC__) window.__TAURI_IPC__ = function() { return Promise.resolve(null); };\n" +
                    "    window.__AI_UI_TUNER_SHELL__ = 'tauri';\n" +
                    "  } catch (_) {}\n";
            }
            else if (preset == ShellPreset.ChromeExtension)
            {
                body =
                    "  try {\n" +
                    "    function makeArea() {\n" +
                    "      var store = {};\n" +
                    "      return {\n" +
                    "        get: function(keys, cb) {\n" +
                    "          var res = {};\n" +
                    "          if (keys == null) { res = Object.assign({}, store); }\n" +
                    "          else if (typeof keys === 'string') { if (keys in store) res[keys] = store[keys]; }\n" +
                    "          else if (Array.isArray(keys)) { for (var i = 0; i < keys.length; i++) { var k = keys[i]; if (k in store) res[k] = store[k]; } }\n" +
                    "          else if (typeof keys === 'object') { var ks = Object.keys(keys); for (var j = 0; j < ks.length; j++) { var kk = ks[j]; res[kk] = (kk in store) ? store[kk] : keys[kk]; } }\n" +
                    "          if (typeof cb === 'function') { setTimeout(function() { cb(res); }, 0); return; }\n" +
                    "          return Promise.resolve(res);\n" +
                    "        },\n" +
                    "        set: function(items, cb) {\n" +
                    "          if (items && typeof items === 'object') { var ks = Object.keys(items); for (var i = 0; i < ks.length; i++) store[ks[i]] = items[ks[i]]; }\n" +
                    "          if (typeof cb === 'function') { setTimeout(function() { cb(); }, 0); return; }\n" +
                    "          return Promise.resolve();\n" +
                    "        },\n" +
                    "        remove: function(keys, cb) {\n" +
                    "          var arr = Array.isArray(keys) ? keys : [keys];\n" +
                    "          for (var i = 0; i < arr.length; i++) delete store[arr[i]];\n" +
                    "          if (typeof cb === 'function') { setTimeout(function() { cb(); }, 0); return; }\n" +
                    "          return Promise.resolve();\n" +
                    "        },\n" +
                    "        clear: function(cb) {\n" +
                    "          store = {};\n" +
                    "          if (typeof cb === 'function') { setTimeout(function() { cb(); }, 0); return; }\n" +
                    "          return Promise.resolve();\n" +
                    "        }\n" +
                    "      };\n" +
                    "    }\n" +
                    "    function makeEvent() { return { addListener: function() {}, removeListener: function() {}, hasListener: function() { return false; } }; }\n" +
                    "    var baseChrome = window.chrome ? Object.assign({}, window.chrome) : {};\n" +
                    "    if (!baseChrome.storage) baseChrome.storage = { local: makeArea(), sync: makeArea(), session: makeArea(), onChanged: makeEvent() };\n" +
                    "    if (!baseChrome.runtime) baseChrome.runtime = { id: 'ai-ui-tuner-mock-ext', lastError: null, getURL: function(p) { return p; }, getManifest: function() { return { name: 'Mock Extension', version: '1.0.0' }; }, sendMessage: function(m, cb) { if (typeof cb === 'function') { setTimeout(function() { cb(null); }, 0); return; } return Promise.resolve(null); }, onMessage: makeEvent(), onInstalled: makeEvent() };\n" +
                    "    if (!baseChrome.tabs) baseChrome.tabs = { query: function(q, cb) { var r = [{ id: 1, active: true, url: location.href, title: document.title }]; if (typeof cb === 'function') { setTimeout(function() { cb(r); }, 0); return; } return Promise.resolve(r); }, sendMessage: function(id, m, cb) { if (typeof cb === 'function') { setTimeout(function() { cb(null); }, 0); return; } return Promise.resolve(null); }, create: function() { return Promise.resolve({}); } };\n" +
                    "    if (!baseChrome.i18n) baseChrome.i18n = { getMessage: function(k) { return k || ''; }, getUILanguage: function() { return 'zh-CN'; } };\n" +
                    "    try { Object.defineProperty(window, 'chrome', { value: baseChrome, configurable: true }); } catch (_) { window.chrome = baseChrome; }\n" +
                    "    window.__AI_UI_TUNER_SHELL__ = 'chrome-extension';\n" +
                    "  } catch (_) {}\n";
            }
            else if (preset == ShellPreset.MiniProgram)
            {
                body =
                    "  try {\n" +
                    "    function makeMpProxy(label) {\n" +
                    "      var fn = function() { return Promise.resolve({}); };\n" +
                    "      var handler = {\n" +
                    "        get: function(target, prop) {\n" +
                    "          if (prop === 'then') return undefined;\n" +
                    "          if (prop === 'getSystemInfoSync') return function() { return { windowWidth: window.innerWidth, windowHeight: window.innerHeight, pixelRatio: window.devicePixelRatio || 1, platform: 'devtools' }; };\n" +
                    "          if (prop === 'getStorageSync') return function() { return ''; };\n" +
                    "          if (prop === 'setStorageSync') return function() {};\n" +
                    "          if (prop === 'toString') return function() { return '[AiUiTuner MiniProgramShim:' + label + ']'; };\n" +
                    "          return makeMpProxy(label + '.' + String(prop));\n" +
                    "        },\n" +
                    "        apply: function() { return Promise.resolve({}); }\n" +
                    "      };\n" +
                    "      return typeof Proxy === 'function' ? new Proxy(fn, handler) : fn;\n" +
                    "    }\n" +
                    "    if (!window.wx) window.wx = makeMpProxy('wx');\n" +
                    "    if (!window.uni) window.uni = makeMpProxy('uni');\n" +
                    "    window.__AI_UI_TUNER_SHELL__ = 'miniprogram';\n" +
                    "  } catch (_) {}\n";
            }

            return header + body + "})();\n";
        }

        public static string BuildBootstrapScript(string tunerScript, ShellPreset preset)
        {
            string guard =
                "(function(){\n" +
                "  try {\n" +
                "    if (window.location && window.location.pathname && (window.location.pathname.indexOf('/__ai_ui_tuner_native/') === 0 || window.location.pathname.indexOf('/__ai_ui_tuner_live/') === 0 || window.location.pathname.indexOf('/__ai_ui_tuner_home/') === 0)) { return; }\n" +
                "  } catch (_) {}\n" +
                "  window.__AI_UI_TUNER_AUTO_OPEN__ = true;\n" +
                "})();\n";

            string wrappedTuner = string.IsNullOrEmpty(tunerScript)
                ? ""
                : "(function(){\n" +
                  "  try {\n" +
                  "    if (window.location && window.location.pathname && (window.location.pathname.indexOf('/__ai_ui_tuner_native/') === 0 || window.location.pathname.indexOf('/__ai_ui_tuner_live/') === 0 || window.location.pathname.indexOf('/__ai_ui_tuner_home/') === 0)) { return; }\n" +
                  "  } catch (_) {}\n" +
                  tunerScript + "\n" +
                  "})();\n";

            return BuildShimOnly(preset) + guard + wrappedTuner;
        }
    }
}
