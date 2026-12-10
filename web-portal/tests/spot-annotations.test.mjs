import test from "node:test";
import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import ts from "typescript";
import { createRequire } from "node:module";

const require = createRequire(import.meta.url);

function loadTsModule(relPath) {
  const fullPath = path.resolve(relPath);
  const src = fs.readFileSync(fullPath, "utf8");
  const { outputText } = ts.transpileModule(src, {
    compilerOptions: {
      module: ts.ModuleKind.CommonJS,
      target: ts.ScriptTarget.ES2020,
      esModuleInterop: true,
    },
    fileName: fullPath,
  });
  const mod = { exports: {} };
  const fn = new Function("exports", "require", "module", "__filename", "__dirname", outputText);
  fn(mod.exports, require, mod, fullPath, path.dirname(fullPath));
  return mod.exports;
}

const spotMath = loadTsModule("src/lib/spot-annotation-math.ts");

test("spot-annotation-math formats signed/unsigned m and mm values cleanly without -0", () => {
  assert.equal(spotMath.formatSpotNumber(-0.0001, "m", true), "0.000");
  assert.equal(spotMath.formatSpotNumber(-0.0001, "mm", true), "0");
  assert.equal(spotMath.formatSpotLength(3.85, "m", true), "+3.850 m");
  assert.equal(spotMath.formatSpotLength(-1.8, "m", true), "-1.800 m");
  assert.equal(spotMath.formatSpotLength(3.85, "mm", true), "+3,850 mm");
  assert.equal(spotMath.formatSpotLength(-1.8, "mm", true), "-1,800 mm");
  assert.equal(spotMath.formatSpotLength(0, "m", true), "0.000 m");
});

test("spot-annotation-math computes nearest relative storey elevation and N/E/EL vs X/Y/Z formats", () => {
  const storeys = [
    { expressId: 1, name: "L1", elevationMeters: 0.0 },
    { expressId: 2, name: "L2", elevationMeters: 3.6 },
    { expressId: 3, name: "RF", elevationMeters: 8.4 },
  ];
  assert.equal(spotMath.formatRelativeStoreyElevation(4.12, storeys, "m"), "L2 +0.520 m");
  assert.equal(spotMath.formatRelativeStoreyElevation(4.12, storeys, "mm"), "L2 +520 mm");
  assert.equal(spotMath.formatRelativeStoreyElevation(-1.5, storeys, "m"), "L1 -1.500 m");

  const pt = { x: 2302.58, y: 3078.1, z: 4.12 };
  assert.equal(spotMath.formatSpotMainText("elevation", pt, "m", "NE"), "EL +4.120 m");
  assert.equal(
    spotMath.formatSpotMainText("coordinate", pt, "m", "NE"),
    "N 3078.100 · E 2302.580 · EL +4.120 m"
  );
  assert.equal(
    spotMath.formatSpotMainText("coordinate", pt, "mm", "XYZ"),
    "X 2,302,580 · Y 3,078,100 · Z +4,120 mm"
  );
  assert.equal(
    spotMath.formatSpotCopyText(
      {
        id: "s1",
        kind: "coordinate",
        bimMeters: pt,
        storeyRelativeLabel: "L2 +0.520 m",
        gridLabel: "C-4",
      },
      "m",
      "NE"
    ),
    "N 3078.100 · E 2302.580 · EL +4.120 m · L2 +0.520 m · C-4"
  );
});

test("TrackAViewport wires SplitButton Spot tools, SpotAnnotationsOverlay, projection, and Capture After compositing", () => {
  const trackSrc = fs.readFileSync(path.resolve("src/components/TrackAViewport.tsx"), "utf8");
  const overlaySrc = fs.readFileSync(path.resolve("src/components/SpotAnnotationsOverlay.tsx"), "utf8");

  assert.match(trackSrc, /import\s*\{[\s\S]*SpotAnnotationsOverlay[\s\S]*compositeSpotAnnotationsOnImage[\s\S]*\}\s*from\s*"\.\/SpotAnnotationsOverlay"/);
  assert.match(trackSrc, /value:\s*"elevation"/);
  assert.match(trackSrc, /value:\s*"coordinate"/);
  assert.match(trackSrc, /for\s*\(const ann of spotAnnotationsRef\.current\)/);
  assert.match(trackSrc, /compositeSpotAnnotationsOnImage\(renderer\.domElement,\s*items\)/);
  assert.match(trackSrc, /<SpotAnnotationsOverlay/);
  assert.match(overlaySrc, /SpotElevationIcon/);
  assert.match(overlaySrc, /SpotCoordinateIcon/);
});
