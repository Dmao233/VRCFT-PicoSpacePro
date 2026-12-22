import type { ReactNode } from "react";
import { CircleStop, Copy, FolderOpen, ScanSearch, Wrench } from "lucide-react";
import { rpc, useFrame } from "./bridge";
import { Pill, SlidingNumber, type Status } from "./components";
import { configStatus, connectStatus, connectValue, dataRoot, DataLocation } from "./health";
import type { PanelProps } from "./main";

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

export function Diagnostics({ t, act, busy, studio, refresh, update }: PanelProps) {
  const ports = useFrame((f) => f.ports),
    running = useFrame((f) => f.running),
    active = useFrame((f) => f.active);
  const h = studio?.health;
  const connect = connectStatus(t, h?.connect ?? []);
  const host = h?.host.tfm;
  const matched = !!host && h?.module?.tfm === host;
  const passed = [connect.ready, active || running, matched, h?.config === "ready" || h?.config === "missing"];
  const count = passed.filter(Boolean).length;
  const ok = t("Ready", "正常"),
    review = t("Needs review", "待处理");
  const stop = (
    <button disabled={busy} onClick={() => act(async () => update(await rpc("stop")))}>
      <CircleStop />
      {t("Stop VRCFT", "关闭 VRCFT")}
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
          status={connect.ready ? ok : review}
          hint={
            h?.connect.length
              ? t("Face tracking uses mode 1 and protocol 2.", "面部追踪使用模式 1、协议 2。")
              : t("Open PICO Connect once to create its settings.", "请先启动一次 PICO Connect 以创建配置。")
          }
          readings={(h?.connect ?? []).map((c) => [connect.name(c.tmp), connectValue(t, c)])}
          action={
            connect.repairable && (
              <button
                disabled={busy || connect.invalid}
                onClick={() => act(async () => update(await rpc("repair")))}
              >
                <Wrench />
                {t("Repair", "备份并修复")}
              </button>
            )
          }
        />
        <Check
          index={2}
          title={t("Tracking stream", "追踪信号")}
          state={active ? "live" : running ? "ok" : "warn"}
          status={active ? t("Receiving", "接收中") : running ? t("In use", "VRCFT 使用中") : t("No signal", "无信号")}
          hint={
            running
              ? t("VRCFT owns the ports while it runs.", "VRCFT 运行时会占用这两个端口。")
              : active
                ? t("Only decoded tracking packets are counted.", "仅统计成功解码的追踪数据包。")
                : t("Connect the headset and start SteamVR.", "请连接头显并启动 SteamVR。")
          }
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
          action={running && stop}
        />
        <Check
          index={3}
          title={t("Host and module", "主程序与模块")}
          state={matched ? "ok" : "warn"}
          status={matched ? ok : review}
          hint={
            host && h?.module && !matched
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
              t("Module", "模块"),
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
            [t("File", "文件"), "PicoSpaceProConfig.json"],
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
