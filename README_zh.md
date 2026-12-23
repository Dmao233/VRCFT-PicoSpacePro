<div align="center">

<a href="https://github.com/Dmao233/VRCFT-PicoSpacePro/releases/latest">
  <img src="docs/images/hero-banner-zh.png" alt="VRCFT-PicoSpacePro v1.5.1 — PICO Space Pro 与 PICO 4 Pro 的 VRCFT 眼动面捕模块与桌面 Studio" width="100%" />
</a>

<br />
<br />

<a href="https://github.com/benaclejames/VRCFaceTracking"><img src="docs/images/vrcft-official-icon.png" alt="VRCFaceTracking 图标" width="88" /></a>

**基于 [VRCFaceTracking](https://github.com/benaclejames/VRCFaceTracking) 的眼动与面捕模块**<br />
导入一个 `.zip` 就能用，桌面应用可装可不装。

[![Release](https://img.shields.io/badge/Release-v1.5.1-38BDF8?style=flat-square&logo=github&logoColor=white)](https://github.com/Dmao233/VRCFT-PicoSpacePro/releases/latest)
[![VRCFT](https://img.shields.io/badge/VRCFaceTracking-6.0%20%7C%205.4.5%2B%20%7C%205.2.x-22D3EE?style=flat-square)](https://docs.vrcft.io/)
[![Target Frameworks](https://img.shields.io/badge/.NET-10.0%20%26%207.0-0EA5E9?style=flat-square&logo=dotnet&logoColor=white)](#安装方式)
[![License](https://img.shields.io/badge/License-MITNC--1.0-EF4444?style=flat-square)](LICENSE)

**简体中文** · [English](README.md)

[要装客户端吗](#模块为主桌面应用可选) · [快速安装](#安装方式) · [成功的样子](#安装成功后的样子) · [两款模块](#两款头显两个模块) · [Studio 全览](#studio-v151) · [多人实测](#跨人零配置自校准实测) · [技术架构](#信号处理架构) · [校准投稿](#社区校准数据投稿) · [常见问题](#常见问题)

</div>

---

两个专属的 **[VRCFaceTracking](https://docs.vrcft.io/)** 眼动与面部追踪模块，分别面向 **PICO Space Pro**（PICO OS 6 / PICO Connect 20.x）和 **PICO 4 Pro**（PICO OS 5 / PICO Connect 10.6.x）。另有一个可选的桌面 **Studio**，可以帮你安装、校准和调参。

不需要 Python，也不用手动调参。戴上头显，放松平视 2–3 秒，模块就能学会你的睁眼底噪、视线中心、下巴位置和静息嘴型。原生兼容 **VRCFT 6.0 / 5.4.5+（`.NET 10`）** 与 **VRCFT 5.2.x（`.NET 7`）**。

---

## 模块为主，桌面应用可选

**本项目就是两款独立的 VRCFaceTracking 追踪模块。** VRCFaceTracking 加载你头显对应的模块，全部追踪工作都由模块完成。

**完全不需要下载桌面应用。** 在 [Releases](https://github.com/Dmao233/VRCFT-PicoSpacePro/releases/latest) 下载对应头显的模块 `.zip`，在 VRCFaceTracking 里导入就能用。`PspCalibrationStudio.exe` 只是辅助工具，让更新模块、引导校准和导出匿名反馈包更省心。

| | 路线 A：只装模块 ZIP | 路线 B：使用 Studio |
| :--- | :--- | :--- |
| **桌面应用** | **不需要** | 可选辅助工具 `PspCalibrationStudio.exe` |
| **安装** | 在 VRCFaceTracking 里导入一个 `.zip` | 一键安装，自动选对版本 |
| **更新** | 卸载旧版并重启 VRCFT，再导入新版 `.zip` | 一键更新 |
| **校准** | 2–3 秒自动完成 | 同样自动，另有引导校准、镜前调参和**一键固化** |
| **反馈包** | – | 可导出匿名 ZIP |
| **追踪效果** | **完全一致** | **完全一致**，Studio 安装的就是同一个模块 |
| | [按路线 A 安装](#路线-a只装模块-zip免下载桌面应用) | [按路线 B 安装](#路线-b使用可选的-studio-桌面应用) |

---

## 两款头显，两个模块

两个模块由同一套源码构建，各自是一个独立的 DLL，标识、配置和默认参数互不影响。它们都监听 UDP `29765`，所以只装自己头显对应的那个就好。用 Studio 切换头显时会自动处理。

| | PICO Space Pro | PICO 4 Pro（v1.5.0 新增） |
| :--- | :--- | :--- |
| 模块文件 | `PicoSpaceProModule.dll` | `Pico4ProModule.dll` |
| 配置文件 | `PicoSpaceProConfig.json` | `Pico4ProConfig.json` |
| 眼睛 | 双眼合成信号：强对齐，平滑 30 Hz 阶梯，单眼闭合保护时间长 | 每只眼一个相机：眨眼和视线各自独立，保留自然会聚，眼球转动更跟手 |
| 单眼眨眼 | 固件把双眼误报成半闭时，保持住眨眼状态 | 闭上的眼睛跟随睁开那只，双眼真的半闭时如实呈现 |
| 笑容 | 较强的笑眼防眯补偿 | 温和补偿，大笑时不会瞪眼 |
| 面部 | 曲线与 v1.4.1 相同；自动学习静息下巴的通用门限放宽到 `0.28`，读数仍偏高时可直接用引导校准 | 同样能学会偏高的静息下巴位置；说话、微笑、拢唇、撅嘴、脸颊和舌头的曲线更柔和 |

**PICO Space Pro 用户可以放心更新**：24 万帧测试中，输出与 v1.4.1 逐位一致。

下表是把**模拟的** PICO 4 Pro 信号送进实际发布的模块，看默认参数改变了什么：

| 模拟 PICO 4 Pro 信号，90 Hz | 原样直通 | Space Pro 参数 | PICO 4 Pro 参数 |
| :--- | ---: | ---: | ---: |
| 放松时最强的嘴/下巴通道（越接近 0 越好） | 0.306 | 0.284 | **0.000** |
| 眨单眼时，睁着那只眼的开度 | 0.85 | 1.00 | **1.00** |
| 眨单眼时，睁着那只眼被带偏多少（0 最好） | 0.000 | 0.603 | **0.000** |
| 保留的自然双眼会聚 | 101% | 25% | **87%** |
| 眨单眼后双眼半闭，左 / 右开度 | 0.48 / 0.47 | 0.00 / 1.00 | **0.45 / 0.47** |
| 大笑时的睁眼开度 | 0.60 | 1.00 | **0.72** |
| 嘴部左右移动时，两侧同时亮起的帧数（共 270 帧） | 270 | 0 | **0** |
| 吐舌信号闪烁时，相邻两帧的最大跳变 | 1.00 | 0.18 | **0.24** |

*这些是设计验证，不是真机实测。真正能让参数更准的，是 PICO 4 Pro 用户的采集数据，欢迎[投稿](#社区校准数据投稿)。*

---

## Studio v1.5.1

Studio 是可选的辅助工具，不装它，模块的追踪效果也完全一样。

<div align="center">
  <img src="docs/images/studio-showcase-zh.png" alt="Studio v1.5.1 四页全览" width="100%" />
</div>

- **选择你的头显**（v1.5.0 新增）：在**模块管理**顶部选 PICO Space Pro 或 PICO 4 Pro，模块、配置、校准和导出都会跟着切换。如果装着另一个模块，Studio 会提示，安装时先备份，点一下就能换回来。
- **模块管理与在线更新**：自动探测 Steam / 自定义路径 / MSIX 版 VRCFT 与对应运行时（`net10.0` / `net7.0`），一键安装或升级内置模块，安全备份其他 PICO 模块且**绝不触碰 VirtualDesktop**，支持一键检查 GitHub Releases 与安全回滚。
- **新手指引与更新公告**：首次使用时用四步带你从安装走到第一次照镜子；升级后先告诉你改了什么，检查到 GitHub 新版本时也会先展示说明再下载。两者都可从标题栏随时重新打开。
- **3D 动作示范引导校准**：开箱默认 `自动通用` 模式已足够自然；如需追求个人极致手感，可在「引导校准」中跟着 3D 角色的示范完成 10 步录制，旁边会实时显示头显读到的数值，一键生成并热应用专属个人精校配置，或导出严格匿名的校准包参与社区优化。
- **镜前实时热重载调参**：站在 VRChat 镜子前随时切换 `自动通用` / `个人精校` / `原始信号`，眼部与脸部自动校准可分别开关（`AutoEye` / `AutoFace`），并可**一键固化当前校准**为固定的个人精校。支持 **一键直视居中**、笑眼防眯补偿、双眼共轭、单眼闭合锁存与实时舌形响应曲线，改动在 **200 ms** 内热生效，无需重启 VRCFT。
- **4 项使用前一键诊断**：只读检查，不改动电脑上的任何设置。一眼确认 PICO Connect 协议（`模式 1 · 协议 2`）、UDP `29765 / 29763` 实时帧率、宿主运行时一致性、是否误装两个模块，以及配置文件监听状态，支持一键复制不含任何本机路径/IP 的脱敏诊断报告。

---

## 安装方式

两条路线任选其一，最后在 VRCFaceTracking 里运行的是同一个模块。

### 路线 A：只装模块 ZIP（免下载桌面应用）

1. **严格按你的头显和 VRCFaceTracking 版本**，下载对应的一个压缩包：

   | VRCFaceTracking 版本 | PICO Space Pro | PICO 4 Pro |
   | :--- | :--- | :--- |
   | **VRCFT 6.0 / 5.4.5+（Steam 版 / `.NET 10`）** | [`VRCFT-PicoSpacePro-net10.0.zip`](https://github.com/Dmao233/VRCFT-PicoSpacePro/releases/latest/download/VRCFT-PicoSpacePro-net10.0.zip) | [`VRCFT-Pico4Pro-net10.0.zip`](https://github.com/Dmao233/VRCFT-PicoSpacePro/releases/latest/download/VRCFT-Pico4Pro-net10.0.zip) |
   | **VRCFT 5.2.x（旧版 / `.NET 7`）** | [`VRCFT-PicoSpacePro-net7.0.zip`](https://github.com/Dmao233/VRCFT-PicoSpacePro/releases/latest/download/VRCFT-PicoSpacePro-net7.0.zip) | [`VRCFT-Pico4Pro-net7.0.zip`](https://github.com/Dmao233/VRCFT-PicoSpacePro/releases/latest/download/VRCFT-Pico4Pro-net7.0.zip) |

2. 打开 VRCFaceTracking → **Module Registry**（中文界面叫「官方模块库」）→ **从 `.zip` 安装模块**（VRCFT 6.0 是搜索框旁的 **+** 按钮），选中刚下载的文件，不用先解压。
3. 移除其他 PICO 模块（它们共用 UDP `29765`），再重启 VRCFT。
4. 确认 PICO Connect 会发送面捕数据：`faceTrackingMode = 1`、`faceTrackingTransferProtocol = 2`（[在哪里看](#常见问题)，见第 2 条）。路线 B 里 Studio 会替你核对这一步。
5. 在 PICO Connect 中连接头显 → 启动 **SteamVR** → 打开 **VRCFaceTracking** → 进 VRChat 放松面部并平视 2–3 秒。[成功后应该长这样](#安装成功后的样子)。

> **手动 `.zip` 升级避坑提示**：如果 VRCFT 中已安装并加载了旧版模块，请先在 **Module Registry** 中点击 **Uninstall（卸载）** 旧版并**重启 VRCFT**，再导入新版 `.zip`。直接覆盖正在加载的 DLL 会触发上游 VRCFT 删除锁定文件时闪退。

<details>
<summary><strong>想自己复制文件？</strong></summary>

把 ZIP 解压至 `%APPDATA%\VRCFaceTracking\CustomLibs\` 下的对应文件夹：PICO Space Pro 为 `6f3e2b9a-8c41-4d75-b2e0-91a4d7c3f812`，PICO 4 Pro 为 `d710bc63-6912-4650-8050-0286fd46d1c8`，然后重启 VRCFT。

</details>

### 路线 B：使用可选的 Studio 桌面应用

1. 前往 [Releases](https://github.com/Dmao233/VRCFT-PicoSpacePro/releases/latest) 下载 **`PspCalibrationStudio-win-x64.zip`** 并完整解压。
2. 双击运行 **`PspCalibrationStudio.exe`**（内置两款头显的 `v1.5.1` 离线模块包与 Edge WebView2 界面，无需安装 .NET 或 Python）。首次运行若被系统拦截或无反应，请右键 `PspCalibrationStudio.exe` → **属性** → 勾选底部 **解除锁定**，或检查 Windows Defender / 杀毒软件放行。
   > 如果双击后完全没有反应，也没有任何错误窗口，多半是 Windows 10 的补丁太旧（事件查看器里会看到 `0x80131506`）。请改用新版 Studio，或先把 Windows 更新到最新。VRCFT 6.0 同样基于 .NET 10，如果它也无法启动，请更新 Windows。
3. 在首页 **模块管理** 选好头显并点击 **安装**，Studio 会自动匹配你的 VRCFT 版本、备份其他 PICO 模块并核对 PICO Connect 配置（`faceTrackingMode = 1`、`faceTrackingTransferProtocol = 2`）。
4. 在 PICO Connect 中连接头显 → 启动 **SteamVR** → 打开 **VRCFaceTracking** → 进 VRChat 放松面部并平视 2–3 秒即可自动完成会话校准。
5. 只有你自己戴的话，校准一两次就够了：在 Studio 的 **镜前调参** 点击 **固化并关闭自动校准**，之后不会再自动重校。

<details>
<summary><strong>另一种免 Studio 的方式：Windows 批处理一键安装 / 回滚包（仅 PICO Space Pro）</strong></summary>

1. 下载 [Releases](https://github.com/Dmao233/VRCFT-PicoSpacePro/releases/latest) 中的 **`VRCFT-PicoSpacePro-Windows-OneClick.zip`** 并完整解压至普通文件夹（勿在压缩包预览中直接双击）。
2. 双击 **`Install_OneClick.bat`** 自动完成进程检测、宿主版本识别（精准区分 `net10.0` 与 `net7.0`，绝不盲选）、旧 PICO 模块备份、模块安装与 PICO Connect 协议校验。
3. 如需卸载或恢复旧版 PICO 模块，双击同目录 **`Uninstall_Rollback.bat`**（自动定位 `%APPDATA%\VRCFaceTracking\Backup\ReplacedPicoModules_*` 最近一次备份，默认保留个人配置）。

</details>

---

## 安装成功后的样子

以下是 VRCFaceTracking 6.0 中加载 PICO Space Pro 模块 `v1.5.1` 的真实截图。PICO 4 Pro 模块会显示自己的名称和图标。

**1. 主页：模块已激活**

<p align="center">
  <img src="docs/images/vrcft-paired-home.png" alt="VRCFaceTracking 主页：PICO Space Pro 模块开关已打开，眼追与面捕已激活，OSC 每秒传出 95 条" width="760" />
</p>

- **Modules** 下出现头显图标和名称，右侧开关亮起。
- 名称下方显示 `眼追已激活` 和 `面捕已激活`。
- OSC 状态的「传出」大于 0，具体数值会浮动。

**2. 模块库：模块已安装**

<p align="center">
  <img src="docs/images/vrcft-paired-registry.png" alt="VRCFaceTracking 模块库：Dmao233 的 PICO Space Pro 显示 Installed，版本号 1.5.1" width="760" />
</p>

- `Dmao233` 的 **PICO Space Pro** 标记为 **Installed**，版本号为 `1.5.1`。

和你看到的不一样？请看[常见问题](#常见问题)。

---

## 跨人零配置自校准实测

<div align="center">
  <img src="docs/images/universal-benchmark-zh.png" alt="多人 90 Hz 真机零配置通用自校准回放成绩单" width="100%" />
</div>

基于多台真机 **PICO Space Pro + PICO Connect 20.6.7 TMP**（`StreamingHeader16`，UDP `29765`，90 Hz）的跨用户实采分析表明：不同脸型与佩戴角度下，PSP 原生输出存在极大个体底噪差异（例如用户 A 静息 `EyeBlink=0.124`、`MouthRollLower=0.190`，而用户 B 静息高达 `EyeBlink=0.314`、`MouthRollLower=0.516`、`GazeY=-0.191`）。单纯照搬老版 PICO 4 Pro 静态倍率或单人拟合偏移，换人后必然出现半闭眼、看地或嘴部常驻误触发。

| 对比维度 | 老版 P4P / 静态单人方案 | `VRCFT-PicoSpacePro v1.4.0`（默认 `Auto`） |
| :--- | :--- | :--- |
| **跨人睁眼底噪（`0.00–0.42`）** | 高底噪佩戴者长期半闭眼（`0.665–0.686`） | **2–3 秒自动锁锚**，双用户静息睁眼均达 **`1.000`**，闭眼干净归 **`0.000`** |
| **静息视线居中与防低头误学** | 垂直偏置直接透传看地（`-0.356`） | 相对门限 + **离开再返回证据门**，锁后居中（`0.000 / -0.033`），长低头不被误吸 |
| **嘴部静息底噪与防飘移** | 高静息通道静息误触发高达 `0.40–0.56` | 意图通道解耦估计，**满 15 块（~1.5s）整场锁锚**：锁后误触 **`0 帧`**，10s 持续大笑 **0 漂移** |
| **大笑变眯眯眼（`Smile→Blink`）** | 满笑触发 `+0.215` 串扰导致半眯眼 | 跨人一致条件睁眼底补偿：笑时开度 **`0.518 → 0.842`** / **`0.729 → 0.997`**，真眨眼仍归 `0` |
| **30 Hz 阶梯抖动 & 嘴部串扰** | 原始 30 Hz 阶跃生硬，`MouthL/R` 同时抬头 | 双态临界阻尼弹簧（**0% 超调**）+ 滤波后 `MouthL/R` 互斥清零（`3,133 → 0 帧`） |
| **舌头近二值阶跃** | 吐舌瞬间弹出/闪烁 | 非对称包络 + 短丢帧 Hold 保持（连续过渡帧显著提升） |

*以上为 PICO Space Pro 在 `v1.4.0` 的实测数据，`v1.5.1` 中它的 `Auto` 信号处理保持不变。*

### 三层互斥校准体系（绝不二次扣底）

- **`Auto`（自动通用，默认）**：静态通道表完全归零，每场会话自动学习当前佩戴者的眼/脸静息基线，断流 `≥ 5s` 或点击「一键直视居中」自动重置；`AutoEye` 与 `AutoFace` 可分别关闭。学到的数值会写入各头显自己的会话快照文件供 Studio 读取，只有主动固化时才会写进配置。
- **`Personal`（个人精校）**：由**一键固化**保存当前 `Auto` 会话（固化前后效果一致），或由 Studio 10 步录制拟合生成。在线自校准保持关闭，个人曲线只执行一次，彻底杜绝双扣；切回 `Auto` 或点「恢复备份」即可还原。
- **`Raw`（原始信号）**：纯净硬件直通，方便在 VRChat 镜子前 A/B 对比。
- **`SchemaVersion = 2` 无痛迁移**：老版本原厂 `v1.x` 配置文件在加载时自动无痛升级为 `Auto`；用户自行定制过的旧配置归入 `Legacy` 原样保留，绝不静默覆盖（仅 PICO Space Pro，PICO 4 Pro 直接从第 2 版开始）。

---

## 信号处理架构

<div align="center">
  <img src="docs/images/pipeline-architecture.png" alt="VRCFT-PicoSpacePro v1.5.1 端到端信号处理架构" width="100%" />
</div>

- **零分配高性能热路径**：从收到数据包到输出权重，托管堆分配 **`0 bytes`**。247 / 247 项 xUnit 测试覆盖两个模块、Space Pro 与 v1.4.1 的一致性、双 TFM 程序集审计、跨人平台、10 秒持续表情抗漂移、原子热重载与断流重置。
- **一套核心，两个独立 DLL**：共享源码分别编译进两个模块，没有复制代码，也没有需要宿主解析的公共程序集。测试会用 VRCFT 5.2 自己的加载代码同时加载两者。
- **原生双协议支持**：同时支持 `StreamingHeader16`（UDP `29765`，912 字节包）与 `StreamingBodyOnly`（UDP `29763`，892 字节包），内置 `MARCO\0 → POLO` 本机回环心跳应答。PICO 4 Pro 模块还能接收只含 72 个权重（288 字节）的数据包，缺少时间戳也能正常工作。
- **严格宿主边界**：遵循 `(ownsEye, ownsFace)` 通道隔离；VRCFT `6.0+` 无实测瞳孔时输出 `0f`（避免误缩瞳），VRCFT `5.x` 输出中性 `3.5f`；预留可选外部方向舌头 `TJR1/TJR2` UDP 扩展口（`127.0.0.1:45682`，默认关闭）。

---

## 社区校准数据投稿

每个人的眼型、脸部结构与头显佩戴角度各不相同。如果你希望帮助 `VRCFT-PicoSpacePro` 持续扩大跨人脸先验样本覆盖，欢迎通过 Studio 提交你的匿名 10 步采样包：

1. 打开 **`PspCalibrationStudio.exe`** → 切换到 **引导校准**（若 VRCFT 正在运行，点击界面中的停止按钮即可在 1 秒内自动接管 UDP `29765`）。
2. 跟着 3D 角色的「跟我做」示范完成约 50 秒的 10 步录制。
3. 录制完成后点击 **导出匿名数据包**，将生成的 `psp_calibration_<时间戳>.zip` 或 `p4p_calibration_<时间戳>.zip` 发送至：

> **投稿邮箱**：`gucenfang@icloud.com`
> **建议邮件主题**：`[PSP 校准数据]` 或 `[P4P 校准数据]`，可附上昵称

- **隐私与用途承诺**：导出压缩包仅包含 72 维浮点面捕权重、相对时间戳、分段标签、头显型号与软件版本，**绝不包含**视频、音频、用户名、主机名或真实 IP 地址，且**仅用于本开源模块的通用校准算法优化**。

---

## 常见问题

<details>
<summary><strong>1. 安装后 VRCFT 显示 <code>No Modules Loaded</code> 并报错 <code>System.Runtime, Version=10.0.0.0</code>？</strong></summary>

说明你的 **VRCFaceTracking 是 5.2.x（`.NET 7`）版本**，但装入了 `net10.0` 模块包。
直接使用 **`PspCalibrationStudio.exe`** 点击安装（或手动下载安装对应头显的 **`net7.0`** 模块包）即可彻底解决。各模块包的 `module.json` 已按头显和运行时严格隔离，不会互相覆盖。

</details>

<details>
<summary><strong>2. PICO Connect 已经连上但 VRCFT 一直收不到面捕数据？</strong></summary>

请确认：
1. PICO Connect / PICO Connect TMP 的 `%APPDATA%\PICO Connect\settings.json` 中 `lab.faceTrackingMode = 1` 且 `lab.faceTrackingTransferProtocol = 2`（实测 PICO Connect TMP 20.6.7 写入 `mode = 2` 会被重置为 `0`，本工具已强制锁定 `mode = 1`）。修改 `settings.json`（或用 Studio 修复）前，请先彻底退出 PICO Connect（含系统托盘），否则改动可能被覆盖；改完后必须重新启动 PICO Connect 才会生效；
2. 启动顺序为 **PICO Connect 连接头显 → 启动 SteamVR → 启动 VRCFaceTracking**；
3. 如果装了 Studio，打开它的 **系统诊断** 页签，4 项检查会直接指出具体卡点。

</details>

<details>
<summary><strong>3. 之前安装过 2.0.0 内部测试版，为什么模块管理没有自动提示更新到 1.5.1？</strong></summary>

由于正式版本号 `1.5.1` 低于内部测试编号 `2.0.0`，已装过 `2.0.0` 测试版的机器只需在 Studio 首页 **模块管理** 点击一次 **重装内置版** 即可切换至正式版。

</details>

<details>
<summary><strong>4. 两款头显都有，或者从一款换到另一款？</strong></summary>

用 Studio 时，在 **模块管理** 选好头显再安装即可。另一个模块会移到备份，两边的配置都会保留，点 **恢复 …** 就能撤销切换。如果你手动装了两个模块，Studio 会给出警告，并可一键只保留当前选中的那个。不用 Studio 时，先在 VRCFT 的 Module Registry 卸载另一个模块并重启 VRCFT，再导入当前头显的 ZIP。

</details>

<details>
<summary><strong>5. 历史版本更新记录（v1.5.0 – v1.0.1）</strong></summary>

- **`v1.5.0`**：推出 PICO 4 Pro 专属独立模块（左右眼独立追踪与下方相机面部调校），并在 Studio 支持双头显切换与自动备份。
- **`v1.4.1`**：眼部与脸部自动校准可分别开关，新增一键固化、新手指引与更新公告。
- **`v1.4.0`**：上线跨人 2–3 秒会话自校准引擎，以及集模块管理、3D 引导校准、镜前调参与系统诊断于一体的 Studio。
- **`v1.3.0`**：推出首版独立 `.NET 10` 单文件桌面采集工具 `PspCalibrationStudio.exe` 与定制应用图标。
- **`v1.2.0`**：推出零 Python 依赖 Windows PowerShell WPF 图形化采样器。
- **`v1.1.1`**：隔离 `net7.0` / `net10.0` 自动更新 `DownloadUrl`，加固安装器对自定义路径与 MSIX 的宿主探测，新增 `AssemblyReferenceAuditTests` 依赖审计守卫。
- **`v1.1.0`**：上线双态临界阻尼眼动引擎、共轭视线、单眼闭合防塌陷锁存与嘴部左右差分防串扰。
- **`v1.0.1`**：开源首版，支持 `net10.0` / `net7.0` 双目标、Windows 一键安装回滚包、官方头显图标与社区校准投稿入口。

</details>

<details>
<summary><strong>6. 本地从源码构建与打包</strong></summary>

前置环境：`.NET 10 SDK` + `Node.js 20+`（仅编译 Studio 前端时需要）。

```bash
# 1. 编译模块与全量单测（含 221 项回归与依赖审计）
dotnet build VRCFT-PicoSpacePro.sln -c Release
dotnet test VRCFT-PicoSpacePro.sln -c Release

# 2. 构建 Studio 离线前端并输出全部 6 个发布包
./tools/package.sh
```

输出产物位于 `artifacts/`：
- `PspCalibrationStudio-win-x64.zip`（可选，一体化桌面应用）
- `VRCFT-PicoSpacePro-Windows-OneClick.zip`（PICO Space Pro 批处理安装/回滚包）
- `VRCFT-PicoSpacePro-net10.0.zip` 与 `VRCFT-Pico4Pro-net10.0.zip`（VRCFT 6.0 / 5.4.5+ 独立模块包）
- `VRCFT-PicoSpacePro-net7.0.zip` 与 `VRCFT-Pico4Pro-net7.0.zip`（VRCFT 5.2.x 独立模块包）

</details>

---

## 许可证与声明

- **作者**：[Dmao233](https://github.com/Dmao233)
- **开源协议**：本项目源代码采用 [**MITNC-1.0**（`LicenseRef-MITNC-1.0`，MIT + NO CLAUDE）](LICENSE) 协议发布。
- **独立项目声明**：本项目是独立的社区模块，不是 VRCFaceTracking 或 PICO 的官方项目，与两者及字节跳动均无隶属关系。
- **VRCFaceTracking 图标**：本 README 中的图标来自 [benaclejames/VRCFaceTracking](https://github.com/benaclejames/VRCFaceTracking)（Apache-2.0，Copyright 2024 benaclejames），仅用于标明本模块所依附的宿主程序，详见 [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt)。
- **第三方美术与商标声明**：模块内置的头显图为 PICO 官方产品图：PICO Space Pro 的图源自本地 PICO Connect 客户端资源，PICO 4 Pro 的图沿用社区 2023 年 VRCFT 模块所用的那张，其商标与产品外观归 PICO 所有。
