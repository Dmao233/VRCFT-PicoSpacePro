import { Power, TriangleAlert, Wrench } from "lucide-react";
import type { T } from "./bridge";
import { connectStatus } from "./health";
import type { Setup } from "./setup";

/**
 * Shown while PICO Connect runs with wrong settings, or with ones it has not loaded yet. Closing it interrupts
 * streaming, so that is always the user's choice.
 */
export function ConnectRepair({ t, setup, busy }: { t: T; setup: Setup; busy: boolean }) {
  const { needsRestart, reverted, repairable, running } = connectStatus(t, setup.h?.connect ?? []);
  if (!needsRestart && !(repairable && running)) return null;
  return (
    <div className="notice" role="status">
      <TriangleAlert />
      <div>
        <h3>
          {needsRestart
            ? t("Settings saved. Restart PICO Connect to use them", "配置已写入，请重启 PICO Connect 使其生效")
            : reverted
              ? t("PICO Connect changed the settings back", "PICO Connect 把配置改了回去")
              : t("PICO Connect is running", "PICO Connect 正在运行")}
        </h3>
        <p>
          {needsRestart
            ? t(
                "Quit it from the system tray and open it again. Closing it here also interrupts streaming for a moment.",
                "请从系统托盘彻底退出，再重新打开。也可以在这里关闭，当前串流会短暂断开。",
              )
            : t(
                "A change made now has no effect, and may be overwritten when it quits. Closing it interrupts streaming for a moment.",
                "直接修改不会生效，它退出时还可能覆盖配置。一键关闭会使当前串流短暂断开。",
              )}
        </p>
      </div>
      <span className="actions">
        {needsRestart ? (
          <button disabled={busy} onClick={() => setup.repair(true)}>
            <Power />
            {t("Close PICO Connect", "关闭 PICO Connect")}
          </button>
        ) : (
          <>
            <button className="quiet" disabled={busy} onClick={() => setup.repair(false)}>
              {t("I quit it, repair now", "我已退出，直接修复")}
            </button>
            <button className="primary" disabled={busy} onClick={() => setup.repair(true)}>
              <Wrench />
              {t("Close and repair", "关闭并修复")}
            </button>
          </>
        )}
      </span>
    </div>
  );
}
