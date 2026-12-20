---
name: ai-ui-tuner
description: >
  使用通用前端 UI 悬浮调参工作台（AI UI Tuner）帮助用户在真实运行的前端页面上可视化调整文案、
  删除/调序模块、微调尺寸间距与主题 CSS 变量，并导出 AI 精准改码单落入源码。
  当用户说「挂上 UI 调参台」「可视化调一下界面」「开启排版拖拽调试」「把改码单写回源码」时触发。
---

# AI UI Tuner · 通用前端 & 原生桌面 UI 调参工作流

## 1. 接入方式（按项目类型选择最轻的一条）

### 方式 A：独立桌面软件 `AI-UI-Tuner.exe`（推荐，零改码，支持 Web + Python + 原生窗口）
- **傻瓜式引导与简洁/专业双态（v1.4.0）**：双击无参启动 `AI-UI-Tuner.exe` 直接进入零术语引导首页（点屏幕软件、`Ctrl+V`/`Ctrl+Shift+V` 秒粘截图、拖入 `.png/.jpg` 图片或项目文件夹智能分流、最近调整记录）；顶部常驻 6 个白话按钮（`首页 / 换个界面 / 撤销 / 看改前 / 发给 AI / 专业工具`），专业功能完整收纳在 `🔧 专业工具` 抽屉。网页台提供元素旁就近 5 按钮浮动条与自然语言意见胶囊（导出 `## 6. 自然语言修改意见与批注`）；截图台默认 `smart` 单模式（轻点选元素 / 拖动自由画框）+ 8 个常用需求胶囊 + 可选滑块；实时热调自动叠加真机窗口实景底图（`./snapshot.png`，无图自动降级线框）并在退出时弹出未清理临时通道提醒。
- **Web / Python 前端项目**：直接将项目文件夹、`.html` 或 `.py`（Streamlit/Gradio/Flask/FastAPI）拖入 `AI-UI-Tuner.exe`：
  - 自动识别 `npm` / `pnpm` / `yarn` / `bun` 及 SPA History 路由回退；
  - 顶部「⚙️ 启动/代理」支持自定义启动命令与 `/api` 本地反向代理；
  - 顶部「壳」下拉框支持一键切换 `自动 Web` / `Electron 垫片` / `Tauri 垫片` / `Chrome 扩展` / `小程序 H5` 模拟环境。
- **Windows 原生桌面软件（WPF 灵动岛、WinForms、WinUI 3、PyQt、PySide、Tkinter、Flutter 等）**：
  - **零侵入模式**：点击顶部「🪟 抓桌面窗口」，从列表选中目标窗口（自动包含无任务栏的置顶透明悬浮窗）或点击屏幕准星拾取，也可粘贴剪贴板截图；导出 `ui-patch.md` + `ui-patch-annotated.png`。
  - **实时滑块热调模式（v1.4.0）**：支持 **WPF**（`bridges\wpf\AiUiTunerWpfBridge.cs`）、**WinForms**（`bridges\winforms\AiUiTunerWinFormsBridge.cs`）、**WinUI 3**（`bridges\winui3\AiUiTunerWinUi3Bridge.cs`）与 **PyQt/PySide/Tkinter**（`bridges\python\ai_ui_tuner_bridge.py`）零依赖单文件 Bridge。**推荐优先点击顶部「🧩 挂载向导」**一键自动识别框架/入口窗口并临时注入（兼容纯代码 WPF 与旧式非 SDK `.csproj`），然后点击「⚡ 实时热调」自动连接 `45821–45830`，拖滑块即刻改真机属性并支持桌面透明高亮框、撤销与全量复位；调完在同一向导点击 **「🧹 一键无残留卸载」**（只删 `[AI-UI-TUNER-TEMP]` 标记行 / Python 围栏块与本工具 Bridge 文件，绝不覆盖调参期间写回的正式改动，并支持 0 残留校验）。
- **三端「改前/改后对比」（v1.3.0）**：
  - **Web DOM 内核**：顶部 `👁 对比`（单击切换 / 按住偷看 / `Ctrl+Shift+B`）及导出页「改前/改后对比卡片 | Markdown 原文」双视图；
  - **原生批注画布**：顶部 `🌓 改前/改后分屏`（快捷键 `B`），可拖动青色滑杆左右对比原图与标注；
  - **实时热调工作台**：顶部 `👁 改前对比` 一键临时还原真机窗口并按序重放恢复，导出页提供「改前/改后对比表（含单项回滚） | Markdown 原文」双视图。

### 方式 B：浏览器网页项目（零改码）
引导用户在 Chrome / Edge 加载 `e:\workspace\ai-ui-tuner\extension`（开启「开发者模式」→「加载已解压的扩展程序」），打开项目网页后点击扩展图标或按 `Ctrl+Shift+U` 直接呼出悬浮工作台（`Ctrl+Shift+F` 冻结悬停/下拉弹窗，`Ctrl+Shift+B` 改前/改后对比）。

### 方式 C：WebView2 / Electron / Tauri / 本地开发服务（临时挂载 V1 单文件）
1. 在目标项目入口 HTML（如 `ui/index.html`、`index.html`）的 `</body>` 前临时追加一行脚本引用（或把 `e:\workspace\ai-ui-tuner\core\ai-ui-tuner.js` 临时复制到项目静态目录后再引）：
   ```html
   <script src="ai-ui-tuner.js"></script>
   ```
2. 告知用户：在真实页面上按 `Ctrl+Shift+U`（或点右下角悬浮胶囊）即可开始调参。

## 2. 用户调参后回填源码

### 2.1 Web 模式（收到 `# AI UI Patch 改码单`）
1. **删除 / 隐藏的模块**：按改码单中的语义选择器（含 Shadow DOM / iframe `>>>` 穿透路径）或 React/Vue 组件路径，定位对应组件或 HTML/JSX 区块并干净移除。
2. **模块顺序调整**：按「由第 X 位调整到第 Y 位」在模板/JSX/Flex-Grid 容器中重排节点顺序。
3. **文字文案修改**：将对应元素的原文替换为新文案，检查是否有单元测试或断言依赖旧文案。
4. **元素样式与尺寸微调**：优先使用改码单附注的 `Tailwind 建议:` 类名或项目原有 CSS 设计 Token，不要硬塞散装内联 style。
5. **全局主题 CSS 变量修改**：直接更新 `:root`（或主题配置文件）中的 `--*` 变量。

### 2.2 原生桌面窗口模式（收到 `# AI UI Patch 改码单（原生桌面窗口）` + `ui-patch-annotated.png`）
1. 先查看标注截图确认 `[#1]`、`[#2]` 编号对应的视觉区域、移位箭头与删隐标记。
2. 依据改码单中的 **进程名、窗口类名、`ControlType`、`ClassName`、`#AutomationId`（WPF `x:Name`）与逻辑 DIP 坐标/尺寸**，在 XAML / C# / PyQt / Flutter 源码中精准定位对应控件并落实修改。
3. 原生窗口尺寸与位移优先采用改码单给出的 **DIP 逻辑值**（已按窗口 DPI 缩放比自动换算）。

### 2.3 实时热调模式（收到 `# AI UI Patch 改码单（实时热调 · WPF/WINFORMS/WINUI3/QT/TKINTER）`）
1. 依据改码单中的 **控件类型、`#Name`（WPF `x:Name` / WinForms `Name` / Qt `objectName`）、层级路径与 `原值 -> 目标值`** 直接落回 XAML / C# / QSS / Tkinter 源码（优先沿用每行附带的框架建议片段）。
2. 调完验收后，**务必移除临时挂载的 Bridge 文件与 `Attach(this)` / `attach(window)` 调用行**。

## 3. 调完清理（必须做）
- 若通过 **`🧩 挂载向导`** 挂载：优先回到向导点击 **「🧹 一键无残留卸载」**，再点 **「🔍 扫描零残留」** 确认 `0` 处残留（不会覆盖调参期间写回的正式代码）。
- 若采用方式 C 临时挂载或手动接入 Bridge：确认用户验收满意后，**务必移除 `<script src="...ai-ui-tuner.js">`、`Attach(...)` / `attach(...)` 与临时拷贝文件**，保证正式构建和仓库零残留。
