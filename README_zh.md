# VRCFT-PicoSpacePro

**简体中文** | [English](README.md)

[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)

专为 **PICO Space Pro**（PICO OS 6 / PICO Connect 20.x）打造的 **[VRCFaceTracking](https://docs.vrcft.io/)** 眼动与面部追踪模块，原生双目标编译支持 **VRCFT 6.0 / 5.4.5+（`.NET 10`）** 与 **VRCFT 5.2.x（`.NET 7`）**。

---

## 为什么要为 PICO Space Pro 单独定制模块？

基于真机 **PICO Space Pro + PICO Connect 20.6.7 TMP**（`StreamingHeader16`，UDP `29765`，~90 Hz）的 10 阶段实采分析，我们定位了通用 PICO 模块未处理的 5 类系统性问题：

| 真机实采特征 | VRChat 中的原生表现 | `VRCFT-PicoSpacePro` 的处理方式 |
| :--- | :--- | :--- |
| **44/52 通道存在显著静息零点漂移**（如 `MouthShrugUpper=0.336`、`MouthPucker=0.283`、`MouthClose=0.254`、`JawOpen=0.120`） | 放松时人物嘴巴始终微撅/紧绷、脸颊微抬 | 分通道静息零点扣除 + 死区平滑重缩放（静息归 `0.000`，同时保留完整 `1.0` 动态范围） |
| **恒定 `EyeBlink` 静息底噪（`0.1235`）** | 正常睁眼时人物呈半闭眼/困倦状态 | 重映射 `[BlinkOpenThreshold, BlinkClosedThreshold]`：静息睁眼度恢复 **`1.000`**，闭眼干净归 **`0.000`** |
| **垂直视线严重偏弱**（`EyeLookUp` 峰值仅 `0.345`，扣除 `0.104` 底噪后净幅仅 `0.24`） | 抬头看上方时眼球几乎不动 | 先扣除四向视线静息零点，再独立配置水平/向上/向下增益（向上峰值 `+0.302 -> +0.699`） |
| **左右峰值不对称与弱通道**（如 `EyeWideL=0.798` vs `R=0.567`、`MouthSmileL=0.526` vs `R=0.659`、`MouthFunnel=0.243`） | 微笑歪嘴、挑眉高低不齐、嘟嘴/鼓腮无力 | 分通道非线性 Gamma/Gain 曲线 + 软左右对称混合（内置 `MaxDeltaForBlend` 保护，不抹平单眼眨眼/刻意歪嘴） |
| **`TongueOut` 近二值阶跃**（`0.004 -> 0.958 -> 1.0`，316 帧中仅 11 帧落在 `[0.2, 0.8)`） | 吐舌瞬间弹入弹出，短丢帧时频繁闪烁 | 非对称上升/下降平滑包络 + 短丢帧 Hold 保持窗口（平滑过渡帧 `11 -> 29`） |

---

## 核心特性

- **原生 PICO Connect 20.x 协议支持**：
  - `StreamingHeader16`（UDP `29765`，908+ / 912 字节包，`byte[2] == 2` 面捕头，兼容纳秒时间戳去重，不因 `validity` 全零丢帧）
  - `StreamingBodyOnly`（UDP `29763`，892 字节直出包）
  - 内置 `MARCO\0` -> `POLO` 心跳应答，默认开启本机回环（`127.0.0.1`）安全限制
- **可组合的 PSP 信号处理管线**：
  1. 静息零点校准 + 死区重缩放 + 分通道非线性曲线（`Offset` / `Deadzone` / `Gain` / `Gamma` / `Min` / `Max`）
  2. 软左右对称混合（带单侧大幅动作保护）
  3. 耦合保护规则（张嘴抑制误皱嘴、大笑抑制误抿唇、闭眼保护眯眼、皱眉分离眉心上抬）
  4. 自适应 **One-Euro** 低通滤波（支持按通道绕过，保持眨眼干脆）
  5. 连续 `TongueOut` 包络整形 + 抗闪烁 Hold 保持
  6. **严格遵守 VRCFT 6 瞳孔约定**：VRCFT `>= 6.0` 无实测瞳孔时写入 `0f`（避免错误缩瞳），VRCFT `5.x` 写入中性 `3.5f`
  7. **严格遵守 SDK 通道所有权边界**：绝不修改或清零不属于当前模块 `(ownsEye, ownsFace)` 的通道
- **JSON 实时热重载**：VRChat 镜子前直接编辑 `PicoSpaceProConfig.json` 即可在 ~200 ms 内实时生效，无需重启 VRCFaceTracking（JSON 写错时自动保留上一份有效配置）。
- **预留外部方向舌头扩展口**：可选回环 UDP 接收器（默认关闭，监听 `127.0.0.1:45682`），支持 `TJR1`（64B）/ `TJR2`（80B）协议叠加 `TongueOut/Left/Right/Up/Down/Roll` 及扩展舌形。
- **离线抓包与自动校准工具链**：只读抓包脚本（`tools/psp_face_probe.py`）+ 离线回放与一键配置生成器（`tools/PspReplayCalibrator`）。

---

## 安装方式

1. 前往 [Releases](https://github.com/Dmao233/VRCFT-PicoSpacePro/releases) 下载对应 VRCFaceTracking 版本的压缩包：
   - **VRCFaceTracking 6.0 / 5.4.5+（Steam 版 / `.NET 10`）**：`VRCFT-PicoSpacePro-net10.0.zip`
   - **VRCFaceTracking 5.2.x（`.NET 7`）**：`VRCFT-PicoSpacePro-net7.0.zip`
2. 打开 VRCFaceTracking -> **Module Registry** -> **从 `.zip` 安装模块**（或直接解压至 `%APPDATA%\VRCFaceTracking\CustomLibs\6f3e2b9a-8c41-4d75-b2e0-91a4d7c3f812\`）。
3. 重启 VRCFaceTracking，主页模块卡片将显示为 **PICO Space Pro**。

---

## PICO Connect 20.x 配置说明

在 PICO Connect 设置（或其配置文件）中：
- 设置 **`faceTrackingMode = 1`**（完整眼面捕数据流）。
- 设置 **`faceTrackingTransferProtocol = 2`**（UDP `29765` `StreamingHeader16` 协议）。

> **注意（Windows 版 PICO Connect TMP 20.6.7）：** 请**不要**将 `faceTrackingMode` 设为 `2`——Windows 端 PICO Connect TMP 20.6.7 会自动将 `2` 重置回 `0`（关闭面捕）。请保持 `faceTrackingMode = 1`。

---

## 实时 JSON 热重载调参

将 [`config/PicoSpaceProConfig.example.json`](config/PicoSpaceProConfig.example.json) 复制为以下任一路径：
- `%APPDATA%\VRCFaceTracking\PicoSpaceProConfig.json`
- 或 `PicoSpaceProModule.dll` 同目录下的 `PicoSpaceProConfig.json`

VRCFaceTracking 运行期间直接修改并保存文件即可自动热加载。内置预设：
- `"PspDefault"` — 基于真机实采拟合的 PICO Space Pro 默认调校
- `"RawNeutral"` — 无增益、无滤波的原始直通模式，用于 A/B 对比

---

## 个人专属校准流程

每个人的脸型与头显佩戴角度略有差异，2 分钟即可生成个人专属配置：

1. **录制 10 阶段标准表情样本**（录制前暂时关闭 VRCFaceTracking 以释放 UDP `29765`）：
   ```bash
   python tools/psp_face_probe.py sample --out captures/my_psp_sample.jsonl
   ```
2. **离线回放并自动生成专属 `PicoSpaceProConfig.json`**：
   ```bash
   dotnet run --project tools/PspReplayCalibrator -- captures/my_psp_sample.jsonl \
     --preset PspDefault \
     --out-config PicoSpaceProConfig.json \
     --out-report captures/my_psp_report.md
   ```
3. 将生成的 `PicoSpaceProConfig.json` 放入 `%APPDATA%\VRCFaceTracking\PicoSpaceProConfig.json`（即时生效）。

---

## 可选：提取本机 PICO Connect 头显图标

为确保本仓库 100% 遵守 MIT 开源协议，内置模块图标（`src/VRCFT.PicoSpacePro/Assets/space-pro-hmd.png`）为原创极简 VR 头显剪影。

如果你想在 VRCFaceTracking 卡片上显示本机已安装的 PICO Connect 自带头显图，可在 Windows 上运行：

```bash
python tools/extract-pico-connect-icon.py
```

脚本会只读解析本机 `app.asar` 并提取头显 PNG 到 `%APPDATA%\VRCFaceTracking\CustomLibs\6f3e2b9a-8c41-4d75-b2e0-91a4d7c3f812\Assets\space-pro-hmd.png`，模块启动时会自动优先加载该本地图标。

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
3. 执行双目标构建、测试与打包：
   ```bash
   dotnet build VRCFT-PicoSpacePro.sln -c Release
   dotnet test VRCFT-PicoSpacePro.sln -c Release --no-build
   ./tools/package.sh
   ```

---

## 开源协议与免责声明

本项目基于 [MIT License](LICENSE) 开源。

本项目为独立社区开源项目，与 PICO、ByteDance 或 VRCFaceTracking 官方无任何隶属、背书或赞助关系。
