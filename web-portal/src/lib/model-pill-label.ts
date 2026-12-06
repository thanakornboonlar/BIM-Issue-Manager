const SEPARATOR_REGEX = /([-_.\s]+)/;

/**
 * Strips shared leading/trailing delimiter-aligned segments across sibling 3D model names
 * (e.g. "ITG-T5C-EE-ALL-V26" + "ITG-T5C-AR-ALL-V26" -> "EE", "AR") so toolbar pills stay
 * compact and scannable while full names remain in tooltips.
 */
export function formatCompactModelLabels(names: readonly string[]): string[] {
  const trimmed = names.map((n) => (n ?? "").trim());
  if (trimmed.length <= 1) return trimmed;

  const tokenized = trimmed.map((n) => n.split(SEPARATOR_REGEX).filter((p) => p.length > 0));
  const minTokens = Math.min(...tokenized.map((t) => t.length));
  if (minTokens <= 2) return trimmed;

  let prefixLen = 0;
  while (prefixLen < minTokens - 1) {
    const candidate = tokenized[0][prefixLen];
    if (tokenized.every((t) => t[prefixLen] === candidate)) {
      prefixLen++;
    } else {
      break;
    }
  }
  // Align prefix cut to end on a delimiter token so we never leave a stray separator.
  while (prefixLen > 0 && !SEPARATOR_REGEX.test(tokenized[0][prefixLen - 1])) {
    prefixLen--;
  }

  let suffixLen = 0;
  while (suffixLen < minTokens - prefixLen - 1) {
    const candidate = tokenized[0][tokenized[0].length - 1 - suffixLen];
    if (tokenized.every((t) => t[t.length - 1 - suffixLen] === candidate)) {
      suffixLen++;
    } else {
      break;
    }
  }
  while (suffixLen > 0 && !SEPARATOR_REGEX.test(tokenized[0][tokenized[0].length - suffixLen])) {
    suffixLen--;
  }

  if (prefixLen === 0 && suffixLen === 0) return trimmed;

  const compact = tokenized.map((tokens, i) => {
    const sliced = tokens.slice(prefixLen, tokens.length - suffixLen).join("").trim();
    return sliced.length >= 2 ? sliced : trimmed[i];
  });

  // Fallback to original names if compaction introduces any duplicate label.
  if (new Set(compact).size !== compact.length) {
    return trimmed;
  }
  return compact;
}
