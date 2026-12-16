# SnowEffect v2.6.0 · 雪夜童话

- 发布日期：2026-12-16
- 发行性质：正式版（非草稿、非预发布）
- 基于：原生 SnowEffect v2.5.8（Windows / .NET Framework 4.x / Direct3D 11 + Direct2D + DirectComposition）

## 下载与校验

推荐下载完整便携包：解压即用，包含两版程序、五首离线八音盒曲目、两段原创音效、署名文件与使用说明。只需原 Snow 或节日视觉时可单独下载任一 exe；离线曲目不内嵌到单 exe。

| 资产 | 内容 | 字节数 | SHA-256 |
| --- | --- | ---: | --- |
| [`SnowEffect-v2.6.0-portable.zip`](https://github.com/zhao-heng-sheng/snow/releases/download/v2.6.0/SnowEffect-v2.6.0-portable.zip) | **推荐** · 完整离线便携包 | 29,939,610 | `0218be37a92e8c552346a9de8dd19283c092039c0dc9830d6a787d4c305edefc` |
| [`SnowEffect-v2.6.0.exe`](https://github.com/zhao-heng-sheng/snow/releases/download/v2.6.0/SnowEffect-v2.6.0.exe) | 管理员版（requireAdministrator） | 1,827,328 | `0a4a75755782d2bf912ba265dd132b83acdb6a9f89d6e1bec548e24a2e69c37c` |
| [`SnowEffect-v2.6.0-noelevation.exe`](https://github.com/zhao-heng-sheng/snow/releases/download/v2.6.0/SnowEffect-v2.6.0-noelevation.exe) | 普通权限版（asInvoker），日常推荐 | 1,827,328 | `df2d7a71a3e62280c44f39d2e1f47e4a68b0dc53808be74b954eefb38d4f1aba` |

完整包内部文件名：`SnowEffect-v2.6.0.exe`、`SnowEffect-v2.6.0-noelevation.exe`、`music/`、`chimes/`、`使用说明.txt`。解压后直接运行任一 exe；请保留 `music`、`chimes` 与 exe 同级，以便加载曲目与音效。未做代码签名，Windows SmartScreen 可能提示，选择「更多信息 → 仍要运行」。管理员版可盖住任务管理器等高权限窗口，普通权限版不弹 UAC。

## 这一版带来什么

### 雪夜童话控制台

- 托盘雪花图标右键 →「设置」→「雪夜童话」。面板改动即时生效并自动保存到 `%APPDATA%\SnowEffect\festive.ini`；提供「恢复默认」与「完成，去玩雪」。
- 顶部总开关可整体关闭节日层，旧 Snow 雪效与参数保持不变；也可用 `SNOW_FESTIVE=0` 临时禁用节日层。
- **18 个场景开关**：窗顶积雪、任务栏积雪、滚雪球玩法、礼物与惊喜、雪地小脚印、圣诞伙伴、圣诞树、顶部彩灯串、铲雪车、雪满自动出车、驯鹿雪橇、圣诞老人同行、银铃音效、圣诞八音盒、随机播放、极光天幕、雪夜烟花、流星许愿。
- **3 组主题**：圣诞树布置（两侧双树 / 底部成排 / 两侧加云杉列）、彩灯配色（经典 / 暖光 / 冰晶 / 糖果）、铲雪车涂装（经典黄 / 圣诞红 / 姜饼糖 / 冰晶雪）。
- **7 个节奏滑杆**：风向（左风 ↔ 无风 ↔ 右风）、彩灯呼吸/闪烁、铲雪车速度、铲雪车定时、驯鹿巡游间隔、八音盒音量、木屋屏保等待。
- **6 类伙伴**：小狗、企鹅、小驯鹿、姜饼人、北极熊、小精灵，每类 0–3 只，0 表示回屋休息。

### 桌面上的冬夜乐园

- **树与礼物**：多套分层圣诞树，积雪、树冠明暗、挂灯与可拆礼物盒；主屏与副屏按各自分辨率独立布局。
- **彩灯与天空**：沿真实窗口上沿悬挂的彩灯串会呼吸与闪烁；极光天幕、雪夜烟花、流星许愿构筑夜空。灯光、雪花、礼物、雪球等由节日粒子系统驱动。
- **伙伴与互动**：六类桌面伙伴有漫步、张望、庆祝等行为，可在桌面玩耍、掷雪球、参与礼物惊喜；右键雪地可发射雪球小炮。
- **铲雪车与雪橇**：多种涂装、可调速度与定时，雪满可自动出车；驯鹿雪橇按设定间隔巡游，可让圣诞老人同行。
- **保留旧雪效**：原有远近雪花、窗沿与桌面底部物理积雪、鼠标热源融化、拖动抖雪、窗沿两端滑落设置默认保留；可分别关闭节日层的窗雪与底雪，避免重复绘制。

### 离线八音盒与音效

- 随完整包分发五首 Kevin MacLeod（incompetech.com）曲目：We Wish You a Merry Christmas、Jingle Bells、Deck the Halls B、Silent Night、Dance of the Sugar Plum Fairies。许可为 Creative Commons Attribution 4.0（CC BY 4.0），署名及链接见 `music/曲目来源.txt`。
- 两段原创银铃与礼物音效 `sleigh_bells_v1.wav`、`gift_sparkle_v1.wav`，生成源码在仓库 `tools/make_chimes.py`。
- 八音盒默认关闭；开启后可调音量与随机播放，支持扫描 `%APPDATA%\SnowEffect\Music` 中用户自备的离线音频。不联网。

### 「雪夜木屋 · 晚安」屏保

- 在雪夜童话控制台选择等待秒数；默认「仅手动」。达到系统键鼠闲置阈值后进入，有键鼠输入即退出并回到桌面乐园；不会主动抢占键鼠输入。
- 深蓝柔光暮色中，雪顶木屋透出暖黄窗灯，烟囱飘起炊烟；圆月、星点、雪松、雪坡脚印、花环与轻粒子共同构成冬夜画面；标题为「雪夜木屋 · 晚安」。
- 背景、木屋、树木、雪坡等不随时间变化的元素一次性烘焙到离屏静态层，每帧只叠加轻量动态，适合长时间闲置展示。

## 性能与验收

测试机为 Windows 10 Pro for Workstations；主屏 1536×960，两块副屏各 1920×1080，普通权限版单实例。表中的「核」为进程 CPU 时间 ÷ 墙钟时间（1 核 = 一个逻辑核 100%）。

| 状态 | 帧节奏 | 进程 CPU | 工作集 | 备注 |
| --- | --- | --- | --- | --- |
| v2.5.8 原 Snow（仅作旧功能量级参考） | 原逻辑 | 约 0.25 核 | 81.2 MB | 不同时段样本，不作严格倍率基准 |
| 初版完整节日场景（优化前） | 主屏约 60 fps | 约 1.22 核 | 119.4 MB | 每帧重复提交较多节日矢量 |
| **最终普通节日模式** | 主循环 60 fps；主屏提交，副屏按原节流策略约 30 次/秒更新 | **约 0.43–0.45 核** | **127.9–129.8 MB** | 相对初版降低约三分之二 CPU，内存增加约 10 MB |
| **最终屏保缓存路径** | **60 fps（实测 59.5–60.0）** | **约 0.173 核** | 146.3 MB | 普通模式 39 秒采样 CPU 17.16 秒；屏保 15 秒差值折算；静态层多占约16 MB |

- 普通模式正式样本运行 39 秒：累计 CPU 17.16 秒、平均 0.427 核，稳态 `fps=60.0 loopMs=16.66`，工作集 129.8 MB、私有约 116.6 MB。
- 清理编译警告与修正日志字段后重新构建并冷启动复测 12 秒：累计 CPU 5.406 秒（0.450 核），工作集 127.9 MB，稳定后 `fps=60.0 loopMs=16.66`。
- 屏保最终缓存路径在 15 秒实测中为 0.173 核、59.5–60.0 fps；运行至 50 秒累计 CPU 10.33 秒，工作集 146.3 MB。自动验收时桌面持续有输入，采用仅强制进入条件的 `SNOW_CABIN_PREVIEW=1` 核验同一渲染分支；日常默认不自动进入。
- 以上均为该测试环境的单次实测样本，受屏幕分辨率、缩放、显卡驱动、后台负载与曲目播放影响；不是所有设备的固定保证。

优化工作包括：定位重复 D2D 矢量提交开销、静态树形几何与精灵缓存、节日整层按主/副屏节流复用离屏位图、屏保整幅静态底图缓存。最终本机构建 0 错误、0 警告；未改变原 Snow 在节日层关闭时的默认行为。

## 复现与说明

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

系统自带 .NET Framework 4.x 的 csc 即可构建，不需要 Visual Studio 或 .NET SDK。产物在本地 `dist\`：管理员版、普通权限版、`music\`、`chimes\`。仓库不提交 exe。

离线音频署名：Kevin MacLeod (incompetech.com)，Licensed under Creative Commons: By Attribution 4.0，https://creativecommons.org/licenses/by/4.0/ 。第三方绑定 SharpDX 使用 MIT 许可；原 Snow 的功能、说明与历史提交保留。
