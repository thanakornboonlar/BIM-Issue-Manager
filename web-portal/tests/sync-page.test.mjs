import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { createRequire } from "node:module";
import test from "node:test";
import { createElement } from "react";
import { renderToStaticMarkup } from "react-dom/server";
import ts from "typescript";

const require = createRequire(import.meta.url);

function loadComponent(path, imports = {}) {
  const source = readFileSync(new URL(`../src/${path}`, import.meta.url), "utf8");
  const { outputText } = ts.transpileModule(source, { compilerOptions: {
    jsx: ts.JsxEmit.ReactJSX,
    module: ts.ModuleKind.CommonJS,
    target: ts.ScriptTarget.ES2022,
    esModuleInterop: true,
  } });
  const module = { exports: {} };
  new Function("exports", "require", "module", outputText)(module.exports, (name) => imports[name] ?? require(name), module);
  return module.exports;
}

const richTooltip = loadComponent("components/ui/RichTooltip.tsx", {
  "@/lib/tooltip-position": loadComponent("lib/tooltip-position.ts"),
});
const cloudPanel = loadComponent("components/CloudSyncPanel.tsx", {
  "@/components/ui/RichTooltip": richTooltip,
  "@/lib/auth-fetch": loadComponent("lib/auth-fetch.ts"),
});

function renderSyncPage({ readOnly = false, lang = "en" } = {}) {
  const { BuildingSyncPanel } = loadComponent("components/workspace/BuildingSyncPanel.tsx", {
    "@/components/CloudSyncPanel": cloudPanel,
    "@/components/ui/RichTooltip": richTooltip,
    "@/components/portal/PortalProvider": { usePortal: () => ({
      lang,
      isTH: lang === "th",
      activeProject: { id: "project-1", projectCode: "P01" },
      activeBuilding: { id: "building-1", buildingCode: "B01", buildingName: "Tower A" },
      authUser: { id: "admin-1" },
      isProjectAdmin: true,
      effectiveReadOnly: readOnly,
      supabaseReady: true,
      syncError: "Test sync error",
      lastSync: { sourceModelName: "Tower_A.nwf", sourceHostApp: "Navisworks", coordinateMode: "Shared", issueCount: 9, beforeCount: 2, afterCount: 1, teamMemberCount: 4 },
      lastCloudPushUtc: "2026-12-05T02:30:00.000Z",
    }) },
  });
  return renderToStaticMarkup(createElement(BuildingSyncPanel));
}

test("Sync page renders Cloud activity before offline backup with one refresh and collapsed legacy pairing", () => {
  const html = renderSyncPage();
  assert.ok(html.indexOf("Automatic Cloud Sync") < html.indexOf("Offline Sync &amp; Backup"));
  assert.equal((html.match(/>Refresh<\/button>/g) ?? []).length, 1);
  assert.match(html, /<details(?![^>]*\bopen(?:=|\s|>))[^>]*><summary/);
  assert.match(html, /Advanced: Legacy Pairing Code/);
  assert.match(html, /Generate Code/);
  assert.match(html, /Recent Cloud Sync Activity/);
  assert.match(html, /<time dateTime="2026-12-05T02:30:00\.000Z"/i);
  assert.match(html, /Import .bimsync into B01/);
  assert.doesNotMatch(html, /Push Web Changes|Pull Navisworks|Team Directory/);
});

test("Thai read-only Sync page retains export, package summary, and errors with write actions hidden", () => {
  const html = renderSyncPage({ readOnly: true, lang: "th" });
  assert.match(html, /ซิงก์อัตโนมัติผ่าน Cloud/);
  assert.match(html, /ส่งออก \.bimsync/);
  assert.match(html, /role="alert"[^>]*>[\s\S]*Test sync error/);
  assert.match(html, /แพ็กเกจล่าสุด · Tower_A\.nwf/);
  assert.doesNotMatch(html, /นำเข้า \.bimsync|type="file"|สร้างรหัสเชื่อม<\/button>/);
});
