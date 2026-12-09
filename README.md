# 下雪特效

一个 Windows 桌面下雪特效应用：全屏透明、鼠标穿透、每块显示器独立飘雪，底部逐渐积雪，鼠标划过会带起风和清除积雪。

> **v2.0 起改为原生实现，v2.1 起改用 GPU 渲染。** 原 Electron 版已移除（历史提交中仍可查看），
> 视觉效果、参数与交互逻辑保持与 v1.0 一致。

## 当前实现：Direct3D + Direct2D + DirectComposition

单进程原生程序（.NET Framework + Win32），每块显示器一个 Web 式透明叠层：

- **GPU 渲染**：共享一个 D3D11 设备、一个 Direct2D 设备上下文和一个 DirectComposition 设备；
  每屏一个合成类型（composition）交换链，雪花用 Direct2D 抗锯齿椭圆绘制，积雪用二次贝塞尔曲线填充。
  位图按 **DIP** 分辨率分配，再通过合成视觉变换缩放到物理像素（与 Chromium 合成 CSS 画布的方式一致）。
- **CPU 只提交绘制指令**，不再逐帧搬 20+ MB 位图；空闲时 CPU 占用约为原来的 1/3。
- **无 WinForms 依赖**：托盘图标、设置窗口全部用原生 Win32 + GDI+ 绘制，降低常驻内存。
- **软件回退**：若设备创建失败（例如远程桌面/无 GPU），自动回退到分层窗口 + 软件光栅化路径；
  也可用环境变量 `SNOW_RENDERER=cpu` 强制走软件路径。

### 实测对比（本机：3 显示器，主屏 3072×1920 @200%，两侧 1920×1080 @100%）

| 指标 | Electron 版 | 软件渲染版 (v2.0) | **GPU 版 (v2.1)** |
| --- | --- | --- | --- |
| 进程数 | 6 | 1 | **1** |
| 内存（私有提交） | ≈ 402 MB | ≈ 42 MB | **≈ 70 MB（长时间稳定）** |
| 内存（工作集） | ≈ 651 MB | ≈ 72 MB | **≈ 75 MB** |
| CPU（占单核） | ≈ 117% | ≈ 50% | **≈ 20–30%** |
| 依赖 | Electron/Node（上百 MB） | Windows 自带 .NET Framework | 同上 + 6 个 SharpDX 托管 DLL（约 1.5 MB） |
| 程序体积 | 安装包上百 MB | ≈ 110 KB | ≈ 125 KB + 依赖 DLL |

> GPU 版内存略高于软件版（D3D/D2D 运行时与显存管理开销），但 CPU 明显下降、帧率更稳。
> 目标区间是 80 MB 以内，实测约 70 MB。

## 效果一致性

`src/SnowEngine.cs` 是从原 `index.html` 逐行移植的模拟逻辑，参数完全一致：

- 雪花半径、初速度、横向漂移、随机分布、数量上限（300）一致
- 鼠标风场：`windX/windY` 衰减、按距离加权、鼠标移动带风一致
- 落地粒子（每片雪花 2 个、生命 1→0、重力 0.02、最多 50 个）一致
- 积雪：`SPACING = 5` 的高度图、按 `1 - |j|/4` 权重扩散、最高 `height * 0.4`、平滑曲线一致
- 鼠标靠近雪面清除积雪的逻辑与范围一致
- 多显示器：每块屏幕独立模拟、独立积雪，与原版相同
- 设置项：雪花大小 / 雪花数量 / 下落速度 / 积雪高度 / 积雪累计速度，范围与默认值一致

## 运行

- 系统要求：Windows 10 1703+ / Windows 11，支持 Direct3D 11 的显卡（几乎全部机型）
- 直接双击 `dist\下雪特效.exe` 运行；`dist` 目录里必须同时保留 6 个 `SharpDX*.dll`（构建脚本会自动复制）
- 托盘图标：双击打开设置；右键菜单「设置 / 退出」
- 如果当前会话不允许创建通知区域图标，程序会在屏幕右下角显示一个小的「❄ 下雪特效 设置 退出」控制条
- 开机自启：把 exe 的快捷方式放进 `shell:startup` 即可

## 构建

无需安装 Visual Studio 或 .NET SDK，使用 Windows 自带的 C# 编译器：

```powershell
# 在仓库根目录
powershell -ExecutionPolicy Bypass -File .\build.ps1
# 输出：dist\下雪特效.exe（以及运行所需的 SharpDX DLL）
```

也可以右键 `build.ps1` →「使用 PowerShell 运行」。

## 实现要点

- **每显示器一个透明叠层窗口**：`WS_EX_NOREDIRECTIONBITMAP | WS_EX_TRANSPARENT | WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE`，
  合成内容由 DirectComposition 呈现；`WM_NCHITTEST` 返回 `HTTRANSPARENT` 保证鼠标穿透、不抢焦点。
- **GPU 管线**：D3D11 设备（BGRA 支持）→ DXGI 合成交换链（预乘 alpha）→ Direct2D 目标位图；
  Direct2D 每帧清空为透明后绘制雪花与积雪，`Present` 提交。
- **DIP 渲染 + 合成缩放**：交换链按 DIP 尺寸分配，视觉矩阵按 `dpi/96` 缩放，
  与 Chromium 对 CSS 画布的缩放方式一致，高 DPI 屏幕下雪点软硬程度与原版相同，同时省显存。
- **60 fps 渲染线程**：独立线程按 60Hz 节拍更新模拟并提交帧，设置窗口/托盘在主线程，
  共享数据用锁保护。
- **无 WinForms**：托盘用 `Shell_NotifyIcon` + 自绘菜单，设置窗口是自绘 Win32 窗口（GDI+，深色渐变、圆角卡片、滑杆）。
- **显示器变化**：每秒检测显示器布局/DPI，变化时重建叠层。
- **回退路径**：`src/OverlayWindow.cs` + `src/SnowRenderer.cs` 保留了纯软件实现（分层窗口 + 软件光栅化），
  在 GPU 不可用时自动启用。

## 目录结构

```
build.ps1             一键构建脚本（调用系统 csc.exe，复制依赖 DLL）
app.manifest          PerMonitorV2 DPI / asInvoker
snow.ico              托盘 & exe 图标
snow.png              原图标源文件
lib/                  SharpDX 托管 DLL（GPU 绑定，构建时复制到 dist）
src/Native.cs         Win32 P/Invoke（窗口、分层窗口、显示器）
src/NativeMore.cs     Win32 P/Invoke（消息循环、托盘、设置窗口相关）
src/IOverlay.cs       叠层接口 + 共享窗口类
src/GpuContext.cs     D3D11 / Direct2D / DirectComposition 共享设备
src/GpuOverlayWindow.cs  GPU 渲染的每屏叠层
src/OverlayWindow.cs  软件回退：分层窗口叠层
src/DibPool.cs        回退路径的共享 DIB 池
src/SnowEngine.cs     雪花/积雪模拟（原 index.html 移植）
src/SnowRenderer.cs   软件光栅化（回退路径）
src/SettingsWindow.cs 原生设置窗口（GDI+ 自绘）
src/NativeTrayIcon.cs 原生托盘图标与菜单
src/ControlWindow.cs  通知区域不可用时的浮动控制条
src/Program.cs        应用主流程、渲染线程、显示器管理
src/DebugLog.cs       可选调试日志（SNOW_DEBUG=1 开启详细日志）
```

## 备注

- 「积雪高度」滑杆与原版行为一致（原版该值并未参与计算，实际雪高上限为屏幕高度的 40%），
  保留此项以维持界面与行为一致。
- 调试：设置环境变量 `SNOW_DEBUG=1` 可在 exe 所在目录生成 `snow-effect.log` 详细日志。
- 强制软件渲染：`SNOW_RENDERER=cpu`。
- 兼容性：Per-Monitor V2 DPI 感知；混合 DPI 多屏会为每块屏幕选择正确的渲染尺寸。