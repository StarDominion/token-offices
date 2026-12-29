---
name: open
description: Open the 3D AI Office window, where Claude Code sessions and subagents sit at desks.
disable-model-invocation: true
allowed-tools: Bash(node *)
---

Run this once and tell the user what it printed, in one sentence:

```
node "${CLAUDE_PLUGIN_ROOT}/scripts/open.mjs"
```
