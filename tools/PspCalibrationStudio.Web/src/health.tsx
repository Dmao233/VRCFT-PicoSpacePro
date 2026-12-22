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
  const ready = list.length > 0 && list.every((c) => c.ready);
  const invalid = list.some((c) => c.invalid);
  return { ready, invalid, repairable: !ready && list.length > 0, name: (tmp: boolean) => (tmp ? "TMP" : t("Standard", "标准版")) };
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
