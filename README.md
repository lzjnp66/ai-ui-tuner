# AI UI Tuner · 通用前端 UI 悬浮调参工作台

一个**零依赖、Shadow DOM 隔离**的通用前端 UI 调试与调参工作台，提供三种无缝使用方式：

1. **V3 Windows 独立桌面软件（`AI-UI-Tuner.exe`）** — 双击运行，直接导入或拖入项目文件夹 / HTML 文件 / `localhost` URL，**无需改动目标项目任何代码**。
2. **V2 Chrome / Edge 浏览器扩展（Manifest V3）** — 在任意网页点击扩展图标或按 `Ctrl+Shift+U` 直接呼出。
3. **V1 单文件内核（`core/ai-ui-tuner.js`）** — 一行 `<script>` 挂载到任何 Web / Electron / Tauri / WebView2 项目。

调完一键导出结构化的 **AI 精准改码单（Markdown Diff）**，粘贴回对话即可让 AI 精准落回源码。

---

## 支持哪些前端项目？（与边界说明）

| 前端技术栈 | 是否支持 | 接入方式 |
| --- | --- | --- |
| **纯 HTML / CSS / 原生 JS** | ✅ 完美支持 | 拖入文件夹或 `.html` 文件到 `AI-UI-Tuner.exe`，内置静态服务即开即调 |
| **React / Vue / Svelte / Solid / Next.js / Nuxt / Vite / Tailwind** | ✅ 完美支持 | 拖入工程文件夹自动 `npm run dev`（或填 `localhost` 端口），还能自动抓 React/Vue 组件名与源码行号 |
| **WebView2 / Electron / Tauri 桌面应用前端**（如企鹅壁纸 `ui/`） | ✅ 完美支持 | 拖入 `ui/` 目录直接调（可开「底图模拟」预览透明效果），或临时挂载 `core/ai-ui-tuner.js` |
| **已部署的任意网站 / 后台原型** | ✅ 完美支持 | 用 V2 浏览器扩展或桌面端输入 URL 直接注入调参 |
| **Canvas / WebGL 游戏画面（内部像素）** | ⚠️ 仅调外层容器 | 可调外部 HUD / 菜单 DOM，无法拆解 Canvas 内部绘制像素 |
| **纯原生非 Web UI**（WPF XAML / WinUI / Qt Widgets / Flutter 桌面 / Unity） | ❌ 不支持 | 这套内核基于浏览器 DOM 与 CSS，仅服务 Web 技术栈界面 |

---

## 核心能力

- **Shadow DOM 彻底隔离**：悬浮面板与高亮框全部挂载于独立 Shadow Root，绝不污染原页面样式。
- **元素点选与层级导航**：悬停显示元素标签与实时尺寸，点击选中后支持一键 `选父级 ↑` / `选子级 ↓` 与拖拽右下角手柄调宽高。
- **原地双击改文案**：双击页面上任意文字直接编辑，自动记录 `选择器 / 组件路径: 原文 -> 新文`。
- **删隐、调序与回收站**：一键隐藏/删除不需要的区块、同级元素前后换位，误删可随时在「回收站」恢复，支持 `Ctrl+Z` 撤销与「全部重置」。
- **自动扫描主题 CSS 变量**：自动抓取页面 `:root` 下的全部 `--*` 变量，色值自动匹配取色器、长度自动匹配滑块。
- **视口切换与透明底图模拟**（桌面端专享）：顶部一键切换 `自适应 / 1440 / 1280 / 手机390`，以及「底图模拟」开关（方便调试透明玻璃 UI）。
- **AI 精准改码单导出**：只导出实际变更的 Diff，附带语义选择器与 React/Vue 组件源码定位，支持一键复制或保存 `ui-patch.md`。

---

## 快速上手

### 方式一：Windows 桌面独立软件（推荐）

前往 [GitHub Releases](https://github.com/lzjnp66/ai-ui-tuner/releases) 下载 `AI-UI-Tuner-v1.0.0-win-x64.zip` 解压，双击 `AI-UI-Tuner.exe`：
- **直接拖入**任意前端项目文件夹或 `.html` 文件到窗口；
- 或点击顶部 **「📂 导入项目」** / **「📄 打开 HTML」** / 输入 `http://localhost:5173`；
- 调试完成后点击顶部 **「📋 复制改码单」** 或 **「💾 存改码单」** 交给 AI 写回源码。

### 方式二：Chrome / Edge 浏览器扩展（Manifest V3）

1. 打开 `chrome://extensions` 或 `edge://extensions`
2. 开启右上角 **「开发者模式」**
3. 点击 **「加载已解压的扩展程序」**，选择 `extension/` 目录
4. 在任意网页点击扩展图标或按 **`Ctrl+Shift+U`** 即可呼出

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
│   └── ai-ui-tuner.js       # V1 核心内核（零依赖单文件 Shadow DOM 工作台）
├── desktop/                 # V3 Windows 独立桌面软件 (WPF + WebView2)
│   ├── src/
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
:: 编译 Windows 桌面端
desktop\build.cmd

:: 运行桌面端自测
desktop\bin\AI-UI-Tuner.exe --self-test

:: 打包绿色发布包
python -X utf8 scripts/pack-release.py

:: 运行 JS 与扩展单元测试
node --test --test-timeout=15000 tests/run.mjs
```
