---
name: antigravity-model-router
description: >-
  Recommend the best Google Antigravity chat model and reasoning effort
  (Gemini 4 Argon, Gemini 4 Hydrogen, Orchestrator (Argon), Gemini 3.8 Flash,
  Claude Opus 5.5, Claude Sonnet 5.5, or GPT-OSS 120B) for a given task,
  accounting for task complexity, speed, and remaining model quotas. Use when
  the user asks which Antigravity model to choose, compare models, optimize
  quota usage, or match tasks to models in Antigravity chat; do not activate
  merely because a task runs on an AI model.
---

# Antigravity Model Router

Recommend the best model and reasoning effort **strictly for Google Antigravity chat** (Model Picker, subagents, and swarm workers). Do not imply that activating this skill switches the current conversation's model automatically—tell the user which model to select in Antigravity's Model Picker (or mention `swarm` / `/teamwork` if delegating subtasks to workers on specific models).

---

## Routing Workflow

1. **Classify the task's dominant need:**
   - **Deep architecture / hard multi-step debugging** (complex state, database schema migrations, tricky root-cause bugs)
   - **Multi-phase project delivery** (needs both architectural planning and heavy multi-file implementation)
   - **Everyday coding & UI iteration** (feature implementation, WinForms/web UI tweaks, bug fixes, tests)
   - **High-volume reading / multimodal / quota-saving** (many files, screenshots, PDFs, logs, localization, docs, repetitive edits)
   - **High-stakes review / nuanced judgment** (ambiguous specs, careful code audit, subtle edge cases)
   - **Quota fallback** (when preferred Gemini/Argon quotas are exhausted or low)

2. **Check live quota when recommending (optional but recommended):**
   - Call `swarm` with `action: "models", all: true` if quota matters or the user mentions rate limits/warning icons (`⚠`).
   - Never recommend a `0%` quota model as the only option—always pair it with an immediately available fallback.

3. **Pick the lightest model that reliably solves the task:**
   - Upgrade **model tier** before cranking reasoning effort to `High`/`XHigh` when the task requires stronger reasoning capability.
   - Use **reasoning effort** to tune thinking depth separately:
     - `Low`: simple edits, text/translation, formatting, quick lookups, obvious fixes.
     - `Medium`: standard coding, feature work, writing, routine debugging.
     - `High`: ambiguous bugs, architecture decisions, schema/XML/binary specs, multi-step verification.
     - `XHigh` *(Gemini 4 Hydrogen only)*: unusually tough coding/logic problems when you want deep thinking on Hydrogen without spending Argon quota.

4. **Return one primary recommendation + one fallback** with a one-sentence tradeoff.

---

## Antigravity Model Profiles

| Model (Antigravity Picker) | Model ID Prefix | Efforts | Strengths & Best Use Cases | Tradeoff / Watch-outs |
| :--- | :--- | :--- | :--- | :--- |
| **Gemini 4 Argon** | `gemini-4-argon-*` | Low, Medium, High | Flagship frontier reasoning for deep system design, major refactors, long-horizon logic, and hard root-cause bugs. | Heavier quota burn; slower on trivial tasks. |
| **Gemini 4 Hydrogen** | `gemini-4-hydrogen-*` | Low, Medium, High, XHigh | Fast, high-intelligence execution workhorse (`1M` context). Best default for daily coding, UI work, rapid debugging, and agentic tool loops. | For huge architectural ambiguity, Argon or Opus 5.5 may plan deeper. |
| **Orchestrator (Argon)** | `gemini-pro-orchestrator-g1-pro` | Auto | Dynamic multi-model mode inside one session: plans/evaluates with Argon and executes code/tests with faster execution models. | Shares Argon quota pool; overkill for quick single-file edits. |
| **Gemini 3.8 Flash** | `gemini-3.8-flash-*` | Low, Medium, High | Fast, quota-efficient multimodal workhorse (`1M` context). Excels at reading many files, screenshots, PDFs, logs, localization, docs, and repetitive agentic sweeps. | Less deep on novel architectural trade-offs than Argon / Opus 5.5. |
| **Claude Opus 5.5** | `claude-opus-5-5-*` | Low, Medium, High | Anthropic's top-tier reasoning (`1M` context, adaptive thinking). Excels at open-ended design judgment, thorough code reviews, and subtle bug hunting. | Slower and heavier than Sonnet 5.5; use when quality outweighs speed. |
| **Claude Sonnet 5.5** | `claude-sonnet-5-5-*` | Low, Medium, High | Balanced everyday coding & refactoring workhorse with near-Opus quality at higher speed. Ideal primary alternative when Gemini quota is low. | Slightly less exhaustive than Opus 5.5 on ambiguous architectural reviews. |
| **GPT-OSS 120B** | `gpt-oss-120b-medium` | Medium | Open-weight Mixture-of-Experts (MoE) model with solid general coding and reasoning. Useful as a backup pool when flagship quotas run low. | Single effort tier (`Medium`); fewer multimodal/long-horizon strengths than flagship tiers. |

---

## Quick Task-to-Model Mapping

- **New complex feature / architecture plan (`/plan`, `/boost`)**: `Gemini 4 Argon (Medium/High)` or `Claude Opus 5.5 (Medium/High)` → Fallback: `Gemini 4 Hydrogen (High)`
- **Large end-to-end feature across many files**: `Orchestrator (Argon)` → Fallback: `Claude Sonnet 5.5 (Medium)` or `Gemini 4 Hydrogen (Medium/High)`
- **Daily coding, WinForms/UI layout, tests, installer/build scripts**: `Gemini 4 Hydrogen (Medium)` → Fallback: `Claude Sonnet 5.5 (Medium)`
- **Hard bug / subtle OpenXML, SQLite migration, or sync conflict**: `Claude Opus 5.5 (High)` or `Gemini 4 Argon (High)` → Fallback: `Gemini 4 Hydrogen (High/XHigh)`
- **Inspecting screenshots, PDFs, changelogs, bulk translation, broad search**: `Gemini 3.8 Flash (Medium)` → Fallback: `Gemini 4 Hydrogen (Low)`
- **Saving quota / quick small edits**: `Gemini 3.8 Flash (Low/Medium)` or `GPT-OSS 120B (Medium)`

---

## Response Format

Keep ordinary recommendations concise (match the user's language, e.g., Thai or English):

```text
Recommended: <Antigravity Model> (<Effort>)
Why: <1-2 line task-specific reason>
Fallback: <Model> (<Effort>) — <speed/quota/capability tradeoff>
Quota note: <optional, only if relevant or checked>
```

When comparing models, use a compact table covering only the relevant candidates rather than dumping unrelated models. Preserve the user's currently selected model unless they explicitly ask to compare or switch.
