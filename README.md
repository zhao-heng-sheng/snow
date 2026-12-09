# 下雪特效

一个 Windows 桌面下雪特效应用：全屏透明、鼠标穿透、每块显示器独立飘雪，底部逐渐积雪，鼠标划过会带起风和清除积雪。

> **v2.0 起改为原生实现，v2.1 起改用 GPU 渲染，v2.2 重写雪花与积雪的物理与绘制。**
> 原 Electron 版已移除（历史提交中仍可查看）。
> v2.2 起不再追求与 v1.0 的逐行一致，而是把「看起来像雪」这件事做好：
> 雪花有远近层次、会飘摆，窗沿积雪是松软的雪堆而不是一条白杠，拖动窗口会把雪抖落。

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
| 内存（私有提交） | ≈ 402 MB | ≈ 42 MB | **≈ 72 MB（长时间稳定）** |
| 内存（工作集） | ≈ 651 MB | ≈ 72 MB | **≈ 75 MB** |
| CPU（占单核） | ≈ 117% | ≈ 50% | **≈ 30%（三屏合计）** |
| 依赖 | Electron/Node（上百 MB） | Windows 自带 .NET Framework | 同上 + 6 个 SharpDX 托管 DLL（约 1.5 MB） |
| 程序体积 | 安装包上百 MB | ≈ 110 KB | ≈ 143 KB + 依赖 DLL |

> GPU 版内存略高于软件版（D3D/D2D 运行时与显存管理开销），但 CPU 明显下降、帧率更稳。
> 目标区间是 80 MB 以内，实测约 72 MB。
>
> 2026-12-09 在 v2.3（雪花按屏幕面积缩放）下复测，逐屏单独跑：
> 主屏 3072×1920 @200% → 单核 12.6%、`frameAvgMs=1.08`、`frameMaxMs=9.09`；
> 侧屏 1920×1080 @100% → 单核 9.7%、`frameAvgMs=0.93`、`frameMaxMs=8.41`；
> 私有内存 72 MB 稳定。注意 `frameMaxMs` 偶尔会飙到 100 ms 以上，那是机器本身的抖动，
> 与改动无关（同一份代码在 100 片雪时也出现过 33/76 ms）。

## 效果与物理（v2.2）

`src/SnowEngine.cs` 不再是 `index.html` 的逐行移植，而是重写过的模拟。原版遗留的 `swing / swingSpeed / swingAmp`
三个字段从未被使用，所以雪花只会直上直下；v2.2 把它们变成了真正的物理量。

- **远近层次**：每片雪花有一个 `Depth`（0 = 远，1 = 近），由它决定半径、下落速度、受风程度与亮度。
  远处的雪小、暗、飘得慢，近处的雪大、亮、飘得快 —— 画面因此有纵深，而不是一张均匀的白点纸。
- **飘摆与环境风**：每片雪花有独立的摆动相位与振幅（就是原版的 swing 概念），另有一层缓慢变化的环境风。
  雪不再是一条直线落下来，而是左右摇摆着飘。
- **闪烁**：近处的雪花会随机闪一下，像真的雪粒在反光。
- **落地与堆积**：落地仍会溅出粉末粒子；地面雪堆按休止角松弛，形成沙丘而不是尖刺。
- **窗沿积雪**：雪落到窗口顶边会堆起来，并按**休止角**（`LedgeSlope = 0.75`）向两侧塌落，
  于是长成一道起伏的雪堆而不是一条平白条；雪堆高度受「积雪深度」滑杆限制。
- **抖落**：拖动窗口时雪会滞后于窗口、被甩向拖动的反方向；窗口下沉时雪直接掉落；
  窗口缩小时雪按世界坐标重排，多出来的部分从边缘溢出；窗口关闭时雪全部落下。
- **遮挡**：被其它窗口盖住的顶边不积雪、也不绘制，积雪只长在真正看得见的那几段上。
- **多显示器**：每块屏幕的积雪**由各自的叠层独立持有**。跨屏且 DPI 不同的窗口不再互相冲掉对方的雪。
- **鼠标**：鼠标风场与鼠标扫开积雪的逻辑保持不变。
- **按面积下雪**：雪是落在**面积**上的，所以实际片数跟着屏幕面积走 —— 设置项「雪花密度」读作
  「每百万平方 DIP 的片数」，换一块更大的屏幕不会变得更稀。

设置项：雪花大小 / **雪花密度** / 下落速度 / **积雪深度** / 积雪累计速度。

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
src/GpuOverlayWindow.cs  GPU 渲染的每屏叠层（雪花精灵、积雪路径、窗沿雪棱）
src/LedgeManager.cs   每屏各自的窗沿积雪：移动/缩放/关闭检测与抖落粒子
src/WindowTracker.cs  可见窗口枚举、z 序与遮挡（只报几何，不存积雪状态）
src/SnowProfile.cs    积雪轮廓构建（GPU 绘制与离线预览共用同一套几何）
src/OverlayWindow.cs  软件回退：分层窗口叠层
src/DibPool.cs        回退路径的共享 DIB 池
src/SnowEngine.cs     雪花/风力/落地粒子/地面与窗沿积雪模拟
src/SnowRenderer.cs   软件光栅化（回退路径）
src/SettingsWindow.cs 原生设置窗口（GDI+ 自绘）
src/NativeTrayIcon.cs 原生托盘图标与菜单
src/ControlWindow.cs  通知区域不可用时的浮动控制条
src/Program.cs        应用主流程、渲染线程、显示器管理
src/DebugLog.cs       可选调试日志（SNOW_DEBUG=1 开启详细日志）
```

## 备注

- 「积雪深度」滑杆（默认 12 px）限制雪能堆多高：窗沿雪堆的上限就是它，地面雪堆的上限是它的 2.5 倍。
  原版把这个值放在设置里却从未参与计算（`index.html` 里的 `accumulation` 同样是死参数），v2.2 把它接回了物理。
- 调试：设置环境变量 `SNOW_DEBUG=1` 可在 exe 所在目录生成 `snow-effect.log` 详细日志。
- 强制软件渲染：`SNOW_RENDERER=cpu`。
- 兼容性：Per-Monitor V2 DPI 感知；混合 DPI 多屏会为每块屏幕选择正确的渲染尺寸。