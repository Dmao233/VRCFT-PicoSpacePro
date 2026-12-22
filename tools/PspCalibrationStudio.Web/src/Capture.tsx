import { useEffect, useRef, useState, type CSSProperties } from "react";
import { motion } from "framer-motion";
import { Check, CircleStop, Copy, Download, Play, RotateCcw, X } from "lucide-react";
import { fieldLabel } from "./fields";
import { Avatar, helloLabel } from "./Avatar";
import { headsets, useFrame, rpc, type Preview, type T } from "./bridge";
import { Dot, Fold, FoldButton, SlidingNumber } from "./components";
import type { PanelProps } from "./main";

const signed = (n: number) => (n < 0 ? "−" : "+") + Math.abs(n).toFixed(2);

/** Shows the expression to copy. The meters beside it show what the headset reads back. */
function Coach({
  t,
  name,
  busy,
  stop,
  stage,
  take,
  done,
}: {
  t: T;
  name: string;
  busy: boolean;
  stop: () => void;
  stage?: { key: string; titleEn: string; titleZh: string };
  take: number;
  done: boolean;
}) {
  const active = useFrame((f) => f.active),
    hz = useFrame((f) => f.hz),
    running = useFrame((f) => f.running);
  return (
    <section className="coach">
      <Avatar
        name={done ? "hello" : (stage?.key ?? "neutral")}
        take={take}
        label={
          done
            ? helloLabel(t)
            : stage
              ? t("Demonstration: " + stage.titleEn, "动作示范：" + stage.titleZh)
              : t("Avatar at rest", "放松的化身")
        }
      />
      <div className="nameplate">
        <Dot state={active ? "ok" : running ? "warn" : "off"} />
        {!done && <b>{name}</b>}
        <span>
          {active ? (
            <>
              <SlidingNumber value={hz} /> Hz
            </>
          ) : (
            t("No signal", "无信号")
          )}
        </span>
      </div>
      {running ? (
        <div className="coachNote">
          {t("VRCFT is using the tracking data", "VRCFT 正在使用追踪数据")}
          <button className="small" disabled={busy} onClick={stop}>
            <CircleStop />
            {t("Stop VRCFT", "关闭 VRCFT")}
          </button>
        </div>
      ) : (
        stage && <div className="coachNote follow">{t("Copy me", "跟我做")}</div>
      )}
    </section>
  );
}

function Channels({ t }: { t: T }) {
  const frame = useFrame((f) => f);
  const e = frame.eye;
  const channels: [label: string, value: number, axis?: boolean][] = [
    [t("Blink L", "左眼闭合"), e.leftBlink],
    [t("Blink R", "右眼闭合"), e.rightBlink],
    [t("Gaze X", "水平视线"), e.eyeLookHorizontalSigned, true],
    [t("Gaze Y", "垂直视线"), e.eyeLookVerticalSigned, true],
    [t("Jaw open", "张嘴"), e.jawOpen],
    [t("Smile", "微笑"), e.mouthSmile],
    [t("Pucker", "撅嘴"), e.mouthPucker],
    [t("Tongue out", "吐舌"), e.tongueOut],
  ];
  // Peak marks fall back over about three seconds, like a level meter.
  const peaks = useRef({ at: 0, marks: channels.map(() => 0) });
  const now = performance.now();
  const fall = Math.min(0.2, ((now - peaks.current.at) / 1000) * 0.32);
  peaks.current = {
    at: now,
    marks: peaks.current.marks.map((peak, i) => {
      const value = channels[i][1];
      const held = Math.sign(peak) * Math.max(0, Math.abs(peak) - fall);
      return Math.abs(value) >= Math.abs(held) ? value : held;
    }),
  };
  return (
    <section className={"channels " + (frame.active ? "active" : "")}>
      <div className="channelsHead">
        <span className="eyebrow">{t("What the headset sees", "头显读到的表情")}</span>
        <span className="mono">
          <SlidingNumber value={frame.packets} /> {t("packets", "包")}
        </span>
      </div>
      {channels.map(([label, value, axis], i) => {
        const peak = peaks.current.marks[i];
        return (
          <div className="channel" key={i}>
            <span>{label}</span>
            <div className={"meter " + (axis ? "axis" : "")}>
              <i style={{ transform: "scaleX(" + (axis ? value / 2 : value) + ")" }} />
              <b style={{ left: (axis ? 50 + peak * 50 : peak * 100) + "%", opacity: Math.abs(peak) > 0.02 ? 1 : 0 }} />
            </div>
            <output>{!frame.active ? "—" : axis ? signed(value) : value.toFixed(2)}</output>
          </div>
        );
      })}
    </section>
  );
}

function Metric({ label, before, after }: { label: string; before?: number; after?: number }) {
  return (
    <div className="metric">
      <span>{label}</span>
      <div>
        {after === undefined ? (
          "—"
        ) : (
          <>
            <small>{before!.toFixed(3)}</small>
            <i />
            <strong>{after.toFixed(3)}</strong>
          </>
        )}
      </div>
    </div>
  );
}

export function Capture({ t, studio, act, busy, refresh, update }: PanelProps) {
  const tick = useFrame((f) => f.tick),
    active = useFrame((f) => f.active),
    running = useFrame((f) => f.running);
  const bound = useFrame((f) => f.ports[0].bound);
  const { mode, stageIndex, overallProgress01, remainingSeconds, totalCapturedFrames } = tick;
  const stage = studio?.stages[stageIndex];
  const headset = headsets(studio).current.name;
  const [preview, setPreview] = useState<Preview>();
  const [applied, setApplied] = useState(false);
  const [zip, setZip] = useState("");
  const [failed, setFailed] = useState("");
  const [revision, setRevision] = useState(0);
  const [all, showAll] = useState(false);
  const [take, setTake] = useState(0);
  useEffect(() => {
    if (mode !== 3) {
      setPreview(undefined);
      setApplied(false);
      setZip("");
      showAll(false);
      return;
    }
    let current = true;
    setFailed("");
    rpc<Preview>("preview")
      .then((p) => {
        if (current) setPreview(p);
      })
      .catch((e) => {
        if (current) setFailed(String(e));
      });
    return () => {
      current = false;
    };
  }, [mode, revision, studio?.index]);
  const recording = mode === 1 || mode === 2;
  const pending = !active && recording;
  const hint = running
    ? t("Stop VRCFT to release the tracking ports.", "请先关闭 VRCFT，释放追踪端口。")
    : !bound
      ? t("UDP 29765 is busy. Close other receivers.", "UDP 29765 被占用，请关闭其他接收程序。")
      : t("Connect your headset in PICO Connect and start SteamVR.", "请在 PICO Connect 中连接头显，并启动 SteamVR。");

  const find = (field: string) => preview?.changes.find((c) => c.field === field);
  const blink = find("BlinkOpenThreshold"),
    gaze = find("GazeRestOffsetY");
  const mouth = preview?.changes
    .filter((c) => /^(Mouth|Jaw|Cheek|Tongue)\w*\.Offset$/.test(c.field))
    .reduce<Preview["changes"][number] | undefined>((top, c) => (top && top.after >= c.after ? top : c), undefined);

  return (
    <div className={"calibration " + (mode === 3 ? "finished" : "")}>
      <Coach
        t={t}
        name={headset}
        busy={busy}
        done={mode === 3}
        stage={recording ? stage : undefined}
        take={take}
        stop={() => act(async () => update(await rpc("stop")))}
      />
      <Channels t={t} />
      <section className="director">
        <ol className="rail">
          {(studio?.stages ?? Array.from({ length: 10 }, () => undefined)).map((s, i) => {
            const fill = Math.max(0, Math.min(1, overallProgress01 * 10 - i));
            return (
              <li key={i} className={fill >= 1 ? "done" : recording && i === stageIndex ? "current" : ""}>
                <span>
                  <i style={{ "--done": fill } as CSSProperties} />
                </span>
                <small>{s ? t(s.titleEn.replace("-", "\u2011"), s.titleZh) : ""}</small>
              </li>
            );
          })}
        </ol>
        {mode === 3 ? (
          <>
            <div className="directorRow">
              <div className="instruction">
                <span className="eyebrow">
                  {t("Session complete", "采集完成")}
                  <span className="mono">
                    <SlidingNumber value={totalCapturedFrames} /> {t("frames", "帧")}
                  </span>
                </span>
                <h1>
                  {applied
                    ? t("Your profile is applied and fixed", "已应用并固定个人校准")
                    : failed && failed !== "incomplete"
                      ? t("Could not read settings", "无法读取配置")
                      : failed
                        ? t("More movement needed", "有效动作不足")
                        : preview
                          ? t("Your profile is ready", "个人校准已就绪")
                          : t("Analyzing…", "正在分析…")}
                </h1>
                <p>
                  {failed && failed !== "incomplete"
                    ? t("Check diagnostics or export this session.", "请检查系统诊断，或先导出本次采集。")
                    : failed
                      ? t("Repeat all ten stages with a steady signal.", "请保持信号稳定，重新完成十个动作。")
                      : applied
                        ? t(
                            "It stays as it is, so you need not calibrate again. Start VRCFT and check a mirror.",
                            "参数不会再自动变动，以后不用反复校准。启动 VRCFT，去镜子前看看效果吧。",
                          )
                        : preview
                        ? t(
                            preview.channels + " channels fitted. Old settings are backed up.",
                            "已拟合 " + preview.channels + " 个通道。仅保存在本机，原配置会自动备份。",
                          )
                        : t("Fitting your resting face and range of motion.", "正在计算静息表情和动作幅度。")}
                </p>
              </div>
              <div className="actions">
                <button className="quiet" disabled={busy} onClick={() => act(() => rpc("cancel"))}>
                  <RotateCcw />
                  {t("Start over", "重新采集")}
                </button>
                <button disabled={busy} onClick={() => act(async () => setZip(await rpc("export")))}>
                  <Download />
                  {t("Export anonymous ZIP", "导出匿名数据包")}
                </button>
                {applied ? (
                  <span className="appliedMark">
                    <Check />
                    {t("Applied", "已应用")}
                  </span>
                ) : (
                  <button
                    className="primary large"
                    disabled={!preview || busy}
                    onClick={() =>
                      act(async () => {
                        try {
                          await rpc("apply");
                          setApplied(true);
                          await refresh();
                        } catch (e) {
                          setRevision((v) => v + 1);
                          throw e;
                        }
                      })
                    }
                  >
                    {t("Apply calibration", "一键应用个人校准")}
                  </button>
                )}
              </div>
            </div>
            <div className="metrics">
              <Metric label={t("Resting blink floor", "静息睁眼阈值")} before={blink?.before} after={blink?.after} />
              <Metric label={t("Gaze center Y", "视线中心 Y")} before={gaze?.before} after={gaze?.after} />
              <Metric
                label={
                  t("Mouth floor", "嘴部静息基线") +
                  (mouth ? " · " + fieldLabel(mouth.field, t).split(" · ")[0] : "")
                }
                before={mouth?.before}
                after={mouth?.after}
              />
            </div>
            <div className="submission">
              {preview && (
                <FoldButton open={all} toggle={() => showAll(!all)}>
                  {t("All " + preview.changes.length + " changes", "全部 " + preview.changes.length + " 项变更")}
                </FoldButton>
              )}
              <span className={zip ? "exported" : ""} title={zip || undefined}>
                {zip
                  ? t(`Saved. Please email it to help tune ${headset}`, `已导出，欢迎发到这个邮箱，帮助改进 ${headset}`)
                  : t(`Sharing the ZIP is optional and helps tune ${headset}`, `可自愿投稿匿名数据包，帮助改进 ${headset}`)}
              </span>
              <button
                className="quiet"
                disabled={busy}
                title={t("Copy address", "复制邮箱")}
                onClick={() => act(() => rpc("email"), t("Address copied", "已复制邮箱"))}
              >
                <Copy />
                {studio?.email}
              </button>
            </div>
            <Fold open={all}>
              <div className="changes">
                {preview?.changes.map((c) => (
                  <div key={c.field}>
                    <span>{fieldLabel(c.field, t)}</span>
                    <code>
                      {c.before} → {c.after}
                    </code>
                  </div>
                ))}
              </div>
            </Fold>
          </>
        ) : (
          <div className="directorRow">
            <motion.div
              className="instruction"
              key={recording ? stageIndex : -1}
              initial={{ opacity: 0, y: 4 }}
              animate={{ opacity: 1, y: 0 }}
              transition={{ duration: 0.18 }}
            >
              <span className={"eyebrow " + (mode === 2 && active ? "rolling" : "")}>
                {recording ? (
                  <>
                    <span className="mono">{String(stageIndex + 1).padStart(2, "0")} / 10</span>
                    {mode === 2 && active && <i className="rec" />}
                    {pending ? t("Paused", "已暂停") : mode === 1 ? t("Get ready", "准备动作") : t("Recording", "正在采集")}
                  </>
                ) : (
                  t("Ten expressions, 50 seconds", "十个表情，约 50 秒")
                )}
              </span>
              <h1>
                {recording && stage
                  ? t(stage.titleEn, stage.titleZh)
                  : active
                    ? t("Ready when you are", "可以开始了")
                    : t("Waiting for tracking data", "等待追踪数据")}
              </h1>
              <p>
                {!active
                  ? hint
                  : recording && stage
                    ? t(stage.tipEn, stage.tipZh)
                    : t(
                        "Face forward and copy the avatar. For one wearer, doing this once is enough.",
                        "面向正前方，跟着示范做动作。只有你自己戴的话，校准一次就够了。",
                      )}
              </p>
            </motion.div>
            {recording && (
              <div className={"countdown " + (mode === 2 && active ? "rolling" : "")}>
                <SlidingNumber value={Math.floor(remainingSeconds)} />
                <span>.{Math.floor((remainingSeconds % 1) * 10)}</span>
                <small>{t("s", "秒")}</small>
              </div>
            )}
            <div className="actions">
              {recording ? (
                <>
                  <button disabled={busy} onClick={() =>
                      act(async () => {
                        await rpc("redo");
                        setTake((n) => n + 1);
                      })
                    }>
                    <RotateCcw />
                    {t("Redo step", "重录本步")}
                  </button>
                  <button className="quiet" disabled={busy} onClick={() => act(() => rpc("cancel"))}>
                    <X />
                    {t("Cancel", "取消")}
                  </button>
                </>
              ) : (
                <button className="primary large" disabled={busy || !active} onClick={() => act(() => rpc("start"))}>
                  <Play />
                  {t("Start capture", "开始采集")}
                </button>
              )}
            </div>
          </div>
        )}
      </section>
    </div>
  );
}
