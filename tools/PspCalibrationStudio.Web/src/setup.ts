import { useState } from "react";
import { headsets, rpc, useFrame, useProgress, type Health, type HeadsetId, type Release, type Studio, type T } from "./bridge";
import { connectStatus } from "./health";
import type { Act } from "./main";

export const newer = (left: string, right: string) => {
  const a = left.split(/[.+-]/).map(Number),
    b = right.split(/[.+-]/).map(Number);
  for (let i = 0; i < 3; i++) if (a[i] !== b[i]) return a[i] > b[i];
  return false;
};

/** Headset, module, runtime and update state, shared by Modules, the first-run guide and the announcement. */
export function useSetup({
  t,
  studio,
  act,
  busy,
  update,
  announce,
}: {
  t: T;
  studio?: Studio;
  act: Act;
  busy: boolean;
  update: (health: Health, index?: number) => void;
  announce: () => void;
}) {
  const h = studio?.health;
  const [choice, choose] = useState("");
  const [release, setRelease] = useState<Release>();
  const [downloading, setDownloading] = useState(false);
  const [updatingStudio, setUpdatingStudio] = useState(false);
  const progress = useProgress();
  const running = useFrame((f) => f.running);
  const host = h?.host.tfm;
  const tfm = host || choice;
  const module = h?.module;
  const { all, current: headset, other } = headsets(studio);
  const bundled = headset.bundled;
  const mismatch = !!host && !!module && host !== module.tfm;
  const available = !!tfm && !!(tfm === "net10.0" ? release?.net10 : release?.net7);
  // The release was fetched once. The desktop answers with what it holds for the new headset.
  const pick = async (id: HeadsetId) => {
    const next = await rpc<{ health: Health; release: Release | null }>("headset", { id });
    setRelease(next.release ?? undefined);
    update(next.health);
  };
  return {
    h,
    all,
    headset,
    other,
    select: (id: HeadsetId) => {
      if (id !== headset.id) act(() => pick(id));
    },
    host,
    tfm,
    choice,
    choose,
    release,
    progress,
    running,
    downloading,
    updatingStudio,
    module,
    bundled,
    mismatch,
    available,
    blocked: busy || !tfm || running || !studio,
    online: !!release && available && (release.moduleUpdate || module?.tfm !== tfm),
    upgrade: !!bundled && (!module || mismatch || newer(bundled, module.version)),
    settled: !!module && !mismatch && !!host,
    /** The newer of the two published parts, or undefined when nothing is newer than this PC. */
    published:
      release && (release.moduleUpdate || release.studioUpdate)
        ? newer(release.studioVersion, release.moduleVersion)
          ? release.studioVersion
          : release.moduleVersion
        : undefined,
    install: (source: "online" | "bundle" | "local", done?: () => void) =>
      act(async () => {
        setDownloading(source === "online");
        try {
          const next = await rpc<Health | null>("install", { tfm, source });
          if (next) {
            update(next);
            setRelease(undefined);
            done?.();
          }
        } finally {
          setDownloading(false);
        }
      }),
    check: () =>
      act(async () => {
        const next = await rpc<Release>("check");
        setRelease(next);
        // Say what changed before offering the download.
        if (next.moduleUpdate || next.studioUpdate) announce();
      }),
    updateStudio: () =>
      act(async () => {
        setUpdatingStudio(true);
        try {
          await rpc("updateStudio");
          return t("Verified. Restarting Studio…", "校验通过，正在替换并重启 Studio…");
        } finally {
          setUpdatingStudio(false);
        }
      }),
    downloadStudio: () => act(() => rpc("studio")),
    stop: () => act(async () => update(await rpc("stop"))),
    /** Corrects the PICO Connect settings. A running client is closed only when asked to, otherwise it refuses. */
    repair: (stopRunning = false) =>
      act(async () => {
        const { needsRestart } = connectStatus(t, h?.connect ?? []);
        try {
          update(await rpc("repair", { stopRunning }));
        } catch (e) {
          // PICO Connect may have been opened since the last look. Showing that brings up the two choices.
          await rpc<Health>("status").then((next) => update(next), () => {});
          throw e;
        }
        return needsRestart
          ? t("Closed. Please open PICO Connect again", "已关闭，请重新打开 PICO Connect")
          : stopRunning
            ? t("Closed and repaired. Please open PICO Connect again", "已关闭并修复，请重新打开 PICO Connect")
            : t("Repaired. Please open PICO Connect", "已修复，请打开 PICO Connect");
      }),
    keepOnly: () => act(async () => update(await rpc("keepOnly"))),
    rollback: () =>
      act(async () => {
        const back = h?.rollbackHeadset;
        update(await rpc("rollback"));
        setRelease(undefined);
        // Taking back a headset switch brings the page along.
        if (back && back !== headset.id) await pick(back);
      }),
  };
}
export type Setup = ReturnType<typeof useSetup>;
