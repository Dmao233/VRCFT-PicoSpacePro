import { useEffect, useState, type CSSProperties, type ReactNode } from "react";
import { motion } from "framer-motion";
import { ArrowRight, Check, Crosshair, FolderOpen, Lock, RotateCcw, TriangleAlert, Undo2, X } from "lucide-react";
import { headsets, rpc, useFrame, type Fit, type T } from "./bridge";
import type { PanelProps } from "./main";
import { Disclosure, Dot, Segmented, type Status } from "./components";
import { CALIBRATION } from "./Onboarding";
import { newer } from "./setup";

type Config = { [key: string]: Config | number | boolean | string };
type Slider = [path: string, label: string, min: number, max: number, step: number, unit?: string];
const at = (config: Config, path: string) =>
  path.split(".").reduce((item, key) => item[key] as Config, config) as unknown;

/** Static response of the tongue shaper: activation floor, power curve, then gain. */
function TongueCurve({ config, label }: { config: Config; label: string }) {
  const floor = Number(at(config, "Tongue.ActivationFloor")),
    gain = Number(at(config, "Tongue.Gain")),
    gamma = Number(at(config, "Tongue.Gamma"));
  const d = Array.from({ length: 41 }, (_, i) => {
    const x = i / 40;
    const y = x > floor ? Math.min(1, Math.pow((x - floor) / Math.max(1e-4, 1 - floor), gamma) * gain) : 0;
    return (i ? "L" : "M") + (4 + x * 92).toFixed(1) + " " + (72 - y * 64).toFixed(1);
  }).join("");
  return (
    <svg className="curve" viewBox="0 0 100 76" role="img" aria-label={label}>
      <path d="M4 8V72H96" className="axis" />
      <path d="M4 72L96 8" className="linear" />
      <path d={d} className="response" />
    </svg>
  );
}

type Readiness = { state: Status; text: string; ready: boolean };

/** Whether the current session can be saved, and what is missing when it cannot. */
function readiness(t: T, fit: Fit | undefined, autoEye: boolean, autoFace: boolean, outdated: boolean): Readiness {
  const eye = autoEye && !!fit?.blinkLocked && fit.centerLocked;
  const face = autoFace && !!fit?.faceLocked;
  const wait = (text: string): Readiness => ({ state: "off", text, ready: false });
  const ready = (text: string, state: Status = "ok"): Readiness => ({ state, text, ready: true });
  if (!autoEye && !autoFace) return wait(t("Turn on eye or face calibration first", "请先开启眼部或脸部自动校准"));
  if (outdated) return wait(t("Update the module to v1.4.1 first", "请先把追踪模块更新到 v1.4.1"));
  if (!eye && !face)
    return wait(t("Wear the headset, look ahead for 2–3\u00a0s", "请先戴上头显，放松平视 2–3 秒"));
  if (autoEye && !eye) return ready(t("Eyes still learning. Saves the face only", "眼部仍在学习，现在固化只保存脸部"), "warn");
  if (autoFace && !face) return ready(t("Face still learning. Saves the eyes only", "脸部仍在学习，现在固化只保存眼部"), "warn");
  if (fit!.stale && fit!.capturedUtc) {
    const time = new Date(fit!.capturedUtc).toLocaleTimeString([], { hour: "2-digit", minute: "2-digit" });
    return ready(t(`Locked at ${time} — ready to save`, `${time} 已锁锚，可直接固化`));
  }
  return ready(
    eye && face
      ? t("Eye + Face locked — ready to save", "眼部与脸部已锁锚，可直接固化")
      : eye
        ? t("Eyes locked — ready to save", "眼部已锁锚，可直接固化")
        : t("Face locked — ready to save", "脸部已锁锚，可直接固化"),
  );
}

export function Tuning({ t, studio, busy, act, refresh, goToTab }: PanelProps) {
  const binocular = headsets(studio).current.id === "Pico4Pro";
  const [config, set] = useState<Config>();
  const [writing, mark] = useState(0);
  const [failed, fail] = useState(false);
  const [centered, setCentered] = useState(0);
  const [countdown, setCountdown] = useState(0);
  const [fit, setFit] = useState<Fit>();
  useEffect(() => {
    rpc<Config>("config")
      .then(set)
      .catch(() => fail(true));
  }, []);
  useEffect(() => {
    if (!centered) return;
    const timer = setTimeout(() => setCentered(0), 2600);
    return () => clearTimeout(timer);
  }, [centered]);
  const learning = config?.CalibrationMode === "Auto";
  useEffect(() => {
    if (!learning) return;
    let current = true;
    const poll = () =>
      rpc<Fit>("calibrationStatus")
        .then((next) => {
          if (current) setFit(next);
        })
        .catch(() => {});
    poll();
    const timer = setInterval(poll, 1000);
    return () => {
      current = false;
      clearInterval(timer);
      setFit(undefined);
    };
  }, [learning]);
  function tune(path: string, value: number | boolean) {
    set((previous) => {
      const copy = structuredClone(previous!);
      const keys = path.split("."),
        key = keys.pop()!;
      keys.reduce((o, k) => o[k] as Config, copy)[key] = value;
      return copy;
    });
    mark((n) => n + 1);
    rpc("tune", { path, value })
      .catch(() => {
        fail(true);
        rpc<Config>("config")
          .then(set)
          .catch(() => {});
      })
      .finally(() => mark((n) => n - 1));
  }
  function replace(name?: string) {
    setCountdown(0);
    act(
      async () => {
        set(await rpc<Config>(name ? "preset" : "restore", { name }));
        fail(false);
        await refresh();
      },
      t("Settings saved", "配置已保存"),
    );
  }
  function lock() {
    setCountdown(0);
    act(async () => {
      const saved = await rpc<{ config: Config; eye: boolean; face: boolean }>("lockCalibration");
      set(saved.config);
      fail(false);
      await refresh();
      return saved.eye && saved.face
        ? t("Saved to Personal. Automatic calibration is off", "已固化为个人精校，自动校准已关闭")
        : saved.eye
          ? t("Eyes saved to Personal. Automatic calibration is off", "已固化眼部校准，自动校准已关闭")
          : t("Face saved to Personal. Automatic calibration is off", "已固化脸部校准，自动校准已关闭");
    });
  }
  const mode = config?.CalibrationMode;
  const modes = ["Auto", "Personal", "Raw", ...(mode === "Legacy" ? ["Legacy"] : [])];
  const raw = mode === "Raw";
  const auto = mode === "Auto";
  const autoEye = !!config?.AutoEye,
    autoFace = !!config?.AutoFace;
  const installed = studio?.health.module?.version;
  const save = readiness(t, fit, autoEye, autoFace, !!studio?.health.running && !!installed && newer("1.4.1", installed));
  const learned = (on: boolean, locked: boolean, off: string) =>
    !auto
      ? t("Auto mode only", "仅自动通用可用")
      : !on
        ? off
        : locked
          ? t("Locked for this session", "本次佩戴已锁锚")
          : t("Learning now", "正在学习静息状态");
  const shadowed = studio?.health.config === "shadowed";
  const centerable = auto && autoEye && !shadowed;
  const waiting = busy || writing > 0;
  // The module takes the center half a second after the request, while the eyes would still be on the button.
  useEffect(() => {
    if (!countdown) return;
    if (!centerable) {
      setCountdown(0);
      return;
    }
    if (waiting) return;
    const timer = setTimeout(() => {
      setCountdown(countdown - 1);
      if (countdown > 1) return;
      act(
        async () => {
          set(await rpc<Config>("recenter"));
          setCentered((n) => n + 1);
        },
        t("Centering. Keep looking straight ahead", "正在居中，请继续目视正前方"),
      );
    }, 1000);
    return () => clearTimeout(timer);
  }, [countdown, centerable, waiting]);
  const restJaw = useFrame((f) => (f.highRestJawBlockingAuto ? f.observedRestJaw : null)),
    restJawLimit = useFrame((f) => f.restJawLimit);
  const highJaw = auto && autoFace && !shadowed && !fit?.faceLocked && restJaw !== null;

  const toggle = (path: string, label: string, hint: string, disabled = false, controls?: ReactNode) => {
    const on = !!at(config!, path);
    const off = busy || disabled || raw;
    return (
      <div className={"control " + (on ? "on" : "")} key={path}>
        <div className="controlHead">
          <div>
            <h3>{label}</h3>
            <p>{hint}</p>
          </div>
          <button
            role="switch"
            aria-label={label}
            className="switch"
            aria-checked={on}
            disabled={off}
            onClick={() => tune(path, !on)}
          >
            <i />
          </button>
        </div>
        {controls}
      </div>
    );
  };
  const sliders = (items: Slider[]) => (
    <div className="sliders">
      {items.map(([path, label, min, max, step, unit]) => {
        const n = Number(at(config!, path));
        return (
          <label className="slider" key={path}>
            <span>{label}</span>
            <output>
              {n.toFixed(step === 1 ? 0 : step === 0.1 ? 1 : 2)}
              {unit && <small>{unit}</small>}
            </output>
            <input
              type="range"
              min={min}
              max={max}
              step={step}
              value={n}
              disabled={busy || raw}
              style={{ "--at": (n - min) / (max - min) } as CSSProperties}
              onChange={(e) => tune(path, Number(e.target.value))}
            />
          </label>
        );
      })}
    </div>
  );

  const explain: Record<string, string> = {
    Auto: t(
      "Learns your resting face in 2–3 s. If only you wear this headset, lock it once and you are done.",
      "放松平视 2–3 秒即可学会你的静息状态。只有你自己戴的话，校准一两次再固化就够了。",
    ),
    Personal: t(
      "Your own fixed values. One or two calibrations are enough, so nothing relearns in the background.",
      "使用你固定下来的参数。校准一两次就够了，不会再在后台反复重校。",
    ),
    Raw: t(
      "Passes the headset signal straight through. Shaping below is paused.",
      "直接输出头显信号，下方的整形与补偿暂停生效。",
    ),
    Legacy: t(
      "Keeps your older custom settings. Switch to Auto to calibrate every session.",
      "沿用你以前改过的配置，切换到自动通用可启用自动校准。",
    ),
  };

  return (
    <div className="tuning">
      <section className="commandBar">
        <Segmented
          className="modes"
          label={t("Calibration mode", "校准模式")}
          disabled={!config || busy || writing > 0}
          labels={[
            t("Auto", "自动通用"),
            t("Personal", "个人精校"),
            t("Raw", "原始信号"),
            ...(mode === "Legacy" ? [t("Legacy", "旧版配置")] : []),
          ]}
          selected={modes.indexOf(String(mode))}
          onSelect={(i) => {
            if (mode !== modes[i]) replace(modes[i]);
          }}
        />
        <button
          className={"recenter " + (countdown ? "counting" : "")}
          disabled={!countdown && (!centerable || waiting)}
          title={
            !auto
              ? t("Available in Auto mode", "仅在自动通用模式下可用")
              : !autoEye
                ? t("Turn on Auto eye calibration first", "请先开启自动眼部校准")
                : undefined
          }
          onClick={() => setCountdown(countdown ? 0 : 3)}
        >
          {centered > 0 && (
            <motion.i
              key={centered}
              className="ripple"
              initial={{ opacity: 0.55, scale: 1 }}
              animate={{ opacity: 0, scale: 1.16 }}
              transition={{ duration: 0.7, ease: "easeOut" }}
            />
          )}
          {countdown ? <X /> : centered > 0 ? <Check /> : <Crosshair />}
          {countdown
            ? t(`Cancel (${countdown})`, `取消（${countdown}）`)
            : centered > 0
              ? t("Centering…", "正在居中…")
              : t("Recenter now", "一键直视居中")}
        </button>
        <span className="utilities">
          <button className="quiet" disabled={busy} onClick={() => act(() => rpc("folder"))}>
            <FolderOpen />
            {t("Folder", "配置目录")}
          </button>
          <button className="quiet" disabled={busy || !studio?.health.canRestore} onClick={() => replace()}>
            <Undo2 />
            {t("Restore", "恢复备份")}
          </button>
          <button className="quiet" disabled={busy} onClick={() => replace("Auto")}>
            <RotateCcw />
            {t("Reset", "重置")}
          </button>
        </span>
      </section>
      <div className="modeNote">
        {countdown ? (
          <p className="lookAhead" role="status">
            {t(`Relax your face and look straight ahead (${countdown} s)…`, `请放松面部，目视正前方（${countdown} 秒）…`)}
          </p>
        ) : (
          <p>{explain[String(mode)] ?? ""}</p>
        )}
        <span className={failed || shadowed ? "attention" : ""}>
          <Dot state={failed || shadowed ? "warn" : config ? "ok" : "off"} />
          {failed
            ? t("Could not save. Check permissions and JSON.", "保存失败，请检查文件权限和 JSON 语法")
            : shadowed
              ? t("A module-local file overrides these edits", "模块目录下的配置优先于此处修改")
              : writing
                ? t("Saving…", "正在保存…")
                : t("Saved on change, live in 200 ms", "调整即保存，200 ms 热重载")}
        </span>
      </div>
      {highJaw && (
        <div className="notice" role="status">
          <TriangleAlert />
          <div>
            <h3>{t("Your jaw reads high at rest", "你的静息下巴读数偏高")}</h3>
            <p>
              {t(
                `Measured ${restJaw.toFixed(3)}, above the ${restJawLimit.toFixed(2)} Auto accepts, so the face may never lock. Guided calibration fits a profile to it.`,
                `实测 ${restJaw.toFixed(3)}，高于自动模式上限 ${restJawLimit.toFixed(2)}，自动脸部校准可能无法锁定。建议用引导校准生成个人配置。`,
              )}
            </p>
          </div>
          <span className="actions">
            <button disabled={busy} onClick={() => goToTab(CALIBRATION)}>
              {t("Guided calibration", "前往引导校准")}
              <ArrowRight />
            </button>
          </span>
        </div>
      )}
      {config && (
        <section className={"baseline " + (auto ? "" : "idle")}>
          {toggle(
            "AutoEye",
            t("Auto eye calibration", "自动眼部校准"),
            learned(autoEye, !!fit?.blinkLocked && fit.centerLocked, t("Using fixed eye values", "使用固定的眼部参数")),
            !auto || shadowed,
          )}
          {toggle(
            "AutoFace",
            t("Auto face baseline", "自动脸部基线"),
            learned(autoFace, !!fit?.faceLocked, t("Face is not corrected", "不修正脸部静息偏移")),
            !auto || shadowed,
          )}
          <div className="saveFit">
            <div>
              <h3>
                {mode === "Personal" ? t("Calibration is locked", "校准已固化") : t("Save and lock calibration", "固化当前校准")}
              </h3>
              <p role="status">
                {auto && <Dot state={shadowed ? "warn" : save.state} />}
                {mode === "Personal" && <Dot state="ok" />}
                {auto
                  ? shadowed
                    ? t("Remove the module-local file first", "请先移除模块目录内的配置文件")
                    : save.text
                  : mode === "Personal"
                    ? t("To learn again, switch to Auto or use Restore", "想重新学习，可切回自动通用或恢复备份")
                    : t("Available in Auto mode", "仅在自动通用模式下可用")}
              </p>
            </div>
            {mode === "Personal" ? (
              <span className="fixedMark">
                <Lock />
              </span>
            ) : (
              <button
                className={auto && save.ready && !shadowed ? "primary" : ""}
                disabled={!auto || !save.ready || shadowed || busy || writing > 0}
                title={t("Saves to Personal and turns automatic calibration off", "存入个人精校，并关闭自动校准")}
                onClick={lock}
              >
                <Lock />
                {t("Save and lock", "固化并关闭自动校准")}
              </button>
            )}
          </div>
        </section>
      )}
      {config && (
        <div className={"groups " + (raw ? "paused" : "")}>
          <section className="group gaze">
            <h2>{t("Gaze", "视线")}</h2>
            {toggle(
              "Eye.Dynamics.Enabled",
              t("Smooth gaze", "平滑视线"),
              t("Steady while you hold a gaze, quick when you look away", "注视时稳定，快速扫视时及时跟上"),
              false,
              sliders([
                [
                  "Eye.Dynamics.FixationFrequencyHz",
                  t("Fixation", "注视响应"),
                  0.5,
                  Math.min(30, Number(at(config, "Eye.Dynamics.SaccadeFrequencyHz"))),
                  0.1,
                  "Hz",
                ],
                [
                  "Eye.Dynamics.SaccadeFrequencyHz",
                  t("Saccades", "扫视响应"),
                  Math.max(2, Number(at(config, "Eye.Dynamics.FixationFrequencyHz"))),
                  60,
                  0.1,
                  "Hz",
                ],
              ]),
            )}
            {toggle(
              "Eye.Conjugate.Enabled",
              t("Conjugate gaze", "双眼联动"),
              binocular
                ? t("Lightly aligns the eyes. Each keeps its own gaze", "轻微对齐双眼，保留各自的视线")
                : t("Keeps both eyes aligned and reduces crossing", "让两眼朝向一致，减少斗鸡眼"),
              false,
              sliders([
                ["Eye.Conjugate.ConjugateWeightX", t("Horizontal", "水平权重"), 0, 1, 0.01],
                ["Eye.Conjugate.ConjugateWeightY", t("Vertical", "垂直权重"), 0, 1, 0.01],
              ]),
            )}
            {toggle(
              "Eye.EyelidGazeCoupling.Enabled",
              t("Eyelid coupling", "眼睑联动"),
              t("Lids follow your gaze up and down", "眼睑随视线上下自然移动"),
              false,
              sliders([
                ["Eye.EyelidGazeCoupling.DownwardDroopWeight", t("Downward droop", "下视垂睑"), 0, 0.4, 0.01],
              ]),
            )}
            <Disclosure title={t("Advanced gaze", "高级视线设置")}>
              {mode === "Legacy" &&
                toggle(
                  "Eye.AdaptiveBaseline.Enabled",
                  t("Adaptive baseline", "自适应基线"),
                  t("Corrects slow drift while you rest", "静息时修正缓慢漂移"),
                )}
              {binocular &&
                toggle(
                  "Eye.Conjugate.FollowOpenEye",
                  t("Follow the open eye", "闭眼时跟随另一只眼"),
                  t("A closing eye takes its gaze from the other one", "眨单眼时，闭上的眼睛沿用睁开那只的视线"),
                )}
              {sliders([
                ["Eye.GazeGainX", t("Horizontal gain", "水平增益"), 0.1, 4, 0.01],
                ...(!auto || !autoEye
                  ? ([
                      ["Eye.GazeGainUp", t("Upward gain", "向上增益"), 0, 5, 0.01],
                      ["Eye.GazeGainDown", t("Downward gain", "向下增益"), 0, 5, 0.01],
                    ] as Slider[])
                  : []),
              ])}
            </Disclosure>
          </section>
          <div className="aside">
            <section className="group face">
              <h2>{t("Face and lids", "面部与眼睑")}</h2>
              {toggle(
                "SmileBlinkCompensation",
                t("Smile-blink guard", "笑眼防眯补偿"),
                t("Your eyes stay open when you smile", "大笑时双眼不会被误判为眯眼"),
                mode === "Legacy",
              )}
              {toggle(
                "Eye.WinkLatch.Enabled",
                t("Wink latch", "单眼闭合锁存"),
                binocular
                  ? t("Bridges a brief dropout while you wink", "眨单眼时补上短暂的信号丢失")
                  : t("The open eye stays open while you wink", "单眼眨眼时，另一只眼保持睁开"),
              )}
            </section>
            <section className="group tongue">
              <h2>{t("Tongue", "舌形")}</h2>
              {toggle(
                "Tongue.Enabled",
                t("Tongue shaping", "舌形塑形"),
                t("Turns a flickering signal into smooth motion", "把闪烁的吐舌信号变得连续平滑"),
                false,
                <div className="shaped">
                  <TongueCurve config={config} label={t("Tongue response curve", "舌形响应曲线")} />
                  {sliders([
                    ["Tongue.Gain", t("Tongue gain", "舌形增益"), 0.1, 4, 0.01],
                    ["Tongue.Gamma", t("Response curve", "响应曲线"), 0.2, 4, 0.01],
                  ])}
                </div>,
              )}
              <Disclosure title={t("Advanced timing", "高级时间设置")}>
                {sliders([
                  ["Eye.WinkLatch.MaxHoldSeconds", t("Wink hold", "单眼保持"), 0.2, 15, 0.1, "s"],
                  ["Tongue.RiseTimeMs", t("Tongue rise", "伸舌时间"), 0, 500, 1, "ms"],
                  ["Tongue.FallTimeMs", t("Tongue fall", "收舌时间"), 0, 1000, 1, "ms"],
                  ["Tongue.HoldMs", t("Tongue hold", "保持时间"), 0, 1000, 1, "ms"],
                ])}
              </Disclosure>
            </section>
          </div>
        </div>
      )}
    </div>
  );
}
