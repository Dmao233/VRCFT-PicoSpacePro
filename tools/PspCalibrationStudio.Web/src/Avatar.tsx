// Rendered clips of an avatar performing each capture stage. Every clip lasts five seconds, the
// length of one stage: it moves into the expression while the stage prepares, then holds it while recording.
const load = (files: Record<string, string>) =>
  Object.fromEntries(Object.entries(files).map(([path, url]) => [path.replace(/^.*\/|\.\w+$/g, ""), url]));
const clips = load(import.meta.glob<string>("./avatar/*.avif", { eager: true, import: "default" }));
const stills = load(import.meta.glob<string>("./avatar/*.webp", { eager: true, import: "default" }));

/** Plays a clip from its start whenever `name` or `take` changes. Reduced motion shows a still. */
export function Avatar({ name, take = 0, label }: { name: string; take?: number; label: string }) {
  const clip = name in clips ? name : "neutral";
  return (
    <picture className="avatar" key={clip + take}>
      <source media="(prefers-reduced-motion: reduce)" srcSet={stills[clip]} />
      <source type="image/avif" srcSet={clips[clip] + "#" + take} />
      <img src={stills[clip]} alt={label} decoding="sync" draggable={false} />
    </picture>
  );
}
