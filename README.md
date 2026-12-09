# 下雪特效

一个 Windows 桌面下雪特效应用：全屏透明、鼠标穿透、每块显示器独立飘雪，底部逐渐积雪，鼠标划过会带起风和清除积雪。

> **v2.0 起改用原生 Win32 方案实现。** 原 Electron 版已移除（历史提交中仍可查看）。
> 视觉效果、参数与交互逻辑保持与 v1.0 一致，但内存占用下降到约 1/10，CPU 占用也降到约 1/2。

## 为什么换方案

原版基于 Electron（6 个进程：主进程 + 3 个渲染进程 + GPU 进程 + 工具进程），在 3 屏环境下常驻占用
400 MB 以上私有内存、100% 以上的单核 CPU。

新版用 **.NET Framework（Windows 自带）+ Win32 分层窗口 + 自研软件光栅化** 重写，
单进程运行，60fps 下私有内存约 42 MB，CPU 约 50%（单核，约占 8 核整机的 6%）。

### 实测对比（本机：3 显示器，主屏 3072×1920 @200%，两侧 1920×1080 @100%）

| 指标 | 原 Electron 版 | 原生版 | 对比 |
| --- | --- | --- | --- |
| 进程数 | 6 | **1** | 减少 5 个 |
| 内存（私有提交） | ≈ 402 MB | **≈ 42 MB** | **约 1/10** |
| 内存（工作集） | ≈ 651 MB | **≈ 72 MB** | 约 1/9 |
| CPU（占单核） | ≈ 117% | **≈ 50%**（8 核整机约 6%） | 约 1/2.3 |
| 安装依赖 | Node.js + Electron 运行时（~200 MB） | Windows 自带 .NET Framework | — |
| 程序体积 | 安装包上百 MB | 单个 ~110 KB exe | — |

## 效果一致性

`src/SnowEngine.cs` 是从原 `index.html` 逐行移植的同一套模拟逻辑，参数完全一致：

- 雪花半径、初速度、横向漂移、随机分布、数量上限（300）一致
- 鼠标风场：`windX/windY` 衰减、按距离加权、鼠标移动带风一致
- 落地粒子（每片雪花 2 个、生命 1→0、重力 0.02、最多 50 个）一致
- 积雪：`SPACING = 5` 的高度图、按 `1 - |j|/4` 权重扩散、最高 `height * 0.4`、平滑曲线一致
- 鼠标靠近雪面清除积雪的逻辑与范围一致
- 多显示器：每块屏幕独立模拟、独立积雪，与原版相同
- 设置项：雪花大小 / 雪花数量 / 下落速度 / 积雪高度 / 积雪累计速度，范围与默认值一致

渲染仍按 **DIP（CSS 像素）坐标系** 进行，再用与 Chromium 相同的方式交给 DWM 缩放到物理像素，
所以 200% 缩放下的小雪点软硬程度与原版一致，不会变成"高清锐利"的另一套观感。

## 运行

- 系统要求：Windows 10 1703+ / Windows 11（自带 .NET Framework 4.x，无需另装运行时）
- 直接双击 `dist\下雪特效.exe` 运行（构建后生成），或编译后从 `dist` 目录启动
- 托盘图标：双击打开设置；右键菜单「设置 / 退出」
- 开机自启：把 exe 的快捷方式放进 `shell:startup` 即可（与原版一致，未内建自启）

## 构建

无需安装 Visual Studio 或 .NET SDK，使用 Windows 自带的 C# 编译器：

```powershell
# 在仓库根目录
powershell -ExecutionPolicy Bypass -File .\build.ps1
# 输出：dist\下雪特效.exe
```

也可以右键 `build.ps1` →「使用 PowerShell 运行」。

## 实现要点

- **每显示器一个分层窗口**：`WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE`，
  用 `UpdateLayeredWindowIndirect` 提交 32bpp 预乘 alpha 位图，天然实现逐像素透明 + 鼠标穿透 + 不抢焦点。
- **内存优化**
  - 位图按 DIP 分辨率分配；与系统 DPI 相同的显示器上，窗口用 DPI 无感知上下文创建，
    由 DWM 把 DIP 位图放大到物理像素（等同 Chromium 合成 CSS 画布），避免 4 倍像素的位图。
  - 其余 DPI 的显示器才使用物理分辨率位图。
  - 像素尺寸相同的显示器共享同一块 DIB（逐窗口顺序呈现），进一步省内存。
- **渲染**：纯软件光栅化，白色圆点按解析覆盖率做抗锯齿；积雪是二次贝塞尔曲线，逐列填充，
  边缘按覆盖率做抗锯齿。60 fps 定时器（`timeBeginPeriod(1)`），每帧重绘 + 一次 ULW 提交。
- **设置窗口**：WinForms 自绘，复刻原 `settings.html` 的深色渐变、圆角卡片、滑杆和按钮样式。
- **显示器变化**：每秒检测一次显示器布局/DPI，变化时重建覆盖窗口。

## 目录结构

```
build.ps1          一键构建脚本（调用系统 csc.exe）
app.manifest       PerMonitorV2 DPI / asInvoker
snow.ico           托盘 & exe 图标
snow.png           原图标源文件
src/Native.cs      Win32 P/Invoke
src/OverlayWindow.cs  每显示器的分层窗口
src/DibPool.cs     共享 DIB 池
src/SnowEngine.cs  雪花/积雪模拟（原 index.html 移植）
src/SnowRenderer.cs 软件光栅化
src/SettingsForm.cs 设置窗口
src/Program.cs     托盘、定时器、显示器管理
src/DebugLog.cs    可选调试日志（SNOW_DEBUG=1 开启详细日志）
```

## 备注

- 「积雪高度」滑杆与原版行为一致（原版该值并未参与计算，实际雪高上限为屏幕高度的 40%），
  保留此项以维持界面与行为一致。
- 调试：设置环境变量 `SNOW_DEBUG=1` 可在 exe 所在目录生成 `snow-effect.log` 详细日志。
- 兼容性：使用 Per-Monitor V2 DPI 感知；混合 DPI 多屏（如 200% + 100%）会分别选择位图模式。