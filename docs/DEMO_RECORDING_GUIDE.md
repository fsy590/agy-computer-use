# `agy-computer-use` README 演示动图录制与上传指南

这份指南帮你用最少时间录出**清晰、丝滑、一眼看懂核心卖点**的 3 段实机演示动图（或 GitHub 原生高清 MP4 视频），直接挂到 `README.md` 和 `README.zh-CN.md` 展示。

---

## 一、推荐格式选择：GitHub 原生 MP4 vs 仓库内 GIF

| 方案 | 优点 | 缺点 | 推荐度 |
| :--- | :--- | :--- | :---: |
| **方案 A：GitHub 原生 MP4（最推荐）** | 1080p 超清文字不糊、体积小（1–2 MB）、自动带播放条，不撑大 Git 仓库体积 | 需在 GitHub 网页端拖拽上传获取链接 | ⭐⭐⭐⭐⭐ |
| **方案 B：仓库内 `assets/demo-*.gif`** | 自动循环播放、离线/镜像站均可见 | 体积较大（建议单张 ≤ 5 MB，分辨率 1280×720、15 fps） | ⭐⭐⭐⭐ |

> **GitHub 免费托管高清 MP4 技巧**：打开你仓库的任意一个新 Issue（不用提交！）或直接在网页编辑 `README.md`，把录好的 `.mp4` 文件直接拖进输入框，GitHub 会自动上传并生成一条 `https://github.com/user-attachments/assets/xxxxxxxx-...` 链接——单独占一行粘贴进 README，GitHub 就会自动渲染成带原生播放器的高清演示视频！

---

## 二、录制前 30 秒准备（保证画面干净又好看）

1. **窗口布局**：把 Antigravity 窗口放在桌面主区域（建议录屏区域框定在 `1280×720` 或 `1600×900` 附近，150% DPI 下字大清晰）。
2. **清理隐私信息**：提前关掉微信/QQ 弹窗通知、隐藏个人路径/Token/真实邮箱。
3. **调好视觉主题**（发给 Antigravity 即可热生效）：
   - 开启发光小蓝点 + 呼吸光环 + 磨砂动作标签 + DWM 画中画预览（`color: "blue"`, `dotSize: 14`, `showRing: true`, `showBadge: true`, `preview: true`）。
4. **录屏工具二选一**：
   - **ScreenToGif**（免费轻量，录完可直接裁掉多余停顿帧并一键导出优化 GIF）；
   - **OBS Studio / Windows 自带 `Win + Alt + R`**（录成 `.mp4`，可直传 GitHub 或用下方 `ffmpeg` 转高画质 GIF）。

---

## 三、3 段核心演示分镜脚本（每段 8–12 秒）

### Scene 1: Zero-Focus-Steal + DWM PiP Live Preview
### 场景一：全程不切屏 + DWM 画中画实时预览

- **保存文件名**：`assets/demo-background-pip.gif`（或 `.mp4`）
- **核心卖点**：让观众 3 秒看懂——**你在前台继续干活，AI 在后台控制另一个软件，画中画实时直播且绝不抢焦点**。
- **拍摄步骤（约 10 秒）**：
  1. **0–2s**：先打开一个目标窗口（例如记事本或 Edge）并**最小化**，前景停留在 Antigravity 聊天界面。
  2. **2–4s**：向 Antigravity 发送指令（如“在后台往记事本里输入一段演示文字，不要切屏”）。
  3. **4–8s**：画面右下角自动弹出 **DWM 画中画实时预览小窗**，目标窗口在底层（`HWND_BOTTOM`）静默恢复；你可以故意在前台 Antigravity 里轻轻晃动鼠标或打几个字，证明**鼠标和焦点完全没被抢走**；同时画中画里能看到发光小蓝点移动、显示磨砂动作标签并完成输入。
  4. **8–10s**：顺手点一下画中画标题栏的 `S/M/L` 或双击折叠成胶囊再展开，展示人机共存交互；对话结束时画中画自动收起。

---

### Scene 2: 100% Occluded Chromium / Electron Background Typing
### 场景二：100% 遮挡 Chromium / Electron 后台中文打字

- **保存文件名**：`assets/demo-occluded-typing.gif`（或 `.mp4`）
- **核心卖点**：直击 Windows 自动化最难啃的痛点——**Edge / Electron 窗口 100% 被最大化窗口盖死，依然精准输入中文且不叠字**。
- **拍摄步骤（约 10 秒）**：
  1. **0–2s**：把一个 Edge 页面（如空白搜索框或本地测试页）完全压在最大化 Antigravity 窗口后面（100% 遮挡）。
  2. **2–7s**：触发 `desktop_act(action="set_value")` 往该页面输入框写入中文测试句（例如“全程不切屏，100% 遮挡后台中文输入测试”），画中画小窗里实时看到文字一次性完整落盘、无叠字、无切屏。
  3. **7–10s**：切过去展示一下 Edge 输入框里的真实文字结果，干净利落。

---

### Scene 3: Double-Esc Emergency Stop & Isolated Playwright
### 场景三：`Double-Esc` 物理急停 + 隔离 Playwright 浏览器

- **保存文件名**：`assets/demo-safety-playwright.gif`（或 `.mp4`）
- **核心卖点**：展示**硬核安全兜底**与**双引擎（桌面 + 隔离浏览器）**。
- **拍摄步骤（约 10 秒）**：
  1. **0–5s（物理急停）**：AI 正在执行多步桌面批处理（`desktop_batch`）时，键盘快速连按两下 **`Esc`** → 浮层瞬间消失，返回 `emergencyStopped: true`，批处理立即硬停。
  2. **5–10s（隔离浏览器）**：调用 `browser_session(action="launch")` 打开隔离 Playwright 窗口访问公开示例页（如 `https://example.com` 或 GitHub 首页），展示页面内发光蓝点与点击涟漪，以及完全隔离的干净配置环境。

---

## 四、将 MP4 转为高清小体积 GIF 的一键命令（可选）

如果本机装有 `ffmpeg`，用下面这条 **两步调色板命令** 转出来的 GIF 清晰度远高于普通直转，且体积通常能压到 2–4 MB：

```powershell
# 参数说明：15 fps、宽 1200px（等比缩放）、使用 stats_mode=diff 优化静态背景体积
$in  = "demo-background-pip.mp4"
$out = "assets\demo-background-pip.gif"
$pal = "$env:TEMP\palette.png"

ffmpeg -y -i $in -vf "fps=15,scale=1200:-1:flags=lanczos,palettegen=stats_mode=diff" $pal
ffmpeg -y -i $in -i $pal -lavfi "fps=15,scale=1200:-1:flags=lanczos [x]; [x][1:v] paletteuse=dither=bayer:bayer_scale=5:diff_mode=rectangle" $out
```

---

## 五、嵌入 README 的最后一步

1. 把导出的 3 个 `.gif` 放进仓库的 `assets/` 目录：
   - `assets/demo-background-pip.gif`
   - `assets/demo-occluded-typing.gif`
   - `assets/demo-safety-playwright.gif`
2. 打开 [README.md](../README.md) 与 [README.zh-CN.md](../README.zh-CN.md)，把表格里对应行的 `<!-- Replace with: ... -->` / `<!-- 录完后替换为: ... -->` 注释取消掉（或者把 GitHub 拖拽上传拿到的 MP4 链接贴到表格下方的独立一行）。
3. 推送到 GitHub：
   ```powershell
   git add assets/ docs/ README.md README.zh-CN.md
   git commit -m "docs: add bilingual README, animated hero preview, and demo GIF guide"
   git push
   ```
