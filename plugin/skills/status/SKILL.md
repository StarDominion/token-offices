---
name: status
description: List the Claude Code sessions and subagents currently in the 3D AI Office and what each is doing. Use when the user asks who is in the office, or what the other agents are working on.
---

Run this and summarise the result for the user. Mention first any agent whose state is `attention`, because it is waiting for them.

```
node "${CLAUDE_PLUGIN_ROOT}/scripts/status.mjs"
```
