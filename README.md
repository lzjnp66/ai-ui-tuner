# AI UI Tuner · 通用前端 & 原生桌面 UI 调参工作台

一个**零外部依赖**的通用 UI 调试与调参工作台，现已升级至 **v1.4.0（傻瓜式体验版）**：默认进入**零术语引导首页 + 6 按钮简洁顶栏**，普通用户 30 秒就能「放进来 → 点哪改哪/说人话 → 一键发给 AI」；同时右上角 **「🔧 专业工具」** 一键展开完整开发级能力（**Web / Python AI 前端** + **Windows 原生桌面零侵入批注** + **真机实时滑块热调与实景底图** + **一键挂载/零残留卸载向导**）。

1. **V3 Windows 独立桌面软件（`AI-UI-Tuner.exe`）** — 双击运行，零侵入拖入 Web/Python 项目，或直接抓取任意 Windows 原生桌面窗口（含置顶透明分层窗如 Loom 灵动岛）提取 UIA 控件树进行可视化标注调参。
2. **V2 Chrome / Edge 浏览器扩展（Manifest V3）** — 在任意网页点击扩展图标或按 `Ctrl+Shift+U` 直接呼出（`Ctrl+Shift+F` 冻结悬停菜单）。
3. **V1 单文件内核（`core/ai-ui-tuner.js`）** — 一行 `<script>` 挂载到任何 Web / Electron / Tauri / WebView2 项目。

调完一键导出结构化的 **AI 精准改码单（`ui-patch.md`）**；原生窗口模式还会同步导出带编号标注的高清图 **`ui-patch-annotated.png`**。

---

## 支持哪些 UI 项目？（v1.3.0 兼容矩阵）

| UI 技术栈 | 是否支持 | 接入方式 |
| --- | --- | --- |
| **纯 HTML / CSS / 原生 JS / SPA `dist/`** | ✅ 完美支持 | 拖入文件夹或 `.html` 文件到 `AI-UI-Tuner.exe`，内置静态服务默认开启 **SPA History 路由回退** 与可选 **`/api` 反向代理** |
| **React / Vue / Svelte / Solid / Next.js / Nuxt / Vite / Tailwind** | ✅ 完美支持 | 自动识别 **`npm` / `pnpm` / `yarn` / `bun`** 及 `dev/start/serve/preview` 脚本；自动探测 React/Vue 组件源码行号与 **Tailwind 类名建议** |
| **Python AI 前端（Streamlit / Gradio / Flask / FastAPI / NiceGUI / Dash）** | ✅ 完美支持 | 直接拖入目录或 `.py` 文件，自动检测 `.venv` / `venv` 启动并改写 `0.0.0.0` URL |
| **Web Components / Storybook（Shadow DOM & 同源 `<iframe>`）** | ✅ 完美支持 | `core/ai-ui-tuner.js` 递归穿透开放 Shadow DOM 与同源 iframe，输出 `>>>` 语义路径 |
| **WebView2 / Electron / Tauri / Chrome 扩展 / 小程序 H5** | ✅ 完美支持 | 顶部「**壳**」下拉框一键切换防崩溃模拟垫片（默认自动屏蔽 `chrome.webview`） |
| **Windows 原生桌面 UI（WPF / WinForms / WinUI 3 / PyQt / PySide / Tkinter）** | ✅ **实时滑块热调** + 一键挂载向导 | 点「**🧩 挂载向导**」一键自动临时注入并在调完外科手术式零残留卸载（不覆盖你的正式改动）；或零侵入用「**🪟 抓桌面窗口**」标注 |
| **其他原生桌面 UI（Qt C++ / Flutter / 自绘界面）** | ✅ 可视化批注支持 | 点击「**🪟 抓桌面窗口**」列出并抓取窗口（含无任务栏置顶透明窗），自动提取 **Windows UIA 控件树** 并按 DPI 换算 **逻辑 DIP**，双文件导出 `ui-patch.md` + `ui-patch-annotated.png` |
| **Canvas / WebGL / 无 UIA 节点自绘区域** | ✅ 自由框选批注 | 切换「**➕ 自由框选区域**」或粘贴剪贴板截图，直接框选标注并导出带编号图与改码单 |

---

## 核心能力（v1.4.0）

- **傻瓜式 3 步体验（零术语默认简洁模式）**：
  - 全新引导首页（直接点屏幕上的软件、`Ctrl+V` 秒粘剪贴板截图、拖入项目/图片/网页、最近调整记录、1 分钟看懂图解）；
  - 顶栏从 19 个控件瘦身为 6 个高频按钮（`首页 / 换个界面 / 撤销 / 看改前 / 发给 AI / 专业工具`）；
  - 网页端元素旁就近 5 按钮浮动条 + 单元素大白话意见与 6 个快捷胶囊 + 人话命名与主题变量中文翻译；
  - 原生截图台智能单模式（轻点选元素 / 拖动自由画框）+ 顶部 3 步进度条 + 8 个常用需求胶囊 + 滑块替代手填 `dip`；
  - 实时热调画布叠加真机真实窗口画面底图（`./snapshot.png`，无图自动降级线框）+ 默认只看有文字/有名字的元素 + 退出前防遗忘临时通道清理提醒；
  - 导出自带通用 AI 开场指令，截图模式弹出「1 复制文字 → 2 复制标注图 / 打包存文件」两步打勾引导。

- **全系原生桌面 Bridge SDK（零第三方依赖）**：在原有 **WPF** 与 **PyQt5/6 / PySide2/6 / Tkinter** 基础上，新增 **WinForms**（`bridges/winforms/AiUiTunerWinFormsBridge.cs`，纯 C# 5.0 零外依）与 **WinUI 3**（`bridges/winui3/AiUiTunerWinUi3Bridge.cs`，兼容 `.NET 6/8+`）。
- **一键临时挂载 / 零残留卸载向导**：`AI-UI-Tuner.exe` 顶部「**🧩 挂载向导**」自动识别框架与入口窗口（兼容纯代码 WPF 与旧式非 SDK `.csproj`），挂载时保留原始 UTF-8 BOM 与 CRLF/LF，卸载时只剔除 `[AI-UI-TUNER-TEMP]` 标记行/Python 围栏块和本工具 Bridge 文件，绝不覆盖调参期间的正式修改，并附带 `0 残留` 扫描校验。
- **三端「改前 / 改后对比」**：
  - **Web DOM 内核**：顶部「**👁 对比**」（支持单击切换、长按临时偷看、`Ctrl+Shift+B`）及导出页「改前/改后对比卡片 | Markdown 原文」双视图；
  - **原生窗口批注画布**：顶部「**🌓 改前/改后分屏**」（快捷键 `B`），可拖动青色竖线滑杆左右对比原图与标注；
  - **实时热调工作台**：顶部「**👁 改前对比**」一键临时还原真机窗口并锁定编辑，导出页提供「改前/改后对比表（含单项回滚） | Markdown 原文」双视图。

- **多生态零配置启动器**：支持 `npm/pnpm/yarn/bun`、monorepo 父级 `node_modules`、Python Web UI 自动识别，并提供「**⚙️ 启动/代理**」自定义命令与 `/api` 本地反代配置弹窗。
- **跨端壳环境模拟垫片**：一键切换 `自动 Web` / `Electron 垫片` / `Tauri 垫片` / `Chrome 扩展` / `小程序 H5`，避免前端因缺少原生 IPC 桥白屏报错。
- **Shadow DOM / 同源 `<iframe>` 穿透**：递归 `elementFromPoint` 穿透点选与高亮框跨文档偏移对齐，自动生成 `>>>` 语义选择器。
- **Tailwind 类名反推**：检测到 Tailwind 元素时，改码单自动附注 `Tailwind 建议: p-4 -> p-6`、`rounded-md -> rounded-xl` 等映射。
- **动态态冻结与明暗主题切换**：按 **`Ctrl+Shift+F`**（或点 `❄️ 冻结`）冻结悬停菜单、Tooltip 和下拉弹窗；「主题」页一键强切 `跟随原页` / `强制 Dark` / `强制 Light`。
- **原生桌面窗口抓图 + UIA 控件树**：零新增依赖调用 .NET 4.8 系统自带 UI Automation 与 DWM 抓图，支持 `WS_EX_LAYERED` 透明分层窗、屏幕十字准星拾取、剪贴板/图片导入、拖拽矢量箭头预览及离屏高清标注 PNG 导出。

---

## 快速上手

### 方式一：Windows 桌面独立软件（推荐）

前往 [GitHub Releases](https://github.com/lzjnp66/ai-ui-tuner/releases) 下载 `AI-UI-Tuner-v1.4.0-win-x64.zip` 解压，双击 `AI-UI-Tuner.exe`：
- **新手 3 步改图**：在首页点「🎯 直接点屏幕上的软件」或按 `Ctrl+V` 粘截图（也可拖入图片/项目文件夹）→ 点哪改哪/写大白话/点常用需求胶囊 → 点顶部青色「📋 发给 AI」粘到任意 AI 聊天框；
- **Web / Python 项目**：直接拖入项目文件夹、`.html` 或 `.py` 文件，展开「🔧 专业工具」可使用网址栏、壳垫片、视口宽度、启动命令与 `/api` 转发；
- **原生桌面窗口（真机实时滑块热调）**：点「换个界面 → 进阶：真机滑块热调」自动发现软件或一键开启调试通道（支持 **WPF / WinForms / WinUI 3 / PyQt / PySide / Tkinter**），支持实景画面底图与退出自动清理提醒。

### 方式二：Chrome / Edge 浏览器扩展（Manifest V3）

1. 打开 `chrome://extensions` 或 `edge://extensions`
2. 开启右上角 **「开发者模式」**
3. 点击 **「加载已解压的扩展程序」**，选择 `extension/` 目录
4. 在任意网页点击扩展图标或按 **`Ctrl+Shift+U`** 呼出（**`Ctrl+Shift+F`** 冻结动态菜单）

### 方式三：V1 单文件临时挂载

在任意项目 `</body>` 前临时引入 `core/ai-ui-tuner.js`：
```html
<script src="path/to/ai-ui-tuner.js"></script>
```
按 **`Ctrl+Shift+U`** 呼出，调完删掉这行 `<script>` 即可。

### 搭配 Antigravity Agent Skill

仓库内的 `skill/SKILL.md` 提供了完整 Agent 工作流（同步安装路径：`~/.gemini/config/skills/ai-ui-tuner/SKILL.md`）。

---

## 目录结构

```text
ai-ui-tuner/
├── core/
│   └── ai-ui-tuner.js       # V1 核心内核（Shadow DOM/iframe 穿透、Tailwind、冻结、主题切换）
├── bridges/                 # 第四层：零依赖单文件实时热调 Bridge SDK (ai-ui-tuner-live/1)
│   ├── wpf/AiUiTunerWpfBridge.cs
│   ├── winforms/AiUiTunerWinFormsBridge.cs
│   ├── winui3/AiUiTunerWinUi3Bridge.cs
│   └── python/ai_ui_tuner_bridge.py
├── desktop/                 # V3 Windows 独立桌面软件 (.NET 4.8 WPF + WebView2 + UIA + Live Hub)
│   ├── src/                 # MainWindow / StaticServer / DevServerRunner / BridgeShims / NativeWindowCapture / Live* / Dialogs
│   ├── assets/
│   │   ├── native-tuner.html # 原生窗口视觉批注与标注图导出画布
│   │   └── live-tuner.html   # 实时热调 3 栏工作台（树 + 线框 + 滑块）
│   ├── lib/
│   └── build.cmd            # 一键编译脚本（产出 desktop/bin/AI-UI-Tuner.exe）
├── extension/               # V2 Manifest V3 浏览器扩展
├── demo/
│   └── index.html           # 离线体验演示页
├── skill/
│   └── SKILL.md             # Antigravity 全局工作流技能
├── scripts/
│   ├── generate-icons.py    # 生成 PNG 图标
│   ├── sync.mjs             # 同步 core/ -> extension/ 并校验 SHA-256
│   └── pack-release.py      # 打包绿色发行 zip
└── tests/
    └── run.mjs              # 自动化测试套件
```

## 编译与测试

```bat
:: 同步 V1 内核到 Chrome 扩展
node scripts/sync.mjs

:: 运行 JS 与扩展单元测试
node --test --test-timeout=15000 tests/run.mjs

:: 编译 Windows 桌面端
desktop\build.cmd

:: 运行桌面端全量自测（多生态识别、SPA 回退、API 反代、403 防穿越、UIA 枚举）
desktop\bin\AI-UI-Tuner.exe --self-test

:: 运行 WebView2 冒烟测试
desktop\bin\AI-UI-Tuner.exe --smoke-webview e:\workspace\penguin-wall2

:: 打包绿色发布包
python -X utf8 scripts/pack-release.py
```
