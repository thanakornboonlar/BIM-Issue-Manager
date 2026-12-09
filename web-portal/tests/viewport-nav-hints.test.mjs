import test from "node:test";
import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";

const trackAPath = path.resolve("src/components/TrackAViewport.tsx");
const hintsPath = path.resolve("src/components/ViewportNavHints.tsx");

test("TrackAViewport replaces raw Navisworks footer hint text with ViewportNavHints", () => {
  const trackASource = fs.readFileSync(trackAPath, "utf8");
  assert.match(trackASource, /import\s+\{\s*ViewportNavHints\s*\}\s+from\s+"\.\/ViewportNavHints"/);
  assert.match(trackASource, /<ViewportNavHints\s+lang=\{lang\}\s*\/>/);
  assert.doesNotMatch(trackASource, /Navisworks:\s*Mid\/Right-Drag=Pan/);
});

test("ViewportNavHints defines all 7 controls, high-contrast mouse SVGs, and bilingual RichTooltip", () => {
  const hintsSource = fs.readFileSync(hintsPath, "utf8");
  for (const id of ["pan", "orbit", "pivot", "menu", "zoom", "fit", "walk"]) {
    assert.match(hintsSource, new RegExp(`id:\\s*"${id}"`));
  }
  assert.match(hintsSource, /#DC2626/);
  assert.match(hintsSource, /#B91C1C/);
  assert.match(hintsSource, /<RichTooltip[\s\S]*side="top"/);
  assert.match(hintsSource, /title:\s*\{\s*th:/);
  assert.match(hintsSource, /hint:\s*\{\s*th:/);
});
