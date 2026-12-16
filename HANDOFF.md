# 交接文档：下雪特效（GPU 原生重写）

> 面向接管本任务的其他 AI。读完本文应能独立继续开发、验证和发布。
> 最后更新：2026-12-11，`master` = `b780060`（v2.4：通透渲染 + 显示平滑 + 鼠标热场融化 + 抖落物理；v2.5：百分比积雪深度 / 落点判定 / 窗角圆肩 / 融化可调 / 托盘设置 / 落地涌浪；v2.5.1：充填速率与深度滑杆对齐；v2.5.2：满堆后两端溢出口改成零星滑落；v2.5.4：雪脊给圆角让位、深度 100% 到屏高、dist 默认管理员版；v2.5.5：默认值重排、融化热区横向 1.5 倍并按可见跨度加热；v2.5.6：SharpDX 绑定内嵌进 exe，单文件自包含，修「双击没反应」；v2.5.7：两端积雪滑落改成设置项且默认关、设置窗字号改像素单位）。
> 设计文档：`D:\AgentWorkspaces\snow-fx-optimize-20261209\雪效改进方案-v2.4.md`；
> 实施与验收记录：仓库内 `docs/v2.4-implementation.md`、`docs/v2.5-implementation.md`（任务工作区同名文档 `雪效改进实施记录-v2.4.md`、`雪效改进实施记录-v2.5.md` 为完整版）。

## 0. 一句话现状

原 Electron 下雪特效已重写为**原生单进程 GPU 程序**（.NET Framework + D3D11/Direct2D/DirectComposition），
内存约 75 MB、CPU 约 12–20% 单核。鼠标穿透、设置窗口、托盘/控制条、多屏都已验证。
v2.4 的四项改进（四层雪体、显示高度低通 + 脏块重建、鼠标热场融化、摩擦+惯性抖落与质量账本）已实现；
v2.5 在 v2.4 之上按用户六条反馈继续改：积雪深度改成百分比（0-100%）、空中雪落到**雪面**、
窗沿两端 smoothstep 圆肩、融化速度/范围可调、设置入口收进托盘并修多屏缩放、抖落团块落地不再顶出雪柱。
v2.5.1 又按 2026-12-09 的新反馈把充填速率与深度滑杆对齐，v2.5.2 再把满堆后两角的「水龙头」收成零星滑落（见 `docs/v2.5-implementation.md` 第 9、10 节；交接要点见 `docs/handover-v2.5.2.md`）。
30 项 headless 量化验收全部通过（`harness/simcheck.exe`），窗角另有 `harness/cornerpreview.exe` 复验；
全屏运行已实测（2026-12-11，三屏 3072×1920@200% + 2×1920×1080，三块 overlay 都走 GPU，雪层在窗口之上可见）；
代码已全部合并进 `master` 并推送（`b780060`），成品挂在 Release `v2.5.7`，仓库不再提交 exe。

**v2.5.5 的包是坏的**：Release 只上传了 exe，`SharpDX.Direct2D1` 等 6 个托管绑定没随包，双击后 `GpuContext.TryCreate()` 抛 `FileNotFoundException`，
清理分支里 `Dispose()` 二次抛异常顶掉软件渲染回退，进程在 `Program.Main()` 里直接退出 —— 没有窗口、没有提示。v2.5.6 用 `src/EmbeddedAssemblies.cs`
把 6 个 DLL 作为 manifest resource 内嵌 + `AssemblyResolve` 按需 `Assembly.Load`，并把 `Application.Run` 挪进 `[NoInlining]` 的 `Run()`，
单个 exe 就能跑（1.65 MB）。判据：`dist` 产物里 `strings` 找不到 `SharpDX.Direct2D1` 路径依赖，或直接把 exe 单独拷到空目录能起窗。

## 1. 仓库与分支

- 仓库：`https://github.com/zhao-heng-sheng/snow`
- `master` = v2.3 之后的全部实现，已快进到 `b780060`（v2.5.7：两端滑落改成开关、设置窗字号修复）
- `feature/fx-v24` 与 `master` 指向同一提交，后续开发直接在 `master` 上做
- 成品**不入库**：Release `v2.5.7` 里有 `SnowEffect-v2.5.7.exe`（管理员，`app.admin.manifest`）和 `SnowEffect-v2.5.7-noelevation.exe`（普通权限），两者都已内嵌 SharpDX，单文件即可运行；`v2.5.5` 的资产缺绑定，只作历史记录，说明已在页面上标注作废；本地构建产物落在 `dist\`，被 `.gitignore` 忽略
- 在线效果页：https://zhao-heng-sheng.github.io/snow/ ，源码在 `docs/`（`index.html` / `style.css` / `snow.js`），Pages 从 `master` 的 `/docs` 发布
- 验证时若 `dist\下雪特效.exe` 正在运行（文件被占用），改用
  `D:\AgentWorkspaces\snow-fx-optimize-20261209\harness\build-app.ps1` 输出到独立目录。

## 2. 目录与文件职责

```
build.ps1             一键构建：系统自带 csc.exe 编译 src/*.cs，lib/*.dll 以 /resource: 内嵌进 exe，产物只留两个 exe 在 dist/
app.manifest          PerMonitorV2 DPI + asInvoker
snow.ico / snow.png   图标（exe/托盘）
lib/*.dll             SharpDX 4.2.0（6 个托管 DLL，构建时内嵌进 exe，运行不再需要同目录）
src/Native.cs         Win32 P/Invoke（窗口、分层窗口、显示器、DIB）
src/NativeMore.cs     Win32 P/Invoke（消息循环、托盘、菜单、设置窗口、GDI 绘制辅助）
src/IOverlay.cs       叠层接口 IOverlay + 共享窗口类（WM_NCHITTEST=HTTRANSPARENT）
src/GpuContext.cs     D3D11 设备 / DXGI 工厂 / DComp 设备 / D2D 设备上下文 / 共享画刷（渐变雪体、阴影、高光、湿膜）
src/GpuOverlayWindow.cs  GPU 叠层：四层雪体、闪点、湿膜、团块、水滴、远近雪花分层
src/SnowSurfaceCache.cs 分块几何缓存（body + rim、局部坐标、脏块判定、每帧重建预算）
src/LedgeManager.cs   每屏各自的窗沿积雪状态：每帧轮询真实窗口矩形，把 dx/dy 交给 LedgeSlide
src/WindowTracker.cs  可见窗口枚举、z 序与遮挡（只报几何，不存任何积雪状态）
src/SnowProfile.cs    积雪轮廓构建 + SnowLook（调色板/渐变停点/CPU 深度表/沉积核/融化核/hash）
src/SnowEngine.cs     雪花/风/落地粒子/地面与窗沿积雪/融化热场/团块与质量账本
src/SnowRenderer.cs   软件光栅化（仅软件回退路径使用，与 GPU 共用 SnowLook）
src/OverlayWindow.cs  软件回退：WS_EX_LAYERED + UpdateLayeredWindow
src/DibPool.cs        软件回退的共享 DIB 池
src/SettingsWindow.cs 原生设置窗口（Win32 + GDI+ 自绘，深色渐变/滑杆/按钮）
src/NativeTrayIcon.cs 原生托盘图标（Shell_NotifyIcon）+ 右键菜单
src/ControlWindow.cs  通知区域不可用时右下角浮动「设置/退出」控制条
src/Program.cs        应用主流程：托盘、叠层、60fps 渲染线程、显示器热插拔检测
src/DebugLog.cs       snow-effect.log（SNOW_DEBUG=1 才写详细日志；错误始终写）
```

## 3. 渲染与窗口机制（关键设计）

1. 每块显示器一个透明叠层窗口：
   `WS_POPUP | WS_EX_LAYERED | WS_EX_NOREDIRECTIONBITMAP | WS_EX_TRANSPARENT | WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE`
   - **`WS_EX_LAYERED` 是鼠标穿透的关键**：分层窗口按像素 alpha 命中测试，完全透明区域点击下传；
     `HTTRANSPARENT` 只在同线程窗口间生效，**跨进程无效**（曾因此把整个桌面点不动）。
   - 运行时可用 `GetWindowLong(GWL_EXSTYLE)` 检查，正常应为 `0x082800A8`。
2. GPU 管线：共享一个 D3D11 设备 → 每屏一个 DXGI **composition swapchain**（尺寸 = DIP 分辨率，
   预乘 alpha）→ Direct2D 目标位图绘制 → `Present(0)`；
   合成视觉矩阵按 `dpi/96` 缩放，把 DIP 内容放大到物理像素（与 Chromium 合成 CSS 画布一致）。
3. 每帧流程（渲染线程，60Hz）：`窗口跟踪刷新(每8帧) → 逐屏 Update(LedgeManager 同步窗沿 → 物理 → 模拟) →
   清空 → 画雪花(精灵图) → 画地面积雪(贝塞尔路径) → 画各窗口雪棱 → EndDraw → Present`。
   窗沿积雪由**每个叠层自己持有**（`LedgeManager`），不再挂在全局共享对象上，
   否则跨屏不同 DPI 的窗口会互相冲掉对方的雪。
4. 无 WinForms：托盘/设置/控制条全部原生实现，避免 WinForms 常驻内存。
5. 回退：GPU 初始化失败或 `SNOW_RENDERER=cpu` → 软件分层窗口路径。

## 4. 构建与运行

```powershell
# 在仓库根目录（无需 VS / .NET SDK，使用系统自带 csc.exe）
powershell -ExecutionPolicy Bypass -File .\build.ps1
# 产物：dist\下雪特效.exe + dist\SharpDX*.dll（6 个）
```

运行：双击 `dist\下雪特效.exe`。若当前会话不允许创建通知区域图标，会在右下角显示
「❄ 下雪特效 设置 退出」控制条；点「退出」结束。

调试环境变量：
- `SNOW_DEBUG=1`：详细日志写 exe 同目录 `snow-effect.log`（含每屏参数、帧耗时均值/峰值、窗口跟踪、caps 统计）
- `SNOW_RENDERER=cpu`：强制软件渲染
- `SNOW_TEST_SMALL=1`：只建一个 400×300 测试叠层（放在 (100,100)），不建托盘/控制条 —— **验证首选，几乎不打扰用户**
- `SNOW_TEST_SCREEN=<n>`：**只在第 n 块屏上建叠层**（按屏幕从左到右编号，0 起）——
  全屏测试时用这个，别在三块屏上一起铺；小窗模式下该变量无效
- `SNOW_TEST_RECT=1`：绘制**整屏**半透明白块（验证叠层是否在渲染）——
  ⚠️ 这会在用户屏幕上糊一整屏白，**只在用户明确不看屏幕的几秒内用**，用完立刻关

## 5. 已完成并已验证

- 三屏 GPU 渲染（主屏 3072×1920@200%、两侧 1920×1080@100%）正常；
- 鼠标穿透正常（用户确认可操作电脑），设置窗口可开关/应用；v2.5 起浮动控制条已删除，
  设置只从托盘图标打开（挂图标失败时 2 s × 15 次重试，explorer 晚就绪也能补上）；
- 内存：私有提交 ~72 MB 且长时间稳定；
- CPU：帧耗时与旧版同量级（小窗实测 0.74 ms/帧，CPU 回退路径 0.29 ms/帧）；
- **v2.3 白斑修复 + 按面积下雪**（本轮）：
  - 修了 `RawRectangleF` 语义误用（`(left, top, right, bottom)` 被当成 x/y/w/h）——
    这是用户看到的「上面一大片空白」的真正根因；
  - 精灵图补上预乘 alpha，羽化边不再是发白的硬边；
  - 雪花数量改为**按屏幕面积缩放**（见第 7 节），大屏不再稀稀拉拉；
  - 受控小窗实测：叠层改动像素 75.7% → 16.9%，纯白像素 55637 → 0；
  - 逐屏单屏实测：主屏 12.6% 单核 / `frameAvgMs=1.08`，侧屏 9.7% / `frameAvgMs=0.93`；
  - **v2.2 物理与绘制重写**：
  - 雪花有远近层次（`Depth` 驱动大小/速度/亮度）、有界摆动、缓慢环境风、近处闪烁；
  - 窗沿积雪改为**休止角松弛堆积**（`LedgeSlope = 0.75`），长成起伏雪堆而不是平白条；
  - 抖落按拖动方向**反向抛出**粒子，窗口下沉时雪直接掉落，缩小时按世界坐标重排并溢出，关闭时全部落下；
  - 被其它窗口盖住的顶边**不积雪也不绘制**（`VisibleSpans` 区间减法）；
  - 积雪状态改为**每屏各自持有**，修掉跨屏不同 DPI 互相冲掉积雪的问题；
  - 绘制改为**雪片精灵图**（一次 `DrawBitmap` 代替光晕+核心两次 `FillEllipse`）；
  - 几何体改为「缓存 + 阈值重建 + 限频重建（90 ms）+ 及时 Dispose」，`PathGeometry` 无法原地复用（见第 7 节）；
  - 「积雪高度」死参数接回物理，改名「积雪深度」，默认 12 px。
- 离线验证（不打扰桌面）：`D:\AgentWorkspaces\snow-fx-optimize-20261209\harness` 里的
  `preview.exe` 用仓库物理 + **真实 CPU 渲染器**出 PNG，可复现 default / melt / drag / dragdown / resize / close；
  `simcheck.exe` 跑 30 项 headless 量化验收（平滑/融化/抖落/账本/积雪深度/落点/落地涌浪）；
  `cornerpreview.exe` 用同一物理脊出 4× 放大的窗角对照图（`corner-v24.png` 方角 / `corner-v25.png` 圆肩）；
  `ctrl-dev.ps1` 在 400×300 受控小窗里做 GPU / CPU 双路径截图对比；
  `build-app.ps1` 把应用编译到独立目录（不覆盖被占用的 `dist\`）。
- **v2.4 本轮**：
  - 四层雪体（接触阴影 / 基线锚定渐变 / 双层轮廓高光 + 折射内线 / 确定性闪点），近景雪花从雪堆前面飘过；
  - 分块几何缓存 + 局部坐标 + 逐帧脏块预算：窗口移动零重建，1080p `maxChunkAgeMs ≤33 ms`；
  - 显示高度低通（速度与加速度双限，单帧 ≤0.25 DIP、二阶差分 ≤0.05 DIP）；
  - 鼠标热场融化：静止 0.42 s 融穿 ~11 DIP 雪棱，20 DIP 外无融水；湿膜约 1~1.5 s 消退，带水滴；
  - 抖落物理：摩擦携带 + 整桶世界坐标重排 + 越界团块 + 悬空间隙 + 上抛；账本误差 0.00%；
    慢下沉 0 掉落，500 DIP/s 拖 0.5 s 掉雪 44%，2 DIP/帧抖动只掉 0.43%；
  - CPU 回退路径同步（并修掉旧的灰底 `memset 0xE6` 与未预乘两个 bug）；
  - 全屏 1920×1080 单屏实测 `frameAvgMs≈1.27`（v2.3 基线 0.93）、CPU≈12%、私有≈75 MB。
- **v2.5 本轮**（用户六条反馈，详见 `docs/v2.5-implementation.md`）：
  - 积雪深度滑块改百分比 0-100%（`SnowSettings.DepthPercent`，40 DIP 满量程）；`MaxDepth` 与地面 `GroundLimit` 共用该上限；
  - 落点判定比较**积雪表面**而不是窗框：`crossed || buried` 两条命中路径，插值读 `LedgeSurfaceHeight`，雪花不再穿过雪体（26905 次穿越零漏落）；
  - 窗沿两端显示曲线加 smoothstep 圆肩（`SnowLook.CornerTaper=28 DIP` + `EndEnvelope`），只作用于被其它窗口遮挡的端，物理脊不动；
  - 融化速度 0.2-3.0×（默认 1.0，90% 融穿 0.367 s）、融化范围 6-40 DIP 进设置面板，松手即生效；
  - 删除浮动控制条，设置改由托盘打开（`WM_APP+2`）；设置窗口 PMv2 + 光标所在屏工作区自适应 + `WM_DPICHANGED` 重排，跨屏不再字号/尺寸错位；单实例互斥，重复启动只弹设置；
  - 落地涌浪：`DepositHalfWidth` 按落量铺开 + 整堆释放 `HoldStagger=0.02 s` 错峰 + 显示高度限速；
    单帧单桶最大 0.065 DIP、单帧 200 DIP 区间最大 0.170 DIP，账本误差 0.00%。
- **v2.5.1**（「设 100% 也只像 10%」）：
  - 根因不是上限：`MaxDepth` 与设置链路都正常，是「每片沉积量固定」+「`add*(1-h/limit)` 指数饱和」让后半程爬行；
  - 新增 `SnowEngine.DepthRefDip=16.0`、`DepthEase=0.12`、`AccretionStride=max(1, MaxDepth/DepthRefDip)`；
    `LandOnLedge` 与地面雪花沉积各乘 `AccretionStride`，团块落地保持原质量账本；
  - `AddLedgeMass` / `AddGroundMass` 改用 `EaseFactor(h, limit)`：离上限 12% 以上全速，最后 12% 线性收口；
  - 实测（`harness\fillprobe.exe`，1920×1080、1600 DIP 窗沿、累计速度 0.2、622 片）：
    40% 30 s 15.7 / 60 s 封顶 16.0（改前 30 s 11.6、270 s 才封顶）；100% 30 s 36.1 / 60 s 封顶 40.0（改前 30 s 14.4、300 s 才 39.0）；
    地面雪堆同比例加快（40% 60 s 到 55.8/64，100% 60 s 到 159.8/160）；
  - `SimCheck.BuildAndWarm` 现在用 `NormalizeRidge` 把预热雪脊按峰值归一到 12 DIP，融化/抖落场景不再被充填速率改动牵连；
    `simcheck.exe` 仍 30 项全过、`cornerpreview.exe` 两肩全过。
- **v2.5.2**（「满了之后两侧往下落的雪太快太多、落区太固定」）：
  - 不是总量问题（满堆后落多少就得排多少），是**出口形状**：旧代码每帧硬夹两端 `h[0] > slope` 并把多余量整段切进银行，两角各两次 pass，
    满堆时每帧可推 0.4 DIP 出去，攒到 3.0 就在固定点 `left−1.5`/`right+1.5` 以固定 `vx=±60`/`vy=10` 释放 —— 等于两条等间隔雪柱；
    实测旧版满堆雪脊均值只有 35.6/40，说明排出去的一大半是把堆好的雪拆掉；
  - 改为**出口限速**：每个 pass 只从端部桶取 `CornerFeedMax=0.03` 进银行（`take = min(超出量, CornerFeedMax)`），坡度松弛仍是全速 `RelaxStepMax`；
  - 释放点从角点移到**角外一段范围**（`left−2−rand·zone` / `right+2+rand·zone`，`zone=min(0.12×宽度, 90 DIP)`），`vy 6–11`、`vx ±(4–18)`、`hold 0–0.08 s` 抖动；
    阈值 `CornerBankRelease` 3.0 → 5.0；`ReleaseClumpSide` 加带 `hold` 的重载；上限溢出释放也加抖动；
  - 实测（`harness\shedprobe.exe`，1920×1080、1200 DIP 窗沿、300 片/MP、100%）：26.5 块/s、85.2 mass/s、落点在两个点 →
    **1.3 块/s、6.4 mass/s、落点摊在 x=[108,1490]**；满堆雪脊均值 35.6 → **39.9**；账本误差 0.00%；
  - 第一版曾把「两角整体放慢松弛」当解法，结果 S2 融化坑壁 4.23（限 3.0）、P5 团块落地 1.33 s（限 1.2 s）、P6 抖动排雪 1.28%、L3 窗下地面反超开放地面四项失败，
    教训是**只给出口限速、坡度照常松弛**，否则坑壁/落地时间/地面分布全被牵连；释放点也必须留在窗体外面，否则雪会堆到窗户正下方的地面。
- **v2.5.7**（「两端滑落太吵，做成开关，默认关；改完发新版本」）：
  - 开关落在 `SnowSettings.LedgeSpill`（默认 `false`）；`RelaxLedge` 里两端角的「取料」照旧，
    但只有 `LedgeSpill` 为真才把量记进 `CornerPendingL/R` 并在 `zone` 内释放，否则计入 `RelAbsorb` 直接压实；
    释放段整体包在 `if (spill)` 内，`else` 分支把残留 pending 归零，运行中从开到关不会再有半空滴落；
  - 判据是「只改出口、不改脊形」：`harness` 外的白盒探针（`ledge-spill-probe.cs`，直接编译 `src\*.cs` 除 `Program.cs`）
    对同一条全跨距累积后的脊给出**完全一致**的高度曲线（h[0]=8.805 / hMid=15.997），开 / 关只差 `relCorner=295.63 vs 0`、
    `clumps=160 vs 0`、`relAbsorb=0 vs 300.85`，`ledgerErr=0`；
  - 设置窗口新增第 8 行「两端积雪滑落」（胶囊开关，行内 `ToggleRect`/`SwitchRect`；`DesignHeight` 666、`ToggleTop` 548、`ButtonTop` 604）；
    `Program.ApplySettings` 逐字段拷贝处补了 `settings.LedgeSpill = s.LedgeSpill;`，漏这行就是「点了没反应」的经典坑；
  - 顺手修了设置窗在 150%/200% 屏上**字号被二次放大**（`GraphicsUnit.Point` + `Graphics.FromImage` 报显示器 DPI）
    导致标签压住滑轨：四套字体改 `GraphicsUnit.Pixel`，字号按 `pt×96/72` 换算再乘 `scale`，100% 屏外观不变；
  - 验收：`SNOW_DEBUG=1` 启动日志 `ledgeSpill=False`、`caps ... corner=0.0 spill=0`，`absorb` 随进料增长说明雪被静默压实；
    设置里点开关 -> `applied ... ledgeSpill=True` 且 `caps ... spill=1`、数秒后 `corner=25.1/40.1` 出现零星释放；再点回关 -> `spill=0`。
    注意仓库外的自动化点击坐标会被 DPI 虚拟化：非 DPI 感知进程要把坐标除以缩放（得到 200,568），感知进程直接送物理坐标（400,1136）。

## 6. 待办（按优先级）

1. **全屏主观验收 v2.5.2**（需要用户同意，见第 9 节）：跑 `dist\下雪特效.exe`（不带 `SNOW_TEST_SMALL`）：
   积雪深度推到 100% 看**半分钟内是否到 36 DIP、一分钟封顶 40 DIP**、空中雪落到窗沿雪面是否堆高、窗角两端是否圆肩、
   融化速度/范围滑块推到底是否够快、托盘图标能否打开设置且换屏后字号不变、
   拖动窗口让雪团落到底部时是否还会顶出一根雪柱、
   **满堆后两端是否只剩零星滑落（不再是两个固定水龙头）——这一项需要实机看，量化侧 `shedprobe` 已给出 1.3 块/s**。
2. **按观感微调满堆溢出口**（v2.5.2 留下的旋钮，全是一行常量，改完必须重跑 `shedprobe` + `simcheck`）：
   - 还嫌多：`SnowEngine.CornerFeedMax` 0.03 → 0.02 / 0.015；
   - 想更碎：`CornerBankRelease` 5.0 → 6.0 / 8.0；
   - 想摊更开：`zone` 上限 90 → 140 DIP（`RelaxLedge` 内）；
   - 判据：100% 深度满堆后团块 1–3 块/s、排出 5–10 mass/s、账本误差 0.00%、`simcheck` 30 项全过。
3. ~~**合并到 master**~~ 已完成（2026-12-10，`master` = `2ec1014`，已推送；成品改走 Release，仓库不再放 exe）。后续直接 `git push origin master`，GitHub 不通时加 `-c http.proxy=http://127.0.0.1:27827`（本机 Clash mixed 端口）。
4. **性能与观感微调**（可选）：
   - 三层 rim 描边约占 0.3 ms；如果全屏 `frameAvgMs` 超预算，可用 `SNOW_NORIM=1` 对比后减一层或只给雪棱画光晕；
   - 主屏 1536×960@200% 尚未实测，按分块预算与 1080p 同级；
   - 宽屏大面积融化时湿膜受 64 桶/帧上限约束，可提高上限或按块合并。
5. 可选：把 `shedprobe` 的判据（团块数/mass/s 上界）固化成 `simcheck` 第 31–33 项，防止以后改拓扑又退化成水龙头。
6. 可选：安装包/开机自启脚本（当前只有便携 exe）。

## 7. 已知坑与证据（务必看）

| 现象 | 根因 | 处理 |
| --- | --- | --- |
| 整个桌面鼠标点击失效 | 只靠 `HTTRANSPARENT`，跨进程不生效 | 叠层必须带 `WS_EX_LAYERED`（现已是） |
| 设置窗口/其他窗口点不动 | 同上 | 同上 |
| 积雪雪面是一条直线、鼠标清雪“无效” | 积雪填充起点用了雪面最高点，把起伏和缺口都盖住 | 改为从最低点开始填充（已修） |
| 窗口积雪完全不生效 | `SnowLedge.Heights` 从未分配（`Reset` 没被调用） | 叠层同步窗沿时 `EnsureBuckets` 分配（已修，v2.2 已换成 `LedgeManager`） |
| 内存 2 分钟从 70 涨到 84 MB | 每帧新建 D2D 路径几何体 | 几何体缓存 + 阈值重建（已修） |
| **帧耗时偶发 33/76 ms** | **`PathGeometry` 不能原地 refill**，第二次 `Open()` 直接抛 `SharpDXException`；旧代码每帧重建几百段贝塞尔 | 只能「缓存 + 阈值/限频重建 + 及时 Dispose」；实测第二次 `Open()` 必抛，别再尝试原地复用 |
| 雪花只会直上直下 | 原版 `index.html` 定义了 `swing/swingSpeed/swingAmp` 却从未使用 | v2.2 用 `SwayPhase/SwayAmp` 实现有界摆动 + 环境风 |
| 窗沿积雪是一条平白杠 | 高度数组直接累加并被 `Math.Min(v, 9)` 硬顶 | v2.2 改成休止角松弛堆积（`LedgeSlope = 0.75`） |
| 跨屏不同 DPI 的窗口互相冲掉积雪 | `Heights` 挂在全局共享的 `SnowLedge` 对象上 | v2.2 改成每个叠层各自持有（`LedgeManager`） |
| 被遮挡的窗口顶边也在积雪/绘制 | 没算 z 序遮挡 | v2.2 用 `VisibleSpans`（区间减法）只画看得见的段 |
| 改设置时满屏雪突然跳位 | `ApplySettings` 每次都 `InitFlakes()` 重生成全部雪花 | v2.2 改成数量变了才重建，否则只改半径 |
| 「积雪高度」滑杆无效 | 该值从未参与物理计算（原版同样是死参数） | v2.2 改名「积雪深度」并接回物理 |
| 深度滑杆设 100% 却像 10%（v2.5.1 前） | 每片雪花沉积量固定 + `add*(1-h/limit)` 指数饱和：临近上限速率趋零，40 DIP 要在默认片量下堆 4 分钟 | v2.5.1 加 `AccretionStride` 并换成 `EaseFactor`（全速到 88% 再 12% 收口）；调这个曲线前先跑 `harness\fillprobe.exe` |
| 积雪满了之后两侧像两个水龙头往下倒（v2.5.2 前） | 两端硬夹每帧把整段多余量切进银行，两角各两次 pass（最多 0.4 DIP/帧），攒到 3.0 就在固定点以固定速度释放；顺带把雪脊自身铲矮（满堆均值仅 35.6/40） | v2.5.2：端部只放行 `CornerFeedMax=0.03`/pass，释放点摊到角外 `min(0.12×宽度,90 DIP)` 并加抖动；调这个口子前先跑 `harness\shedprobe.exe`（含 `git stash` 取基线） |
| 雪花/雪棱“看不见” | 白色 0.9 叠加在浅色窗口上 | 不是 bug；验证请用深色背景 |
| **整屏被一大片白糊住（用户报“上面一大片空白”）** | **`SharpDX` 的 `RawRectangleF` 构造函数是 `(left, top, right, bottom)`，不是 `(x, y, w, h)`**；`DrawFlakes` 传了 `(f.X-r, f.Y-r, r*2, r*2)`，于是每片雪花都被画成从 `(f.X-r, f.Y-r)` 到 `(2r, 2r)` 的大矩形，互相重叠成整片白 | 改成 `(f.X-r, f.Y-r, f.X+r, f.Y+r)`（`GpuOverlayWindow.DrawFlakes/DrawParticles`）；`RawRectangleF` 没有 `Width/Height` 属性，编译期不会报错，只能靠反射或实测发现 |
| 雪花边缘发白发灰、有硬边 | 精灵图按 `AlphaMode.Premultiplied` 创建，却写入了未预乘的 RGB | 生成像素时 RGB 也要乘 alpha（`CreateFlakeSprite`） |
| 大屏上雪很稀（每屏只有零星几点） | 雪花数量是绝对值（默认 100），撒在 1536×960 DIP 上密度只有小窗的 1/30 | v2.2 改成**按面积缩放**：设置项读作「每百万平方 DIP 的片数」，实际片数 = `Quantity × 面积 / 1e6`（下限 80，上限 `MaxFlakes`） |
| 托盘图标没有 | 受限会话里 `Shell_NotifyIcon` 返回 False（Access Denied） | 自动显示右下角控制条（预期行为） |
| **v2.4 雪体整块发白、没有渐变** | CPU 路径按行往下走时深度分数用错了符号（`pos += lutStep` 应为 `pos -= lutStep`），整列都停在最厚的一档 | 已修 `SnowRenderer.FillColumns`；同一 bug 会让 GPU/CPU 观感差 ~20% |
| **v2.4 窗口抖动 1 s 掉 18% 雪** | 世界坐标重排如果每帧做分数插值，会反复重采样、把雪“磨”掉 | 改为整桶平移 + 亚桶余量累计（`LedgeView.ShiftAccum`），抖动降到 0.4%，拖拽时越界质量仍以团块释放 |
| **v2.4 窗角像漏水一样一直滴雪团** | 每次 `LedgeDeposit` 都会调 `RelaxLedge`，角部溢雪每帧释放 → 实测 100+ 团块/s | 角部改为累计到 3.0 再作为一个团块释放（`CornerPendingL/R`） |
| **v2.4 融坑挖不深、中心 90% 融化 >1 s** | 松弛每帧把最多 0.4 DIP 回填进坑，融化速率不够就永远追不上 | 加 `RelaxStepMax=0.2` 限速 + `MeltRate` 提高；融坑只对湿区局部松弛 |
| **v2.4 `maxChunkAgeMs=9999`** | 该统计字段跨帧累加、从不清零，把第一帧的“未建块”一直带在日志里 | `Render()` 每帧开头清零；真实 max chunk age 33 ms |
| `git push` 连接被重置 | 本机直连 GitHub 不通 | 用本机 Clash 代理：先探测 `127.0.0.1` 上的 mixed-port（本次为 27827/27828），`git -c http.proxy=http://127.0.0.1:<port> push`；或用 GitHub API |

## 8. 验收清单（每轮改动后跑一遍）

1. `build.ps1` 无错误无警告；
2. 启动日志（`SNOW_DEBUG=1`）每块屏都有 `gpu overlay ... exstyle=0x082800A8`；
3. 私有内存 ~75 MB 且 2 分钟内不持续增长；CPU 单核 12–20%；
4. 鼠标点击其他窗口正常（穿透），设置窗口可开、可应用；
5. 深色背景上可见雪花与光晕；
6. `SNOW_DEBUG` 日志中 `caps ledges` 行：普通窗口 `withSnow>0`，最大化窗口不计入；
   同一行的 `maxChunkAgeMs ≤50`、`error`（团块账本）≤2%；
7. 拖动普通窗口后雪散落、随后在新位置继续堆积；
8. **headless 量化验收**（无需窗口，先在任务目录跑；任务目录在公司机上是 `D:\AgentWorkspaces\snow-fx-optimize-20261209\harness`，
   在家用同步目录上是 `D:\1801834\123同步文件夹\works\snow-fx-optimize-20261209\harness`，两者等价）：
   ```powershell
   cd <任务目录>\harness
   powershell -ExecutionPolicy Bypass -File .\build-simcheck.ps1
   powershell -ExecutionPolicy Bypass -File .\build-corner.ps1
   powershell -ExecutionPolicy Bypass -File .\build-shedprobe.ps1
   .\simcheck.exe            # 期望 ALL CHECKS PASSED（30 项）
   .\cornerpreview.exe .     # 期望 CORNER CHECKS PASSED
   .\shedprobe.exe 100 120   # 满堆后应 ≈1.3 块/s、≈6.4 mass/s、落点摊在角外
   ```
   注意：这些探针是**编译期内联** `src\SnowEngine.cs` 的，改完引擎必须重新 build，否则测的是旧逻辑。
9. **离线复现**（不需要占用桌面）：
   ```powershell
   powershell -ExecutionPolicy Bypass -File D:\AgentWorkspaces\snow-fx-optimize-20261209\harness\build-preview.ps1
   & D:\AgentWorkspaces\snow-fx-optimize-20261209\harness\preview.exe <outDir> 1200 default
   & D:\AgentWorkspaces\snow-fx-optimize-20261209\harness\preview.exe <outDir> 720 melt
   ```
   看 PNG：雪棱应是“亮边 + 下方渐变透明”的雪堆；melt 后光标位置应出现融坑与蓝色湿痕；
   `PREVIEW_GRAY=1` 可把背景换成中性灰，方便判断透明度。
10. **受控小窗实机**（400×300，约 10 s）：
    ```powershell
    powershell -ExecutionPolicy Bypass -File D:\AgentWorkspaces\snow-fx-optimize-20261209\harness\ctrl-dev.ps1 -Seconds 10 -Seed 12345
    ```
    `SNOW_TEST_RENDERER=cpu` 再跑一次，对比同种子下 GPU / CPU 的截图；两者在同一列上的像素应基本一致。

## 9. 对用户环境的约束（第一原则）

- **尽量不干扰用户日常使用**：不要在其桌面启动全屏/置顶测试程序，除非用户明确同意；
- 优先用 `SNOW_TEST_SMALL=1` 小窗验证；需要全屏验证时先征求同意并立即关闭；
- 任何会拦截鼠标的改动都视为严重回归（历史上曾导致用户无法操作电脑）；
- 不要动用户的窗口/文件；测试进程结束后清理干净（`Get-Process` 检查无残留）。

## 10. 给接管 AI 的建议开场（可直接复制）

```
项目：https://github.com/zhao-heng-sheng/snow（Windows 下雪特效，已从 Electron 重写为原生 GPU 版，C# + D3D11/D2D）
当前分支：master（= 2ec1014，v2.5.5；README 已按原生实现重写；成品走 Release，在线效果页走 Pages）
先读仓库根目录 HANDOFF.md，再读 docs/handover-v2.5.2.md（专门写给你的变更交接），
细节看 docs/v2.5-implementation.md 第 9–12 节（v2.5.1 深度滑杆 / v2.5.2 满堆溢出口 / v2.5.4 圆角与管理员版 / v2.5.5 默认值与融化热区）：
1) git checkout master && powershell -ExecutionPolicy Bypass -File .\build.ps1
2) 在任务目录 harness 里跑 simcheck.exe（30 项必须全过）、cornerpreview.exe、shedprobe.exe 100 120（满堆 ≈1.3 块/s）
3) 下一步是全屏主观验收（先征得用户同意），重点看深度 100% 满堆后两端是否只剩零星滑落
4) 需要微调时只动 SnowEngine.CornerFeedMax / CornerBankRelease / zone 三个旋钮，改完必须重跑上面三项；
   不要为了「少掉雪」去放慢坡度松弛（会让 S2/P5/P6/L3 四项失败），释放点也必须留在窗体外面
5) 推送：git push origin master；GitHub 直连不通时加 -c http.proxy=http://127.0.0.1:27827（本机 Clash mixed 端口）
约束：不要打扰用户桌面，全屏测试先征得同意；验证优先用 SNOW_TEST_SMALL=1 小窗；探针编译期内联引擎源码，改引擎必须重建探针。
```

## 11. v2.5.8：三屏卡顿的定位与修法（2026-12-11）

用户报「多屏时每隔几秒卡一下」。结论与证据：

1. **卡顿不在模拟里**。给 `SNOW_DEBUG=1` 加了 `spike`（单帧 >15 ms 时逐屏打印 sim / render / endDraw / present）和 `hitch`（帧间 >40 ms 打印 `gap`、GC 次数、堆大小）。一次 90 秒采样里 19 次 spike、57 个 overlay 帧的分阶段合计是 `sim=63 ms, render=703 ms, endDraw=513 ms, present=205 ms` —— 时间全在 D2D 刷新与 DXGI 提交，模拟只有 63 ms。
2. **每帧提交三块屏是根因**。`Present(0)` 一帧往 DWM 递三张 3072×1920 / 1920×1080 的合成面，Intel Iris Xe 顶不住，DXGI 队列满了就阻塞我们的线程，表现就是一串 40–400 ms 的停顿；三块屏同时同步提交更糟。
3. **对照数据（单实例、各 60–90 秒）**：只画 40×40 小方块 → 0 次 hitch；`SNOW_NOTHROTTLE=1`（关隔帧）→ 40 次 hitch、最差 1297 ms；`SNOW_VSYNC=1`（Present 间隔 1）→ 188–202 次 hitch、最差 759–927 ms。异步提交 + 次屏隔帧 + 过载降帧 → 三轮 90 秒全 0 次 hitch、0–2 次 spike、CPU ≈ 8%。
4. **改了什么**：
   - `GpuOverlayWindow.Render()`：次屏按 `StaggerIndex` 相位隔帧提交（每帧最多两块屏）；`costEma = endDraw + present` 的滑动均值 >6 ms 时该屏降到 30 fps（<3 ms 恢复），整体由 `SNOW_NOTHROTTLE=1` 关闭。
   - `Program.cs`：600 帧那条 `GC.Collect(2, ...)` 改成只在堆 >64 MB 时才做（原来每 10 秒无条件 gen2，而且它在帧耗时统计之后执行，所以旧日志完全看不到这段停顿）。
   - `Program.cs` 建 overlay 时判断主屏（`bounds` 跨 0,0）并分配 `StaggerIndex`，日志新增 `presSkip=`。
   - 保留 `SNOW_VSYNC=1` 作为排查开关，**默认必须异步**。
5. **验收方式**（任务目录 `D:\AgentWorkspaces\snow-fx-optimize-20261209`）：`one.ps1 -Seconds 90 -Label xx [-EnvPairs 'SNOW_NOTHROTTLE=1']` 跑单实例，输出 `hitches` / `worstGap` / `frameSpikes` / CPU；`diagperf\dwmprobe\DwmProbe.exe`（DwmFlush 探针）用来看合成器有没有 stall。判定标准：90 秒 0 次 hitch、worstGap=0、CPU ≤10%。
6. **注意事项**：`下雪特效.exe` 带管理员清单，中权限 shell 杀不掉，测量一律用 `下雪特效-普通权限.exe`；用户自己可能已经开着提权实例，占着单实例互斥量，新实例会走 `second instance` 直接退出，测出来的 `cpu=exited` 就是这个原因。

---

# 2026-12-16 · 雪夜童话复刻与三屏性能收尾

## 这一版是什么

在原 SnowEffect v2.5.8 上增加独立可开关的节日层，入口是托盘「设置」→「雪夜童话」。原物理雪引擎、窗沿/任务栏积雪、鼠标热场与旧设置都保留；总开关关闭时 `WindBias=0` 且允许窗雪/底雪，走默认旧链路。节日模式包含 18 个场景开关、树木/灯串/铲雪车三组主题、7 个节奏滑杆、6 类伙伴（每类 0–3 只）、离线八音盒、极光/烟花/流星及闲置屏保「雪夜木屋 · 晚安」。公开版用户向说明、资产校验值与实测结果见 `docs/release-v2.6.0.md`；本机验收截图保留在任务归档，不提交含桌面背景的实拍到公开仓库。

## 源文件地图

- `FestiveModels.cs`：树、挂灯、礼物、伙伴、雪球、雪人、特效与状态模型。
- `FestiveSettings.cs`：全部设置默认值、规范化、读取与保存。`festive.ini` 默认在 `%APPDATA%\SnowEffect`；`SNOW_CONFIG_DIR` 可重定向到独立验收目录。读取失败显式写日志；`Save` 用 `Directory.CreateDirectory` 创建目录后落盘，不能假定 AppData 子目录已存在（曾因此无法保存）。
- `FestiveWorld.cs`：节日模拟。整合原 `SnowEngine` 的运行时接口（风偏、是否允许窗雪/底雪）、伙伴及交互状态、闲置检测。`CabinScreenSaverActive` 由 `Enabled && (ForceCabinPreview || 等待秒数>0且空闲达标)` 决定。
- `FestiveWindow.cs`：Direct2D/GDI 自绘控制台，卡片命中、主题循环、滑杆拖动、人数加减、默认恢复、即时回调与滚动。
- `FestiveAudio.cs`：离线音乐与音效播放器，默认 `MusicEnabled=false`。曲目与许可见 `assets/music/曲目来源.txt`；两段原创提示音由 `tools/make_chimes.py` 生成，`build.ps1` 把素材复制到 `dist`。
- `FestiveRenderer*.cs`：全部分层绘制。`Characters` 负责树/伙伴/礼物等，`Scenes` 负责铲雪车、雪橇、足迹/雪球等，`Sky` 负责极光/烟花/流星/彩灯/音频可视化/屏保标题，`Cabin` 负责屏保静态与动态分层。
- `GpuOverlayWindow.cs`：每个显示器一个节日世界/渲染器；修改只在节日分支和可回退的引擎开关，旧 Snow 的渲染主体保留。
- `Program.cs`：加载/应用/保存节日设置，初始化音频，三屏传参；托盘设置入口仍保留。

## 性能教训：贵在重复提交，不在雪粒计算

1. 早先三屏完整节日版约 1.22 个逻辑核、119 MB。增加离屏整层缓存后最初仍有约 0.6 核，不能把“缓存了整屏”当成已经优化完成。
2. 分类计数表明主要开销来自每帧重复的 D2D 路径/文字/渐变与灯串、伙伴、树的提交；单次 CPU 采样中模拟耗时很低。**先测再改**，不要盲改雪粒子物理，也不要靠盲目限制帧率掩盖问题。
3. 普通场景最终措施：静态树形几何一次性构造并预烘焙为 D2D 兼容位图，减少每帧矢量；节日整层按主/副屏节流复用离屏位图，之后和旧雪层合成。主屏默认每 2 次调用刷新、副屏每 4 次（`SNOW_FESTIVE_MAIN_EVERY` / `SNOW_FESTIVE_SECONDARY_EVERY` 可诊断覆盖，旧副屏节流还在，日志的 `renders` 是 `Render()` 调用次数，不等于每次重绘节日层）。不要仅凭 FPS 一条指标断定每块屏都以 60 Hz 重画。
4. 屏保最终措施：`PrepareCabinResources()` 只在进入屏保/尺寸变化时把渐变、木屋、月亮、雪松、雪坡等烘焙到 `cabinStaticLayer`；每帧 `DrawCabinLive` 先绘制静态层再叠加少量动态，`DrawCabinScreenSaver` 组织最终画面。静态层与标题位图必须在 `Dispose` 释放。
5. 多目标 D2D 切换顺序很关键：`GpuOverlayWindow.Render` 在**本帧尚未 BeginDraw 活动目标前**切到节日离屏位图，烘焙后 `EndDraw`，再切回桌面交换链目标。节日缓存与背景层都使用预乘 alpha；若改缓存格式或生命周期，必须重新实拍核对透明合成与 Dispose 顺序。

## 最终实测（普通权限、三屏同时）

- 最终普通节日模式：60 fps 主循环，`fps=60.0 loopMs=16.66`；单次 39 秒采样 CPU 17.16 秒 = 0.427 核，WS 129.8 MB；最终仅清警告/修正日志字段后重建再跑 12 秒，CPU 5.406 秒（0.450 核），WS 127.9 MB，预热后 60 fps。
- 最终屏保缓存路径（强制预览入口，同正常闲置后的渲染分支）：15 秒 CPU 差折算 0.173 核，59.5–60.0 fps；50 秒累计 CPU 10.33 秒，WS 146.3 MB、私有约 133.8 MB。屏保多付约 16 MB 常驻内存换大幅 CPU 下降；默认仅手动模式不会先建该静态层。
- 旧 Snow-only 对照约 0.25 核 / 81 MB；这些是同一台机器的单次样本，后台负载不同勿宣传为跨设备保证。优化收益以最终普通模式相对初版节日模式的约 0.43–0.45 核为准。
- 性能主日志 `SNOW_PERF=1` 的 `total` 采样早期约 7.41 ms，最终约 5.56 ms；`SNOW_STATS=1` 每 300 帧记录 fps/loopMs/各 overlay renders 等。`frameLastMs` 是写完时最近一帧的样本，**不是平均帧耗时**（曾误标为 `frameAvgMs`，已改）。

## 复现、调试开关与验收陷阱

```powershell
# Win10 自带 Windows PowerShell 5 需 Bypass；最终零错误零警告
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1

# 独立配置 + 状态输出 + 自动打开控制台
$env:SNOW_CONFIG_DIR = (Join-Path $PWD '验收临时配置')
$env:SNOW_STATS = '1'; $env:SNOW_PERF = '1'; $env:SNOW_OPEN_FESTIVE = '1'
.\dist\下雪特效-普通权限.exe

# 仅核验屏保：强制进入条件，不改渲染路径；人工看屏时不要长期留着
$env:SNOW_CABIN_PREVIEW = '1'
```

- `SNOW_FESTIVE=0` 强制关闭节日层，用于回归旧功能；日常用控制台总开关即可。
- 自动验收时系统可能持续收到工具/用户输入，所以自然闲置倒计时反复归零。最终屏保用 `SNOW_CABIN_PREVIEW=1` 实拍并测性能；默认 `ScreensaverIdleSeconds=0` 不会自动触发，正式使用按需要设置等待秒数。
- DirectComposition 叠加层在最小化/非活动或普通 GDI `CopyFromScreen` 下可能截到黑图/缺层；这不是程序黑屏。最终证据用桌面实拍工具在真实解锁桌面上获取，另以运行日志/CPU 增量交叉核验，别把中间的黑截图当最终结果。
- 环境日志的 `tray add failed ... err=5` 是自动化会话通知区权限，不是崩溃；控制台可用 `SNOW_OPEN_FESTIVE=1` 验证，正常交互桌面可从托盘进入。管理员版仅多清单/输出差异，自动化普通权限实跑；需要验证高权限窗口时再以管理员运行。
- **交付前必须确保旧临时探针、备份和实验配置没有混回 `src`/`dist`。** 本次已清除树探针、快速生长测试开关、probe-backup 与中间黑图；仅保留 `SNOW_CABIN_PREVIEW` 这种默认关闭且不改变实际渲染逻辑的验收入口。正式发布前如需极简，可把该入口也编译条件化，但当前行为由默认环境关闭，无运行时影响。
