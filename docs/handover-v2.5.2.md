# 变更交接：v2.5.1 + v2.5.2（2026-12-09 晚）

> 对象：明天接手的人 / 另一个 AI。读完这份 + 仓库 `HANDOFF.md` 就能直接继续。
> 分支：`feature/fx-v24`；本文件对应的提交：`62ba78a`（v2.5.1）、`d045b00`（v2.5.2），均已 push。

## 0. 一句话状态

两轮用户反馈都已实现、量化验收、提交、构建，**唯一没做的是全屏主观验收**。代码可用，参数还有可调空间（第 6 节）。

## 1. 用户这两轮到底说了什么

1. （v2.5.1，上一轮已交付）「积雪高度我设成 100%，好像也是到 10% 左右就不往上加高度了」；
2. （v2.5.2，本轮）「窗口积雪满了之后，两侧往下落的雪太快太多，落区太固定了，减少一些」。

## 2. v2.5.1：把深度滑杆真正堆起来（提交 `62ba78a`）

**根因**：不是上限。`MaxDepth = 40 × DepthPercent/100` 与设置链路都正常，问题在

- 每片雪花的沉积量固定，不随深度滑杆变化；
- `AddLedgeMass` / `AddGroundMass` 用 `add × (1 − h/limit)` 的指数饱和，临近上限速率趋零，看起来像「卡在 10%」。

**改动**（`src/SnowEngine.cs`）

| 位置 | 内容 |
| --- | --- |
| `SnowEngine.cs:320` | `AccretionStride = max(1, MaxDepth / DepthRefDip)`，`DepthRefDip = 16.0` |
| `SnowEngine.cs:692` | `EaseFactor(h, limit)`：离上限 >12% 全速，最后 12% 线性收口（`DepthEase = 0.12`） |
| `SnowEngine.cs:682` / `:1593` | 窗沿与地面沉积改用 `EaseFactor` |
| `SnowEngine.cs:1773` / `:1400` | 雪花落窗沿 / 落地面的沉积量各乘 `AccretionStride` |

团块（抖落雪块）落地仍按原质量入账，质量账本 `P1` 不受影响。

**实测**（`harness\fillprobe.exe`，1920×1080、1600 DIP 窗沿、`AccumulationSpeed=0.2`、622 片）：100% 从「30 s 14.4 → 300 s 才 39.0」变成「30 s 36.1 → 60 s 封顶 40.0」；40% 从「270 s 才封顶」变成「60 s 封顶 16.0」。

## 3. v2.5.2：满堆后两角的水龙头（提交 `d045b00`）

**根因**：不是排出总量——质量守恒决定满堆后落多少就得排多少，能改的是**出口形状**。

- `RelaxLedge` 每帧对两端硬夹：`h[0] > 0.75` 就把整段超出量切进 `CornerPendingL/R`，两角各两次 pass，满堆时每帧最多推 0.4 DIP；
- 攒到 3.0 就在写死的 `left−1.5` / `right+1.5`、用写死的 `vx=±60, vy=10` 整块释放 → 0.125 s 一块，两条等间隔雪柱；
- 更糟的是硬夹每帧都在把雪往外铲，满堆时雪脊均值只有 **35.6/40**：排出去的一大半是把堆好的雪拆掉。

**改动**（`src/SnowEngine.cs`）

| 位置 | 内容 |
| --- | --- |
| `:237` | 新增 `CornerFeedMax = 0.03`（每个松弛 pass 端部最多放行多少质量） |
| `:240` | `CornerBankRelease` 3.0 → **5.0** |
| `:746` / `:752` | 硬夹改限速：`take = min(超出量, CornerFeedMax)`，不再整段切走 |
| `:761` | `zone = min(0.12 × 窗宽, 90 DIP)`：释放点摊到角外这一段 |
| `:763` / `:776` | 释放改为 `left−2−rand·zone` / `right+2+rand·zone`，`vx ±(4–18)`、`vy 6–11`、`hold 0–0.08 s` 抖动 |
| `:1059` | `ReleaseClumpSide` 新增带 `hold` 的重载（`:1050` 的 6 参版本转调它） |
| `:797` 附近 | 上限溢出（`h[i] > MaxDepth`）释放同样加位置/速度抖动 |

**实测**（`harness\shedprobe.exe`，1920×1080、1200 DIP 窗沿、300 片/MP、100%，满堆后 20 s 窗口）

| 指标 | v2.5.1 | v2.5.2 |
| --- | --- | --- |
| 团块数 | 26.5 块/s | 1.3 块/s |
| 排出质量 | 85.2 mass/s | 6.4 mass/s |
| 落点 | x=[198,1403] 两个点 | x=[108,1490] 一整段 |
| 落在角点 ±4 DIP | 100% | ~5% |
| 满堆雪脊均值 | 35.6 | 39.9（上限 40） |
| 质量账本误差 | 0.00% | 0.00% |

40%：1.2 块/s、6.0 mass/s、雪脊均值 15.8/16。

**踩过的坑（重要）**：第一版用「把两角松弛整体放慢」实现，`simcheck` 立刻挂了四项——
`S2` 融化坑壁 4.23（限 3.0）、`P5` 团块落地 1.33 s（限 1.2 s）、`P6` 抖动排雪 1.28%、`L3` 窗下地面反超开放地面。
结论：**只给出口限速、坡度松弛照常全速**；释放点必须留在窗体外面，否则雪会堆到窗户正下方的地面（`L3`）。

## 4. 复验命令（改任何参数前后都跑这一组）

```powershell
cd D:\1801834\123同步文件夹\works\snow-fx-optimize-20261209\harness
powershell -ExecutionPolicy Bypass -File .\build-simcheck.ps1     # 30 项量化验收
powershell -ExecutionPolicy Bypass -File .\build-corner.ps1        # 窗角两肩
powershell -ExecutionPolicy Bypass -File .\build-shedprobe.ps1     # 满堆溢出口
powershell -ExecutionPolicy Bypass -File .\build-fillprobe.ps1     # 充填速率（无脚本时按 README 第 9 节的 csc 命令）

.\simcheck.exe            # 期望 ALL CHECKS PASSED（30 项）
.\cornerpreview.exe .     # 期望 CORNER CHECKS PASSED
.\shedprobe.exe 100 120   # 期望满堆后 ≈1.3 块/s、≈6.4 mass/s、落点摊开
.\shedprobe.exe 40 120
.\fillprobe.exe           # 期望 100% 60 s 封顶 40.0

cd D:\local-work\snow_repo
powershell -ExecutionPolicy Bypass -File .\build.ps1   # -> dist\下雪特效.exe
```

取基线（要和 v2.5.1 比数时）：`git stash push -- src/SnowEngine.cs` → 重建探针 → 跑 → `git stash pop`（别忘重建，探针是静态链接引擎源码的）。

## 5. 已知环境细节（省得重新踩）

- C# 编译用 `harness\common.ps1` 里的 `Get-SnowCsc`；直接用系统 `csc.exe` 加 `/langversion:latest` 会报 `CS1617`（只认到 ISO-5）。
- `SnowSettings` / `SnowLook` 都在 `src\SnowProfile.cs` 里，没有 `SnowSettings.cs`。
- 探针是**编译期内联**引擎源码，改完 `SnowEngine.cs` 必须重新 build 探针，否则跑的是旧逻辑。
- 工作区 `works\snow-fx-optimize-20261209` 是 123 云同步目录，产物写进去就是同步；`AGENTS.md` 里提到的 `D:\AgentWorkspaces\_bin\sync-works.ps1` 在本机不存在，别去找。

## 6. 明天可以接着做的（按价值排序）

1. **全屏主观验收**（必须先做）：`dist\下雪特效.exe`，深度 100% 等满堆 → 看两端是否变成零星滑落；再拖窗、抖窗、鼠标融化各看一遍。
2. **按观感调参**（都是一行常量，改完跑 `shedprobe` 对齐）：
   - 还嫌多：`CornerFeedMax` 0.03 → 0.02 / 0.015；
   - 想更碎：`CornerBankRelease` 5.0 → 6.0 / 8.0；
   - 想摊更开：`zone` 上限 90 → 140 DIP（`SnowEngine.cs:761`）；
   - 嫌稀：`CornerFeedMax` 提到 0.04。
   判据：满堆后 100% 深度下团块数落在 1–3 块/s、排出质量 5–10 mass/s、账本误差 0.00%、`simcheck` 30 项全过。
3. **合并 master**（验收通过后）：`git checkout master && git merge --ff-only feature/fx-v24 && powershell -File .\build.ps1 && git push`。
4. 可选：把 `shedprobe` 的判据（块数/mass/s 上限）固化成 `simcheck` 的第 31–33 项，避免以后改拓扑又退化成水龙头。

## 7. 给接管 AI 的复制提示词

```text
接手 D:\local-work\snow_repo 的 feature/fx-v24 分支（Windows 原生下雪特效，C# + D3D11/D2D）。
先读仓库 HANDOFF.md 和 docs/handover-v2.5.2.md，再看 docs/v2.5-implementation.md 第 9、10 节。
当前版本 v2.5.2（提交 d045b00，已 push），量化验收在
D:\1801834\123同步文件夹\works\snow-fx-optimize-20261209\harness（simcheck / cornerpreview / shedprobe / fillprobe）。
下一步是全屏主观验收，然后按用户观感微调 SnowEngine.cs 里的 CornerFeedMax / CornerBankRelease / zone；
任何参数改动都要重跑 simcheck（30 项必须全过）与 shedprobe（满堆 1–3 块/s）。
注意：探针编译期内联引擎源码，改完引擎必须重建探针；不要为了「少掉雪」去动坡度松弛，只限出口。
```
