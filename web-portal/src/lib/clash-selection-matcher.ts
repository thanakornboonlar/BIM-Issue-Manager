import type { BatchedElementRange } from "./ifc-mesh-batcher";
import type { Condition, SelectionSet } from "./clash-xml-parser";

function categories(type: string, name: string, discipline: string): string[] {
  const t = type.toUpperCase();
  if (/^IFC(FOOTING|PILE)$/.test(t) || (discipline === "ST" && /foundation|pile/i.test(name)))
    return ["Structural Foundations"];
  if (/^IFC(BEAM|MEMBER)/.test(t)) return ["Structural Framing"];
  if (/^IFCCOLUMN/.test(t)) return ["Structural Columns"];
  if (/^IFCSLAB/.test(t)) return /edge/i.test(name) ? ["Slab Edges"] : ["Floors"];
  if (t === "IFCCOVERING" && /ceil|clg|ฝ้า/i.test(name)) return ["Ceilings"];
  if (/^IFCWALL/.test(t)) return ["Walls"];
  if (/^IFCDOOR/.test(t)) return ["Doors"];
  if (/^IFCDUCT/.test(t)) return ["Duct"];
  if (/^IFCPIPE/.test(t) || (t === "IFCFLOWSEGMENT" && /^(SN|FP|MEP)$/.test(discipline)))
    return [t.includes("FITTING") ? "Pipe Fittings" : "Pipes"];
  if (/^IFCCABLECARRIER/.test(t)) {
    if (/tray|ladder/i.test(name)) return [t.includes("FITTING") ? "Cable Tray Fittings" : "Cable Trays"];
    if (/conduit/i.test(name) || discipline === "EE")
      return [t.includes("FITTING") ? "Conduit Fittings" : "Conduit"];
  }
  if (/^IFC(ELECTRICDISTRIBUTIONBOARD|ELECTRICAPPLIANCE)/.test(t)) return ["Electrical Equipment"];
  if (/^IFC(OUTLET|SWITCHINGDEVICE|FLOWTERMINAL)/.test(t)) return ["Electrical Fixtures"];
  return t === "IFCLIGHTFIXTURE" ? ["Lighting"] : [];
}
function compare(input: string, c: Condition) {
  const text = c.caseInsensitive ? input.toLowerCase() : input;
  const term = c.caseInsensitive ? c.value.toLowerCase() : c.value;
  switch (c.test) {
    case "contains":
      return text.includes(term);
    case "equals":
    case "not_equals":
      return text === term;
    case "wildcard":
      return new RegExp(
        "^" +
          term
            .split("*")
            .map((s) => s.replace(/[.*+?^${}()|[\]\\]/g, "\\$&"))
            .join(".*") +
          "$",
      ).test(text);
    default:
      return false;
  }
}
export function matchesSelection(set: SelectionSet, e: BatchedElementRange, discipline: string): boolean {
  if (!set.conditions.length || (set.name === "ARC_FloorFinish" && discipline !== "AR")) return false;
  let matched = false;
  for (const [i, c] of set.conditions.entries()) {
    const values = /Category$/i.test(c.property)
      ? categories(e.ifcType, e.name, discipline)
      : /Name$/i.test(c.property)
        ? [e.name]
        : /Id$/i.test(c.property)
          ? [e.revitElementId]
          : [];
    if (!values.length && !/Category$/i.test(c.property)) return false;
    const equal = values.some((v) => compare(v, c));
    const pass = c.negated !== (c.test === "not_equals") ? !equal : equal;
    matched = i === 0 ? pass : set.mode === "any" || c.logicalOp === "OR" ? matched || pass : matched && pass;
  }
  return matched;
}
