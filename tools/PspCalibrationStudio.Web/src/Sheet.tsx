import { useEffect, useId, useRef, type ReactNode } from "react";
import { motion } from "framer-motion";
import { X } from "lucide-react";
import type { T } from "./bridge";

/**
 * A dialog over the workspace. It starts below the title bar, so the window can still be moved,
 * minimized and closed. The workspace behind it is inert while it is open.
 */
export function Sheet({
  t,
  className,
  title,
  dismissOnScrim = false,
  onClose,
  children,
}: {
  t: T;
  className: string;
  title: string;
  dismissOnScrim?: boolean;
  onClose: () => void;
  children: ReactNode;
}) {
  const id = useId();
  const panel = useRef<HTMLDivElement>(null);
  useEffect(() => {
    const before = document.activeElement as HTMLElement | null;
    panel.current?.focus();
    return () => before?.focus?.();
  }, []);
  return (
    <motion.div
      className="scrim"
      initial={{ opacity: 0 }}
      animate={{ opacity: 1 }}
      exit={{ opacity: 0 }}
      transition={{ duration: 0.16 }}
      onClick={(e) => {
        if (dismissOnScrim && e.target === e.currentTarget) onClose();
      }}
      onKeyDown={(e) => {
        if (e.key === "Escape") onClose();
      }}
    >
      <motion.div
        ref={panel}
        role="dialog"
        aria-modal="true"
        aria-labelledby={id}
        tabIndex={-1}
        className={"sheet " + className}
        initial={{ y: 10, scale: 0.985 }}
        animate={{ y: 0, scale: 1 }}
        exit={{ y: 6 }}
        transition={{ duration: 0.22, ease: [0.2, 0.8, 0.2, 1] }}
      >
        <span className="spoken" id={id}>
          {title}
        </span>
        {children}
        <button className="quiet sheetClose" aria-label={t("Close", "关闭")} onClick={onClose}>
          <X />
        </button>
      </motion.div>
    </motion.div>
  );
}
