import { useEffect, useState } from "react";
import { createRoot } from "react-dom/client";
import { AnimatePresence, MotionConfig, motion } from "framer-motion";
import { BookOpen, Minus, Star, X } from "lucide-react";
import { version } from "../package.json";
import { capturing, command, headsets, rpc, useFrame, type Health, type Studio, type StudioState, type T } from "./bridge";
import { Dot, Segmented, SlidingNumber } from "./components";
import { Capture } from "./Capture";
import { Diagnostics } from "./Diagnostics";
import { Modules } from "./Modules";
import { Tuning } from "./Tuning";
import { Announcement } from "./Announcement";
import { Onboarding } from "./Onboarding";
import { StarPrompt } from "./StarPrompt";
import { applyStarClick, applyStarDismiss, resolveInitialSheet, resolveSheetAfterNewsClose, type SheetKind } from "./starState";
import { useSetup, type Setup } from "./setup";
import "./studio.css";

/** Runs one operation at a time and reports it in the toast. A returned string replaces the message. */
export type Act = (fn: () => Promise<unknown>, message?: string) => void;
export type PanelProps = {
  t: T;
  studio?: Studio;
  act: Act;
  setup: Setup;
  openNews: () => void;
  openGuide: () => void;
  goToTab: (tab: number) => void;
  busy: boolean;
  refresh: () => Promise<void>;
  update: (health: Health, index?: number) => void;
};

function Signal({ t }: { t: T }) {
  const active = useFrame((f) => f.active),
    hz = useFrame((f) => f.hz),
    running = useFrame((f) => f.running);
  return (
    <div className="signal">
      <Dot state={active ? "live" : "off"} />
      {active ? (
        <span className="mono">
          <SlidingNumber value={hz} /> Hz
        </span>
      ) : running ? (
        t("VRCFT on", "VRCFT 运行中")
      ) : (
        t("UDP idle", "UDP 空闲")
      )}
    </div>
  );
}

function App() {
  const [zh, setZh] = useState(() =>
    localStorage.language ? localStorage.language === "zh" : navigator.language.toLowerCase().startsWith("zh"),
  );
  const t: T = (en, cn) => (zh ? cn : en);
  const [tab, select] = useState(0);
  const [studio, set] = useState<Studio>();
  const [busy, lock] = useState(false);
  const [error, fail] = useState("");
  const [notice, show] = useState("");
  const [sheet, open] = useState<SheetKind>();
  const [starDismissedInSession, setStarDismissedInSession] = useState(false);
  const guiding = sheet === "guide";
  const starred = !!studio?.studioState?.starClicked;
  const recording = useFrame((f) => capturing(f.tick.mode));
  const update = (health: Health, index?: number) => set((s) => s && { ...s, health, index: index ?? s.index });
  const refresh = async () => update(await rpc("status", { discover: true }));
  const act: Act = async (fn, message = "") => {
    if (busy) return;
    lock(true);
    fail("");
    show("");
    try {
      const result = await fn();
      show(typeof result === "string" ? result : message);
    } catch (e) {
      fail(String(e));
    } finally {
      lock(false);
    }
  };
  const setup = useSetup({ t, studio, act, busy, update, announce: () => open("news") });
  // Remember what was shown. Losing this file only means showing it once more.
  const remember = (method: "completeOnboarding" | "acknowledgeRelease" | "dismissStar" | "openStar") =>
    rpc<StudioState>(method)
      .then((studioState) => set((s) => (s && studioState ? { ...s, studioState } : s)))
      .catch(() => fail("state"));
  const closeNews = () => {
    const nextSheet = resolveSheetAfterNewsClose(studio?.studioState, starDismissedInSession);
    open(nextSheet);
    if (studio && studio.studioState?.lastSeenVersion !== studio.version) remember("acknowledgeRelease");
  };
  const finishGuide = (next?: number) => {
    open(undefined);
    if (next !== undefined) select(next);
    if (!studio?.studioState?.onboardingCompleted || studio.studioState.lastSeenVersion !== studio.version)
      remember("completeOnboarding");
  };
  const dismissStar = () => {
    setStarDismissedInSession(true);
    open(undefined);
    set((s) => (s ? { ...s, studioState: applyStarDismiss(s.studioState) } : s));
    remember("dismissStar");
  };
  const openStar = () => {
    setStarDismissedInSession(true);
    if (sheet === "star") open(undefined);
    set((s) => (s ? { ...s, studioState: applyStarClick(s.studioState) } : s));
    remember("openStar");
  };
  const name = headsets(studio).current.name;
  useEffect(() => {
    document.title = name + " Studio";
  }, [name]);
  useEffect(() => {
    document.documentElement.lang = zh ? "zh-CN" : "en";
    localStorage.language = zh ? "zh" : "en";
    show("");
  }, [zh]);
  useEffect(() => {
    rpc<Studio>("ready")
      .then((next) => {
        set(next);
        open(resolveInitialSheet(next.welcome, next.studioState, false));
      })
      .catch((e) => fail(String(e)));
  }, []);
  useEffect(() => {
    if (!studio) return;
    rpc("listen", { enabled: tab !== 0 }).catch(() => fail("failed"));
    if (tab === 3 || tab === 0 || guiding) {
      let scans = 0;
      const scan = () =>
        rpc<Health>("status", { discover: ++scans % 4 === 0 })
          .then((h) => update(h))
          .catch(() => fail("failed"));
      scan();
      const timer = setInterval(scan, 4000);
      return () => clearInterval(timer);
    }
  }, [tab, !!studio, guiding]);
  useEffect(() => {
    if (notice || error) {
      const timer = setTimeout(() => {
        show("");
        fail("");
      }, 5000);
      return () => clearTimeout(timer);
    }
  }, [notice, error]);
  const errors: Record<string, string> = {
    desktop: t(
      "Open PspCalibrationStudio.exe to connect to the desktop.",
      "请运行 PspCalibrationStudio.exe 连接桌面服务。",
    ),
    profile: t("No Personal profile yet. Save and lock in Auto, or finish Calibration.", "还没有个人精校，请先固化当前校准或完成引导校准。"),
    offline: t("GitHub is unavailable. Offline tools are ready.", "无法连接 GitHub，仍可使用离线功能。"),
    access: t("Access denied. Check folder permissions.", "访问被拒绝，请检查文件夹权限。"),
    stream: t("Wait for a live tracking signal.", "请等待追踪信号。"),
    running: t("Stop VRCFT before installing.", "安装前请关闭 VRCFT。"),
    connect_running: t(
      "PICO Connect is still running. Quit it from the system tray first.",
      "PICO Connect 仍在运行，请先从系统托盘彻底退出。",
    ),
    recording: t("Finish or cancel the capture first.", "请先完成或取消当前采集。"),
    changed: t("Settings changed. Review the new preview.", "配置已更改，请重新核对预览。"),
    invalid: t("Check the settings file for invalid JSON.", "请检查配置文件中的 JSON 格式。"),
    package: t("Invalid package or incompatible runtime.", "安装包无效或运行时不兼容。"),
    incomplete: t("Repeat all ten stages with a steady signal.", "请保持信号稳定，重新完成十个动作。"),
    host: t("Check the VRCFT version and select its runtime.", "请核对 VRCFT 版本并选择对应运行时。"),
    unlocked: t(
      "Nothing learned yet. Put on the headset and look straight ahead for 2–\u20603\u00a0s.",
      "还没有完成锁锚，请戴上头显放松平视 2–3 秒后再试。",
    ),
    mode: t("Switch to Auto first.", "请先切换到自动通用模式。"),
    readonly: t(
      "Studio’s folder is read-only. Use Download ZIP in Release notes or move Studio to a writable folder.",
      "当前目录不可写，请在更新公告中点「手动下载」，或将 Studio 移至可写目录后再试。",
    ),
    checksum: t(
      "Checksum verification failed. Nothing was replaced; please retry or use Download ZIP.",
      "校验和验证未通过，未修改原程序。请重试或改用手动下载。",
    ),
    cet: t(
      "Downloaded build failed Windows 10 compatibility check. Nothing was replaced.",
      "下载的包未通过 Windows 10 兼容性校验，未修改原程序。",
    ),
    state: t("Could not save. This may be shown again next time.", "无法保存记录，下次启动可能会再次显示。"),
  };
  const toast = error
    ? (errors[error] ?? t("Action failed. Check diagnostics and try again.", "操作失败，请检查系统诊断后重试。"))
    : busy
      ? setup.updatingStudio
        ? t("Downloading & verifying Studio…", "正在下载并校验 Studio…")
        : t("Working…", "正在处理…")
      : notice;
  const Panel = [Modules, Capture, Tuning, Diagnostics][tab];
  return (
    <MotionConfig reducedMotion="user">
      <header
        onMouseDown={(e) => {
          if (e.button === 0 && !(e.target as HTMLElement).closest("button")) command("drag");
        }}
      >
        <div className="brand">
          <strong>{headsets(studio).current.name}</strong>
          <button
            className="quiet edition"
            title={t("Release notes", "更新公告")}
            aria-label={t("Release notes", "更新公告") + " v" + (studio?.version ?? version)}
            disabled={recording || !!sheet}
            onClick={() => open("news")}
          >
            <span>Studio </span>v{studio?.version ?? version}
          </button>
          <button
            className="quiet guideButton"
            title={t("Quick guide", "新手指引")}
            aria-label={t("Quick guide", "新手指引")}
            disabled={recording || !!sheet}
            onClick={() => open("guide")}
          >
            <BookOpen />
          </button>
        </div>
        <nav inert={!!sheet}>
          <Segmented
            label={t("Workspace", "工作区")}
            className={"tabs " + (recording ? "locked" : "")}
            labels={[t("Modules", "模块管理"), t("Calibration", "引导校准"), t("Tuning", "镜前调参"), t("Diagnostics", "系统诊断")]}
            selected={tab}
            disabled={busy || recording}
            onSelect={(i) => {
              select(i);
              show("");
              fail("");
            }}
          />
        </nav>
        <div className="controls">
          <Signal t={t} />
          <button
            className={"quiet starButton" + (starred ? " starred" : "")}
            title={starred ? t("Starred on GitHub · Open repository", "已在 GitHub 点星 · 打开仓库") : t("Star on GitHub", "在 GitHub 点个 Star")}
            aria-label={starred ? t("Starred on GitHub · Open repository", "已在 GitHub 点星 · 打开仓库") : t("Star on GitHub", "在 GitHub 点个 Star")}
            aria-pressed={starred}
            onClick={openStar}
          >
            <Star fill={starred ? "currentColor" : "none"} />
          </button>
          <Segmented
            className="language"
            label={t("Language", "语言")}
            labels={["中", "EN"]}
            selected={zh ? 0 : 1}
            onSelect={(i) => setZh(i === 0)}
          />
          <button className="window" title={t("Minimize", "最小化")} onClick={() => command("minimize")}>
            <Minus />
          </button>
          <button className="window close" title={t("Close", "关闭")} onClick={() => command("close")}>
            <X />
          </button>
        </div>
      </header>
      <motion.main
        key={tab}
        inert={!!sheet}
        initial={{ opacity: 0, y: 4 }}
        animate={{ opacity: 1, y: 0 }}
        transition={{ duration: 0.18, ease: "easeOut" }}
      >
        {/* Loaded settings belong to one headset. Modules has nothing to reload, and keeps its selector animation. */}
        <Panel key={(studio?.index ?? 0) + (tab ? headsets(studio).current.id : "")} {...{ t, studio, busy, act, update, refresh, setup }} openNews={() => open("news")} openGuide={() => open("guide")} goToTab={select} />
      </motion.main>
      <AnimatePresence>
        {sheet === "guide" && (
          <Onboarding
            key="guide"
            {...{ t, setup, busy }}
            onNews={() => {
              finishGuide();
              open("news");
            }}
            onFinish={finishGuide}
          />
        )}
        {sheet === "news" && (
          <Announcement
            key="news"
            {...{ t, studio, setup, busy }}
            offerGuide={!!studio && !studio.studioState?.onboardingCompleted}
            onGuide={() => {
              closeNews();
              open("guide");
            }}
            onClose={closeNews}
          />
        )}
        {sheet === "star" && <StarPrompt key="star" t={t} onStar={openStar} onDismiss={dismissStar} />}
      </AnimatePresence>
      <AnimatePresence>
        {toast && (
          <motion.aside
            role="status"
            className={"toast " + (error ? "error" : "")}
            initial={{ opacity: 0, x: "-50%", y: 6 }}
            // Routine calls finish quickly, so the progress note waits before appearing.
            animate={{ opacity: 1, x: "-50%", y: 0, transition: { duration: 0.16, delay: busy ? 0.35 : 0 } }}
            exit={{ opacity: 0, x: "-50%", transition: { duration: 0.12 } }}
          >
            <Dot state={error ? "bad" : busy ? "off" : "ok"} />
            {toast}
          </motion.aside>
        )}
      </AnimatePresence>
    </MotionConfig>
  );
}

createRoot(document.getElementById("root")!).render(<App />);
