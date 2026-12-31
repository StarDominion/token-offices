# AI Office

A 3D office for Claude Code and Codex, on a plot of land in a city. It starts as one room on the ground floor, and the tokens your agents write pay for making it bigger. You hire robots, and they work on your sessions and subagents: the monitor on a robot's desk shows the real console, so walk up and type.

The plugin for Claude Code and Codex (other harnesses may follow) uses hooks to track output tokens, new sessions/agents, and other info it needs. You can review the source before running.

Feel free to copy, modify, or vibe code your own version of it. At this point It's pointless to even try to stop copies, and instead make better ones.

![The office from above: robots at their desks, a break room, and the list of robots and their tasks](docs/images/office.webp)

| | |
|---|---|
| ![A console filling the screen of a desk](docs/images/console.webp)<br>**Sit down at a desk** and type in the real console | ![A robot stands on its chair under a big question mark](docs/images/question.webp)<br>**A robot with a question** stands on its chair and waves |
| ![The card of a robot with its level and what it has done](docs/images/robot-card.webp)<br>**Click a robot** to see its level and what it has done | ![The build bar with furniture and prices](docs/images/build.webp)<br>**Build** with the tokens your agents write |
| ![Notes and arrows on a whiteboard](docs/images/whiteboard.webp)<br>**Plan** on the whiteboards | ![A robot in the shredder, with sparks and paper flying](docs/images/shredder.webp)<br>**Let a robot go**, and it takes the shredder |

## Start

You need Node.js 20+, the .NET 10 SDK, the .NET build of Godot 4.8, and Claude Code or Codex, or both (the copies inside their VS Code extensions work).

Double-click `start.bat`, or run `./start.sh` in a shell. `start.sh` keeps running while the office is open: close the window or press Ctrl+C, and both the office and its bridge stop. If you close the window and choose to leave agents working, the bridge stays until they are done or you press Ctrl+C. `start.bat` only opens the window; the bridge then stops by itself about a minute and a half after the window is closed and the last agent has left.

The first run installs the bridge's packages, builds the office and finds Godot in a folder next to this one. Later runs rebuild only when the C# code has changed. If Godot is somewhere else, name it once:

```
start.bat "C:\path\to\Godot_v4.8-stable_mono_win64"
```

## Monitor or Play

The office asks how you want to use it every time it opens. Enter takes what you chose last.

| | |
|---|---|
| **Monitor** | Every session and every subagent gets a robot of its own, which leaves when it is done. The robot, its card and the list show what that agent has done: tokens, commands and lines, read from its transcript. Building is free, and nothing is lost when many work at once. There are no levels |
| **Play** | You start small, and pay for robots, rooms and furniture with the tokens your agents write. Robots gain levels, and lose tokens when they do too much at once |

Both can have as many saves as you like. **New save…** asks for a name and opens a new office; the list has the ones you made before, with when each was last changed. Every save has its own building, whiteboards and robots, and going from one to another changes none of them.

A new save counts tokens from when you make it, and one in Play starts with 125k and one robot. From then on it gets everything your agents write, also while another save is open (then in full). To go to another save, close the office and open it again; sessions that you leave working come along.

What follows is about Play where it speaks of hiring, levels, prices and selling.

## Using it

| | |
|---|---|
| **New agent** (N) | Choose a project, then a new or earlier conversation. With both Claude Code and Codex installed, choose which one a new conversation runs in. The least busy robot gets it |
| **Hire robot**, or click an empty desk | Hire another robot |
| Click a robot, in the office or in the list | Its card: level, what it has done, **New task** and **Let go** |
| Click a robot's desk, or a task in the list | Sit down. Keys now go to that console. The desk of a robot with nothing to do shows its card instead |
| Shift+Esc | Leave the desk (plain Esc goes to the agent) |
| Ctrl+Tab | Next task, at the same desk or another |
| Shift+Enter | New line without sending |
| Drag over the screen | Copy text. Ctrl+V pastes |
| Mouse wheel | Scroll the console |
| WASD, right-drag, wheel, Q/E | Move, turn and zoom the camera |
| **Walk** (V) | Walk around on foot, stairs included |
| Page Up / Page Down | Look at the storey above or below |
| **–** / **+** on the agent list | Minimize the list to a count of sessions and subagents, or of those that need you, and open it again |

Eyes, antenna and the lamp on the chest show the state: cyan is working, green is ready, amber needs you.

- **Needs you**: the robot stands on its chair and waves under a big question mark when it has a question or wants permission. An exclamation mark means it stopped on an error. The list on the right shows the same marks.
- **Thinking**: it rests its chin on its fist, spins in its chair, leans back or taps its head, with a thought cloud beside it.
- **Using tools**: it hammers on the keyboard with both fists, and new output is typed out on its screen instead of appearing all at once. The console of a session you sit at yourself is never held back.
- **Ready**: it fidgets, dozes off, or wanders around to get coffee, read, water the plants, play at the arcade machine, admire the fish, dance or visit a colleague. It hurries back when you go to its desk or it gets work.
- **Let go**: it walks to the shredder, waves, and jumps in. If several are let go at once, they queue. Without a shredder it can get to, it leaves by the door.

## Robots

A new office comes with one robot. The second costs 50k tokens, the third 100k, and so on. Robots stay when a session ends. Letting one go brings back what it cost, but its level is lost.

A robot dresses for the task on its screen: white with an antenna for Claude Code, graphite with a `>_` on its visor for Codex. It keeps its own colour in both.

Every running session and every running subagent is a task. Tasks go to the robots you have, spread as evenly as possible. A robot with several keeps switching between their tabs, and **loses 25% of the tokens for each extra one**: two at once bring in 75%, three 50%, four 25%, and five or more nothing. Sessions that are waiting for you do not count. A robot you have just hired gets its first work when it reaches its desk: it then takes over tasks, running or waiting, from robots with more than one. The robot you are sitting with keeps the task on its screen, and other tasks move away from it when someone is free.

| Experience for | |
|---|---|
| A session or subagent that starts | 10 |
| One that ends | 50 |
| A command (any use of a tool) | 1 |
| Ten lines written with the Write, Edit and NotebookEdit tools, or with patches in Codex | 1 |

There are ten levels, each taking 100 more than the last. After level 10 comes prestige: a crown in a new colour, and levels start again but take longer. Ranks are for show and do not change what a robot earns.

Every task that ends puts a sheet of paper on the robot's desk. Ten sheets go into a folder and ten folders into a binder. The pile stops growing at 599, the count does not.

All of this is read from hooks and from the transcripts on your disk, so it uses no tokens. Lines that a shell command writes to a file are not counted.

## Whiteboards

Click a whiteboard to go up to it. It keeps its notes when the office is closed.

| | |
|---|---|
| Double-click the board, **Add note** or N | A new note. Just start typing |
| Double-click a note, or Enter | Change its text. Esc or a click beside it finishes. Long text is written smaller |
| Drag a note, or its lower right corner | Move or resize it |
| Drag a blue dot to another note | Connect them with an arrow. Drag it the other way to turn the arrow round |
| Click a colour | For the selected note and for new ones |
| Delete | Remove the selected note or arrow |
| Ctrl+D, Ctrl+Z, Ctrl+Y | Copy a note, undo, redo |
| Esc | Leave the board |

Moving a whiteboard takes its notes along. Selling it removes them, which can be undone until you close the office.

## Tokens and building

The money of the office is the tokens Claude Code and Codex write on this computer (their output), for sessions in the office or outside it, also while the office is closed. What it reads does not count. Robots that do several things at once lose a part of it, see above; what is written while the office is closed counts in full. Counting starts when you first open the office (for Codex, when you first open a version that supports it), and a new office has 125k to begin with. When a robot earns something, it floats up over its head.

**Build** (B) opens the editor. Its bar shows a picture and the price of every piece, sorted into Building, Desks, Work, Break room, Decoration and On the wall. Moving things is free, and selling brings the full price back.

| | |
|---|---|
| **Floor** | Drag over the area. Upper storeys need a room underneath, and each costs twice as much as the one below it |
| **Wall**, **Window**, **Door** | Click one metre or drag a line. Shift+drag goes around a room. They replace each other |
| **Stairs** | Place them, then press Page Up and lay a floor around the top. Up to five storeys |
| **Knock down walls**, **Take up floor** | Drag over what should go |
| Furniture | Pick a piece from the bar or click one in the room, then click to put it down. R turns it, Shift+click places several, Delete sells it |
| **Paintings** | Five sizes, from half a metre to three metres wide. Point at a solid wall and click, then paste the address (URL) of an image. Click the painting outside the editor to change it |
| **Wall clock** | Goes on a solid wall like a painting, and shows the time of your computer |
| Ctrl+Z | Undo, money included |
| **Start over** | Sells everything and begins again with the small office |

The shredder is under Work. An office from before there were shredders gets one for nothing, near the entrance if there is room by a wall. Robots move with their desks and return to their own when you reopen the office. If you sell a desk, its robot looks for another. A robot that has no desk to go to, or cannot get to one, stands around with a laptop on its arm and is angry about it. Its laptop works like any other console: click its task in the list. It takes the first desk that you build or that becomes free.

Closing the window asks whether open sessions should go on. Those that do keep working in the background, and are on your robots' screens when you reopen the office.

## Sessions outside the office

Sessions of Claude Code and Codex running in VS Code or a terminal appear too, read-only. **Continue as a copy** opens the same conversation in the office. Untick "Show sessions outside the office" to hide them; robots still work on them.

Sessions started in the office load the plugin by themselves. To let outside sessions raise their hand when they need permission, and to get `/ai-office:open` and `/ai-office:status` everywhere, install it:

```
claude plugin marketplace add C:\path\to\godot-ai-office
claude plugin install ai-office@ai-office
```

For Codex:

```
codex plugin marketplace add C:\path\to\godot-ai-office
codex plugin add ai-office@ai-office
```

## Codex

- **Trusting the hooks.** The first time you start Codex in the office, it says "Hooks need review" on the robot's screen. The hooks are what tells the office about permission requests and new conversations. Choose *Trust all and continue*, or review them first; Codex remembers the answer. They are passed on the command line and do not change your Codex settings, apart from that answer. If you continue without them, the office still follows what Codex writes to disk and still sees when it needs you, but finds a new conversation a few seconds later and may mix up desks that share a folder. The plugin has its own hooks, so Codex asks about those as well.
- **`/new`** starts another conversation at the same desk. It counts as a new task for the robot.
- **Outside sessions** appear at their first prompt. If Codex runs with its background server, a session stays in the office after you close its terminal, until the server closes it too.
- **Windows** is where this was tested, with Codex 0.172. Which outside sessions are open is read from the locks Codex holds. On Linux that has not been tried, and on macOS a session counts as open for an hour after its last activity.
- Versions of Codex that do not write `token_usage_record` entries to their session files earn no tokens.

## How it works

- `bridge/` (Node) runs each `claude` or `codex` in a real pseudo-terminal, keeps its screen in a terminal emulator, and sends changed rows to the office. It follows transcripts for subagents and outside sessions.
- `plugin/` is the plugin for Claude Code and Codex. Its hooks tell the bridge about prompts, permission requests and subagents. When the office is closed they do nothing.
- `office/` (Godot, C#) is the office.

The bridge listens on 127.0.0.1 only and requires a random token, stored in `~/.ai-office/bridge.json`. Anyone who can read that file can type into your sessions. The layout, `boards.json` (the notes on whiteboards), settings, `wallet.json` (tokens earned), `robots.json` (your robots and what they have done) and `bridge.log` are in the same folder. The first save of Monitor is in `monitor/` there, and saves that you add are in `saves/`, each with its own layout, notes and robots. To delete one of those, close the office and delete its folder; `save.json` in it has its name. An office from the time it was at the top of a tower moves to the ground floor with everything in it; the old file is kept as `layout.json.tower`.

Outside sessions and subagent screens rely on files Claude Code keeps for itself (`~/.claude/sessions` and the transcripts), and on the session files and locks in `~/.codex`, so an update of either may change how those look. Consoles of sessions started in the office do not depend on them.

## Tests

```
cd bridge && npm test          # the bridge, with stand-ins for Claude Code and Codex
node office/test/run.mjs       # the whole office, without opening a window or touching your mouse
node office/test/run.mjs idle  # one part of it: smoke, crew, robots, desks, idle, building, shredder, painting, board, monitor or saves
```

## Future plans

- Multiplayer servers, where you can connect with your friends and see their robots working, only replicate things like robot states, not terminals or anything. 
- More in depth building system
- Long term goals that cost lots of tokens, so like statues, etc.