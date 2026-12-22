import { useEffect, useState } from "react";
import { createRoot } from "react-dom/client";
import { AnimatePresence, MotionConfig, motion } from "framer-motion";
import { Activity, Box, Minus, SlidersHorizontal, Smile, X } from "lucide-react";
import { version } from "../package.json";
import { command, rpc, useFrame, type Health, type Studio, type T } from "./bridge";
import { Dot, Segmented, SlidingNumber } from "./components";
import { Capture } from "./Capture";
import { Diagnostics } from "./Diagnostics";
import { Modules } from "./Modules";
import { Tuning } from "./Tuning";
import "./studio.css";

export type PanelProps = {
  t: T;
  studio?: Studio;
  act: (fn: () => Promise<unknown>, message?: string) => void;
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
  const recording = useFrame((f) => f.tick.mode === 1 || f.tick.mode === 2);
  const update = (health: Health, index?: number) => set((s) => s && { ...s, health, index: index ?? s.index });
  const refresh = async () => update(await rpc("status", { discover: true }));
  async function act(fn: () => Promise<unknown>, message = "") {
    if (busy) return;
    lock(true);
    fail("");
    show("");
    try {
      await fn();
      show(message);
    } catch (e) {
      fail(String(e));
    } finally {
      lock(false);
    }
  }
  useEffect(() => {
    document.documentElement.lang = zh ? "zh-CN" : "en";
    localStorage.language = zh ? "zh" : "en";
    show("");
  }, [zh]);
  useEffect(() => {
    rpc<Studio>("ready")
      .then(set)
      .catch((e) => fail(String(e)));
  }, []);
  useEffect(() => {
    if (!studio) return;
    rpc("listen", { enabled: tab === 1 || tab === 3 }).catch(() => fail("failed"));
    if (tab === 3 || tab === 0) {
      let scans = 0;
      const scan = () =>
        rpc<Health>("status", { discover: ++scans % 4 === 0 })
          .then((h) => update(h))
          .catch(() => fail("failed"));
      scan();
      const timer = setInterval(scan, 4000);
      return () => clearInterval(timer);
    }
  }, [tab, !!studio]);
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
    profile: t("Apply a profile in Calibration first.", "请先在引导校准中应用个人校准。"),
    offline: t("GitHub is unavailable. Offline tools are ready.", "无法连接 GitHub，仍可使用离线功能。"),
    access: t("Access denied. Check folder permissions.", "访问被拒绝，请检查文件夹权限。"),
    stream: t("Wait for a live tracking signal.", "请等待追踪信号。"),
    running: t("Stop VRCFT before installing.", "安装前请关闭 VRCFT。"),
    changed: t("Settings changed. Review the new preview.", "配置已更改，请重新核对预览。"),
    invalid: t("Check the settings file for invalid JSON.", "请检查配置文件中的 JSON 格式。"),
    package: t("Invalid package or incompatible runtime.", "安装包无效或运行时不兼容。"),
    incomplete: t("Repeat all ten stages with a steady signal.", "请保持信号稳定，重新完成十个动作。"),
    host: t("Check the VRCFT version and select its runtime.", "请核对 VRCFT 版本并选择对应运行时。"),
  };
  const toast = error
    ? (errors[error] ?? t("Action failed. Check diagnostics and try again.", "操作失败，请检查系统诊断后重试。"))
    : busy
      ? t("Working…", "正在处理…")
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
          <span className="emblem">
            <img src="/icon.png" alt="" draggable={false} />
          </span>
          <strong>PICO Space Pro</strong>
          <span className="edition">
            <span>Studio </span>v{studio?.version ?? version}
          </span>
        </div>
        <nav>
          <Segmented
            label={t("Workspace", "工作区")}
            className={recording ? "locked" : ""}
            labels={[
              <>
                <Box />
                {t("Modules", "模块管理")}
              </>,
              <>
                <Smile />
                {t("Calibration", "引导校准")}
              </>,
              <>
                <SlidersHorizontal />
                {t("Tuning", "镜前调参")}
              </>,
              <>
                <Activity />
                {t("Diagnostics", "系统诊断")}
              </>,
            ]}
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
        initial={{ opacity: 0, y: 4 }}
        animate={{ opacity: 1, y: 0 }}
        transition={{ duration: 0.18, ease: "easeOut" }}
      >
        <Panel key={studio?.index ?? 0} {...{ t, studio, busy, act, update, refresh }} />
      </motion.main>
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
