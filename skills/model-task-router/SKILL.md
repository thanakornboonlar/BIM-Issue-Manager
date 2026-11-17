---
name: model-task-router
description: Recommend the most suitable GPT-6 or GPT-5-family model and reasoning effort for a Codex task. Use when choosing or comparing models for Codex app, CLI, or IDE workflows; do not use for ChatGPT chat or direct OpenAI API model selection.
---

# Model Task Router

Recommend a model for Codex; do not imply that loading this skill changes the model of the current thread.

## Routing workflow

1. Identify the Codex surface: desktop app, CLI, or IDE extension. Model availability can differ by client, authentication method, plan, and workspace configuration.
2. Classify the Codex task by its dominant need:
   - maximum reasoning and judgment;
   - balanced everyday professional work;
   - visual understanding or computer use;
   - focused, repeatable, high-volume work;
   - long-horizon agentic coding;
   - compatibility with an existing Codex configuration pinned to GPT-5.
3. Select the smallest model that can reliably complete the task. Increase model capability before increasing reasoning effort when the task needs capabilities the smaller model lacks.
4. Recommend one primary model and, when useful, one cheaper or faster fallback. State the tradeoff in one sentence.
5. Recommend reasoning effort separately:
   - `low`: simple edits, extraction, classification, or obvious fixes;
   - `medium`: normal coding, writing, and analysis;
   - `high`: ambiguous debugging, architecture, or multi-step research;
   - `xhigh` or `max`: only for unusually difficult work where latency and token use are acceptable;
   - `ultra`: only when the client supports it and the work benefits from parallel subagents.

## Model selection

Prefer currently available GPT-6 models for new work:

- **GPT-6.2 Astra**: demanding cross-domain projects, difficult reasoning, multi-service debugging, and high-stakes deliverables.
- **GPT-6.2 Sol**: default for everyday coding, writing, planning, and work across multiple sources.
- **GPT-6 Astra**: complex reasoning, coding, research, and computer-use workflows when 6.2 is unavailable.
- **GPT-6.1 Sol**: long-running or repeated professional work needing near-Astra capability at lower cost.
- **GPT-6.1 Terra**: visual interpretation, screenshots, charts, browser/desktop interaction, and clear direct writing.
- **GPT-6 Luna**: summarization, extraction, classification, focused coding, and other high-volume cost-sensitive tasks.

Use GPT-5-family models only for an existing Codex configuration, API-key-authenticated Codex session, or environment where GPT-6 is unavailable:

- **GPT-5 Pro**: deeper, slower reasoning when an existing GPT-5 workflow requires maximum quality.
- **GPT-5 Codex / Codex Max**: legacy agentic coding and long-horizon repository work.
- **GPT-5 mini**: lower-latency, cost-sensitive general work.
- **GPT-5 nano**: simple structured or high-volume processing.

Do not recommend a retired or shut-down model for a new Codex configuration. If current availability, credit usage, context limits, or retirement status affects the answer, verify it using official Codex documentation before recommending a model.

## Response format

Keep ordinary recommendations compact:

```text
Recommended: <model> at <reasoning effort>
Why: <task-specific reason>
Alternative: <model> - <speed/cost/capability tradeoff>
Codex note: <client, authentication, availability, or migration note, only when relevant>
```

When the user asks for a comparison, use a small table based on their actual candidates rather than listing every model. If they provide credit, latency, context-window, or tool requirements, treat those as hard constraints.

For Codex CLI, provide a command only when helpful:

```powershell
codex --model <model-id>
```

Never invent a model ID. Preserve the user's explicitly selected Codex model unless they ask to change or compare it. Do not provide ChatGPT model-picker or direct API integration advice from this skill.
