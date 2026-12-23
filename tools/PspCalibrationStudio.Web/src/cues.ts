// Soft tones for the guided capture, so nobody has to watch the window with a headset on.
type Note = [frequency: number, start: number, length: number];
const cues = {
  go: [[880, 0, 0.14]],
  rest: [[523, 0, 0.26]],
  ask: [
    [659, 0, 0.16],
    [659, 0.24, 0.16],
  ],
  done: [
    [523, 0, 0.7],
    [659, 0.09, 0.7],
    [784, 0.18, 0.8],
  ],
} satisfies Record<string, Note[]>;

let context: AudioContext | undefined;

/** A PC without a sound device must still be able to calibrate, so every failure is silent. */
export function playCue(name: keyof typeof cues) {
  try {
    context ??= new AudioContext();
    context.resume().catch(() => {});
    for (const [frequency, start, length] of cues[name]) {
      const at = context.currentTime + start;
      const tone = context.createOscillator(),
        volume = context.createGain();
      tone.frequency.value = frequency;
      volume.gain.setValueAtTime(0.0001, at);
      volume.gain.exponentialRampToValueAtTime(0.12, at + 0.02);
      volume.gain.exponentialRampToValueAtTime(0.0001, at + length);
      tone.connect(volume).connect(context.destination);
      tone.start(at);
      tone.stop(at + length);
    }
  } catch {
    // No sound this time.
  }
}

/** Gives the sound device back. The next cue opens it again. */
export function closeCues() {
  context?.close().catch(() => {});
  context = undefined;
}
