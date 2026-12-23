import { useSyncExternalStore } from "react";

export type T = (en: string, zh: string) => string;
export type HeadsetId = "PicoSpacePro" | "Pico4Pro";
export type Health = {
  headset: HeadsetId;
  /** The module of the other headset is installed as well, or instead. */
  otherModule: boolean;
  /** Both modules are installed and would share UDP 29765. */
  conflict: boolean;
  /** Whose module the next rollback brings back. Null when it only removes the current one. */
  rollbackHeadset: HeadsetId | null;
  host: { tfm: string | null; version: string | null; ambiguous: boolean };
  msix: boolean;
  running: boolean;
  module: { version: string; tfm: string } | null;
  invalidModule: boolean;
  config: string;
  canRestore: boolean;
  canRollback: boolean;
  connect: {
    tmp: boolean;
    mode: number | null;
    protocol: number | null;
    invalid: boolean;
    running: boolean;
    /** The file is right. A client started before the repair still uses the old settings. */
    configured: boolean;
    needsRestart: boolean;
    ready: boolean;
    /** True once a repair was undone, false once it survived a restart, null while unknown. */
    reverted: boolean | null;
  }[];
  /** Also known when there is no settings file to list. */
  connectRunning: boolean;
};
export type StudioState = {
  onboardingCompleted: boolean;
  lastSeenVersion: string | null;
  launchCount?: number;
  starPromptDismissed?: boolean;
  starClicked?: boolean;
};
/** What the module, or Studio's own receiver, has learned so far. */
export type Fit = {
  available: boolean;
  source: "vrcft" | "studio" | null;
  capturedUtc: string | null;
  blinkLocked: boolean;
  centerLocked: boolean;
  faceLocked: boolean;
  stale: boolean;
};
export type Studio = {
  version: string;
  studioState: StudioState | null;
  welcome: "none" | "onboarding" | "whatsNew";
  headsets: { id: HeadsetId; name: string; configFile: string; bundled: string | null }[];
  email: string;
  health: Health;
  locations: boolean[];
  index: number;
  stages: Stage[];
};
export type Stage = {
  key: string;
  titleZh: string;
  titleEn: string;
  tipZh: string;
  tipEn: string;
  prepDurationSec: number;
  holdDurationSec: number;
};
/** The selected headset and the other one. Names are fixed, so they also work before the desktop answers. */
export function headsets(studio?: Studio) {
  const other = studio?.health.headset === "Pico4Pro" ? 0 : 1;
  const known = studio?.headsets ?? [
    { id: "PicoSpacePro" as const, name: "PICO Space Pro", configFile: "PicoSpaceProConfig.json", bundled: null },
    { id: "Pico4Pro" as const, name: "PICO 4 Pro", configFile: "Pico4ProConfig.json", bundled: null },
  ];
  return { all: known, current: known[1 - other], other: known[other] };
}
export type Release = {
  releaseNotes: string;
  publishedAt: string | null;
  moduleVersion: string;
  studioVersion: string;
  net7: boolean;
  net10: boolean;
  moduleUpdate: boolean;
  studioUpdate: boolean;
};
export type Preview = {
  channels: number;
  frames: number;
  changes: { field: string; before: number; after: number }[];
  /** The jaw rests above what Auto accepts. */
  highRestJaw: boolean;
  neutralJaw: number;
  restJawLimit: number;
  missingGazeDirections: ("up" | "down" | "left" | "right")[];
  cappedGainCount: number;
};
/** Capture modes as the desktop numbers them. */
export const PREP = 1,
  RECORDING = 2,
  COMPLETED = 3,
  CONFIRM_NEUTRAL = 4;
export const capturing = (mode: number) => mode === PREP || mode === RECORDING || mode === CONFIRM_NEUTRAL;
export type Telemetry = {
  running: boolean;
  active: boolean;
  packets: number;
  hz: number;
  ports: { port: number; bound: boolean; hz: number; format: string | null }[];
  /** Counts of the last five seconds. They lag behind, so only "active" tells whether data arrives now. */
  diagnostics: {
    port: number;
    rawPackets: number;
    validPackets: number;
    heartbeatPackets: number;
    allZeroPackets: number;
    compactRejectedPackets: number;
    lastRejectedLength: number | null;
  }[];
  observedRestJaw: number | null;
  /** The jaw rests too high for Auto to learn this face. */
  highRestJawBlockingAuto: boolean;
  restJawLimit: number;
  tick: {
    mode: number;
    stageIndex: number;
    remainingSeconds: number;
    overallProgress01: number;
    totalCapturedFrames: number;
    neutralRetryCount: number;
    neutralWarning: "off_center" | "unsteady" | null;
    neutralGazeX: number;
    neutralGazeY: number;
    /** Up, down, left, right while eye_gaze records, otherwise -1. */
    subCueIndex: number;
  };
  eye: {
    leftGazeX: number;
    leftGazeY: number;
    rightGazeX: number;
    rightGazeY: number;
    leftBlink: number;
    rightBlink: number;
    eyeLookVerticalSigned: number;
    eyeLookHorizontalSigned: number;
    jawOpen: number;
    mouthSmile: number;
    mouthPucker: number;
    cheekPuff?: number;
    tongueOut: number;
  };
};
const empty: Telemetry = {
  running: false,
  active: false,
  packets: 0,
  hz: 0,
  ports: [29765, 29763].map((port) => ({ port, bound: false, hz: 0, format: null })),
  diagnostics: [],
  observedRestJaw: null,
  highRestJawBlockingAuto: false,
  restJawLimit: 0,
  tick: {
    mode: 0,
    stageIndex: 0,
    remainingSeconds: 0,
    overallProgress01: 0,
    totalCapturedFrames: 0,
    neutralRetryCount: 0,
    neutralWarning: null,
    neutralGazeX: 0,
    neutralGazeY: 0,
    subCueIndex: -1,
  },
  eye: {
    leftGazeX: 0,
    leftGazeY: 0,
    rightGazeX: 0,
    rightGazeY: 0,
    leftBlink: 0,
    rightBlink: 0,
    eyeLookVerticalSigned: 0,
    eyeLookHorizontalSigned: 0,
    jawOpen: 0,
    mouthSmile: 0,
    mouthPucker: 0,
    tongueOut: 0,
  },
};

type Webview = {
  postMessage(data: unknown): void;
  addEventListener(type: "message", listener: (e: MessageEvent) => void): void;
};
const host = (window as Window & { chrome?: { webview?: Webview } }).chrome?.webview;
let sequence = 0;
const pending = new Map<number, { resolve: (value: unknown) => void; reject: (reason: string) => void }>();
let frame = empty,
  progress = 0;
const listeners = new Set<() => void>();
const subscribe = (fn: () => void) => {
  listeners.add(fn);
  return () => {
    listeners.delete(fn);
  };
};
export function useFrame<V>(read: (frame: Telemetry) => V) {
  return useSyncExternalStore(subscribe, () => read(frame));
}
export const useProgress = () => useSyncExternalStore(subscribe, () => progress);
// Coalesce bursts from the native dispatcher. Keep the optical frame current while
// letting counters settle between changes, even with 90 Hz input.
let waiting = false,
  lastReadout = -Infinity;
host?.addEventListener("message", ({ data }) => {
  if (data.method === "telemetry") {
    const next: Telemetry = data.params;
    const now = performance.now();
    if (now - lastReadout >= 180 || !next.active || !frame.active) lastReadout = now;
    else {
      next.packets = frame.packets;
      next.hz = frame.hz;
    }
    if (next.tick.mode === frame.tick.mode && (next.tick.mode === 0 || next.tick.mode === COMPLETED))
      next.tick = frame.tick;
    frame = next;
  } else if (data.method === "progress") progress = data.params;
  else {
    const handler = pending.get(data.id);
    pending.delete(data.id);
    if (data.error) handler?.reject(data.error.message);
    else handler?.resolve(data.result);
    return;
  }
  if (!waiting) {
    waiting = true;
    requestAnimationFrame(() => {
      waiting = false;
      listeners.forEach((fn) => fn());
    });
  }
});
export function command(method: string) {
  host?.postMessage({ jsonrpc: "2.0", id: 0, method, params: {} });
}
export function rpc<R = boolean>(method: string, params: unknown = {}): Promise<R> {
  return new Promise((resolve, reject) => {
    if (!host) {
      reject("desktop");
      return;
    }
    const id = ++sequence;
    pending.set(id, { resolve: (value) => resolve(value as R), reject });
    host.postMessage({ jsonrpc: "2.0", id, method, params });
  });
}
