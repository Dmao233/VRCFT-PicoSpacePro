import { useEffect, useRef, useState } from "react";
import { motion } from "framer-motion";
import { type Studio, type T } from "./bridge";
import { Fold, spring } from "./components";
import { Markdown } from "./Markdown";
import { releases } from "./releaseNotes";
import type { Setup } from "./setup";
import { Sheet } from "./Sheet";

/** Release notes: this version and its predecessors, plus a newer GitHub release once one is found. */
export function Announcement({
  t,
  studio,
  setup,
  busy,
  offerGuide,
  onGuide,
  onClose,
}: {
  t: T;
  studio?: Studio;
  setup: Setup;
  busy: boolean;
  offerGuide: boolean;
  onGuide: () => void;
  onClose: () => void;
}) {
  const zh = t("en", "zh") === "zh";
  const { release, published } = setup;
  const current = studio?.version ?? releases[0].version;
  // Structured notes cover versions this build knows. Anything newer comes from GitHub.
  const remote = published && !releases.some((r) => r.version === published) ? published : undefined;
  const versions = [...(remote ? [remote] : []), ...releases.map((r) => r.version)];
  const [chosen, choose] = useState(published ?? current);
  const version = versions.includes(chosen) ? chosen : versions[0];
  const local = releases.find((r) => r.version === version);
  const offered = version === published;
  const body = useRef<HTMLDivElement>(null);
  useEffect(() => {
    if (body.current) body.current.scrollTop = 0;
  }, [version]);
  const date =
    release?.publishedAt &&
    new Date(release.publishedAt).toLocaleDateString(zh ? "zh-CN" : "en-US", { year: "numeric", month: "long", day: "numeric" });
  const installed = setup.module?.version;

  return (
    <Sheet t={t} className="news" title={t("Release notes", "更新公告")} onClose={onClose}>
      <aside>
        <h2>{t("Release notes", "更新公告")}</h2>
        <div role="group" aria-label={t("Version", "版本")}>
          {versions.map((v) => (
            <button key={v} aria-pressed={v === version} onClick={() => choose(v)}>
              {v === version && <motion.i className="pill" layoutId="news-version" transition={spring} />}
              <span>v{v}</span>
              {v === published ? (
                <small className="fresh">{t("New", "新版本")}</small>
              ) : (
                v === current && <small>{t("Current", "当前")}</small>
              )}
            </button>
          ))}
        </div>
      </aside>
      <article>
        <div className="newsBody" ref={body} tabIndex={0} aria-label={"v" + version}>
          <motion.div
            key={version}
            initial={{ opacity: 0, y: 4 }}
            animate={{ opacity: 1, y: 0 }}
            transition={{ duration: 0.18, ease: "easeOut" }}
          >
            {local ? (
              <>
                <span className="eyebrow">
                  {offered ? t("Ready to install", "可以更新") : version === current ? t("What’s new", "本次更新") : t("Earlier release", "历史版本")}
                  <span>v{version}</span>
                </span>
                <h1>{t(local.title.en, local.title.zh)}</h1>
                <p className="lead">{t(local.lead.en, local.lead.zh)}</p>
                <ul>
                  {local.items.map(({ title, body }) => (
                    <li key={title.en}>
                      <h2>{t(title.en, title.zh)}</h2>
                      <p>{t(body.en, body.zh)}</p>
                    </li>
                  ))}
                </ul>
              </>
            ) : (
              <>
                <span className="eyebrow">
                  {t("New release", "发现新版本")}
                  {date && <span>{date}</span>}
                </span>
                <h1>{t(`v${version} is available`, `v${version} 已发布`)}</h1>
                <p className="lead">
                  {t(
                    `You have Studio v${current}${installed ? ` and module v${installed}` : ""}. Nothing downloads until you choose to.`,
                    `当前为 Studio v${current}${installed ? `、模块 v${installed}` : ""}。由你决定何时下载，不会自动更新。`,
                  )}
                </p>
                {release?.releaseNotes ? (
                  <Markdown source={release.releaseNotes} zh={zh} />
                ) : (
                  <p>{t("No notes were published for this version.", "此版本没有发布说明。")}</p>
                )}
              </>
            )}
          </motion.div>
        </div>
        <Fold open={setup.updatingStudio || setup.downloading}>
          <div className="download" role="progressbar" aria-valuenow={setup.progress} aria-valuemin={0} aria-valuemax={100}>
            <i style={{ transform: "scaleX(" + setup.progress / 100 + ")" }} />
          </div>
        </Fold>
        <footer>
          {offerGuide && (
            <button className="quiet" onClick={onGuide}>
              {t("Open quick guide", "查看新手指引")}
            </button>
          )}
          <span className="actions">
            {offered ? (
              <>
                <button className="quiet" onClick={onClose}>
                  {t("Later", "稍后再说")}
                </button>
                {release?.studioUpdate && (
                  <>
                    <button
                      className="quiet"
                      disabled={busy}
                      title={t("Download the release ZIP in your browser instead.", "改为通过浏览器手动下载压缩包。")}
                      onClick={setup.downloadStudio}
                    >
                      {t("Download ZIP", "手动下载")}
                    </button>
                    <button
                      className={setup.online ? "" : "primary"}
                      disabled={busy}
                      onClick={setup.updateStudio}
                    >
                      {setup.updatingStudio
                        ? setup.progress + "%"
                        : t("Update Studio to ", "更新 Studio 到 ") + "v" + release.studioVersion}
                    </button>
                  </>
                )}
                {setup.online &&
                  (setup.running ? (
                    <button disabled={busy} onClick={setup.stop}>
                      {t("Stop VRCFT to update", "关闭 VRCFT 后更新")}
                    </button>
                  ) : (
                    <button className="primary" disabled={setup.blocked} onClick={() => setup.install("online", onClose)}>
                      {setup.downloading
                        ? setup.progress + "%"
                        : t("Update module to ", "更新模块到 ") + "v" + release!.moduleVersion}
                    </button>
                  ))}
              </>
            ) : (
              <button className="primary" onClick={onClose}>
                {t("Got it", "我知道了")}
              </button>
            )}
          </span>
        </footer>
      </article>
    </Sheet>
  );
}
