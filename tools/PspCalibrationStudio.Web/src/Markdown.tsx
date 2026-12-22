import type { ReactNode } from "react";

type Block =
  | { kind: "heading"; level: number; text: string }
  | { kind: "item"; depth: number; marker: string; text: string }
  | { kind: "quote" | "text"; text: string }
  | { kind: "table"; rows: string[][] }
  | { kind: "rule" };

const cjk = /[\u3400-\u9fff]/;

/** Published notes label things as "English / 中文". Keeps the side that matches the interface. */
export function pickLanguage(text: string, zh: boolean) {
  const sides = text.split(" / ");
  if (sides.length !== 2 || cjk.test(sides[0]) === cjk.test(sides[1])) return text;
  // A shared prefix such as "1. " or a trailing colon belongs to both sides.
  const prefix = /^\d+\.\s+/.exec(sides[0])?.[0] ?? "";
  const side = sides.find((part) => cjk.test(part) === zh)!;
  return side.startsWith(prefix) ? side : prefix + side;
}

export function parseMarkdown(source: string): Block[] {
  const blocks: Block[] = [];
  let paragraph = false;
  for (const raw of source.split(/\r?\n/)) {
    const line = raw.trim();
    const wasParagraph = paragraph;
    paragraph = false;
    if (!line) continue;
    const heading = /^(#{1,6})\s+(.*?)\s*#*$/.exec(line);
    const item = /^(\s*)(?:([-*+])|(\d{1,3})[.)])\s+(.*)$/.exec(raw);
    if (heading) blocks.push({ kind: "heading", level: heading[1].length, text: heading[2] });
    else if (/^([-*_])(\s*\1){2,}$/.test(line)) blocks.push({ kind: "rule" });
    else if (item)
      blocks.push({
        kind: "item",
        depth: Math.min(2, Math.floor(item[1].replace(/\t/g, "  ").length / 2)),
        marker: item[3] ? item[3] + "." : "",
        text: item[4],
      });
    else if (line.startsWith(">")) blocks.push({ kind: "quote", text: line.replace(/^>\s?/, "") });
    else if (line.startsWith("|")) {
      if (/^\|?[\s:|-]+\|?$/.test(line)) continue;
      const cells = line.replace(/^\||\|$/g, "").split("|").map((cell) => cell.trim());
      const last = blocks.at(-1);
      if (last?.kind === "table") last.rows.push(cells);
      else blocks.push({ kind: "table", rows: [cells] });
    } else {
      const last = blocks.at(-1);
      if (wasParagraph && last?.kind === "text") last.text += " " + line;
      else blocks.push({ kind: "text", text: line });
      paragraph = true;
    }
  }
  return blocks;
}

function inline(text: string, zh: boolean): ReactNode[] {
  const plain = text.replace(/!?\[([^\]]*)\]\([^)]*\)/g, "$1");
  return plain
    .split(/(`[^`]+`|\*\*.+?\*\*|(?<![\w*])\*[^*\s][^*]*\*(?!\w))/)
    .filter(Boolean)
    .map((part, i) => {
      if (part.startsWith("`") && part.length > 2) return <code key={i}>{part.slice(1, -1)}</code>;
      if (part.startsWith("**") && part.length > 4)
        return <b key={i}>{inline(pickLanguage(part.slice(2, -2), zh), zh)}</b>;
      if (/^\*.+\*$/.test(part)) return <em key={i}>{part.slice(1, -1)}</em>;
      return part;
    });
}

/** Renders release notes as React elements. Nothing in the source is ever treated as HTML or as a link. */
export function Markdown({ source, zh }: { source: string; zh: boolean }) {
  return (
    <div className="markdown">
      {parseMarkdown(source).map((block, i) => {
        switch (block.kind) {
          case "heading":
            return block.level < 3 ? (
              <h2 key={i}>{inline(pickLanguage(block.text, zh), zh)}</h2>
            ) : (
              <h3 key={i}>{inline(pickLanguage(block.text, zh), zh)}</h3>
            );
          case "item":
            return (
              <p key={i} className={"item depth" + block.depth} data-marker={block.marker || undefined}>
                {inline(block.text, zh)}
              </p>
            );
          case "table":
            return (
              <dl key={i}>
                {block.rows.slice(1).map((row, r) => (
                  <div key={r}>
                    <dt>{inline(row[0], zh)}</dt>
                    <dd>{inline(row.slice(1).join(" · "), zh)}</dd>
                  </div>
                ))}
              </dl>
            );
          case "rule":
            return <hr key={i} />;
          default:
            return (
              <p key={i} className={block.kind}>
                {inline(block.text, zh)}
              </p>
            );
        }
      })}
    </div>
  );
}
