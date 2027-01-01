<div align="center">
  <img src="assets/logo.svg" alt="agy-computer-use 图标" width="96" height="96" />
  <h1>agy-computer-use</h1>
  <p><strong>面向 Google Antigravity 的 Windows 后台不切屏桌面操控 + 隔离式 Playwright 浏览器插件</strong></p>
  <p>
    <a href="README.md">English</a> ·
    <a href="README.zh-CN.md"><strong>简体中文</strong></a> ·
    <a href="docs/DEMO_RECORDING_GUIDE.md">演示动图录制指南</a>
  </p>
  <p>
    <img alt="版本" src="https://img.shields.io/badge/version-v0.9.4-38BDF8?style=flat-square" />
    <img alt="平台" src="https://img.shields.io/badge/platform-Windows%20x64-6366F1?style=flat-square" />
    <img alt="原生运行库" src="https://img.shields.io/badge/native-.NET%20Framework%204.x%20(免装SDK)-A855F7?style=flat-square" />
    <img alt="协议" src="https://img.shields.io/badge/license-MIT-34D399?style=flat-square" />
  </p>
</div>

---

## 效果预览与演示动图

<div align="center">
  <img src="assets/demo-overview.svg" alt="agy-computer-use 后台不切屏与 DWM 画中画实时预览效果示意" width="100%" />
</div>

> **你继续写代码、刷网页甚至玩游戏，AI 在后台静默帮你操作 Windows 桌面软件。**
> 最小化窗口自动置底（`HWND_BOTTOM`）恢复、右上/右下角 **DWM GPU 画中画小窗**实时监工且绝不抢焦点，任意时刻连按两下 **`Esc`** 即可触发物理急停。

### 实机演示动图说明

| 序号 | 演示场景 | 核心看点 | 动图位置 |
| :-: | :--- | :--- | :--- |
| **1** | **全程不切屏 + DWM 画中画实时预览** | 你在前台正常操作当前窗口，AI 在后台观察并点击目标软件；画中画小窗实时显示目标画面、发光小蓝点与磨砂动作标签，支持 `S/M/L` 缩放、双击折叠成胶囊、一键 `置底`。 | <!-- 录完后替换为: ![后台画中画演示](assets/demo-background-pip.gif) --> *录制脚本见 [动图录制指南](docs/DEMO_RECORDING_GUIDE.md#场景一全程不切屏--dwm-画中画实时预览)* |
| **2** | **100% 遮挡 Chromium / Electron 后台打字** | 目标 Edge / Electron 窗口完全被最大化窗口盖住时，`set_value` 依然通过批处理 Unicode `WM_CHAR` 后台稳定输入中文，内置 60 秒防重与上界清空保护，全程零切屏。 | <!-- 录完后替换为: ![完全遮挡后台打字演示](assets/demo-occluded-typing.gif) --> *录制脚本见 [动图录制指南](docs/DEMO_RECORDING_GUIDE.md#场景二100-遮挡-chromium--electron-后台中文打字)* |
| **3** | **物理 `Double-Esc` 急停 + 隔离 Playwright 浏览器** | 450ms 内连按两下 `Esc` 立即硬锁定停止批处理（绝不自动恢复）；隔离式 Chrome/Edge 浏览器不碰个人配置，通过 ARIA `[eN]` 编号与 Closed Shadow DOM 蓝点涟漪精准操作。 | <!-- 录完后替换为: ![安全急停与浏览器演示](assets/demo-safety-playwright.gif) --> *录制脚本见 [动图录制指南](docs/DEMO_RECORDING_GUIDE.md#场景三double-esc-物理急停--隔离-playwright-浏览器)* |

---

## 核心特色

- **真正的人机共存（四级低干扰调度 `L4 → L3 → L2 → L1`）**：默认走 **Level 4**（UI Automation 无障碍树 + Win32/Chromium 后台消息）和 **Level 3**（`HWND_BOTTOM` 后台置底恢复），不抢鼠标光标、不抢窗口焦点。
- **GPU DWM 画中画实时预览 + 无焦点透明浮层**：零依赖 WPF 透明穿透层（`WS_EX_NOACTIVATE | TOOLWINDOW | TRANSPARENT`，自带 `WDA_EXCLUDEFROMCAPTURE` 绝不污染 AI 截屏），带可自定义发光圆点、呼吸光环、磨砂动作胶囊、智能遮挡让位、`S/M/L` 缩放、边缘吸附持久化，并在每轮对话结束时由 `Stop` Hook 自动收起。
- **100% 遮挡 Chromium / Electron 后台输入加固**：集成 Win32 GDI 区域遮挡检测、空富文本防误删、60 秒防重复提交保护与上界清空策略，攻克后台遮挡态 UIA 冻结导致的叠字顽疾。
- **默认关闭的安全护栏与物理急停**：未授权应用默认拦截（`APP_APPROVAL_REQUIRED`）、内置密码管理器/UAC/注册表黑名单、Level 1 系统级键鼠按次限时授权、Raw Input 识别真人输入自动礼让、全局被动 **`Double-Esc`** 物理急停与按日落盘 JSONL 审计日志。
- **隔离式 Playwright 浏览器**：自动调用本机 Chrome/Edge 启动干净隔离环境，绝不触碰用户个人浏览器配置与 Cookie，支持 ARIA 快照、`[eN]` 交互编号、域名黑白名单及无污染 Shadow DOM 点击动效。

---

## 快速安装（Windows Antigravity）

### 环境要求
- **Windows 10 / 11 (x64)**（系统自带 .NET Framework 4.x，无需额外装 SDK）
- **Node.js 18+**
- **Google Antigravity** 桌面端 / CLI

### 方式一：下载 Release 压缩包（推荐）
1. 前往 [Releases](https://github.com/fsy590/agy-computer-use/releases) 下载 `agy-computer-use-v0.9.4-src.zip`。
2. 解压到插件目录：
   ```text
   %USERPROFILE%\.gemini\config\plugins\agy-computer-use
   ```
3. 安装依赖并编译原生二进制（若压缩包未预带 `dist/bin/*.exe`）：
   ```powershell
   cd "$env:USERPROFILE\.gemini\config\plugins\agy-computer-use"
   npm install
   npm run build:native
   npm run build:overlay
   ```
4. 完全退出并重启 Antigravity，在聊天框输入测试：
   > “检查电脑操控插件状态并列出当前运行中的桌面窗口”

### 方式二：Git 克隆安装
```powershell
git clone https://github.com/fsy590/agy-computer-use.git "$env:USERPROFILE\.gemini\config\plugins\agy-computer-use"
cd "$env:USERPROFILE\.gemini\config\plugins\agy-computer-use"
npm install
npm run build:native
npm run build:overlay
```

---

## 四级低干扰调度模型

| 级别 | 机制 | 是否抢焦点 | 适用场景 |
| :---: | :--- | :---: | :--- |
| **L4** *(默认)* | UIA 无障碍树（原生 `filter` / `showDiff`）+ `invoke` / `set_value` / 后台 `WM_*` | 否 | 读界面结构、点控件、Win32 与 Chromium/Electron 后台静默输入 |
| **L3** | `window_show`（`SW_SHOWNOACTIVATE` + `HWND_BOTTOM`） | 否 | 将最小化窗口自动恢复到最底层，供后台操作与 DWM 画中画实时渲染 |
| **L2** | `window_activate`（显式切前台，避开真人打字） | 是 | 仅在 L4 后台路由确认不支持时，经说明后作为回退 |
| **L1** *(手动开启)* | `SendInput`（`useSystemInput: true`，默认 5 分钟自动过期） | 是 | 兜底系统键鼠；遇真人操作或窗口遮挡自动降级回 `L4` |

---

## 额度与 Token 消耗说明

与传统“每点一下就传一张高清截屏”的纯视觉 Computer Use 工具不同，`agy-computer-use` 在设计上默认以**低 Token、低额度消耗**为目标：

| 使用状态 / 模式 | 典型消耗水平 | 原因说明 |
| :--- | :---: | :--- |
| **待机（已安装未调用）** | 几乎为零 | 仅在上下文加载少量常用工具声明与精简规则（`desktop_batch` / `browser_batch` 为按需懒加载）。 |
| **默认桌面模式（`mode="tree"` + `filter` + `showDiff` + `desktop_batch`）** | **极低**（约 300～1,500 tokens/轮） | 全程走纯文本 UIA 增量树，**不传截图**；配合批处理把多步点击/输入合并为 1 轮，相比纯截图循环**节省 5～10 倍以上**额度。 |
| **隔离浏览器模式（`browser_observe` ARIA `[eN]` + `browser_batch`）** | **低**（约 500～2,000 tokens/轮） | 提取精简的 ARIA 无障碍结构与 `[eN]` 编号，默认不附带内联图片。 |
| **视觉 / SoM 模式（`mode="screenshot"` 或 `som: true` 且 `includeInlineImage: true`）** | **中高** | 图片会额外占用视觉 Token，且在超长会话（>150k tokens）中容易导致提示词缓存失效；因此默认 `includeInlineImage: false`，仅在 UIA/ARIA 文本不足时按需查看落盘截图。 |

### 内置省额度最佳实践
- **文本树优先**：优先用 `desktop_observe(mode="tree", filter=..., showDiff=true)` 增量观察，避免动辄整窗截屏。
- **拒绝内联图刷屏**：`includeInlineImage` 默认关闭，截屏仅保存路径并自动清理旧图，不撑爆主对话上下文。
- **多步合批执行**：连续点击/输入尽量打包进 `desktop_batch` 或 `browser_batch`，大幅减少多轮往返开销。
- **按场景分工**：日常纯看网页优先走 Antigravity 内置 `flash` 浏览器子代理；需要操控 Windows 本地软件、后台不切屏干活或桌面+浏览器联动时，再调用 `agy-computer-use`。

---

## 10 个 MCP 工具一览

| 分类 | 工具名 | 核心能力 |
| :--- | :--- | :--- |
| **状态与护栏** | `cua_status`、`cua_guard` | 查看运行态与授权；增删应用/域名白名单；热改圆点与画中画参数（`set_overlay`）；人工接管/恢复/查审计日志 |
| **Windows 桌面** | `desktop_apps`、`desktop_observe`、`desktop_act`、`desktop_batch` | 发现与 `shell:` 直达启动；UIA 树原生过滤 + Set-of-Marks 编号截屏（`som: true`）；L4–L1 动作与可断点续传批处理 |
| **隔离浏览器** | `browser_session`、`browser_observe`、`browser_act`、`browser_batch` | 隔离 Chrome/Edge 多标签管理；ARIA + `[eN]` 编号提取；域名护栏与 Shadow DOM 视觉反馈 |

### 热调整视觉浮层与画中画示例

```json
{
  "action": "set_overlay",
  "color": "blue",
  "dotSize": 14,
  "showRing": true,
  "showBadge": true,
  "preview": true,
  "previewSmartHide": true,
  "previewOpacity": 240
}
```

---

## 本地构建与端到端测试

```powershell
# 重新编译原生 C# 助手与 WPF 透明浮层/画中画
npm run build:native
npm run build:overlay

# 运行完整 E2E 自动化测试
npm test
```

## 致谢与开源协议

- 本项目基于 **MIT License** 开源（详见 [LICENSE](LICENSE)）。
- 桌面架构、四级干扰模型（`L4 → L3 → L2 → L1`）、Windows UIA 树格式、Win32 后台/系统输入分离、输入间隙保护、可视化浮层设计与操作安全规范改编自 **DeepSeek Harness**（`github.com/deepseek-ai/deepseek-harness`，`packages/computer-use/*`，tag `dsh-v0.3.0-rc.4`，MIT License，Copyright (c) 2026 DeepSeek）。
