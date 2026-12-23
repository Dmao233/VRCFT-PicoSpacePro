type Text = { en: string; zh: string };
export type LocalRelease = {
  version: string;
  title: Text;
  lead: Text;
  items: { title: Text; body: Text }[];
};

/** Newest first. The first entry must describe the version being built. */
export const releases: LocalRelease[] = [
  {
    version: "1.5.3",
    title: { en: "In-app Studio self-update", zh: "Studio 支持软件内一键自更新" },
    lead: {
      en: "Update Studio itself in one click: in-app download with progress, SHA-256 and Windows 10 compatibility verification, and automatic replacement with rollback.",
      zh: "无需再去浏览器下载解压包，点击即可在 Studio 内直接下载、校验完整性并自动替换重启，失败时自动回滚。",
    },
    items: [
      {
        title: { en: "One-click in-app self-update", zh: "软件内一键下载、替换并重启" },
        body: {
          en: "Click Update Studio after checking for updates to download with a live progress bar, swap PspCalibrationStudio.exe cleanly without helper batch scripts, and reopen into the new version.",
          zh: "检查更新后直接点「更新 Studio」，即可在应用内带进度条下载，退出后由新程序原生完成替换并自动重启，不再依赖外部批处理脚本。",
        },
      },
      {
        title: { en: "Strict SHA-256 & Windows 10 safety checks", zh: "SHA-256 校验和与旧版 Win10 兼容双重核验" },
        body: {
          en: "Verifies archive SHA-256 (from GitHub release digests and SHA256SUMS.txt), Zip-Slip safety, PE32+ x64 headers, and disabled CET shadow stacks before touching your current executable.",
          zh: "替换原程序前严格校验压缩包 SHA-256、防路径穿越与 PE32+ x64 / 非 CET 标志；任何一项不通过即中止并保持原程序不动。",
        },
      },
      {
        title: { en: "Automatic rollback & manual ZIP fallback", zh: "替换失败自动回滚与手动下载兜底" },
        body: {
          en: "Checks folder write permissions before downloading, automatically restores the previous executable if replacement fails, and keeps Download ZIP available in Release notes.",
          zh: "下载前先检测当前目录是否可写，替换失败时自动恢复原版本；如目录受限，仍可在更新公告中一键打开浏览器手动下载压缩包。",
        },
      },
    ],
  },
  {
    version: "1.5.2",
    title: { en: "Redesigned Studio, clearer diagnostics & safer calibration", zh: "Studio 深色改版、无信号诊断与稳健校准" },
    lead: {
      en: "A redesigned dark Studio interface, finer no-signal diagnostics, older Windows 10 startup compatibility, guided gaze checks and a wider Space Pro resting jaw limit.",
      zh: "带来全新的 Studio 深色界面与虚拟房间背景、细粒度无信号诊断与安全修复、旧版 Windows 10 启动修复、引导校准复测与稳健拟合，以及更宽的 Space Pro 静息下巴上限。",
    },
    items: [
      {
        title: { en: "Redesigned dark Studio & virtual room backdrop", zh: "Studio 深色界面改版与虚拟房间背景" },
        body: {
          en: "Cleaner near-black layout with aligned columns, matching startup window colors with no white flash, and the demonstration avatar standing in a softly blurred dusk room.",
          zh: "采用更克制的近黑三栏排版，WPF 启动窗口底色与页面对齐不再闪白，示范角色置身柔和虚化的暮色房间背景。",
        },
      },
      {
        title: { en: "No-signal UDP diagnostics & safe PICO Connect repair", zh: "无信号 UDP 诊断与 PICO Connect 安全修复" },
        body: {
          en: "Diagnostics now separates no packets, heartbeat-only, all-zero frames, wrong-headset payloads and non-face traffic on UDP 29765/29763. Repairing settings checks whether PICO Connect is running, lets you close-and-repair or quit manually, and reminds you to restart it.",
          zh: "诊断页现可细分无数据、仅心跳包、全零帧、头显模式不匹配与非面捕包；修复 settings.json 前会检测 PICO Connect 是否运行，支持一键关闭并修复或手动退出，并提醒重启以防配置被写回。",
        },
      },
      {
        title: { en: "Older Windows 10 startup & WebView2 guidance", zh: "旧版 Windows 10 启动修复与 WebView2 提示" },
        body: {
          en: "Disabled hardware shadow-stack CET compatibility so the standalone .NET 10 app starts cleanly on unpatched Windows 10 instead of exiting silently with 0x80131506, alongside clearer WebView2 runtime prompts.",
          zh: "关闭硬件影子栈 CET 兼容标志，解决未更新补丁的旧版 Windows 10 上 .NET 10 单文件程序静默闪退（0x80131506）的问题，并完善缺失 WebView2 时的引导提示。",
        },
      },
      {
        title: { en: "Neutral gaze checks & robust personal fitting", zh: "引导校准静息视线复测与稳健拟合" },
        body: {
          en: "Gives 3 s to look back at center and 6 s with four-direction cues for eye gaze, checks neutral gaze centering with auto-retry and confirmation, adds a 3-2-1 recenter countdown, and fits baselines with median and MAD so brief slips do not skew your profile.",
          zh: "放松静息准备延长至 3 秒、四向眼球采集延长至 6 秒并附分向提示，静息看偏或晃动时自动复测并支持二次确认，直视居中增加 3-2-1 倒计时，个人拟合改用中位数与 MAD 抵御偶发抖动。",
        },
      },
      {
        title: { en: "Higher Space Pro resting jaw limit", zh: "PICO Space Pro 静息下巴上限提升至 0.28" },
        body: {
          en: "Raised PICO Space Pro Auto RestJaw limit from 0.24 to 0.28 so wearers with higher resting jaw readings lock onto Auto calibration reliably, with live hints in Studio when readings stay above the limit.",
          zh: "将 PICO Space Pro 自动校准静息下巴上限从 0.24 放宽至 0.28，解决静息下巴偏高导致长期锁不住脸的问题，并在 Studio 中为高于阈值的佩戴者提供实时提示。",
        },
      },
    ],
  },
  {
    version: "1.5.1",
    title: { en: "Quick link to GitHub", zh: "新增 GitHub 星标快捷入口" },
    lead: {
      en: "A small Studio polish release. Both PICO Space Pro and PICO 4 Pro tracking modules remain unchanged from 1.5.0.",
      zh: "一次轻量的 Studio 体验更新。PICO Space Pro 与 PICO 4 Pro 的面捕追踪算法与 1.5.0 完全一致。",
    },
    items: [
      {
        title: { en: "Permanent GitHub Star shortcut", zh: "顶栏常驻 GitHub Star 快捷入口" },
        body: {
          en: "Click the star icon in the title bar at any time to open the project repository in your default browser.",
          zh: "点击顶栏星标图标，随时在默认浏览器中直达项目仓库页面。",
        },
      },
      {
        title: { en: "One-time second-launch reminder", zh: "第二次启动时的一次性轻提醒" },
        body: {
          en: "New users see a single gentle Star reminder on their second launch. Starring or choosing Maybe later dismisses it for good.",
          zh: "新用户在第二次启动时会收到一次轻提醒；点星或选择「下次一定」后永久不再打扰。",
        },
      },
      {
        title: { en: "Startup crash log & native dialog", zh: "启动异常崩溃日志与原生弹窗提示" },
        body: {
          en: "Unexpected startup errors now write to crash.log and show a clear native error dialog with troubleshooting steps instead of exiting silently.",
          zh: "遇到启动或运行异常时自动写入 crash.log 并弹出原生排查提示，不再静默无反应。",
        },
      },
      {
        title: { en: "Smart dual VRCFT folder detection", zh: "双 VRCFT 目录自动识别与快捷切换" },
        body: {
          en: "Automatically picks the active folder when both Standard (%APPDATA%) and Microsoft Store (MSIX) installs exist, with a quick switcher right on the home screen.",
          zh: "同时存在常规/Steam 版与微软商店 MSIX 版目录时，自动优先匹配正在使用的一套，并可在首页直接切换安装目标。",
        },
      },
    ],
  },
  {
    version: "1.5.0",
    title: { en: "PICO 4 Pro gets its own module", zh: "PICO 4 Pro 有了专属模块" },
    lead: {
      en: "Studio now looks after two headsets. PICO Space Pro tracking stays exactly as it was in 1.4.1.",
      zh: "Studio 现在同时支持两款头显。PICO Space Pro 的追踪效果与 1.4.1 完全一致。",
    },
    items: [
      {
        title: { en: "Two eyes that move on their own", zh: "左右眼各自独立" },
        body: {
          en: "The PICO 4 Pro module keeps each eye's own blink and gaze, so winks look crisp and the open eye stays on target.",
          zh: "PICO 4 Pro 模块保留每只眼睛自己的眨眼和视线，单眼眨眼更干脆，睁着的那只也不会被带偏。",
        },
      },
      {
        title: { en: "The whole face, tuned for PICO 4 Pro", zh: "整张脸都为 PICO 4 Pro 调过" },
        body: {
          en: "Learns your resting jaw and mouth in 2–3 seconds, then shapes speech, smiles, cheeks and tongue for its lower camera.",
          zh: "2–3 秒学会你放松时的下巴和嘴型，再按下方相机的特点处理说话、微笑、脸颊和舌头。",
        },
      },
      {
        title: { en: "Pick your headset in Modules", zh: "在模块管理里选头显" },
        body: {
          en: "Each headset has its own module and settings. Switching backs up the other module, and you can go back in one click.",
          zh: "两款头显的模块和配置互不影响。切换时会先备份另一个模块，点一下就能换回来。",
        },
      },
      {
        title: { en: "Captures name the headset", zh: "采集包会注明头显" },
        body: {
          en: "Anonymous calibration ZIPs now say which headset they came from. PICO 4 Pro recordings are especially welcome.",
          zh: "匿名校准数据包会写明来自哪款头显。PICO 4 Pro 的采集数据尤其欢迎投稿。",
        },
      },
    ],
  },
  {
    version: "1.4.1",
    title: { en: "Calibrate once, then keep it", zh: "校准一次，就此固定" },
    lead: {
      en: "If only you wear this headset, calibrating once or twice is enough. Studio can now hold on to a good fit.",
      zh: "头显只有你一个人戴的话，校准一两次就够了。现在可以把满意的效果直接固定下来。",
    },
    items: [
      {
        title: { en: "Save and lock", zh: "一键固化当前校准" },
        body: {
          en: "One click in Tuning saves what Auto has learned as your Personal profile and turns automatic calibration off. Your avatar looks the same before and after.",
          zh: "在「镜前调参」点一下，就能把自动校准学到的结果存为个人精校，并关闭自动校准。固化前后，虚拟形象的效果保持一致。",
        },
      },
      {
        title: { en: "Eyes and face, separately", zh: "眼部与脸部分开校准" },
        body: {
          en: "Auto eye calibration has its own switch. Turning it off leaves the face baseline as it is.",
          zh: "新增「自动眼部校准」开关，关掉它不会影响已经学好的脸部基线。",
        },
      },
      {
        title: { en: "A guide for the first launch", zh: "首次使用有新手指引" },
        body: {
          en: "Four short steps from installing the module to your first mirror. Reopen it from the title bar at any time.",
          zh: "从安装模块到第一次照镜子，一共四步。之后随时可以从标题栏重新打开。",
        },
      },
      {
        title: { en: "Release notes come first", zh: "更新前先看公告" },
        body: {
          en: "Studio shows what changed after an upgrade, and before you download a newer version.",
          zh: "升级后会先告诉你改了什么；检查到新版本时，也会先展示说明再下载。",
        },
      },
    ],
  },
  {
    version: "1.4.0",
    title: { en: "One engine for every face", zh: "换谁戴都合适" },
    lead: {
      en: "The tracking engine learns whoever is wearing the headset, and Studio became one desktop app.",
      zh: "追踪引擎会自动适应当前佩戴者，Studio 也整合成了一个桌面应用。",
    },
    items: [
      {
        title: { en: "Automatic fit in 2–3 seconds", zh: "2–3 秒自动适配" },
        body: {
          en: "Learns your resting eyelids, gaze center and mouth each session, and does not drift while you hold a smile.",
          zh: "每次佩戴自动学习睁眼底噪、视线中心和静息嘴型，长时间保持笑容也不会漂移。",
        },
      },
      {
        title: { en: "Calibration with a 3D avatar", zh: "3D 角色示范校准" },
        body: {
          en: "Copy ten expressions in about 50 seconds to build a Personal profile.",
          zh: "跟着示范做十个表情，约 50 秒即可生成个人精校。",
        },
      },
      {
        title: { en: "Live tuning at a mirror", zh: "镜前实时调参" },
        body: {
          en: "Changes reach VRChat in about 200 ms, without restarting VRCFT.",
          zh: "调整约 200 毫秒后在 VRChat 中生效，不用重启 VRCFT。",
        },
      },
      {
        title: { en: "Install, roll back, diagnose", zh: "安装、回滚与诊断" },
        body: {
          en: "Picks the right build for VRCFT 6.0 or 5.2.x, keeps backups, and checks four links before you play.",
          zh: "自动匹配 VRCFT 6.0 或 5.2.x，安装前先备份，并提供四项使用前检查。",
        },
      },
    ],
  },
  {
    version: "1.3.0",
    title: { en: "Studio becomes a desktop app", zh: "Studio 成为桌面应用" },
    lead: {
      en: "The calibration recorder moved from a script to a standalone Windows program.",
      zh: "校准采集工具从脚本升级为独立的 Windows 程序。",
    },
    items: [
      {
        title: { en: "One file, nothing to install", zh: "单文件，免安装" },
        body: {
          en: "PspCalibrationStudio.exe runs without Python or a separate .NET runtime.",
          zh: "PspCalibrationStudio.exe 开箱即用，无需 Python，也不用另装 .NET。",
        },
      },
      {
        title: { en: "Live signal preview", zh: "实时信号预览" },
        body: {
          en: "Watch gaze, eyelids and mouth respond before you record.",
          zh: "录制前就能看到视线、眼睑和嘴部的实时读数。",
        },
      },
    ],
  },
];
