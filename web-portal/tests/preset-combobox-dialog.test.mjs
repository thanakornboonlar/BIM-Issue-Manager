import test from "node:test";
import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";

const comboPath = path.resolve("src/components/ui/PresetComboBox.tsx");

test("PresetComboBox portals into enclosing native <dialog> Top Layer with document.body fallback", () => {
  const src = fs.readFileSync(comboPath, "utf8");
  assert.match(src, /el\.closest\("dialog"\)\s+as\s+HTMLElement\s*\|\s*null\)\s*\?\?\s*document\.body/);
  assert.match(src, /portalTarget:\s*HTMLElement/);
  assert.match(src, /coords\.portalTarget/);
  assert.doesNotMatch(src, /createPortal\([\s\S]*?document\.body\s*\)/);
});
