<div align="center">

<a href="https://github.com/Dmao233/VRCFT-PicoSpacePro/releases/latest">
  <img src="docs/images/hero-banner-zh.png" alt="VRCFT-PicoSpacePro：你笑的时候，虚拟形象也在笑。VRCFaceTracking 的眼动与面捕模块，支持 PICO Space Pro 与 PICO 4 Pro" width="100%" />
</a>

<br />
<br />

<a href="https://github.com/benaclejames/VRCFaceTracking"><img src="docs/images/vrcft-official-icon.png" alt="VRCFaceTracking 图标" width="88" /></a>

**基于 [VRCFaceTracking](https://github.com/benaclejames/VRCFaceTracking) 的眼动与面捕模块**<br />
导入一个 `.zip` 就能用，桌面应用可装可不装。

[![Release](https://img.shields.io/badge/Release-v1.5.3-38BDF8?style=flat-square&logo=github&logoColor=white)](https://github.com/Dmao233/VRCFT-PicoSpacePro/releases/latest)
[![VRCFT](https://img.shields.io/badge/VRCFaceTracking-6.0%20%7C%205.4.5%2B%20%7C%205.2.x-22D3EE?style=flat-square)](https://docs.vrcft.io/)
[![Target Frameworks](https://img.shields.io/badge/.NET-10.0%20%26%207.0-0EA5E9?style=flat-square&logo=dotnet&logoColor=white)](#安装方式)
[![License](https://img.shields.io/badge/License-MITNC--1.0-EF4444?style=flat-square)](LICENSE)

**简体中文** · [English](README.md)

[30 秒看懂](#30-秒看懂) · [安装](#安装方式) · [成功的样子](#安装成功后的样子) · [没有信号？](#没有信号先查这三处) · [两款模块](#两款头显两个模块) · [Studio](#studio) · [校准模式](#三种校准模式) · [多人实测](#跨人零配置自校准实测) · [技术架构](#信号处理架构) · [校准投稿](#社区校准数据投稿) · [常见问题](#常见问题)

</div>

---

## 30 秒看懂

| 问题 | 答案 |
| :--- | :--- |
| **这是什么？** | 两个独立的 VRCFaceTracking（VRCFT）模块，把头显的眼动和面捕带进 VRChat。一个给 **PICO Space Pro**，一个给 **PICO 4 Pro**。 |
| **桌面应用？** | **不用装。** 追踪全部由模块完成。桌面应用 Studio 只帮你安装、校准和排查，装不装追踪效果都一样。 |
| **哪种串流？** | **只支持 PICO Connect。** 用 Virtual Desktop 等其他方式串流时，这两个模块收不到数据。 |
| **下载什么？** | 按头显和 VRCFT 版本，在[这张表](#路线-a只装模块-zip免下载桌面应用)里选**一个** ZIP。 |
| **要校准吗？** | 不用手动校准。戴好头显，放松平视 2–3 秒，它会自己适应你。 |
| **成功了吗？** | VRCFT 主页里模块开关亮着，**并且** OSC「传出」大于 0。[看真实截图](#安装成功后的样子) |
| **没有信号？** | [先查三处](#没有信号先查这三处)：串流方式、头显里的开关、PICO Connect 的两个数值。 |

---

## 安装方式

两条路线任选其一，最后在 VRCFT 里运行的是同一个模块。

| | 路线 A：只装模块 ZIP | 路线 B：用 Studio |
| :--- | :--- | :--- |
| **安装** | 在 VRCFT 里导入一个 `.zip` | 点一下，自动选对版本 |
| **更新** | 先卸载旧版并重启 VRCFT，再导入新版 | 点一下 |
| **PICO Connect 设置** | 自己核对两个数值 | 自动检查，可以一键修复 |
| **校准** | 2–3 秒自动完成 | 同样自动，另有引导校准、镜前调参和一键固化 |

### 路线 A：只装模块 ZIP（免下载桌面应用）

1. 按头显和 VRCFT 版本，下载**一个** ZIP。版本号可以在 VRCFT 的「设置 → 关于」里查到。

   | VRCFT 版本 | PICO Space Pro | PICO 4 Pro |
   | :--- | :--- | :--- |
   | **6.0 / 5.4.5+（Steam 版 / `.NET 10`）** | [`VRCFT-PicoSpacePro-net10.0.zip`](https://github.com/Dmao233/VRCFT-PicoSpacePro/releases/latest/download/VRCFT-PicoSpacePro-net10.0.zip) | [`VRCFT-Pico4Pro-net10.0.zip`](https://github.com/Dmao233/VRCFT-PicoSpacePro/releases/latest/download/VRCFT-Pico4Pro-net10.0.zip) |
   | **5.2.x（旧版 / `.NET 7`）** | [`VRCFT-PicoSpacePro-net7.0.zip`](https://github.com/Dmao233/VRCFT-PicoSpacePro/releases/latest/download/VRCFT-PicoSpacePro-net7.0.zip) | [`VRCFT-Pico4Pro-net7.0.zip`](https://github.com/Dmao233/VRCFT-PicoSpacePro/releases/latest/download/VRCFT-Pico4Pro-net7.0.zip) |

2. 打开 VRCFT → **Module Registry**（中文界面叫「官方模块库」）→ 从 `.zip` 安装（6.0 里是搜索框旁的 **+**），选中刚下载的文件，不用先解压。
3. 移除其他 PICO 模块，再重启 VRCFT。它们共用 UDP `29765`，同时装会互相抢数据。
4. 核对 PICO Connect 的两个数值：`faceTrackingMode = 1`、`faceTrackingTransferProtocol = 2`。[在哪里改](#没有信号先查这三处)
5. 在 PICO Connect 中连接头显 → 启动 **SteamVR** → 打开 **VRCFT** → 进 VRChat，放松平视 2–3 秒。[装好后是这样](#安装成功后的样子)

> **更新模块时**：先在 Module Registry 里点 **Uninstall** 卸载旧版，**重启 VRCFT**，再导入新版 `.zip`。直接覆盖正在使用的 DLL，可能让 VRCFT 闪退。

<details>
<summary><strong>想自己复制文件？</strong></summary>

把 ZIP 解压到 `%APPDATA%\VRCFaceTracking\CustomLibs\` 下的对应文件夹，然后重启 VRCFT：

- PICO Space Pro：`6f3e2b9a-8c41-4d75-b2e0-91a4d7c3f812`
- PICO 4 Pro：`d710bc63-6912-4650-8050-0286fd46d1c8`

</details>

### 路线 B：使用可选的 Studio 桌面应用

1. 从 [Releases](https://github.com/Dmao233/VRCFT-PicoSpacePro/releases/latest) 下载 **`PspCalibrationStudio-win-x64.zip`**，完整解压到一个普通文件夹。
2. 运行 **`PspCalibrationStudio.exe`**。不用装 .NET 或 Python，两款头显的模块都已内置。打不开时，看[常见问题](#常见问题)第 2 条。
3. 在**模块管理**里选好头显，点**安装**。Studio 会匹配你的 VRCFT 版本，备份其他 PICO 模块，并检查 PICO Connect。如果它提示需要修复，点一下，再重新打开 PICO Connect。
4. 在 PICO Connect 中连接头显 → 启动 **SteamVR** → 打开 **VRCFT** → 进 VRChat，放松平视 2–3 秒。[装好后是这样](#安装成功后的样子)
5. 头显只有你自己戴？效果满意后，在**镜前调参**里点**固化并关闭自动校准**，以后就不再重新学习。

<details>
<summary><strong>另一种方式：Windows 批处理安装包（仅 PICO Space Pro）</strong></summary>

1. 从 [Releases](https://github.com/Dmao233/VRCFT-PicoSpacePro/releases/latest) 下载 **`VRCFT-PicoSpacePro-Windows-OneClick.zip`**，完整解压后再运行，不要在压缩软件里直接双击。
2. 双击 **`Install_OneClick.bat`**。它会识别 VRCFT 版本，备份其他 PICO 模块，安装模块，并检查 PICO Connect。如果设置需要修改，而 PICO Connect 正在运行，它会先问你：现在关闭并修复，还是稍后自己处理（默认）。
3. 想卸载或换回旧模块时，双击 **`Uninstall_Rollback.bat`**。它会问你要不要恢复最近一次备份，个人设置默认保留。

包里还有一个不需要 Python 的采样工具 `calibration\Sample_For_Calibration.bat`，可以录制[校准数据](#社区校准数据投稿)。

</details>

---

## 安装成功后的样子

下面是 VRCFT 6.0 里的真实截图，头显是 PICO Space Pro。PICO 4 Pro 模块会显示自己的名称和图标，版本号以你安装的为准。

**1. 主页：模块已启用，数据正在发送**

<p align="center">
  <img src="docs/images/vrcft-paired-home.png" alt="VRCFT 主页：PICO Space Pro 模块的开关亮着，显示眼追已激活、面捕已激活，OSC 每秒传出 95 条" width="760" />
</p>

- 模块右侧的开关亮着，名称下面是「眼追已激活」和「面捕已激活」。
- OSC 状态里的「传出」大于 0，数值会浮动。**这一条最关键**：即使没有收到数据，模块也会显示已激活。

**2. 官方模块库：模块已安装**

<p align="center">
  <img src="docs/images/vrcft-paired-registry.png" alt="VRCFT 官方模块库：列表里 Dmao233 的 PICO Space Pro 显示 Installed，右侧是它的版本号和说明" width="760" />
</p>

- `Dmao233` 的 **PICO Space Pro** 显示 **Installed**。
- 它上面的 **Virtual Desktop** 是 Virtual Desktop, Inc. 的另一个模块，不属于本项目，用这里的模块也不需要装它。

---

## 没有信号？先查这三处

如果「传出」一直是 0，或者脸不会动，请依次检查：

1. **串流方式和启动顺序**：必须用 **PICO Connect** 串流，Virtual Desktop 等其他方式不行。先用 PICO Connect 连接头显，再启动 SteamVR，最后打开 VRCFT。
2. **头显里的开关**：戴好头显，在头显设置的**实验室**里打开眼动和唇动追踪。
3. **PICO Connect 的两个数值**：在它的 `settings.json` 里，`lab` 下面的这两项应该是：

   ```json
   "faceTrackingMode": 1,
   "faceTrackingTransferProtocol": 2
   ```

   - 先**彻底退出** PICO Connect（包括系统托盘图标），再改文件，然后重新打开。它只在启动时读取设置，退出时还可能把旧值写回去。
   - `faceTrackingMode` 不要填 `2`：实测 PICO Connect TMP 20.6.7 会把它重置成 `0`。
   - 文件在 `%APPDATA%\PICO Connect\`。PICO Space Pro 如果用的是 TMP 版，则在 `%APPDATA%\PICO Connect TMP\`。
   - 装了 Studio 就不用手动改，在**模块管理**里点一下即可。

还是没有信号？先确认只装了一个 PICO 模块，再关闭 VRCFT，打开 Studio 的**系统诊断**。它会直接说出原因：端口被占用、PICO Connect 没有运行、在运行但没有发送数据、只连上了但没有面捕、数值全是 0、数据像是来自另一款头显，或者数据无法识别。

---

## 两款头显，两个模块

两个模块由同一套源码构建，各是一个独立的 DLL，标识、设置和默认参数互不影响。它们共用 UDP `29765`，所以**只装自己头显的那一个**。

| | PICO Space Pro | PICO 4 Pro |
| :--- | :--- | :--- |
| 系统与串流 | PICO OS 6，PICO Connect 20.x | PICO OS 5，PICO Connect 10.6.x |
| 模块文件 | `PicoSpaceProModule.dll` | `Pico4ProModule.dll` |
| 设置文件 | `PicoSpaceProConfig.json` | `Pico4ProConfig.json` |
| 眼睛 | 双眼合成为一路信号：强对齐，并平滑 30 Hz 的跳动 | 每只眼睛一个相机：眨眼和视线各自独立，保留自然会聚，转动更跟手 |
| 眨单眼 | 固件会把双眼误报成半闭，模块会保持住眨眼的状态 | 闭上的眼睛跟随睁开的那只；双眼真的半闭时如实呈现 |
| 笑 | 较强的笑眼防眯补偿 | 温和补偿，大笑时不会瞪眼 |
| 脸 | 曲线与 v1.4.1 相同 | 说话、微笑、拢唇、撅嘴、脸颊和舌头的曲线更柔和 |
| 自动模式接受的静息下巴读数 | 最高 `0.28` | 最高 `0.32` |

**PICO Space Pro 用户可以放心更新。** 测试会把它的输出与 v1.4.1 逐帧比对。在那之后只改过一处：自动模式接受的静息下巴读数从 `0.24` 放宽到了 `0.28`。

<details>
<summary><strong>PICO 4 Pro 的默认参数改变了什么（模拟信号对比）</strong></summary>

把同一段**模拟的** PICO 4 Pro 信号（90 Hz）送进模块，用三种方式处理：

| 对比项目 | 原样直通 | Space Pro 参数 | PICO 4 Pro 参数 |
| :--- | ---: | ---: | ---: |
| 放松时最强的嘴/下巴通道（越接近 0 越好） | 0.306 | 0.000 | **0.000** |
| 眨单眼时，睁着那只眼的开度 | 0.85 | 1.00 | **1.00** |
| 眨单眼时，睁着那只眼被带偏多少（0 最好） | 0.000 | 0.603 | **0.000** |
| 保留的自然双眼会聚 | 101% | 25% | **87%** |
| 眨单眼后双眼半闭，左 / 右开度 | 0.48 / 0.47 | 0.00 / 1.00 | **0.45 / 0.47** |
| 大笑时的睁眼开度 | 0.60 | 1.00 | **0.72** |
| 嘴部左右移动时，两侧同时亮起的帧数（共 270 帧） | 270 | 0 | **0** |
| 吐舌信号闪烁时，相邻两帧的最大跳变 | 1.00 | 0.18 | **0.24** |

*这是设计验证，不是真机实测。真正能让参数更准的，是 PICO 4 Pro 用户的采集数据，欢迎[投稿](#社区校准数据投稿)。*

</details>

---

## Studio

可选的 Windows 桌面应用，安装、校准、调参和排查都在一个窗口里完成。不装它，模块的追踪效果也完全一样。

<div align="center">
  <img src="docs/images/studio-showcase-zh.png" alt="Studio 的四个页面：模块管理显示可以进 VRChat 了，引导校准正在录制微笑，镜前调参列出视线、面部和舌形开关，系统诊断指出追踪信号待检查" width="100%" />
  <br />
  <sub>四个页面：模块管理、引导校准、镜前调参、系统诊断。截图使用示例数据。</sub>
</div>

<br />

- **模块管理**：选好头显，一键安装或更新，自动匹配 VRCFT 的版本和位置（Steam 版、微软商店版、自选目录）。其他 PICO 模块会先备份，可以回滚，Virtual Desktop 模块不会动。只有你点**检查更新**时，它才会访问 GitHub，并支持在软件内直接下载、校验 SHA-256 并自动替换重启更新 Studio 自身。
- **引导校准**：跟着 3D 角色做十个表情，约 54 秒。提示音会告诉你什么时候做、什么时候放松，不用盯着窗口。第一步视线没看正时，会自动重录一次。完成后一键应用成个人精校，也可以导出匿名数据包。
- **镜前调参**：站在 VRChat 镜子前拨开关，约 200 毫秒就能看到变化，不用重启 VRCFT。视线偏了就点**一键直视居中**，倒数 3 秒后重新学习；效果满意就点**固化并关闭自动校准**。
- **系统诊断**：四项只读检查，看 PICO Connect 设置、追踪信号、主程序与模块、实时配置。没有信号时，直接说出原因和下一步。诊断报告不含本机路径、账户名和网络地址。
- **新手指引和更新公告**：第一次打开时，用四步带你走到镜子前；升级后，先告诉你改了什么。两者都能从标题栏重新打开。

---

## 三种校准模式

| 模式 | 做什么 | 适合 |
| :--- | :--- | :--- |
| **自动通用**（`Auto`，默认） | 每次佩戴花 2–3 秒，学会你放松时的眼睑、视线中心、下巴和嘴型 | 大多数人，尤其是几个人轮流戴 |
| **个人精校**（`Personal`） | 使用固定下来的参数，不再自动学习。来自一键固化或引导校准 | 只有你自己戴 |
| **原始信号**（`Raw`） | 直接输出头显信号，不做处理 | 在镜子前对比效果 |

- **什么时候会重新学习**：自动通用在信号断开 5 秒以上，或你点**一键直视居中**之后，会重新学习。眼部和脸部可以分别关闭（`AutoEye`、`AutoFace`）。
- **固化前后效果一致**：自动学到的数值只有在你点固化时才会写进设置。想还原，切回自动通用或点**恢复备份**。
- **静息下巴读数偏高**：超过[你那款头显的上限](#两款头显两个模块)时，自动脸部校准可能一直锁不住。Studio 会提醒你改用引导校准。
- **手动编辑**：设置文件在 `%APPDATA%\VRCFaceTracking\`，保存后立即生效，不用重启。
- **旧版设置**：v1.3.0 及更早版本留下的 PICO Space Pro 设置，没改过的会自动换成自动通用；改过的会原样保留（`Legacy`），不会被悄悄覆盖。

---

## 跨人零配置自校准实测

两位用户各录了一段 PICO Space Pro 数据（PICO Connect 20.6.7 TMP，90 Hz），再送进编译好的模块回放。两个人放松时的读数差得很远：用户 A 的 `EyeBlink` 是 `0.124`，用户 B 是 `0.314`；`MouthRollLower` 分别是 `0.190` 和 `0.516`。按一个人调好的固定参数，换个人戴就会半闭眼、视线朝下、嘴角乱动。所以自动通用会重新学习每一位佩戴者。

<div align="center">
  <img src="docs/images/universal-benchmark-zh.png" alt="用户 A 与用户 B 的 90 Hz 回放对比图，数值见下表" width="100%" />
</div>

<br />

| 实测项目 | 之前 | 自动通用 |
| :--- | :--- | :--- |
| 放松时的睁眼开度（用户 B） | `0.665` | **`1.000`**，闭眼仍是 `0.000` |
| 放松时的垂直视线误差（用户 A / B） | `0.092` / `0.356` | **`0.000`** / **`0.033`** |
| 放松时嘴部误触发的帧数（用户 B） | `316 / 316` | **`0 / 176`** |
| 大笑时的睁眼开度（用户 A / B） | `0.729` / `0.518` | **`0.997`** / **`0.842`**，真眨眼仍是 `0` |
| 嘴部左右两侧同时动作的帧数 | `3,133` | **`0`** |

*测于 v1.4.0。「之前」指 v1.1.1；大笑一行指关闭笑眼防眯补偿，最后一行指原始信号。持续大笑 10 秒，学到的基线没有漂移。v1.4.0 之后，自动通用只改过一处：接受更高的静息下巴读数。*

---

## 信号处理架构

<div align="center">
  <img src="docs/images/pipeline-architecture.png" alt="信号处理流程图：PICO Connect 数据、会话自适应、头显参数、VRCFaceTracking 四步，文字说明见下" width="100%" />
  <br />
  <sub>从左到右：接收 PICO Connect 数据 → 学会这次佩戴的静息状态 → 套用头显参数 → 写入 VRCFaceTracking。</sub>
</div>

<br />

- **处理时不分配内存**：从解码到输出，处理每一帧都不分配托管内存，测试里有专门检查。
- **一套核心，两个独立 DLL**：共享源码分别编译进两个模块，没有复制代码，也没有需要宿主解析的公共程序集。测试会用 VRCFT 5.2 自己的加载代码同时加载两者。
- **两种数据包**：`StreamingHeader16`（UDP `29765`，912 字节）和 `StreamingBodyOnly`（UDP `29763`，892 字节），默认只监听本机，并用 `POLO` 应答 PICO Connect 的 `MARCO` 心跳。PICO 4 Pro 模块还接受只含 72 个权重的数据包（288 字节），没有时间戳也能工作。
- **只写自己负责的通道**：VRCFT 分给模块哪些通道，就只写哪些。没有实测瞳孔时，6.0+ 输出 `0`，5.x 输出中性的 `3.5`。
- **外部舌头方向**：可以接收 `TJR1` / `TJR2` 数据（UDP `127.0.0.1:45682`），默认关闭。
- **300 多项自动测试**：覆盖两个模块、Space Pro 与 v1.4.1 的一致性、两种 .NET 运行时、不同佩戴者、长时间保持表情、热重载和断线恢复。

---

## 社区校准数据投稿

每个人的眼型、脸型和佩戴角度都不一样。你的录制能让默认参数适合更多人，PICO 4 Pro 的数据尤其欢迎。

1. 打开 Studio 的**引导校准**。如果 VRCFT 正在运行，先点**关闭 VRCFT**，让出追踪端口。
2. 跟着 3D 角色做完十个表情，约 54 秒。
3. 点**导出匿名数据包**，把 `psp_calibration_<时间戳>.zip` 或 `p4p_calibration_<时间戳>.zip` 发到：

> **投稿邮箱**：`gucenfang@icloud.com`<br />
> **建议主题**：`[PSP 校准数据]` 或 `[P4P 校准数据]`，可以附上昵称

**隐私**：数据包里只有面捕数值、时间数据、动作标签、头显型号和软件版本，**没有**视频、音频、用户名、电脑名或 IP 地址，也只用来改进本项目的校准参数。

---

## 常见问题

<details>
<summary><strong>1. VRCFT 显示 <code>No Modules Loaded</code>，日志里有 <code>System.Runtime, Version=10.0.0.0</code></strong></summary>

你的 VRCFT 是 **5.2.x（`.NET 7`）**，但装的是 `net10.0` 模块。换成同一款头显的 **`net7.0`** ZIP 就好，也可以让 Studio 重新安装，它会自动选对版本。

</details>

<details>
<summary><strong>2. Studio 打不开</strong></summary>

- **Windows 提示拦截**：右键 `PspCalibrationStudio.exe` → **属性** → 勾选底部的**解除锁定**，或在杀毒软件里放行。
- **提示缺少 WebView2**：按提示下载安装 Microsoft Edge WebView2，再重试。
- **双击后没有任何窗口**：多半是 Windows 10 缺少更新，事件查看器里会看到 `0x80131506`。请下载最新版 Studio，或先装完 Windows 更新。VRCFT 6.0 同样基于 .NET 10，如果它也打不开，请更新 Windows。

</details>

<details>
<summary><strong>3. 视线偏了，或者放松时脸还在动</strong></summary>

- **视线偏了**：在 Studio 的**镜前调参**点**一键直视居中**，倒数时放松平视正前方。不用 Studio 的话，重启 VRCFT 就会重新学习。
- **放松时脸还在动**：先放松几秒，让自动脸部基线学完。如果一直锁不住，可能是静息下巴读数偏高，用**引导校准**生成个人精校即可。

</details>

<details>
<summary><strong>4. 两款头显都有，或者从一款换到另一款</strong></summary>

用 Studio 时，在**模块管理**选好头显再安装。另一个模块会移到备份，两边的设置都会保留，点**恢复**按钮就能换回来。如果手动装了两个模块，Studio 会提醒你，并可以一键只留一个。

不用 Studio 时，先在 VRCFT 的 Module Registry 卸载另一个模块，重启 VRCFT，再导入当前头显的 ZIP。

</details>

<details>
<summary><strong>5. 以前装过 2.0.0 内部测试版，Studio 没有提示更新</strong></summary>

正式版的版本号比测试编号 `2.0.0` 低，所以不会自动提示。在**模块管理**里点一次**重装内置版**，就能换成正式版。

</details>

<details>
<summary><strong>6. 历史版本</strong></summary>

完整说明见 [Releases](https://github.com/Dmao233/VRCFT-PicoSpacePro/releases)。

- **`v1.5.3`**：Studio 支持软件内一键自更新（应用内下载进度、SHA-256 与旧版 Win10 非 CET 校验、无脚本原生原子替换重启与失败自动回滚，保留手动下载兜底），发布产物新增 `SHA256SUMS.txt`。
- **`v1.5.2`**：Studio 深色界面与虚拟房间背景改版，新增细粒度 UDP 无信号诊断与安全的 PICO Connect 修复流程，修复旧版 Windows 10 的 CET 启动兼容问题，引导校准新增静息视线复测与中位数/MAD 稳健拟合，PICO Space Pro 自动校准静息下巴上限由 `0.24` 提升至 `0.28`。
- **`v1.5.1`**：Studio 标题栏新增 GitHub Star 入口，启动异常时显示说明并写入日志，能自动识别标准版和微软商店版 VRCFT 的目录。
- **`v1.5.0`**：推出 PICO 4 Pro 专属模块，左右眼独立追踪，面部按下方相机调校；Studio 支持两款头显切换与自动备份。
- **`v1.4.1`**：眼部与脸部自动校准可以分别开关，新增一键固化、新手指引与更新公告。
- **`v1.4.0`**：上线 2–3 秒会话自校准，Studio 整合模块管理、3D 引导校准、镜前调参与系统诊断。
- **`v1.3.0`**：推出独立的 `.NET 10` 单文件采集工具 `PspCalibrationStudio.exe`。
- **`v1.2.0`**：推出不需要 Python 的 Windows 图形化采样器。
- **`v1.1.1`**：`net7.0` 与 `net10.0` 使用各自的更新地址，安装器能识别自选目录和微软商店版。
- **`v1.1.0`**：上线临界阻尼眼动平滑、双眼联动、单眼闭合锁存与嘴部左右防串扰。
- **`v1.0.1`**：首个公开版本，支持 `net10.0` / `net7.0`，提供 Windows 一键安装与回滚包。

</details>

<details>
<summary><strong>7. 从源码构建与打包</strong></summary>

需要 `.NET 10 SDK`、`Python 3` 和 `Node.js 20.19+`（用来构建 Studio 界面）。VRCFT 的引用程序集不在仓库里，放置方法见 [AGENTS.md](AGENTS.md)。

```bash
# 1. 编译，并运行全部测试（300 多项）
dotnet build VRCFT-PicoSpacePro.sln -c Release
dotnet test VRCFT-PicoSpacePro.sln -c Release

# 2. 构建 Studio 界面，并生成全部 6 个发布包
./tools/package.sh
```

产物在 `artifacts/`：

- `PspCalibrationStudio-win-x64.zip`：Studio 桌面应用（可选）
- `VRCFT-PicoSpacePro-Windows-OneClick.zip`：PICO Space Pro 批处理安装与回滚包
- `VRCFT-PicoSpacePro-net10.0.zip`、`VRCFT-Pico4Pro-net10.0.zip`：VRCFT 6.0 / 5.4.5+ 的模块包
- `VRCFT-PicoSpacePro-net7.0.zip`、`VRCFT-Pico4Pro-net7.0.zip`：VRCFT 5.2.x 的模块包

</details>

---

## 许可证与声明

- **作者**：[Dmao233](https://github.com/Dmao233)
- **开源协议**：本项目源代码采用 [**MITNC-1.0**（`LicenseRef-MITNC-1.0`，MIT + NO CLAUDE）](LICENSE) 协议发布。
- **独立项目声明**：本项目是独立的社区模块，不是 VRCFaceTracking 或 PICO 的官方项目，与两者及字节跳动均无隶属关系。
- **VRCFaceTracking 图标**：本 README 中的图标来自 [benaclejames/VRCFaceTracking](https://github.com/benaclejames/VRCFaceTracking)（Apache-2.0，Copyright 2024 benaclejames），仅用于标明本模块所依附的宿主程序，详见 [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt)。
- **头显图片与商标**：模块图标和本页配图里的头显是 PICO 官方产品图。PICO Space Pro 的图来自本地 PICO Connect 客户端资源，PICO 4 Pro 的图沿用社区 2023 年 VRCFT 模块所用的那张。商标与产品外观归 PICO 所有。
