import { useState, type CSSProperties, type ReactNode } from "react";
import { motion } from "framer-motion";
import { ArrowRight, Check, ChevronRight, CircleStop, Eye, Lock, PackageCheck, ScanFace, Smile, Sparkles, Waves, Wrench, Zap } from "lucide-react";
import { Avatar, helloLabel } from "./Avatar";
import { useFrame, type T } from "./bridge";
import { ConnectRepair } from "./ConnectRepair";
import { Dot, HeadsetPicker, Segmented, type Status } from "./components";
import { connectStatus, connectValue } from "./health";
import { releases } from "./releaseNotes";
import type { Setup } from "./setup";
import { Sheet } from "./Sheet";

export const MODULES = 0,
  CALIBRATION = 1,
  TUNING = 2;

function Task({ state, title, note, children }: { state: Status; title: string; note: ReactNode; children?: ReactNode }) {
  return (
    <div className="task">
      <span className={"taskMark " + state}>{state === "ok" ? <Check /> : <Dot state={state} />}</span>
      <div>
        <h3>{title}</h3>
        <p>{note}</p>
      </div>
      {children}
    </div>
  );
}

/** Four short steps for a first launch. Leaving at any point counts as done. */
export function Onboarding({
  t,
  setup,
  busy,
  onNews,
  onFinish,
}: {
  t: T;
  setup: Setup;
  busy: boolean;
  onNews: () => void;
  onFinish: (tab?: number) => void;
}) {
  const [step, go] = useState(0);
  const [guided, chooseGuided] = useState(false);
  const [feature, show] = useState(0);
  const streaming = useFrame((f) => f.active || f.running);
  const { h, host, module, bundled, settled, upgrade, headset, other } = setup;
  const connect = connectStatus(t, h?.connect ?? []);
  const shown = h?.connect.find((c) => !c.ready) ?? h?.connect[0];
  const installed = settled && !upgrade && !h?.conflict;
  const checks = [connect.ready, streaming, settled, h?.config === "ready" || h?.config === "missing"].filter(Boolean).length;
  const latest = releases[0];

  const features = [
    {
      icon: Eye,
      clip: "eye_gaze",
      title: t("Auto eye calibration", "自动眼部校准"),
      body: t("Learns how far your lids open and where center is", "学习你的睁眼幅度和视线中心"),
    },
    {
      icon: ScanFace,
      clip: "neutral",
      title: t("Auto face baseline", "自动脸部基线"),
      body: t("Keeps a relaxed mouth from twitching", "放松时嘴角不误动"),
    },
    {
      icon: Smile,
      clip: "smile",
      title: t("Smile-blink guard", "笑眼防眯补偿"),
      body: t("Your eyes stay open when you laugh", "大笑时双眼不会被误判为眯眼"),
    },
    {
      icon: Waves,
      clip: "tongue_misc",
      title: t("Tongue curve", "舌形响应曲线"),
      body: t("Smooths a flickering tongue signal", "让闪烁的吐舌信号变得平滑"),
    },
  ];

  const steps = [
    {
      name: t("Install", "安装"),
      clip: "greet",
      title: t("Which headset do you wear?", "你用的是哪款头显？"),
      lead: t(
        "Each one has its own module. Studio installs the right build and backs up other PICO modules. VirtualDesktop stays untouched.",
        "两款头显各有专属模块。Studio 会装好匹配的版本，并备份其他 PICO 模块，不会改动 VirtualDesktop。",
      ),
      body: (
        <>
          <HeadsetPicker
            label={t("Headset", "头显")}
            all={setup.all}
            current={h && headset.id}
            disabled={busy || !h}
            onSelect={setup.select}
          />
          {h && !host && (
            <Segmented
              className="runtime"
              label={t("VRCFT version", "VRCFT 版本")}
              labels={["VRCFT 5.2.x", "VRCFT 5.4.5+ · 6.0"]}
              selected={["net7.0", "net10.0"].indexOf(setup.choice)}
              onSelect={(i) => setup.choose(i ? "net10.0" : "net7.0")}
            />
          )}
          <div className="tasks">
            <Task
              state={installed ? "ok" : h ? "warn" : "off"}
              title={t(`${headset.name} module`, `${headset.name} 模块`)}
              note={
                !h
                  ? t("Checking this PC", "正在检查本机")
                  : installed
                    ? `v${module!.version} · ${module!.tfm}`
                    : setup.running
                      ? t("Close VRCFT before installing", "安装前需要先关闭 VRCFT")
                      : !setup.tfm
                        ? t("Choose your VRCFT version above", "请先在上方选择 VRCFT 版本")
                        : h.otherModule
                          ? t(`Replaces the ${other.name} module, which is backed up`, `会替换 ${other.name} 模块，并先备份`)
                          : module
                          ? t(`v${module.version} is installed`, `已安装 v${module.version}`)
                          : t("Not installed yet", "尚未安装")
              }
            >
              {h && !installed && bundled && (setup.running ? (
                <button disabled={busy} onClick={setup.stop}>
                  <CircleStop />
                  {t("Stop VRCFT", "关闭 VRCFT")}
                </button>
              ) : (
                <button className="primary" disabled={setup.blocked} onClick={() => setup.install("bundle")}>
                  <PackageCheck />
                  {(module && upgrade ? t("Upgrade to ", "升级到 ") : t("Install ", "安装 ")) + "v" + bundled}
                </button>
              ))}
            </Task>
            <Task
              state={connect.ready ? "ok" : h ? "warn" : "off"}
              title="PICO Connect"
              note={
                !h
                  ? t("Checking this PC", "正在检查本机")
                  : connect.ready
                    ? connectValue(t, shown!)
                    : connect.needsRestart
                      ? t("Settings saved, waiting for a restart", "配置已写入，等待重启")
                    : shown
                      ? t("Face tracking needs Mode 1 · Protocol 2", "面部追踪需要模式 1 · 协议 2")
                      : t("Open PICO Connect once, then come back", "请先启动一次 PICO Connect")
              }
            >
              {connect.repairable && !connect.running && (
                <button disabled={busy} onClick={() => setup.repair()}>
                  <Wrench />
                  {t("Repair", "备份并修复")}
                </button>
              )}
            </Task>
          </div>
          <ConnectRepair {...{ t, setup, busy }} />
        </>
      ),
    },
    {
      name: t("Calibrate", "校准"),
      clip: guided ? "jaw_open" : "neutral",
      title: t("Pick how you calibrate", "选一种校准方式"),
      lead: t(
        "For a single wearer, once or twice is enough. Both paths end in a fixed profile that does not keep changing.",
        "只有你一个人戴，校准一两次就够了。两种方式最后都会固定下来，不会一直自动重校。",
      ),
      body: (
        <div className="paths" role="radiogroup" aria-label={t("Calibration", "校准方式")}>
          {[
            {
              icon: Zap,
              title: t("Quick fit", "快速校准"),
              time: t("2–3 seconds", "2–3 秒"),
              body: t(
                "Put on the headset, relax and look ahead. Then select Save and lock in Tuning.",
                "戴好头显，放松平视前方，再到「镜前调参」点一下「固化」。",
              ),
              flow: [t("Auto", "自动通用"), t("Save and lock", "固化"), t("Personal", "个人精校")],
            },
            {
              icon: Sparkles,
              title: t("3D guided calibration", "3D 引导校准"),
              time: t("About 1 minute", "约 1 分钟"),
              body: t(
                "Copy ten expressions from the avatar. It also measures how far your face moves.",
                "跟着 3D 角色做十个表情，还会测出你的动作幅度，更贴合。",
              ),
              flow: [t("Ten expressions", "十个表情"), t("Apply", "应用"), t("Personal", "个人精校")],
            },
          ].map(({ icon: Icon, title, time, body, flow }, i) => (
            <button
              key={title}
              role="radio"
              aria-checked={guided === !!i}
              className="path"
              onClick={() => chooseGuided(!!i)}
            >
              <span className="pathHead">
                <Icon />
                <b>{title}</b>
                <small>{time}</small>
              </span>
              <span className="pathBody">{body}</span>
              <span className="flow">
                {flow.map((name, n) => (
                  <span key={name}>
                    {n > 0 && <ChevronRight />}
                    {n === 2 && <Lock />}
                    {name}
                  </span>
                ))}
              </span>
            </button>
          ))}
        </div>
      ),
    },
    {
      name: t("Tune", "微调"),
      clip: features[feature].clip,
      title: t("Fine-tune at a mirror", "站到镜子前微调"),
      lead: t(
        "Stand at a VRChat mirror and flip a switch. The change shows up in about 200 ms, with no restart.",
        "站在 VRChat 镜子前直接拨开关，约 200 毫秒生效，不用重启。",
      ),
      body: (
        <>
          <div className="features">
            {features.map(({ icon: Icon, title, body }, i) => (
              <button key={title} aria-pressed={feature === i} onClick={() => show(i)}>
                <Icon />
                <span>
                  <b>{title}</b>
                  <small>{body}</small>
                </span>
              </button>
            ))}
          </div>
          <p className="aside4">
            <span className="mono">{checks}/4</span>
            {t("Something off? Diagnostics checks the whole chain in four steps.", "效果不对？「系统诊断」会逐项检查四个环节。")}
          </p>
        </>
      ),
    },
    {
      name: t("Play", "开玩"),
      clip: "hello",
      title: t("Ready to jump in", "可以出发了"),
      lead: t("Start things in this order, then say hi to your avatar in a mirror.", "按这个顺序启动，再去镜子前和你的虚拟形象打个招呼。"),
      body: (
        <>
          <ol className="order">
            {["PICO Connect", "SteamVR", "VRCFaceTracking", "VRChat"].map((name, i) => (
              <li key={name}>
                <span>{i + 1}</span>
                {name}
              </li>
            ))}
          </ol>
          <div className="fresh4">
            <span className="tag">v{latest.version}</span>
            <div>
              <h3>{t("New in this version", "这个版本新增")}</h3>
              <p>{latest.items.slice(0, 2).map((item) => t(item.title.en, item.title.zh)).join(t(" · ", "、"))}</p>
            </div>
            <button className="quiet" onClick={onNews}>
              {t("Details", "详情")}
            </button>
          </div>
        </>
      ),
    },
  ];
  const { clip, title, lead, body } = steps[step];
  const last = step === steps.length - 1;
  // The main button leads to whatever is still missing on this PC.
  const next = !installed ? MODULES : guided ? CALIBRATION : TUNING;
  const jump = {
    [MODULES]: t("Go to Modules and install", "前往模块管理安装"),
    [CALIBRATION]: t("Start guided calibration", "开始 3D 引导校准"),
    [TUNING]: t("Open Tuning", "打开镜前调参"),
  };

  return (
    <Sheet t={t} className="guide" title={t("Quick guide", "新手指引")} onClose={() => onFinish()}>
      <div className="guideStage">
        <Avatar name={clip} take={step} label={clip === "hello" ? helloLabel(t) : t("Demonstration avatar", "示范角色")} />
        <div className="nameplate">
          <Dot state={installed && connect.ready ? "ok" : h ? "warn" : "off"} />
          <b>{headset.name}</b>
        </div>
      </div>
      <div className="guideBody">
        <ol className="rail">
          {steps.map((s, i) => (
            <li key={s.name} className={i < step ? "done" : i === step ? "current" : ""}>
              <button aria-current={i === step ? "step" : undefined} onClick={() => go(i)}>
                <span>
                  <i style={{ "--done": i <= step ? 1 : 0 } as CSSProperties} />
                </span>
                <small>{s.name}</small>
              </button>
            </li>
          ))}
        </ol>
        <motion.div
          className="guideStep"
          key={step}
          initial={{ opacity: 0, x: 8 }}
          animate={{ opacity: 1, x: 0 }}
          transition={{ duration: 0.2, ease: "easeOut" }}
        >
          <h1>{title}</h1>
          <p className="lead">{lead}</p>
          {body}
        </motion.div>
        <footer>
          {step === 0 ? (
            <button className="quiet" onClick={() => onFinish()}>
              {t("Skip", "跳过")}
            </button>
          ) : (
            <button className="quiet" onClick={() => go(step - 1)}>
              {t("Back", "上一步")}
            </button>
          )}
          <span className="actions">
            {last ? (
              <>
                {next !== CALIBRATION && (
                  <button onClick={() => onFinish(CALIBRATION)}>{t("Guided calibration", "3D 引导校准")}</button>
                )}
                {next === CALIBRATION && <button onClick={() => onFinish(MODULES)}>{t("Modules", "模块管理")}</button>}
                <button className="primary" onClick={() => onFinish(next)}>
                  {jump[next]}
                  <ArrowRight />
                </button>
              </>
            ) : (
              <button className="primary" onClick={() => go(step + 1)}>
                {t("Next", "下一步")}
                <ArrowRight />
              </button>
            )}
          </span>
        </footer>
      </div>
    </Sheet>
  );
}
