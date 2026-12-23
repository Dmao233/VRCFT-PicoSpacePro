import type { ReactNode } from "react";
import { ArrowRight, Copy, FolderOpen, ScanSearch } from "lucide-react";
import { headsets, rpc, useFrame, type Telemetry } from "./bridge";
import { Pill, SlidingNumber, type Status } from "./components";
import { configStatus, connectStatus, connectValue, dataRoot, DataLocation } from "./health";
import type { PanelProps } from "./main";
import { MODULES } from "./Onboarding";

function Check({
  index,
  title,
  state,
  status,
  hint,
  readings,
  action,
}: {
  index: number;
  title: string;
  state: Status;
  status: string;
  hint: ReactNode;
  readings: [label: ReactNode, value: ReactNode][];
  action?: ReactNode;
}) {
  return (
    <article className={"check " + state}>
      <span className="ordinal">{index}</span>
      <div className="checkTitle">
        <h2>{title}</h2>
        <p>{hint}</p>
      </div>
      <dl>
        {readings.map(([label, value], i) => (
          <div key={i}>
            <dt>{label}</dt>
            <dd>{value}</dd>
          </div>
        ))}
      </dl>
      <div className="checkState">
        <Pill state={state}>{status}</Pill>
        {action}
      </div>
    </article>
  );
}

/** Why nothing usable arrives, judged over both ports. The first match says the most. */
function silence({ ports, diagnostics }: Telemetry) {
  const sum = (key: "rawPackets" | "validPackets" | "heartbeatPackets" | "allZeroPackets" | "compactRejectedPackets") =>
    diagnostics.reduce((n, port) => n + port[key], 0);
  const raw = sum("rawPackets");
  if (!ports[0].bound) return "busy";
  if (!raw) return "none";
  if (sum("validPackets")) return "stopped";
  if (sum("heartbeatPackets") === raw) return "heartbeat";
  if (sum("allZeroPackets")) return "zero";
  return sum("compactRejectedPackets") ? "compact" : "unknown";
}

export function Diagnostics({ t, act, busy, studio, refresh, update, goToTab }: PanelProps) {
  const ports = useFrame((f) => f.ports),
    running = useFrame((f) => f.running),
    active = useFrame((f) => f.active);
  const quiet = useFrame(silence),
    oddLength = useFrame((f) => f.diagnostics.find((d) => d.lastRejectedLength !== null)?.lastRejectedLength);
  const h = studio?.health;
  const { current: headset, other } = headsets(studio);
  const connect = connectStatus(t, h?.connect ?? []);
  const host = h?.host.tfm;
  const conflict = !!h?.conflict;
  const matched = !!host && h?.module?.tfm === host && !conflict;
  const passed = [connect.ready, active || running, matched, h?.config === "ready" || h?.config === "missing"];
  const count = passed.filter(Boolean).length;
  const ok = t("Ready", "正常"),
    review = t("Needs review", "待处理");
  const noSignal = {
    busy: t("UDP 29765 is busy. Close other receivers.", "UDP 29765 被占用，请关闭其他接收程序。"),
    none: !h
      ? t("Connect the headset and start SteamVR.", "请连接头显并启动 SteamVR。")
      : h.connectRunning
        ? t(
            "PICO Connect is running but sends no face data. Quit it completely, open it again, then start SteamVR.",
            "PICO 互联正在运行，但没有发送面捕数据。请完全退出后重新打开，再启动 SteamVR。",
          )
        : t(
            "PICO Connect is not running. Open it and connect the headset. Streaming with Virtual Desktop brings no face data.",
            "未检测到 PICO 互联。请打开它并连接头显；使用 Virtual Desktop 串流时收不到面捕。",
          ),
    stopped: t("The data just stopped. Check that the headset is on and connected.", "数据刚刚中断，请检查头显是否戴好并保持连接。"),
    heartbeat: t(
      "PICO Connect is there, but no face data yet. Wear the headset and turn on eye and lip tracking under Lab in its settings.",
      "已连上 PICO 互联，但还没有面捕数据。请戴好头显，并在头显设置的实验室里打开眼动和唇动追踪。",
    ),
    zero: t(
      "Data arrives, but every value is 0. Wear the headset and check that eye and lip tracking are on.",
      "收到了数据，但数值全是 0。请戴好头显，并检查眼动和唇动追踪是否打开。",
    ),
    compact: t(
      "These compact packets look like a PICO 4 Pro. Switch to PICO 4 Pro in Modules.",
      "收到类似 PICO 4 Pro 的紧凑数据包，请在模块管理切换到 PICO 4 Pro。",
    ),
    unknown: t(
      `Unrecognized data (${oddLength ?? "?"} bytes). Please copy the report and send it to us.`,
      `收到无法识别的数据（长度 ${oddLength ?? "?"} 字节）。请复制诊断报告反馈给我们。`,
    ),
  }[quiet];
  const toModules = (label: string) => (
    <button onClick={() => goToTab(MODULES)} disabled={busy}>
      {label}
      <ArrowRight />
    </button>
  );
  return (
    <div className="diagnostics">
      <aside className="summary">
        <span className="eyebrow">{t("Preflight", "使用前检查")}</span>
        <div className="score">
          <SlidingNumber value={count} />
          <span>/4</span>
        </div>
        <h1>{count === 4 ? t("Ready for VRChat", "可以进 VRChat 了") : t("A few things to check", "还有项目待检查")}</h1>
        <p>
          {count === 4
            ? t("Every link from headset to avatar is in order.", "从头显到虚拟形象，各个环节都已就绪。")
            : t("Work down the list. Each item says what it needs.", "请从上到下逐项查看，每项都写明了所需操作。")}
        </p>
        <button onClick={() => act(refresh)} disabled={busy}>
          <ScanSearch />
          {t("Scan again", "重新检测")}
        </button>
      </aside>
      <div className="checks">
        <Check
          index={1}
          title="PICO Connect"
          state={connect.ready ? "ok" : "warn"}
          status={connect.ready ? ok : connect.needsRestart ? t("Restart needed", "需重启") : review}
          hint={
            !h?.connect.length
              ? t("Open PICO Connect once to create its settings.", "请先启动一次 PICO Connect 以创建配置。")
              : connect.ready
                ? t("Face tracking uses mode 1 and protocol 2.", "面部追踪使用模式 1、协议 2。")
                : connect.needsRestart
                  ? t(
                      "Settings saved. Quit PICO Connect completely, also from the system tray, and open it again.",
                      "配置已写入，请彻底退出（含系统托盘）并重新打开 PICO Connect 使其生效。",
                    )
                  : connect.invalid
                  ? t("Its settings.json cannot be read. Check the file.", "无法读取 settings.json，请检查该文件。")
                  : connect.reverted
                    ? t(
                        "PICO Connect changed the settings back. Quit it completely before repairing.",
                        "PICO Connect 启动后将配置改回，请先彻底退出再修复。",
                      )
                    : t("Needs mode 1 and protocol 2. Modules can set both.", "需要模式 1、协议 2，可在模块管理中一键设置。")
          }
          action={
            connect.needsRestart
              ? toModules(t("Show me", "去处理"))
              : connect.repairable
                ? toModules(t("Repair", "去修复"))
                : undefined
          }
          readings={(h?.connect ?? []).map((c) => [connect.name(c.tmp), connectValue(t, c)])}
        />
        <Check
          index={2}
          title={t("Tracking stream", "追踪信号")}
          state={active ? "live" : running ? "ok" : "warn"}
          status={active ? t("Receiving", "接收中") : running ? t("In use", "VRCFT 使用中") : /^(zero|compact|unknown)$/.test(quiet) ? t("No face data", "无面捕数据") : t("No signal", "无信号")}
          hint={
            running
              ? t("VRCFT owns the ports while it runs.", "VRCFT 运行时会占用这两个端口。")
              : active
                ? t("Only decoded tracking packets are counted.", "仅统计成功解码的追踪数据包。")
                : noSignal
          }
          action={!running && !active && quiet === "compact" ? toModules(t("Switch", "去切换")) : undefined}
          readings={ports.map((p) => [
            <span className="mono">UDP {p.port}</span>,
            p.format ? (
              <>
                <SlidingNumber value={p.hz} /> Hz · {p.format.replace("Streaming", "")}
              </>
            ) : running ? (
              "VRCFT"
            ) : p.bound ? (
              t("Listening", "监听中")
            ) : (
              t("Port busy", "端口占用")
            ),
          ])}
        />
        <Check
          index={3}
          title={t("Host and module", "主程序与模块")}
          state={matched ? "ok" : "warn"}
          status={matched ? ok : review}
          hint={
            conflict
              ? t(`The ${other.name} module is installed too. Keep one in Modules.`, `还装了 ${other.name} 模块，请在模块管理中只留一个。`)
              : host && h?.module && !matched
              ? t("Runtime mismatch. Reinstall the module.", "运行时不匹配，请重新安装模块。")
              : h?.host.ambiguous
                ? t("Several runtimes found. Pick one in Modules.", "存在多个运行时，请在模块管理中选择。")
                : matched
                  ? t("Host and module share one runtime.", "主程序与模块的运行时一致。")
                  : t("Install the module from the Modules tab.", "请在模块管理中完成安装。")
          }
          readings={[
            [
              "VRCFT",
              host
                ? (h?.host.version ? h.host.version + " · " : "") + host
                : h?.host.ambiguous
                  ? t("Conflict", "冲突")
                  : t("Unknown", "未知"),
            ],
            [
              headset.name,
              h?.module
                ? h.module.version + " · " + h.module.tfm
                : h?.invalidModule
                  ? t("Damaged", "模块异常")
                  : t("Not installed", "未安装"),
            ],
          ]}
          action={
            studio && studio.locations.length > 1 ? (
              <DataLocation
                t={t}
                locations={studio.locations}
                index={studio.index}
                disabled={busy}
                onChange={(index) => act(async () => update(await rpc("location", { index }), index))}
              />
            ) : undefined
          }
        />
        <Check
          index={4}
          title={t("Live configuration", "实时配置")}
          state={passed[3] ? "ok" : "warn"}
          status={h?.config === "missing" ? t("Using defaults", "使用默认值") : passed[3] ? ok : review}
          hint={configStatus(t, h?.config)}
          readings={[
            [t("File", "文件"), headset.configFile],
            [t("Folder", "目录"), h?.msix ? "MSIX LocalCache" : dataRoot()],
          ]}
          action={
            <button onClick={() => act(() => rpc("folder"))} disabled={busy}>
              <FolderOpen />
              {t("Open folder", "打开目录")}
            </button>
          }
        />
      </div>
      <footer className="report">
        <span>
          {t(
            "The report leaves out paths, account names and network addresses.",
            "诊断报告不含本机路径、账户名和网络地址。",
          )}
        </span>
        <button
          onClick={() => act(() => rpc("report"), t("Sanitized report copied", "已复制脱敏报告"))}
          disabled={busy}
        >
          <Copy />
          {t("Copy report", "复制诊断报告")}
        </button>
      </footer>
    </div>
  );
}
