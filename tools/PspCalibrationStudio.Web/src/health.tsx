import type { Health, T } from "./bridge";

export function configStatus(t: T, state?: string) {
  if (state === "ready") return t("Valid JSON, reloads in 200 ms", "配置有效，200 毫秒热重载");
  if (state === "shadowed") return t("A module-local file takes priority", "模块目录内有优先加载的配置");
  if (state === "missing") return t("Created on first save", "首次保存时创建");
  if (state === "invalid") return t("Cannot read configuration", "无法读取配置");
  return "—";
}

export const dataRoot = (msix?: boolean) =>
  (msix ? "LocalCache\\Roaming" : "%APPDATA%") + "\\VRCFaceTracking";

export function connectStatus(t: T, list: Health["connect"]) {
  const invalid = list.some((c) => c.invalid);
  const configured = list.length > 0 && list.every((c) => c.configured);
  const ready = configured && !list.some((c) => c.needsRestart);
  return {
    ready,
    invalid,
    /** Every file is right, but a client still runs with what it read before. */
    needsRestart: configured && !ready,
    repairable: list.length > 0 && !configured && !invalid,
    /** PICO Connect undid an earlier repair. */
    reverted: list.some((c) => c.reverted),
    /** A client that is not ready is open, so it has to close before a repair can last. */
    running: list.some((c) => c.running && !c.ready),
    name: (tmp: boolean) => (tmp ? "TMP" : t("Standard", "标准版")),
  };
}

export function connectValue(t: T, c: Health["connect"][number]) {
  return c.invalid
    ? t("Unreadable", "无法读取")
    : t("Mode ", "模式 ") + (c.mode ?? "—") + " · " + t("Protocol ", "协议 ") + (c.protocol ?? "—");
}

export function DataLocation({
  t,
  locations,
  index,
  disabled,
  onChange,
}: {
  t: T;
  locations: boolean[];
  index: number;
  disabled: boolean;
  onChange: (index: number) => void;
}) {
  const msixCount = locations.filter(Boolean).length;
  let msixRank = 0;
  return (
    <select
      aria-label={t("Data location", "数据目录")}
      disabled={disabled}
      value={index}
      onChange={(e) => onChange(Number(e.target.value))}
    >
      {locations.map((msix, i) => {
        if (msix) msixRank += 1;
        const label = msix
          ? msixCount > 1
            ? t(`Microsoft Store (MSIX ${msixRank})`, `微软商店 (MSIX ${msixRank})`)
            : t("Microsoft Store (MSIX)", "微软商店 (MSIX)")
          : t("Standard (%APPDATA%)", "常规（Steam / 独立版）");
        return (
          <option key={i} value={i}>
            {label}
          </option>
        );
      })}
    </select>
  );
}
