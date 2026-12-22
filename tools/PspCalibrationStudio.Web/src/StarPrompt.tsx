import { Star } from "lucide-react";
import type { T } from "./bridge";
import { Sheet } from "./Sheet";

/** One-time gentle GitHub Star reminder shown on the second launch after onboarding. */
export function StarPrompt({
  t,
  onStar,
  onDismiss,
}: {
  t: T;
  onStar: () => void;
  onDismiss: () => void;
}) {
  return (
    <Sheet t={t} className="starPrompt" title={t("Star on GitHub", "在 GitHub 点个 Star")} dismissOnScrim onClose={onDismiss}>
      <div className="starPromptBody">
        <div className="starBadge" aria-hidden="true">
          <Star />
        </div>
        <h1>{t("Enjoying the tracking? Star on GitHub", "用得顺手的话，给项目点个 Star？")}</h1>
        <p className="lead">
          {t(
            "This open-source module is free for PICO users. A quick star on GitHub helps more people find it.",
            "这个开源项目免费提供给 PICO 玩家使用。如果追踪效果帮到了你，点个 Star 能让更多朋友找到它。",
          )}
        </p>
        <p className="starHint">
          {t(
            "You can open the repo anytime from the top-right star icon. This reminder won't show again.",
            "以后随时可点右上角星标直达仓库，本提示不会再弹出。",
          )}
        </p>
      </div>
      <footer>
        <span className="actions">
          <button className="quiet" onClick={onDismiss}>
            {t("Maybe later", "下次一定")}
          </button>
          <button className="primary" onClick={onStar}>
            <Star />
            {t("Star on GitHub", "去点个 Star")}
          </button>
        </span>
      </footer>
    </Sheet>
  );
}
