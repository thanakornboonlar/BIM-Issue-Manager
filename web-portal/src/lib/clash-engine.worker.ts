import { runClashTest, type GeometryContext } from "./clash-geometry";
import type { ClashTest, SelectionSet } from "./clash-xml-parser";
self.onmessage = (
  event: MessageEvent<{ tests: ClashTest[]; sets: SelectionSet[]; context: GeometryContext }>,
) => {
  const { tests, sets, context } = event.data;
  try {
    for (const [i, test] of tests.entries()) {
      let matchedLeft = 0,
        matchedRight = 0;
      const results = runClashTest(
        test,
        sets,
        context,
        (pct) => self.postMessage({ progress: Math.round((i * 100 + pct) / tests.length) }),
        (a, b) => {
          matchedLeft = a;
          matchedRight = b;
        },
      );
      self.postMessage({ testGuid: test.guid, results, matchedLeft, matchedRight });
    }
    self.postMessage({ done: true });
  } catch (error) {
    self.postMessage({ error: error instanceof Error ? error.message : String(error) });
  }
};
