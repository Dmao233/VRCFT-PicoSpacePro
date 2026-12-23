import { useEffect, useRef, useState, type CSSProperties } from "react";
import { motion } from "framer-motion";
import { ArrowDown, ArrowLeft, ArrowRight, ArrowUp, Check, CircleStop, Copy, Download, Play, RotateCcw, TriangleAlert, Volume2, VolumeX, X } from "lucide-react";
import { fieldLabel } from "./fields";
import { Avatar, helloLabel } from "./Avatar";
import {
  capturing,
  COMPLETED,
  CONFIRM_NEUTRAL,
  headsets,
  PREP,
  RECORDING,
  rpc,
  useFrame,
  type Preview,
  type T,
} from "./bridge";
import { closeCues, playCue } from "./cues";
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

/** What the finished recording lacks. None of it stops the profile from being used. */
function remarks(t: T, preview: Preview) {
  const names = { up: t("up", "向上"), down: t("down", "向下"), left: t("left", "向左"), right: t("right", "向右") };
  const missing = preview.missingGazeDirections.map((d) => names[d]).join(t(", ", "、"));
  return [
    preview.highRestJaw &&
      t(
        `Your jaw rests at ${preview.neutralJaw.toFixed(3)}, above the ${preview.restJawLimit.toFixed(2)} Auto accepts. This profile fits you better, so apply it.`,
        `你的静息下巴读数 ${preview.neutralJaw.toFixed(3)} 高于自动模式上限 ${preview.restJawLimit.toFixed(2)}，建议直接应用这份个人校准。`,
      ),
    missing &&
      t(
        `Eye movement not fully recorded: ${missing}. The profile still works. Start over if you want these too.`,
        `眼球转动没有录全：${missing}。这份校准仍可使用，需要时可重新采集。`,
      ),
    preview.cappedGainCount > 0 &&
      t(
        `${preview.cappedGainCount} channels reached the largest gain, 2.5. If they look exaggerated in a mirror, tune them down or start over.`,
        `有 ${preview.cappedGainCount} 个通道的增益达到上限 2.5。镜前若觉得偏夸张，可微调或重新采集。`,
      ),
  ].filter(Boolean);
}

export function Capture({ t, studio, act, busy, refresh, update }: PanelProps) {
  const tick = useFrame((f) => f.tick),
    active = useFrame((f) => f.active),
    running = useFrame((f) => f.running);
  const bound = useFrame((f) => f.ports[0].bound);
  const { mode, stageIndex, overallProgress01, remainingSeconds, totalCapturedFrames, subCueIndex } = tick;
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
    if (mode !== COMPLETED) {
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
  const recording = capturing(mode);
  const asking = mode === CONFIRM_NEUTRAL;
  const finished = mode === COMPLETED;
  const pending = !active && recording;
  const rolling = mode === RECORDING && active;
  const seconds = Math.round((studio?.stages ?? []).reduce((sum, s) => sum + s.prepDurationSec + s.holdDurationSec, 0));
  const directions = [
    { icon: ArrowUp, name: t("Up", "向上看"), label: t("Look up", "向上看") },
    { icon: ArrowDown, name: t("Down", "向下看"), label: t("Look down", "向下看") },
    { icon: ArrowLeft, name: t("Left", "向左看"), label: t("Look left", "向左看") },
    { icon: ArrowRight, name: t("Right", "向右看"), label: t("Look right", "向右看") },
  ];
  const fourWay = recording && stage?.key === "eye_gaze";
  const cue = fourWay ? directions[subCueIndex] : undefined;
  // Only the first repeat is automatic. Later ones were asked for.
  const repeated = stage?.key === "neutral" && tick.neutralRetryCount === 1 && !asking;

  const [sound, setSound] = useState(() => localStorage.cueSound !== "off");
  const heard = useRef({ mode, subCueIndex });
  useEffect(() => {
    const before = heard.current;
    heard.current = { mode, subCueIndex };
    if (!sound) return;
    if (mode === RECORDING && (before.mode !== RECORDING || subCueIndex > before.subCueIndex)) playCue("go");
    else if (mode === before.mode) return;
    else if (mode === PREP && before.mode !== 0) playCue("rest");
    else if (mode === CONFIRM_NEUTRAL) playCue("ask");
    else if (mode === COMPLETED) playCue("done");
  }, [mode, subCueIndex]);
  useEffect(() => closeCues, []);
  const redo = () =>
    act(async () => {
      await rpc("redo");
      setTake((n) => n + 1);
    });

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
    <div className={"calibration " + (finished ? "finished" : "")}>
      <Coach
        t={t}
        name={headset}
        busy={busy}
        done={finished}
        stage={recording && !asking ? stage : undefined}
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
        {finished ? (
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
            {preview && !applied && remarks(t, preview).map((text, i) => (
              <p className="caution" key={i}>
                <TriangleAlert />
                {text}
              </p>
            ))}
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
              key={asking ? "ask" : recording ? stageIndex : -1}
              initial={{ opacity: 0, y: 4 }}
              animate={{ opacity: 1, y: 0 }}
              transition={{ duration: 0.18 }}
            >
              <span className={"eyebrow " + (rolling ? "rolling" : "")}>
                {recording ? (
                  <>
                    <span className="mono">{String(stageIndex + 1).padStart(2, "0")} / 10</span>
                    {rolling && <i className="rec" />}
                    {asking ? t("One question", "请确认") : pending ? t("Paused", "已暂停") : mode === PREP ? t("Get ready", "准备动作") : t("Recording", "正在采集")}
                  </>
                ) : (
                  t("Ten expressions", "十个表情") + (seconds ? t(`, ${seconds} seconds`, `，约 ${seconds} 秒`) : "")
                )}
              </span>
              <h1>
                {asking
                  ? t("Were you looking straight ahead?", "你刚才看的是正前方吗？")
                  : cue
                  ? cue.label
                  : recording && stage
                  ? t(stage.titleEn, stage.titleZh)
                  : active
                    ? t("Ready when you are", "可以开始了")
                    : t("Waiting for tracking data", "等待追踪数据")}
              </h1>
              <p role={asking || repeated ? "status" : undefined}>
                {asking
                  ? (tick.neutralWarning === "unsteady"
                      ? t("Your gaze moved a lot at rest", "检测到静息视线晃动较大")
                      : t("Your resting gaze is off center", "检测到静息视线偏离正中")) +
                    t(
                      ` (X ${signed(tick.neutralGazeX)}, Y ${signed(tick.neutralGazeY)}). Some headsets sit at an angle that really shifts it. If you looked ahead, go on.`,
                      `（X ${signed(tick.neutralGazeX)}，Y ${signed(tick.neutralGazeY)}）。有些头显的佩戴角度本身就带有视线偏置，只要看的是正前方就可以继续。`,
                    )
                  : !active
                    ? hint
                    : repeated
                      ? tick.neutralWarning === "unsteady"
                        ? t("Your gaze moved too much, so step 1 starts again. Relax and look straight ahead.", "刚才视线晃动较大，已自动重录第 1 步，请放松平视正前方。")
                        : t("Your gaze was off center, so step 1 starts again. Relax and look straight ahead.", "刚才视线偏离中心，已自动重录第 1 步，请放松平视正前方。")
                      : recording && stage
                        ? t(stage.tipEn, stage.tipZh)
                        : t(
                            "Move this window straight in front of you first. After you start, relax and look at the center.",
                            "请先将窗口移到屏幕正前方，点击开始后放松目视中央。",
                          )}
              </p>
              {fourWay && (
                <ol className="directions">
                  {directions.map(({ icon: Icon, name }, i) => (
                    <li key={i} className={i < subCueIndex ? "done" : i === subCueIndex ? "current" : ""} aria-current={i === subCueIndex ? "step" : undefined}>
                      <Icon />
                      {name}
                    </li>
                  ))}
                </ol>
              )}
            </motion.div>
            {recording && !asking && (
              <div className={"countdown " + (rolling ? "rolling" : "")}>
                <SlidingNumber value={Math.floor(remainingSeconds)} />
                <span>.{Math.floor((remainingSeconds % 1) * 10)}</span>
                <small>{t("s", "秒")}</small>
              </div>
            )}
            <div className="actions">
              <button
                className="quiet soundButton"
                aria-pressed={sound}
                title={sound ? t("Mute cues", "关闭提示音") : t("Turn on cues", "打开提示音")}
                aria-label={t("Sound cues", "提示音")}
                onClick={() => {
                  localStorage.cueSound = sound ? "off" : "on";
                  setSound(!sound);
                  if (!sound) playCue("go");
                }}
              >
                {sound ? <Volume2 /> : <VolumeX />}
              </button>
              {recording ? (
                <>
                  {asking && (
                    <button className="primary" disabled={busy} onClick={() => act(() => rpc("confirmNeutral"))}>
                      <Check />
                      {t("Yes, go on", "是的，继续下一步")}
                    </button>
                  )}
                  <button disabled={busy} onClick={redo}>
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
