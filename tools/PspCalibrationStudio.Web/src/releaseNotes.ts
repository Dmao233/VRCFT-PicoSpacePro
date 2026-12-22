import { BellRing, Box, Eye, Lock, MonitorCheck, ScanFace, SlidersHorizontal, Sparkles, type LucideIcon } from "lucide-react";

type Text = { en: string; zh: string };
export type LocalRelease = {
  version: string;
  title: Text;
  lead: Text;
  items: { icon: LucideIcon; title: Text; body: Text }[];
};

/** Newest first. The first entry must describe the version being built. */
export const releases: LocalRelease[] = [
  {
    version: "1.4.1",
    title: { en: "Calibrate once, then keep it", zh: "校准一次，就此固定" },
    lead: {
      en: "If only you wear this headset, calibrating once or twice is enough. Studio can now hold on to a good fit.",
      zh: "头显只有你一个人戴的话，校准一两次就够了。现在可以把满意的效果直接固定下来。",
    },
    items: [
      {
        icon: Lock,
        title: { en: "Save and lock", zh: "一键固化当前校准" },
        body: {
          en: "One click in Tuning saves what Auto has learned as your Personal profile and turns automatic calibration off. Your avatar looks the same before and after.",
          zh: "在「镜前调参」点一下，就能把自动校准学到的结果存为个人精校，并关闭自动校准。固化前后，虚拟形象的效果保持一致。",
        },
      },
      {
        icon: Eye,
        title: { en: "Eyes and face, separately", zh: "眼部与脸部分开校准" },
        body: {
          en: "Auto eye calibration has its own switch. Turning it off leaves the face baseline as it is.",
          zh: "新增「自动眼部校准」开关，关掉它不会影响已经学好的脸部基线。",
        },
      },
      {
        icon: Sparkles,
        title: { en: "A guide for the first launch", zh: "首次使用有新手指引" },
        body: {
          en: "Four short steps from installing the module to your first mirror. Reopen it from the title bar at any time.",
          zh: "从安装模块到第一次照镜子，一共四步。之后随时可以从标题栏重新打开。",
        },
      },
      {
        icon: BellRing,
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
        icon: ScanFace,
        title: { en: "Automatic fit in 2–3 seconds", zh: "2–3 秒自动适配" },
        body: {
          en: "Learns your resting eyelids, gaze center and mouth each session, and does not drift while you hold a smile.",
          zh: "每次佩戴自动学习睁眼底噪、视线中心和静息嘴型，长时间保持笑容也不会漂移。",
        },
      },
      {
        icon: Sparkles,
        title: { en: "Calibration with a 3D avatar", zh: "3D 角色示范校准" },
        body: {
          en: "Copy ten expressions in about 50 seconds to build a Personal profile.",
          zh: "跟着示范做十个表情，约 50 秒即可生成个人精校。",
        },
      },
      {
        icon: SlidersHorizontal,
        title: { en: "Live tuning at a mirror", zh: "镜前实时调参" },
        body: {
          en: "Changes reach VRChat in about 200 ms, without restarting VRCFT.",
          zh: "调整约 200 毫秒后在 VRChat 中生效，不用重启 VRCFT。",
        },
      },
      {
        icon: MonitorCheck,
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
        icon: Box,
        title: { en: "One file, nothing to install", zh: "单文件，免安装" },
        body: {
          en: "PspCalibrationStudio.exe runs without Python or a separate .NET runtime.",
          zh: "PspCalibrationStudio.exe 开箱即用，无需 Python，也不用另装 .NET。",
        },
      },
      {
        icon: Eye,
        title: { en: "Live signal preview", zh: "实时信号预览" },
        body: {
          en: "Watch gaze, eyelids and mouth respond before you record.",
          zh: "录制前就能看到视线、眼睑和嘴部的实时读数。",
        },
      },
    ],
  },
];
