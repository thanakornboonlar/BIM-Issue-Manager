---
trigger: always_on
description: Mandatory graphify knowledge graph workflow (auto-build if missing, graph-first query, auto-update after edits) across all projects.
---

## graphify (Mandatory — All Projects)

Always use the **graphify** knowledge graph (`graphify-out/graph.json`) for every code project:

1. **Auto-Build If Missing**: When starting work in any code project that does not yet have `graphify-out/graph.json`, build the local AST graph first (no LLM API cost):
   - Run `graphify extract . --code-only` and `graphify cluster-only . --no-label`
   - Ensure `graphify-out/` is in `.gitignore`
   - If the project is a Git repo without graphify hooks, run `graphify hook install`
2. **Always Check the Map First (Mandatory)**: Before running raw `grep`, text search, or reading source files to explore code or architecture:
   - Prefer `graphify` MCP tools (`query_graph`, `get_node`, `affected`, `shortest_path`, `get_section`, `god_nodes`) — **always pass `project_path` set to the active workspace root** so the right project's graph is queried — OR run CLI `graphify query "<question>"`, `graphify path "<A>" "<B>"`, `graphify explain "<concept>"`, `graphify affected "<symbol>"`, `graphify section "<heading>"`.
   - Include this graph-first rule in every subagent prompt that explores code.
   - Read raw source files only for specific files/lines already located by the graph or an earlier read.
   - Read `graphify-out/GRAPH_REPORT.md` only for broad architecture review when targeted queries do not surface enough context.
3. **Auto-Update After Code Changes**: After modifying, adding, or deleting code files in any session, run `graphify update .` (AST-only, no API cost) so `graphify-out/graph.json` stays current automatically.
4. **Ignore Dirty Graph Diffs**: Dirty `graphify-out/` files are expected after hooks or incremental updates and are never a reason to skip graphify. Only skip graphify if the user explicitly asks to skip it or the task is debugging stale graph output.
