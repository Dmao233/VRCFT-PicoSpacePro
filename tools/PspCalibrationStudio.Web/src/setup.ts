import { useState } from "react";
import { headsets, rpc, useFrame, useProgress, type Health, type HeadsetId, type Release, type Studio } from "./bridge";
import type { Act } from "./main";

export const newer = (left: string, right: string) => {
  const a = left.split(/[.+-]/).map(Number),
    b = right.split(/[.+-]/).map(Number);
  for (let i = 0; i < 3; i++) if (a[i] !== b[i]) return a[i] > b[i];
  return false;
};

/** Headset, module, runtime and update state, shared by Modules, the first-run guide and the announcement. */
export function useSetup({
  studio,
  act,
  busy,
  update,
  announce,
}: {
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
    stop: () => act(async () => update(await rpc("stop"))),
    repair: () => act(async () => update(await rpc("repair"))),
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
