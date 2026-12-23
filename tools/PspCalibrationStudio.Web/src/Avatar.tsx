import type { T } from "./bridge";

// Every avatar has a WebP still. Only animated demonstrations and the first-run greeting have clips.
// The figure is cut out, so the color behind it belongs to the page.
const load = (files: Record<string, string>) =>
  Object.fromEntries(Object.entries(files).map(([path, url]) => [path.replace(/^.*\/|\.\w+$/g, ""), url]));
const clips = load(import.meta.glob<string>("./avatar/*.avif", { eager: true, import: "default" }));
const stills = load(import.meta.glob<string>("./avatar/*.webp", { eager: true, import: "default" }));
const known = (name: string) => (Object.hasOwn(stills, name) ? name : "neutral");

export const helloLabel = (t: T) =>
  t("Your avatar smiles, winks and waves hello", "虚拟形象笑着眨眼，挥手打招呼");

/** Restart a demonstration when the stage or take changes. Static portraits use only the image. */
export function Avatar({ name, take = 0, label }: { name: string; take?: number; label: string }) {
  const avatar = known(name);
  const clip = clips[avatar];
  return (
    <picture className="avatar" data-clip={avatar} key={avatar + take}>
      {clip && <source type="image/avif" media="(prefers-reduced-motion: no-preference)" srcSet={clip + "#" + take} />}
      <img src={stills[avatar]} alt={label} decoding="sync" draggable={false} />
    </picture>
  );
}

/** One frame of the contact strip. Its caption already names the expression. */
export function Still({ name }: { name: string }) {
  return <img src={stills[known(name)]} alt="" decoding="async" draggable={false} />;
}
