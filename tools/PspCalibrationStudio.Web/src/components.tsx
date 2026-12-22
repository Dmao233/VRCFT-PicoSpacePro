import { memo, useId, useState, type ReactNode } from "react";
import { motion } from "framer-motion";
import { ChevronDown } from "lucide-react";
import type { HeadsetId } from "./bridge";

// Settles in roughly 200 ms without visible overshoot.
export const spring = { type: "spring", stiffness: 560, damping: 42, mass: 0.7 } as const;
const ease = { duration: 0.2, ease: [0.2, 0.7, 0.2, 1] } as const;

export const SlidingNumber = memo(function SlidingNumber({ value }: { value: string | number }) {
  const chars = String(value).split("");
  return (
    <span className="digits">
      <span className="spoken">{value}</span>
      {chars.map((char, i) =>
        /[0-9]/.test(char) ? (
          <span key={chars.length - i} className="digit" aria-hidden="true">
            <span style={{ transform: "translateY(-" + char + "00%)" }}>
              {"0123456789".split("").map((n) => (
                <span key={n}>{n}</span>
              ))}
            </span>
          </span>
        ) : (
          <span key={chars.length - i} aria-hidden="true">
            {char}
          </span>
        ),
      )}
    </span>
  );
});

export function Segmented({
  labels,
  selected,
  onSelect,
  label,
  disabled = false,
  className = "",
}: {
  labels: ReactNode[];
  selected: number;
  onSelect: (index: number) => void;
  label: string;
  disabled?: boolean;
  className?: string;
}) {
  const id = useId();
  return (
    <div className={"segmented " + className} role="group" aria-label={label}>
      {labels.map((item, i) => (
        <button key={i} aria-pressed={selected === i} disabled={disabled} onClick={() => onSelect(i)}>
          {selected === i && <motion.i className="pill" layoutId={id} layoutDependency={selected} transition={spring} />}
          <span>{item}</span>
        </button>
      ))}
    </div>
  );
}

/** Which headset everything in Studio is about. */
export function HeadsetPicker({
  label,
  all,
  current,
  disabled,
  onSelect,
}: {
  label: string;
  all: { id: HeadsetId; name: string }[];
  /** Undefined until the desktop has answered. */
  current?: HeadsetId;
  disabled: boolean;
  onSelect: (id: HeadsetId) => void;
}) {
  return (
    <Segmented
      className="headsets"
      label={label}
      labels={all.map((h) => h.name)}
      selected={all.findIndex((h) => h.id === current)}
      disabled={disabled}
      onSelect={(i) => onSelect(all[i].id)}
    />
  );
}

export function Fold({ open, children }: { open: boolean; children: ReactNode }) {
  return (
    <motion.div
      className="fold"
      inert={!open}
      initial={false}
      animate={{ height: open ? "auto" : 0, opacity: open ? 1 : 0 }}
      transition={ease}
    >
      <div>{children}</div>
    </motion.div>
  );
}

export function FoldButton({ open, toggle, children }: { open: boolean; toggle: () => void; children: ReactNode }) {
  return (
    <button className={"foldButton " + (open ? "open" : "")} aria-expanded={open} onClick={toggle}>
      {children}
      <ChevronDown />
    </button>
  );
}

export function Disclosure({ title, children }: { title: ReactNode; children: ReactNode }) {
  const [open, set] = useState(false);
  return (
    <div className="disclosure">
      <FoldButton open={open} toggle={() => set(!open)}>
        {title}
      </FoldButton>
      <Fold open={open}>{children}</Fold>
    </div>
  );
}

export type Status = "live" | "ok" | "warn" | "bad" | "off";
export function Dot({ state = "off" }: { state?: Status }) {
  return <i className={"dot " + state} />;
}
export function Pill({ state, children }: { state: Status; children: ReactNode }) {
  return (
    <span className={"statusPill " + state}>
      <Dot state={state} />
      {children}
    </span>
  );
}
