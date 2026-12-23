import { useState, type ReactNode } from "react";
import {
  BookOpen,
  CircleStop,
  CloudDownload,
  ExternalLink,
  FolderOpen,
  PackageCheck,
  RefreshCw,
  ScanSearch,
  ScrollText,
  TriangleAlert,
  Undo2,
  Wrench,
} from "lucide-react";
import { Avatar, helloLabel } from "./Avatar";
import { rpc, type T } from "./bridge";
import { ConnectRepair } from "./ConnectRepair";
import { Dot, Fold, FoldButton, HeadsetPicker, Pill, Segmented, SlidingNumber, type Status } from "./components";
import { configStatus, connectStatus, connectValue, dataRoot, DataLocation } from "./health";
import type { PanelProps } from "./main";
import { releases } from "./releaseNotes";

function Portrait({ t, name, version, state }: { t: T; name: string; version: string; state: Status }) {
  return (
    <div className="portrait">
      <Avatar name="hello" label={helloLabel(t)} />
      <div className="nameplate" title={`${name} Studio ${version}`}>
        <Dot state={state} />
        <b>v{version}</b>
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

export function Modules({ t, act, busy, studio, refresh, update, setup, openNews, openGuide }: PanelProps) {
  const [details, showDetails] = useState(false);
  const { h, host, tfm, choice, choose, release, progress, running, downloading, module, bundled } = setup;
  const { mismatch, available, blocked, online, upgrade, settled, install, check, headset, other } = setup;
  const connect = connectStatus(t, h?.connect ?? []);
  const shown = h?.connect.find((c) => !c.ready) ?? h?.connect[0];

  const conflict = !!h?.conflict;
  const settling = settled && !conflict;
  const title = !h
    ? t("Reading this PC", "正在读取本机状态")
    : h.invalidModule
      ? t("The module needs a reinstall", "模块需要重新安装")
      : conflict
        ? t("Two modules installed", "装了两个 PICO 模块")
      : !module
        ? t(`Set up ${headset.name}`, `安装 ${headset.name} 模块`)
        : mismatch
          ? t("The module needs another build", "模块版本需要更换")
          : online || upgrade
            ? t("An update is ready", "有新版本可用")
            : connect.ready
              ? t("Ready for VRChat", "可以进 VRChat 了")
              : connect.needsRestart
                ? t("Restart PICO Connect to finish", "重启 PICO Connect 就好")
                : t("One step left in PICO Connect", "还差 PICO Connect 一步");
  const lead = !h
    ? t("Host, module and PICO Connect are being checked.", "正在检查主程序、追踪模块和 PICO Connect。")
    : !host
      ? h.host.ambiguous
        ? t("Several runtimes were found. Choose the VRCFT version you use.", "检测到多个运行时，请选择你使用的 VRCFT 版本。")
        : t("Choose the VRCFT version you use to continue.", "请选择你使用的 VRCFT 版本，再继续安装。")
      : running && (online || upgrade || conflict)
        ? t("Stop VRCFT first. Your current module is backed up before any change.", "请先关闭 VRCFT。更改前会自动备份当前模块。")
        : settling && !online && !upgrade
          ? connect.ready
            ? t(
                "Put on the headset, relax and look ahead for a moment, then say hi to your avatar in a mirror.",
                "戴好头显，放松直视前方几秒，再去镜子前和你的虚拟形象打个招呼。",
              )
            : connect.needsRestart
              ? t("It loads the new settings the next time it starts.", "它会在下次启动时读取新配置。")
              : t("Turn on face tracking there, then you can hop into VRChat.", "在那里开启面部追踪，就能进 VRChat 了。")
          : t(
              "Existing PICO modules are backed up first. VirtualDesktop is left untouched.",
              "安装前自动备份已有 PICO 模块，VirtualDesktop 模块保持不变。",
            );

  return (
    <div className="modules">
      <section className="hero">
        <div className="heroCopy">
          <HeadsetPicker
            label={t("Headset", "头显")}
            all={setup.all}
            current={studio && headset.id}
            disabled={busy || !studio}
            onSelect={setup.select}
          />
          <h1>{title}</h1>
          {!(conflict && host) && <p>{lead}</p>}
          {h?.otherModule && (
            <p className="caution" role="status">
              <TriangleAlert />
              {conflict
                ? t(
                    `Both listen on UDP 29765, so tracking data gets lost. Keep one. The ${other.name} module goes to a backup.`,
                    `两个模块都监听 UDP 29765，会互相抢走追踪数据。请只留一个，${other.name} 模块会移到备份。`,
                  )
                : t(
                    `The ${other.name} module is installed now. It shares UDP 29765, so installing this one moves it to a backup.`,
                    `当前装的是 ${other.name} 模块。两者共用 UDP 29765，安装时会先把它移到备份。`,
                  )}
            </p>
          )}
          {studio && studio.locations.length > 1 && (
            <div className="locationNotice" role="status">
              <FolderOpen />
              <span>{t("Multiple VRCFT data folders found. Target:", "检测到多个 VRCFT 数据目录，当前安装目标：")}</span>
              <DataLocation
                t={t}
                locations={studio.locations}
                index={studio.index}
                disabled={busy || running}
                onChange={(index) => act(async () => update(await rpc("location", { index }), index))}
              />
            </div>
          )}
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
                {downloading ? progress + "%" : t("Update to ", "更新到 ") + "v" + release!.moduleVersion}
              </button>
            ) : upgrade ? (
              <button className="primary large" disabled={blocked} onClick={() => install("bundle")}>
                <PackageCheck />
                {(module && !mismatch ? t("Upgrade to ", "升级到 ") : t("Install ", "安装 ")) + "v" + bundled}
              </button>
            ) : conflict && module ? (
              <button className="primary large" disabled={busy || running} onClick={setup.keepOnly}>
                <PackageCheck />
                {t(`Keep only ${headset.name}`, `只保留 ${headset.name}`)}
              </button>
            ) : (
              <button className="primary large" disabled={busy || !studio} onClick={check}>
                <RefreshCw />
                {t("Check for updates", "检查更新")}
              </button>
            )}
            {running && (
              <button className="large" disabled={busy} onClick={setup.stop}>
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
                <button className="quiet" disabled={busy || running} onClick={setup.rollback}>
                  <Undo2 />
                  {h.rollbackHeadset && h.rollbackHeadset !== headset.id
                    ? t(`Back to ${other.name}`, `恢复 ${other.name}`)
                    : t("Roll back", "回滚")}
                </button>
              )}
            </span>
          </div>
        </div>
        <Portrait t={t} name={headset.name} version={studio?.version ?? releases[0].version} state={settling && connect.ready ? "ok" : h ? "warn" : "off"} />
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
          state={settling ? "ok" : h ? "warn" : "off"}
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
              : conflict
                ? t(`${other.name} is installed too`, `同时装了 ${other.name} 模块`)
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
              : connect.needsRestart
                ? t("Restart it to apply", "重启后生效")
              : connect.invalid
                ? t("Check its settings.json", "请检查 settings.json")
              : connect.reverted
                ? t("Settings were changed back", "配置被改回")
              : shown
                ? t("Needs mode 1, protocol 2", "需要模式 1、协议 2")
                : t("Open PICO Connect once", "请先启动一次 PICO Connect")
          }
        >
          {connect.repairable && !connect.running && (
            <button className="inlineAction" disabled={busy} onClick={() => setup.repair()}>
              <Wrench />
              {t("Repair", "备份并修复")}
            </button>
          )}
        </Fact>
      </section>
      <ConnectRepair {...{ t, setup, busy }} />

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
            {!release && (
              <button className="quiet" onClick={openGuide}>
                <BookOpen />
                {t("Quick guide", "新手指引")}
              </button>
            )}
            <button className="quiet" onClick={openNews}>
              <ScrollText />
              {setup.published ? t("What's in it", "查看更新内容") : t("Release notes", "更新公告")}
            </button>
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
