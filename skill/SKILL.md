---
name: ai-ui-tuner
description: >
  使用通用前端 UI 悬浮调参工作台（AI UI Tuner）帮助用户在真实运行的前端页面上可视化调整文案、
  删除/调序模块、微调尺寸间距与主题 CSS 变量，并导出 AI 精准改码单落入源码。
  当用户说「挂上 UI 调参台」「可视化调一下界面」「开启排版拖拽调试」「把改码单写回源码」时触发。
---

# AI UI Tuner · 通用前端 UI 调参工作流

## 1. 接入方式（按项目类型选择最轻的一条）

### 方式 A：浏览器网页项目（零改码）
引导用户在 Chrome / Edge 加载 `e:\workspace\ai-ui-tuner\extension`（开启「开发者模式」→「加载已解压的扩展程序」），打开项目网页后点击扩展图标或按 `Ctrl+Shift+U` 直接呼出悬浮工作台。

### 方式 B：WebView2 / Electron / Tauri / 本地开发服务（临时挂载 V1 单文件）
1. 在目标项目入口 HTML（如 `ui/index.html`、`index.html`）的 `</body>` 前临时追加一行脚本引用（或把 `e:\workspace\ai-ui-tuner\core\ai-ui-tuner.js` 临时复制到项目静态目录后再引）：
   ```html
   <script src="ai-ui-tuner.js"></script>
   ```
   - 若项目像 `penguin-wall2` 一样加载本地静态目录（`ui/index.html`），可临时拷贝到 `ui/ai-ui-tuner.js` 并在 `ui/index.html` 末尾加入 `<script src="ai-ui-tuner.js"></script>`，这样在真实桌面透明窗口里也能直接按 `Ctrl+Shift+U` 调试。
2. 告知用户：在真实页面上按 `Ctrl+Shift+U`（或点右下角悬浮胶囊）即可开始调参。

## 2. 用户调参后回填源码（收到 `# AI UI Patch 改码单`）

当用户粘贴回由工作台「导出」页生成的 `# AI UI Patch 改码单` 时：
1. **删除 / 隐藏的模块**：按改码单中的语义选择器或 React/Vue 组件路径，定位对应组件或 HTML/JSX 区块并干净移除（避免只留 `display: none` 死代码，除非用户要求保留开关）。
2. **模块顺序调整**：按「由第 X 位调整到第 Y 位」在模板/JSX/Flex-Grid 容器中重排节点顺序。
3. **文字文案修改**：将对应元素的原文替换为新文案，检查是否有单元测试或断言依赖旧文案。
4. **元素样式与尺寸微调**：把微调的 `width` / `height` / `padding` / `margin` / `gap` / `border-radius` / `font-size` / `opacity` / `backdrop-filter` / 颜色合并进项目原本的 CSS 类或 Tailwind 类中（优先沿用项目设计 Token，不要硬塞散装内联 style）。
5. **全局主题 CSS 变量修改**：直接更新 `:root`（或主题配置文件）中的 `--*` 变量。

## 3. 调完清理（必须做）
确认用户验收满意后，**务必移除开发态临时挂载的 `<script src="...ai-ui-tuner.js">` 与临时拷贝文件**，保证正式构建和仓库零残留。
