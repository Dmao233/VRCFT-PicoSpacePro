import { useState, type ReactNode } from "react";
import {
  CircleStop,
  CloudDownload,
  ExternalLink,
  FolderOpen,
  PackageCheck,
  RefreshCw,
  ScanSearch,
  Undo2,
  Wrench,
} from "lucide-react";
import { Avatar } from "./Avatar";
import { version } from "../package.json";
import { rpc, useFrame, useProgress, type Health, type Release, type T } from "./bridge";
import { Disclosure, Dot, Fold, FoldButton, Pill, Segmented, SlidingNumber, type Status } from "./components";
import { configStatus, connectStatus, connectValue, dataRoot, DataLocation } from "./health";
import type { PanelProps } from "./main";

const newer = (left: string, right: string) => {
  const a = left.split(/[.+-]/).map(Number),
    b = right.split(/[.+-]/).map(Number);
  for (let i = 0; i < 3; i++) if (a[i] !== b[i]) return a[i] > b[i];
  return false;
};

function Portrait({ t, version, state }: { t: T; version: string; state: Status }) {
  return (
    <div className="portrait">
      <Avatar name="greet" label={t("Your avatar", "你的化身")} />
      <div className="nameplate">
        <Dot state={state} />
        <b>PICO Space Pro</b>
        <span>Studio {version}</span>
      </div>
    </div>
  );
}

function Fact({
  label,
  state,
  value,
  badge,
  note,
  children,
}: {
  label: string;
  state: Status;
  value: ReactNode;
  badge?: string | null;
  note: ReactNode;
  children?: ReactNode;
}) {
  return (
    <div className="fact">
      <span className="factLabel">
        <Dot state={state} />
        {label}
      </span>
      <div className="factValue">
        {value}
        {badge && <span className="tag">{badge}</span>}
      </div>
      <div className="factNote">
        <span>{note}</span>
        {children}
      </div>
    </div>
  );
}

/** Minimal release-note formatting. Everything is rendered as text. */
function Notes({ text }: { text: string }) {
  return (
    <div className="notes">
      {text
        .split(/\r?\n/)
        .map((line) => line.replace(/\*\*|`/g, "").trim())
        .filter(Boolean)
        .map((line, i) =>
          line.startsWith("#") ? (
            <h4 key={i}>{line.replace(/^#+\s*/, "")}</h4>
          ) : /^[-*]\s/.test(line) ? (
            <p key={i} className="bullet">
              {line.slice(2)}
            </p>
          ) : (
            <p key={i}>{line}</p>
          ),
        )}
    </div>
  );
}

export function Modules({ t, act, busy, studio, refresh, update }: PanelProps) {
  const h = studio?.health;
  const [choice, choose] = useState("");
  const [release, setRelease] = useState<Release>();
  const [downloading, setDownloading] = useState(false);
  const [details, showDetails] = useState(false);
  const progress = useProgress();
  const running = useFrame((f) => f.running);
  const host = h?.host.tfm;
  const tfm = host || choice;
  const blocked = busy || !tfm || running || !studio;
  const install = (source: string) =>
    act(async () => {
      setDownloading(source === "online");
      try {
        const next = await rpc<Health | null>("install", { tfm, source });
        if (next) {
          update(next);
          setRelease(undefined);
        }
      } finally {
        setDownloading(false);
      }
    });
  const check = () => act(async () => setRelease(await rpc("check")));

  const module = h?.module;
  const bundled = studio?.bundled;
  const mismatch = !!host && !!module && host !== module.tfm;
  const available = tfm && (tfm === "net10.0" ? release?.net10 : release?.net7);
  const online = !!release && !!available && (release.moduleUpdate || module?.tfm !== tfm);
  const upgrade = !!bundled && (!module || mismatch || newer(bundled, module.version));
  const connect = connectStatus(t, h?.connect ?? []);
  const shown = h?.connect.find((c) => !c.ready) ?? h?.connect[0];
  const settled = !!module && !mismatch && !!host;

  const title = !h
    ? t("Reading this PC", "正在读取本机状态")
    : h.invalidModule
      ? t("The module needs a reinstall", "模块需要重新安装")
      : !module
        ? t("Install the tracking module", "安装追踪模块")
        : mismatch
          ? t("The module needs another build", "模块版本需要更换")
          : online || upgrade
            ? t("An update is ready", "有新版本可用")
            : connect.ready
              ? t("Ready for VRChat", "可以进 VRChat 了")
              : t("One step left in PICO Connect", "还差 PICO Connect 一步");
  const lead = !h
    ? t("Host, module and PICO Connect are being checked.", "正在检查主程序、追踪模块和 PICO Connect。")
    : !host
      ? h.host.ambiguous
        ? t("Several runtimes were found. Choose the VRCFT version you use.", "检测到多个运行时，请选择你使用的 VRCFT 版本。")
        : t("Choose the VRCFT version you use to continue.", "请选择你使用的 VRCFT 版本，再继续安装。")
      : running && (online || upgrade)
        ? t("Stop VRCFT first. Your current module is backed up before any change.", "请先关闭 VRCFT。更改前会自动备份当前模块。")
        : settled && !online && !upgrade
          ? connect.ready
            ? t(
                "Put on the headset, relax and look ahead for a moment, then say hi to your avatar in a mirror.",
                "戴好头显，放松直视前方几秒，再去镜子前和你的虚拟形象打个招呼。",
              )
            : t("Turn on face tracking there, then you can hop into VRChat.", "在那里开启面部追踪，就能进 VRChat 了。")
          : t(
              "Existing PICO modules are backed up first. VirtualDesktop is left untouched.",
              "安装前自动备份已有 PICO 模块，VirtualDesktop 模块保持不变。",
            );

  return (
    <div className="modules">
      <section className="hero">
        <div className="heroCopy">
          <span className="eyebrow">{t("Eye and face tracking for VRChat", "VRChat 眼动与面部追踪")}</span>
          <h1>{title}</h1>
          <p>{lead}</p>
          {h && !host && (
            <Segmented
              className="runtime"
              label={t("VRCFT version", "VRCFT 版本")}
              labels={["VRCFT 5.2.x", "VRCFT 5.4.5+ · 6.0"]}
              selected={["net7.0", "net10.0"].indexOf(choice)}
              onSelect={(i) => choose(i ? "net10.0" : "net7.0")}
            />
          )}
          <div className="heroActions">
            {online ? (
              <button className="primary large" disabled={blocked} onClick={() => install("online")}>
                <CloudDownload />
                {downloading ? progress + "%" : t("Update to ", "更新到 ") + "v" + release.moduleVersion}
              </button>
            ) : upgrade ? (
              <button className="primary large" disabled={blocked} onClick={() => install("bundle")}>
                <PackageCheck />
                {(module && !mismatch ? t("Upgrade to ", "升级到 ") : t("Install ", "安装 ")) + "v" + bundled}
              </button>
            ) : (
              <button className="primary large" disabled={busy || !studio} onClick={check}>
                <RefreshCw />
                {t("Check for updates", "检查更新")}
              </button>
            )}
            {running && (
              <button className="large" disabled={busy} onClick={() => act(async () => update(await rpc("stop")))}>
                <CircleStop />
                {t("Stop VRCFT", "关闭 VRCFT")}
              </button>
            )}
            <span className={"quietActions " + (running ? "ownLine" : "")}>
              {bundled && (online || !upgrade) && (
                <button className="quiet" disabled={blocked} onClick={() => install("bundle")}>
                  <PackageCheck />
                  {module ? t("Reinstall", "重装内置版") : t("Install bundled", "安装内置版")}
                </button>
              )}
              <button className="quiet" disabled={blocked} onClick={() => install("local")}>
                <FolderOpen />
                {t("From ZIP", "选择 ZIP")}
              </button>
              {h?.canRollback && (
                <button
                  className="quiet"
                  disabled={busy || running}
                  onClick={() =>
                    act(async () => {
                      update(await rpc("rollback"));
                      setRelease(undefined);
                    })
                  }
                >
                  <Undo2 />
                  {t("Roll back", "回滚")}
                </button>
              )}
            </span>
          </div>
        </div>
        <Portrait t={t} version={studio?.version ?? version} state={settled && connect.ready ? "ok" : h ? "warn" : "off"} />
      </section>

      <section className="facts">
        <Fact
          label="VRCFaceTracking"
          state={host ? "ok" : h ? "warn" : "off"}
          value={h?.host.version ?? (host ? t("Detected", "已识别") : h ? t("Not identified", "未识别") : "—")}
          badge={host}
          note={
            h?.host.ambiguous
              ? t("Conflicting runtimes", "运行时冲突")
              : running
                ? t("Running now", "正在运行")
                : t("Not running", "未运行")
          }
        />
        <Fact
          label={t("Tracking module", "追踪模块")}
          state={settled ? "ok" : h ? "warn" : "off"}
          value={
            module ? (
              <SlidingNumber value={module.version} />
            ) : h?.invalidModule ? (
              t("Damaged", "模块异常")
            ) : h ? (
              t("Not installed", "未安装")
            ) : (
              "—"
            )
          }
          badge={module?.tfm}
          note={
            mismatch
              ? t("Runtime mismatch, reinstall it", "运行时不匹配，请重新安装")
              : settled
                ? t("Matches the host runtime", "与主程序运行时一致")
                : bundled
                  ? t("Bundled ", "内置 ") + "v" + bundled
                  : t("Check for a download", "可在线获取")
          }
        />
        <Fact
          label="PICO Connect"
          state={connect.ready ? "ok" : h ? "warn" : "off"}
          value={shown ? connectValue(t, shown) : h ? t("Not found", "未找到配置") : "—"}
          note={
            connect.ready
              ? t("Face tracking stream enabled", "面捕传输已开启")
              : shown
                ? t("Needs mode 1, protocol 2", "需要模式 1、协议 2")
                : t("Open PICO Connect once", "请先启动一次 PICO Connect")
          }
        >
          {connect.repairable && (
            <button
              className="inlineAction"
              disabled={busy || connect.invalid}
              onClick={() => act(async () => update(await rpc("repair")))}
            >
              <Wrench />
              {t("Repair", "备份并修复")}
            </button>
          )}
        </Fact>
      </section>

      <section className="ledger">
        <div className="ledgerItem">
          <div className="ledgerRow">
            <h2>{t("Release updates", "版本更新")}</h2>
            <span className="ledgerNote">
              {release ? (
                <>
                  <span className="mono">
                    {t("Module", "模块")} v{release.moduleVersion}
                  </span>
                  <span className="mono">Studio v{release.studioVersion}</span>
                  {tfm && !available ? (
                    <Pill state="warn">{t("No matching ZIP", "缺少对应的 ZIP")}</Pill>
                  ) : online || release.studioUpdate ? (
                    <Pill state="live">{t("Update available", "有可用更新")}</Pill>
                  ) : available ? (
                    <Pill state="ok">{t("Up to date", "已是最新")}</Pill>
                  ) : null}
                </>
              ) : (
                t("Asks GitHub only when you do. Nothing downloads by itself.", "仅在你点击时查询 GitHub，不会自动下载。")
              )}
            </span>
            {release?.studioUpdate && (
              <button className="quiet" disabled={busy} onClick={() => act(() => rpc("studio"))}>
                <ExternalLink />
                {t("Get Studio", "下载 Studio")}
              </button>
            )}
            {(online || upgrade) && (
              <button className="quiet" disabled={busy || !studio} onClick={check}>
                <RefreshCw />
                {t("Check for updates", "检查更新")}
              </button>
            )}
          </div>
          <Fold open={downloading}>
            <div className="download" role="progressbar" aria-valuenow={progress} aria-valuemin={0} aria-valuemax={100}>
              <i style={{ transform: "scaleX(" + progress / 100 + ")" }} />
            </div>
          </Fold>
          {release?.notes && (
            <Disclosure title={t("Release notes", "发行说明")}>
              <Notes text={release.notes} />
            </Disclosure>
          )}
        </div>
        <div className="ledgerItem">
          <div className="ledgerRow">
            <h2>{t("Environment", "环境详情")}</h2>
            <span className="ledgerNote">
              {studio && studio.locations.length > 1 ? (
                <DataLocation
                  t={t}
                  locations={studio.locations}
                  index={studio.index}
                  disabled={busy}
                  onChange={(index) => act(async () => update(await rpc("location", { index }), index))}
                />
              ) : (
                <span className="mono">{h?.msix ? "MSIX" : "%APPDATA%"}</span>
              )}
              <span>{h?.canRollback ? t("Backup available", "已有模块备份") : t("No module backup yet", "暂无模块备份")}</span>
            </span>
            <button className="quiet" disabled={busy} onClick={() => act(refresh)}>
              <ScanSearch />
              {t("Detect again", "重新检测")}
            </button>
            <FoldButton open={details} toggle={() => showDetails(!details)}>
              {t("Details", "详情")}
            </FoldButton>
          </div>
          <Fold open={details}>
            <dl className="details">
              <dt>{t("Module folder", "模块目录")}</dt>
              <dd>
                <code>{dataRoot(h?.msix)}\CustomLibs</code>
              </dd>
              <dt>{t("Backups", "备份目录")}</dt>
              <dd>
                <code>{dataRoot(h?.msix)}\Backup</code>
              </dd>
              <dt>{t("Live configuration", "实时配置")}</dt>
              <dd>{configStatus(t, h?.config)}</dd>
              <dt>PICO Connect</dt>
              <dd>
                {h?.connect.length
                  ? h.connect.map((c) => connect.name(c.tmp) + t(": ", "：") + connectValue(t, c)).join(t(", ", "，"))
                  : "—"}
              </dd>
            </dl>
          </Fold>
        </div>
      </section>
    </div>
  );
}
