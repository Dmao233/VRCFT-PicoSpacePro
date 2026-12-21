# VRCFT-PicoSpacePro

**简体中文** | [English](README.md)

[![License: MITNC-1.0](https://img.shields.io/badge/License-MITNC--1.0-red.svg)](LICENSE)
[![Version: v1.3.0](https://img.shields.io/badge/Release-v1.3.0-38BDF8.svg)](https://github.com/Dmao233/VRCFT-PicoSpacePro/releases)

专为 **PICO Space Pro**（PICO OS 6 / PICO Connect 20.x）打造的 **[VRCFaceTracking](https://docs.vrcft.io/)** 眼动与面部追踪模块，原生双目标编译支持 **VRCFT 6.0 / 5.4.5+（`.NET 10`）** 与 **VRCFT 5.2.x（`.NET 7`）**，开箱内置 PICO Space Pro 头显模块卡片图标，并提供**零依赖 Windows 一键安装与安全回滚包**。

---

## 快速上手（4 步完成安装与实时调参）

![VRCFT-PicoSpacePro 4 步快速上手与实时调参指南](docs/images/quickstart-workflow.png)

### 方式一：Windows 一键安装包（推荐，零 Python 依赖）

1. 前往 [Releases](https://github.com/Dmao233/VRCFT-PicoSpacePro/releases) 下载 **`VRCFT-PicoSpacePro-Windows-OneClick.zip`**。
2. **先完整解压**到一个普通文件夹（请勿在压缩软件预览窗口里直接双击）。
3. 双击运行 **`Install_OneClick.bat`**，脚本会自动完成以下全部操作：
   - 检测并提示安全关闭正在运行的 `VRCFaceTracking` 进程（关闭前先记录进程路径以精准识别版本），避免 DLL 占用；
   - 自动扫描运行中进程目录、各盘符根目录自定义安装（如 `C:\VRCFaceTracking`、`D:\VRCFaceTracking`）、Steam 库、AppData / Program Files、快捷方式、SteamVR `appconfig.json` 与 `%APPDATA%\VRCFaceTracking\Logs\` 日志版本，精准识别 **VRCFT 6.0 / 5.4.5+ (`net10.0`)** 或 **VRCFT 5.2.x (`net7.0`)**（同时支持检测 Microsoft Store MSIX 数据目录；未检测到或多版本冲突时绝不盲选 `net10.0`）；
   - 安全扫描 `%APPDATA%\VRCFaceTracking\CustomLibs` 下冲突的旧版 PICO 模块（`Pico4SAFT` / `UnifiedPicoModule`），**移入 `%APPDATA%\VRCFaceTracking\Backup\ReplacedPicoModules_<时间>\` 备份（绝不删除，且绝不触碰 VirtualDesktop）**；
   - 安装 `v1.3.0` 模块（已内置 PICO Space Pro 头显图标），并初始化 `%APPDATA%\VRCFaceTracking\PicoSpaceProConfig.json`（若已有个人配置默认保留不覆盖）；
   - 自动检查并备份 PICO Connect / PICO Connect TMP 的 `settings.json`，确保 `lab.faceTrackingMode = 1` 且 `lab.faceTrackingTransferProtocol = 2`。
4. 连接 PICO Space Pro -> **启动 SteamVR** -> 打开 **VRCFaceTracking**，确认主页 **PICO Space Pro** 卡片的 Eye & Face 亮绿灯即可使用。

### 方式二：在 VRCFaceTracking 内手动导入 ZIP

如果你更习惯手动安装，请在 [Releases](https://github.com/Dmao233/VRCFT-PicoSpacePro/releases) **严格按你的 VRCFaceTracking 版本**下载对应的独立模块包：
- **VRCFaceTracking 6.0 / 5.4.5+（Steam 版 / `.NET 10`）** -> `VRCFT-PicoSpacePro-net10.0.zip`
- **VRCFaceTracking 5.2.x（旧版 / `.NET 7`）** -> `VRCFT-PicoSpacePro-net7.0.zip`

> **重要提示**：在 **VRCFT 5.2.x** 上误装 `net10.0.zip` 会导致首页显示 `No Modules Loaded` 且日志报错 `Could not load file or assembly 'System.Runtime, Version=10.0.0.0'`。VRCFT 5.2.x 用户请务必选择 `net7.0.zip`（自 `v1.1.1` 起，两个版本的 `module.json` `DownloadUrl` 已严格隔离到各自 TFM，不再发生跨版本自动更新覆盖）。

打开 VRCFaceTracking -> **Module Registry** -> **从 `.zip` 安装模块**（或直接解压到 `%APPDATA%\VRCFaceTracking\CustomLibs\6f3e2b9a-8c41-4d75-b2e0-91a4d7c3f812\`），并确保已卸载或禁用旧版 PICO 模块后重启 VRCFT。

### 卸载与一键回滚

如需卸载本模块或恢复之前备份的旧版 PICO 模块：
- 双击一键包中的 **`Uninstall_Rollback.bat`**（或在终端运行 `tools/installer/uninstall.ps1`）。
- 脚本会移除 `VRCFT-PicoSpacePro` 目录，自动定位 `%APPDATA%\VRCFaceTracking\Backup\ReplacedPicoModules_*` 中最近一次备份并询问是否一键还原回 `CustomLibs`，默认保留你的个人配置文件 `PicoSpaceProConfig.json`。

---

## 为什么要为 PICO Space Pro 单独定制模块？

![PICO Space Pro 实采校准前后对比与 TongueShaper 波形](docs/images/before-after-calibration.png)

基于真机 **PICO Space Pro + PICO Connect 20.6.7 TMP**（`StreamingHeader16`，UDP `29765`，~90 Hz）的 3,156 帧（10 阶段）实采分析，通用 PICO 模块存在 5 类未校正的系统性特征：

| 真机实采特征 | VRChat 中的原生表现 | `VRCFT-PicoSpacePro` 的处理方式 |
| :--- | :--- | :--- |
| **44/52 通道存在显著静息零点漂移**（如 `MouthShrugUpper=0.336`、`MouthPucker=0.283`、`MouthClose=0.254`、`JawOpen=0.120`） | 放松时人物嘴巴始终微撅/紧绷、脸颊微抬 | 分通道静息零点扣除 + 死区平滑重缩放（静息归 `0.000`，同时保留完整 `1.0` 动态范围） |
| **恒定 `EyeBlink` 静息底噪（`0.1235`）** | 正常睁眼时人物呈半闭眼/困倦状态 | 重映射 `[BlinkOpenThreshold=0.125, BlinkClosedThreshold=0.85]` 并采用线性 `OpennessGamma=1.0`：静息睁眼度恢复 **`1.000`**，半眨眼平滑跟随，闭眼干净归 **`0.000`** |
| **垂直视线严重偏弱**（`EyeLookUp` 峰值仅 `0.345`，扣除 `0.104` 底噪后净幅仅 `0.24`） | 抬头看上方时眼球几乎不动 | 拮抗通道直接差分抵消共模底噪（支持差分 `GazeRestOffsetX/Y` 与极轻 `GazeDeadzone=0.003`），再施加水平/向上/向下独立增益（向上峰值 `+0.302 -> +0.750`） |
| **左右峰值不对称与弱通道**（如 `EyeWideL=0.798` vs `R=0.567`、`MouthSmileL=0.526` vs `R=0.659`、`MouthFunnel=0.243`） | 微笑歪嘴、挑眉高低不齐、嘟嘴/鼓腮无力 | 分通道非线性 Gamma/Gain 曲线 + 软左右对称混合（内置 `MaxDeltaForBlend` 保护，不抹平单眼眨眼/刻意歪嘴） |
| **`TongueOut` 近二值阶跃**（`0.004 -> 0.958 -> 1.0`，316 帧中仅 11 帧落在 `[0.2, 0.8)`） | 吐舌瞬间弹入弹出，短丢帧时频繁闪烁 | 非对称上升/下降平滑包络 + 短丢帧 Hold 保持窗口（平滑过渡帧 **`11 -> 29`**） |

### `v1.3.0` 新特性：独立 Windows WPF 桌面应用 `PspCalibrationStudio.exe`

- **独立零依赖单文件桌面应用（`PspCalibrationStudio-win-x64.zip` -> `PspCalibrationStudio.exe`）**：基于 `.NET 10` WPF（`net10.0-windows`、`win-x64` 自包含单文件发布）并内置定制多分辨率应用图标（`app_icon.ico` / `app_icon_512.png`），无需安装 `.NET` 运行时或 Python，双击即用。
- **实时 2D 眼动/眼睑可视化画布 + 8 通道实时条**：深色工作室分栏界面，左侧实时绘制左右眼圆形瞄准框、发光青色虹膜/瞳孔视线点与随眨眼平滑闭合的上下眼睑幕帘，右侧以 ~30 Hz 刷新 8 通道核心权重条（左右闭眼、视线上下/左右、张嘴、微笑、撅嘴、鼓腮、吐舌）。
- **一键关闭 VRCFT + UDP 29765 自动重绑**：自动检测运行中的 `VRCFaceTracking` 进程并提供红色 **「关闭 VRCFT / Stop VRCFT」** 按钮；无论通过按钮还是手动关闭 VRCFT，端口都会在 1 秒内自动重绑接管。
- **10 步引导录制 + 自动打包 ZIP**：标准 10 阶段双语引导（支持单步重录与取消、0 帧保护），完成后自动在 `captures\psp_calibration_<时间戳>.zip` 生成与 `tools/PspReplayCalibrator` 100% 兼容的校准压缩包。

### `v1.2.0` 新特性：零 Python 依赖 Windows WPF 图形化校准采样器

- **开箱即用的原生 Windows 图形化采样器（`calibration\Sample_For_Calibration.bat` -> `Sample_For_Calibration.ps1`）**：基于系统内置 Windows PowerShell 5.1+ 与 WPF 构建，无需安装 Python 或任何第三方依赖。
- **实时端口体检与可视化进度条**：自动检测正在运行的 `VRCFaceTracking` 进程并在顶部提供一键 **「关闭 VRCFT / Stop VRCFT」** 按钮自动释放 UDP `29765`；内置 `MARCO\0` -> `POLO` 心跳应答与 8 通道实时进度条（左右闭眼、视线上下/左右、张嘴、微笑、撅嘴、鼓腮、吐舌），深色大字排版在 VR 桌面视图下同样清晰可读。
- **10 步引导录制 + 一键自动打包 ZIP**：支持单步重录与取消，自动输出与 `PspReplayCalibrator` 100% 兼容的 `.jsonl` / `.summary.json` / `.report.md` 并打包为 **`psp_calibration_<时间>.zip`**，附带一键打开文件夹并选中 ZIP 与复制投稿邮箱按钮。

### `v1.1.1` 修复：VRCFT 5.2.x（`net7.0`）打包隔离与安装器宿主探测加固

- **修复跨 TFM 自动更新覆盖问题（`module.json` `DownloadUrl`）**：`VRCFT-PicoSpacePro-net7.0.zip` 与一键包 `payload/net7.0/module.json` 现严格指向 `VRCFT-PicoSpacePro-net7.0.zip`（`net10.0` 包指向 `net10.0.zip`），避免 VRCFT 5.2.x 启动自动更新时误拉取 `net10.0` 覆盖导致无法加载。
- **加固 `install.ps1` 宿主版本探测**：关闭进程前自动记录 `VRCFaceTracking` 进程路径，新增全盘符根目录自定义路径（如 `C:\VRCFaceTracking`、`D:\VRCFaceTracking`）、快捷方式、SteamVR `appconfig.json`、Microsoft Store MSIX 数据目录及 `%APPDATA%\VRCFaceTracking\Logs\` 日志版本解析；无法唯一识别时**绝不静默默认选 `net10.0`**。
- **永久自动化 `net7.0` 程序集引用守卫**：新增单元测试与打包期元数据校验门禁，确保 `net7.0` 产物永不泄漏 `System.Runtime, Version=10.0.0.0` 或任何 `.NET 8+` `System.*` 引用。

### `v1.1.0` 旗舰眼动引擎与 PICO 固件缺陷防护升级

- **双态临界阻尼 30 Hz 阶跃平滑引擎（`Eye.Dynamics`）**：采用解析闭式临界阻尼二阶弹簧（`zeta = 1.0`）配合扫视（`22 Hz`）/ 注视（`6.5 Hz`）双态速度步进门控，从数学上保证 **0% 超调（零果冻眼）**、断流 `>150 ms` 自动无速度重置；在 3,156 帧真机实采中将 `eye_gaze` 最大单帧跳变由 `0.629` 降至 **`0.268`（-57.4%）**，同时保持 1 帧即时扫视响应。
- **共轭视线 + 聚散限幅与克制型眼睑-视线联动（`Eye.Conjugate`、`Eye.EyelidGazeCoupling`）**：合并共轭运动（垂直方向强共轭 `0.80` 大幅削弱单眼噪声）并将水平聚散差限幅在 `MaxVergenceDelta = 0.15` 内，保留近镜自然聚散同时杜绝斗鸡眼/外斜视漂移；新增克制型向下看眼睑跟随（默认 `DownwardDroopWeight = 0.12`，可热重载设为 `0.0` 完全关闭），不与模型自带 EyeLook 冲突。
- **严格门控自适应基线追踪（`Eye.AdaptiveBaseline`）**：仅在中心注视、视线稳定、双眼平静睁开且面部无表情活动连续 `>= 1.5 s` 时，以极慢时间常数（`tau = 25 s`）和硬护栏（视线 `±0.06`、眨眼底噪 `±0.04`）自动抵消头显位移引起的微漂移，绝不吞噬有意眼神或表情。
- **PICO 固件缺陷专项防护（`Eye.WinkLatch`、`Coupling.MouthLeftRightDifferential`）**：
  - **单眼眨眼塌陷锁存**：当单眼眨眼且睁眼侧看向边缘触发 PICO 固件双侧 `~0.4–0.6` 半闭塌陷时，自动锁存干净的单眼眨眼状态（内置 `4.0 s` 安全超时，双眨眼或双眼睁开即时释放）。
  - **嘴部左右差分防串扰**：消除横向撇嘴时 `MouthLeft` 与 `MouthRight` 同时抬升的对侧串扰（3,156 帧真机实采中串扰帧由 **`594 -> 0`**）。
- **完全向后兼容**：现有 `v1.0.x` 的 `PicoSpaceProConfig.json` 无需修改即可无缝加载并自动应用安全默认值。

---

## 端到端信号处理架构

![VRCFT-PicoSpacePro 端到端信号处理管线架构](docs/images/pipeline-architecture.png)

- **原生 PICO Connect 20.x 协议支持**：
  - `StreamingHeader16`（UDP `29765`，908+ / 912 字节包，`byte[2] == 2` 面捕头，纳秒时间戳去重，兼容 `validity` 全零帧）
  - `StreamingBodyOnly`（UDP `29763`，892 字节直出包）
  - 内置 `MARCO\0` -> `POLO` 心跳应答，默认启用本机回环（`127.0.0.1`）安全限制
- **6 阶段可组合 PSP 信号处理管线**：
  1. 静息零点校准 + 死区重缩放
  2. 分通道非线性 `Gain` / `Gamma` 响应曲线
  3. 软左右对称混合（带 `MaxDeltaForBlend` 单侧动作保护）+ 表情耦合防串扰规则
  4. 眼睑开合度重映射 + 水平/向上/向下独立视线增益
  5. 自适应 **One-Euro** 低通滤波（支持按通道绕过，保持眨眼干脆）
  6. 连续 `TongueOut` 包络整形（55 ms 上升 / 90 ms 保持 / 130 ms 回落）+ 可选外部方向舌头 `TJR1`/`TJR2` UDP 扩展口（`127.0.0.1:45682`，默认关闭）
- **严格宿主兼容性与所有权边界**：
  - **VRCFT 6 瞳孔约定**：VRCFT `>= 6.0` 无实测瞳孔时写入 `0f`（避免误缩瞳），VRCFT `5.x` 写入中性 `3.5f`；
  - 绝不覆写或清零不属于当前模块 `(ownsEye, ownsFace)` 的通道。

---

## 实时 JSON 热重载调参

一键安装会自动在 `%APPDATA%\VRCFaceTracking\PicoSpaceProConfig.json` 创建默认配置（手动安装可复制 [`config/PicoSpaceProConfig.example.json`](config/PicoSpaceProConfig.example.json) 至该路径或 `PicoSpaceProModule.dll` 同目录）。

VRCFaceTracking 运行期间站在 VRChat 镜子前直接修改并保存文件即可在 ~200 ms 内生效，无需重启 VRCFT（若 JSON 语法写错会自动保留上一份有效配置）。内置预设：
- `"PspDefault"` — 基于真机实采拟合的 PICO Space Pro 默认调校
- `"RawNeutral"` — 无增益、无滤波的原始直通模式，便于 A/B 对比

### 个人专属 2 分钟自动校准

每个人的脸型与头显佩戴角度略有差异，也可以录制自己的 10 阶段表情一键生成专属配置：

1. **录制 10 阶段标准表情样本**（录制前暂时关闭 VRCFaceTracking 以释放 UDP `29765`）：
   ```bash
   python tools/psp_face_probe.py sample --out captures
   ```
2. **离线回放并生成专属 `PicoSpaceProConfig.json`**：
   ```bash
   dotnet run --project tools/PspReplayCalibrator -- captures/sample_<timestamp>.jsonl \
     --preset PspDefault \
     --out-config PicoSpaceProConfig.json \
     --out-report captures/my_psp_report.md
   ```
3. 将生成的 `PicoSpaceProConfig.json` 覆盖至 `%APPDATA%\VRCFaceTracking\PicoSpaceProConfig.json` 即可实时生效。

---

## 社区校准数据征集（帮助改进默认预设）

<img src="tools/PspCalibrationStudio/Assets/app_icon_512.png" alt="PspCalibrationStudio 图标" width="72" align="left" style="margin-right: 14px;" />

> **说明**：当前初始默认预设 `PspDefault` 基于单人实采样本拟合而成。由于每个人的脸型、五官比例与头显佩戴角度不同，我们诚邀更多 **PICO Space Pro** 玩家自愿提交匿名数值采样数据，帮助我们统计多人群体分布并持续优化默认预设与信号管线。

<br clear="left" />

### 隐私承诺
- 独立桌面应用 **`PspCalibrationStudio.exe`**、一键包内置图形化采样器（`calibration\Sample_For_Calibration.bat`）与可选命令行脚本（`tools/psp_face_probe.py`）**仅记录 52+20 维纯数值表情权重与脱敏时间/协议头标签**（仅保留 `loopback` / `peer` 标记），**绝不包含任何 IP 地址、照片、视频、音频、用户名或本机设备信息**。
- 提交的采样数据**仅用于校准与改进本开源模块的默认预设与信号处理算法**，绝不二次分发或用于任何其他用途。

### 3 步提交方式（独立 `.exe` 双击即用，零依赖）
1. 前往 [Releases](https://github.com/Dmao233/VRCFT-PicoSpacePro/releases) 下载 **`PspCalibrationStudio-win-x64.zip`** 并解压得到 **`PspCalibrationStudio.exe`**（也可使用一键安装包内的轻量脚本 `calibration\Sample_For_Calibration.bat`）。
2. 连接 PICO Space Pro 并确保 **SteamVR** 正在运行。双击运行 **`PspCalibrationStudio.exe`**（若 VRCFaceTracking 正在运行，直接点击右上角红色 **「关闭 VRCFT」** 按钮，1 秒内自动接管 UDP `29765`）；确认左侧 2D 眼动画布与右侧 8 条实时进度条正常跳动后，点击 **「开始 1 分钟采样」** 按界面提示完成 10 步标准表情录制。
3. 录制完成后，应用会自动将 `.report.md`、`.summary.json` 与 `.jsonl` 打包为 **`captures\psp_calibration_<时间>.zip`**，点击界面上的 **「打开文件夹（选中 ZIP）」** 与 **「复制投稿邮箱」** 即可发送：
   - **投稿邮箱**：`gucenfang@icloud.com`
   - **建议邮件标题**：`[PSP Calibration] <PICO Connect 版本> / <可选备注>`
   - 或直接通过本仓库的 [GitHub Issues](https://github.com/Dmao233/VRCFT-PicoSpacePro/issues) 附件提交。（进阶用户仍可使用命令行回退方案：`python tools/psp_face_probe.py sample`。）

---

## 常见问题排查（FAQ）

<details>
<summary><b>0. VRCFT 5.2.x 主页显示 <code>No Modules Loaded</code>，日志报错 <code>Could not load file or assembly 'System.Runtime, Version=10.0.0.0'</code>？</b></summary>

- 这说明在 **VRCFT 5.2.x（`.NET 7`）** 上误装了仅适用于 VRCFT 6.0 / 5.4.5+ 的 **`net10.0`** 版本（或旧版 `v1.1.0` 被 VRCFT 自动更新覆盖成了 `net10.0`）。
- **解决方法**：下载 **`v1.1.1+`**，重新运行 `Install_OneClick.bat` 并选择 **`[2] VRCFT 5.2.x (net7.0)`**（或手动导入 `VRCFT-PicoSpacePro-net7.0.zip`），重启 VRCFaceTracking 即可。
</details>

<details>
<summary><b>1. VRCFaceTracking 里模块已加载，但眼动/面捕没有数值变化？</b></summary>

- **请确认已启动 SteamVR**：PICO Connect 20.x 只有在 SteamVR 运行且串流会话激活时，才会向本地 UDP `29765` 发送面捕数据包；仅连接 PICO Connect 桌面而不开 SteamVR 时不会有数据流。
- 检查 PICO Connect 设置中是否已开启面部追踪（VRCFT 兼容模式）。
</details>

<details>
<summary><b>2. 为什么 PICO Connect 的 <code>faceTrackingMode</code> 必须设为 <code>1</code> 而不是 <code>2</code>？</b></summary>

- 在 Windows 版 **PICO Connect TMP 20.6.7** 上，将 `lab.faceTrackingMode` 设为 `2` 会被客户端自动重置回 `0`（完全关闭面捕）。
- 请保持 `lab.faceTrackingMode = 1` 且 `lab.faceTrackingTransferProtocol = 2`（一键安装脚本会自动为你校验并修正）。
</details>

<details>
<summary><b>3. UDP 29765 端口占用 / 与旧版 PICO 模块冲突怎么办？</b></summary>

- 不要同时启用 `Pico4SAFT`、`UnifiedPicoModule` 与 `VRCFT-PicoSpacePro`，它们都会监听 UDP `29765` 并互相抢占端口。
- 使用 `Install_OneClick.bat` 会自动将旧版 PICO 模块安全移入备份目录（不影响 `VirtualDesktop`）；若手动安装，请先在 VRCFT 中卸载或移出旧版 PICO 模块。
</details>

<details>
<summary><b>4. 如何自定义模块卡片图标？</b></summary>

- `v1.1.0+` 已开箱内置 PICO Space Pro 头显透明图标，无需额外操作。
- 若你想替换为自定义图标，将任意 PNG 放置于 `%APPDATA%\VRCFaceTracking\CustomLibs\6f3e2b9a-8c41-4d75-b2e0-91a4d7c3f812\Assets\space-pro-hmd.png`，模块启动时会自动优先加载该本地文件。
</details>

---

## 从源码构建

1. 安装 [.NET 10 SDK](https://dotnet.microsoft.com/download)。
2. 将宿主参考程序集（`VRCFaceTracking.Core.dll`、`VRCFaceTracking.SDK.dll`，不提交入仓库）放到以下任一路径：
   - 环境变量或 MSBuild 属性 `VrcftSdkRoot`
   - 仓库根目录 `.sdk/`
   - 用户缓存：`~/Library/Caches/VRCFT-SDK`（macOS/Linux）或 `%LOCALAPPDATA%\VRCFT-SDK`（Windows）

   目录结构：
   ```text
   <VrcftSdkRoot>/
     v6.0/
       VRCFaceTracking.Core.dll
       VRCFaceTracking.SDK.dll
     v5.2/
       VRCFaceTracking.Core.dll
       VRCFaceTracking.SDK.dll
   ```
3. 执行双目标构建、测试与四包打包（输出 `net10.0.zip`、`net7.0.zip`、`Windows-OneClick.zip` 与 `PspCalibrationStudio-win-x64.zip`）：
   ```bash
   dotnet build VRCFT-PicoSpacePro.sln -c Release
   dotnet test VRCFT-PicoSpacePro.sln -c Release --no-build
   ./tools/package.sh
   ```

---

## 开源协议与免责声明

本项目代码基于 **[MIT + NO CLAUDE License（`MITNC-1.0`）](LICENSE)**（`SPDX-License-Identifier: LicenseRef-MITNC-1.0`）发布——对除 Anthropic, PBC 及其受限关联实体/管线以外的所有人提供 MIT 风格的宽松授权（注：`MITNC-1.0` 为衍生自 MIT 的源码可用协议 / source-available license，并非 OSI 认证的开源协议）。

本项目为独立社区开源项目，与 PICO、ByteDance 或 VRCFaceTracking 官方无任何隶属、背书或赞助关系。PICO 与 PICO Space Pro 的产品名称及头显外观图像归 PICO / ByteDance 所有，本项目仅将其用于 VRCFaceTracking 非商业社区设备识别展示。
