import { readFileSync } from "node:fs";
import { dirname, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { describe, expect, it } from "vitest";

const here = dirname(fileURLToPath(import.meta.url));
const tokens = readFileSync(resolve(here, "../tokens.less"), "utf8");
const styleCss = readFileSync(resolve(here, "../../style.css"), "utf8");

function primaryStack(source: string): string {
  const match = source.match(/--font-family-primary:\s*([^;]+);/s);
  if (!match?.[1]) {
    throw new Error("missing --font-family-primary");
  }
  return match[1].replace(/\s+/g, " ").trim();
}

describe("arrow glyph fallback", () => {
  it("lists the arrow face before Inter", () => {
    for (const source of [tokens, styleCss]) {
      const stack = primaryStack(source);
      expect(stack.startsWith('"TallyJ Arrows"')).toBe(true);
      expect(stack.indexOf('"TallyJ Arrows"')).toBeLessThan(
        stack.indexOf('"Inter"'),
      );
      expect(stack).toContain('"Segoe UI Symbol"');
      expect(stack).toContain('"Noto Sans Symbols"');
      expect(stack).toContain('"DejaVu Sans"');
    }
  });

  it("covers only U+2191 and U+2193 from local fonts", () => {
    const faceStart = tokens.indexOf("@font-face");
    const face = tokens.slice(faceStart, tokens.indexOf(":root {", faceStart));
    expect(face).toContain('font-family: "TallyJ Arrows"');
    expect(face).toContain("unicode-range: U+2191, U+2193");
    expect(face).toContain('local("Segoe UI Symbol")');
    expect(face).toContain('local("Noto Sans Symbols")');
    expect(face).toContain('local("DejaVu Sans")');
    expect(face).toContain('local("Liberation Sans")');
    expect(face).not.toMatch(/url\(/);
    expect(face).not.toContain("@fontsource");
  });
});
