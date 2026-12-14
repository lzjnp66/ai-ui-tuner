# AI UI Tuner · 通用前端 UI 悬浮调参工作台

一个**零依赖、Shadow DOM 隔离**的通用前端 UI 调试与调参工作台。直接注入任意正在运行的真实网页、React/Vue 开发环境或桌面客户端（Electron / Tauri / WebView2），**所见 100% 即真机渲染效果**，调完一键导出结构化的 **AI 精准改码单（Markdown Diff）**，粘贴回对话即可让 AI 精准落回源码。

---

## 核心能力

- **Shadow DOM 彻底隔离**：悬浮面板与高亮框全部挂载于独立 Shadow Root，绝不污染原页面样式。
- **元素点选与层级导航**：悬停显示元素标签与实时尺寸，点击选中后支持一键 `选父级 ↑` / `选子级 ↓` 与拖拽右下角手柄调宽高。
- **原地双击改文案**：双击页面上任意文字直接编辑，自动记录 `选择器 / 组件路径: 原文 -> 新文`。
- **删隐、调序与回收站**：一键隐藏/删除不需要的区块、同级元素前后换位，误删可随时在「回收站」恢复，支持 `Ctrl+Z` 撤销与「全部重置」。
- **自动扫描主题 CSS 变量**：自动抓取页面 `:root` 下的全部 `--*` 变量，色值自动匹配取色器、长度自动匹配滑块。
- **AI 精准改码单导出**：只导出实际变更的 Diff，附带语义选择器与 React/Vue 组件源码定位（开发态下自动探测 `_debugSource` / `__file`）。

---

## 快速上手

### 1. V1：单文件脚本（适用于所有 Web / Electron / Tauri / WebView2 项目）

直接打开本地演示页体验：
```text
demo/index.html
```

或在任意项目开发时临时引入 `core/ai-ui-tuner.js`（位于 `</body>` 前）：
```html
<script src="path/to/ai-ui-tuner.js"></script>
```
按 **`Ctrl+Shift+U`**（或点击右下角悬浮胶囊 `UI 调参 · Ctrl+Shift+U`）即可打开工作台。  
*(比如 `penguin-wall2` 这类 WebView2 透明桌面窗口，也可临时挂载后直接对着真实桌面毛玻璃效果调参，调完再删掉这行 `<script>`。)*

### 2. V2：Chrome / Edge 浏览器扩展（Manifest V3，零改码网页直调）

1. 打开 `chrome://extensions` 或 `edge://extensions`
2. 开启右上角 **「开发者模式」**
3. 点击 **「加载已解压的扩展程序」**，选择本仓库下的 `extension/` 目录
4. 打开任意本地 `localhost` 或线上网页，点击扩展图标或按 **`Ctrl+Shift+U`** 即可呼出

### 3. 搭配 Antigravity Agent Skill

仓库内的 `skill/SKILL.md` 提供了完整 Agent 工作流（同步安装路径：`~/.gemini/config/skills/ai-ui-tuner/SKILL.md`）：
- 让 AI 帮你把 `ai-ui-tuner.js` 临时挂载到当前项目并启动预览；
- 你在页面上可视化微调后点「复制给 AI」；
- AI 照着改码单落入正式源码并自动清理临时脚本。

---

## 快捷键

| 快捷键 | 作用 |
| --- | --- |
| `Ctrl+Shift+U` | 打开 / 收起调参工作台 |
| `双击元素` | 进入原地改字模式（`Enter` 确认，`Esc` 取消） |
| `Esc` | 退出当前编辑或点选模式 |
| `Ctrl+Z` | 撤销上一步改动 |

---

## 目录结构

```text
ai-ui-tuner/
├── core/
│   └── ai-ui-tuner.js       # V1 核心内核（零依赖单文件 Shadow DOM 工作台）
├── extension/               # V2 Manifest V3 浏览器扩展
│   ├── manifest.json
│   ├── background.js
│   ├── ai-ui-tuner.js       # 由 scripts/sync.mjs 从 core/ 同步
│   └── icons/               # 16 / 48 / 128 PNG 图标
├── demo/
│   └── index.html           # 离线体验演示页
├── skill/
│   └── SKILL.md             # Antigravity 全局工作流技能
├── scripts/
│   ├── generate-icons.py    # 生成 PNG 图标
│   └── sync.mjs             # 同步 core/ -> extension/ 并校验 SHA-256
└── tests/
    └── run.mjs              # 自动化测试套件
```

## 开发与校验

```bash
# 重新生成扩展图标
python -X utf8 scripts/generate-icons.py

# 同步核心内核到扩展目录
node scripts/sync.mjs

# 运行自动化测试
node --test --test-timeout=15000 tests/run.mjs
```
