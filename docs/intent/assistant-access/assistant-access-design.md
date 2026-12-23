---
parent: high-level-design
prefix: ASK
---

# Assistant Access

## Context and Design Philosophy

When something looks wrong during a rip, or the person wants to know how a disc
went, a coding assistant can find out for itself if it can ask the running app.
This component lets it, through the Model Context Protocol (MCP), the common way
an assistant such as Claude Code is given new things it can do.

It is a window onto the app, not a remote control. Three rules come before
everything else it does:

- **It only reads.** The channel understands a fixed set of questions and
  nothing else. None of them can change the app, its files, its settings or the
  drive, and the part that answers is given nothing it could change them with.
  This is what the component is, not a first stage of it.
- **It never gets in the way of a rip.** No question reaches the drive, and none
  makes the thread that reads discs do any work.
- **Only the person can ask.** It is reachable from this PC, by the Windows
  account that runs the app, and by nothing else.

## Two parts

```
Claude Code ──(standard input and output)──▶ CdUtil.Mcp ──(named pipe)──▶ the app
```

**The helper** (`CdUtil.Mcp`) is a small console program that the assistant
starts and talks MCP to. It holds no knowledge of discs: it lists the tools,
passes each question to the app, and hands back the answer. It runs whether or
not the app does, so the assistant always gets a plain answer.

**The app's listener** waits on a named pipe for one question at a time and
answers it.

The helper is installed outside the build folders, in
`%LOCALAPPDATA%\CdUtil\mcp\`, so that an assistant holding it open never stops
the app from being rebuilt.

## The pipe

The pipe is named `CdUtil.Ask.<the account's security identifier>`. Its access
list grants the account that runs the app and explicitly denies anyone coming in
over the network. No network port is opened.

The helper connects only to a pipe that its own account created.

One connection carries one question and one answer, each a single line of JSON.
The app serves one connection at a time, drops one that sends no question within
5 seconds, and refuses a question longer than 64 KB.

An app started with a data folder of its own, as tests are, listens on a pipe
name of its own.

## Where answers come from

| Answer | Source |
|---|---|
| Everything about discs, progress, settings in the window | The latest view Session has handed to the window |
| Log lines | Diagnostics, which reads the end of its own log files |
| App version | The running program |

The view is a finished, unchanging snapshot, replaced whole whenever something
changes and at least once a second. The listener keeps a reference to the latest
one and builds its answer from that on a background thread of below-normal
priority. Nothing is asked of Session's thread or the window's thread. An answer
is therefore up to about a second old, and says when its snapshot was taken.

Settings the window does not show (the drive retry limit, whether damaged tracks
are labelled) are added to the view.

## Tools

| Tool | Answers |
|---|---|
| `get_status` | What the app is doing and why it is waiting, the app version, the drive and save folder, and the disc in the drive: each track's state and progress, the current step, read speed, time taken and left, extra reads, and whether it is being cleaned or repaired. |
| `list_discs` | The finishing, needing-a-name, unfinished, problem and finished discs, one line each with an identity, name, date and counts of tracks in trouble. Can be narrowed to one list and to names containing some text. |
| `get_disc` | All the window holds of one disc. For the disc in the drive, the last disc and finished discs: every track's state, damaged spots, re-reads, repair result, match against other rips and the person's ratings, and the disc map. For any listed disc: its list entries, with a problem's reason and report path. The disc in the drive also carries its recent read speeds. |
| `get_settings` | The settings in effect. |
| `get_log` | The most recent log lines, 100 unless asked, at most 1000, optionally only those containing some text or about one disc. It looks through the last 2 MB of the log. |

Positions within a track are given as minutes and seconds as well as sectors.
Audio, cover pictures and microphone input are never sent.

A list answer that would be very long is cut off and says how many were left
out.

## When there is nothing to ask

| Situation | Answer |
|---|---|
| The app is not running | `CD Util is not running.` as an ordinary tool answer |
| The app is still starting | `CD Util is starting. Ask again in a moment.` |
| The app does not answer within 10 seconds | `CD Util is running but did not answer.` |
| The running app is older than the helper or newer | The app answers what it knows; a question it does not know is answered saying which versions are talking |
| No disc by that identity | Says so |

A failure in answering is logged and reported back to the asker. It never stops
the app or shows the person anything.

## Speaking MCP

The helper reads one JSON message per line and writes one per line, and writes
nothing else to standard output. It handles `initialize`, `ping`, `tools/list`
and `tools/call`, ignores notifications, answers any other request with
"method not found", and exits when its input closes. It offers protocol version
2025-11-25 and accepts 2025-06-18.

## Connecting an assistant

The helper is published once:

```powershell
dotnet publish src\CdUtil.Mcp -c Release -r win-x64 --self-contained -o "$env:LOCALAPPDATA\CdUtil\mcp"
```

and registered with Claude Code once:

```powershell
claude mcp add --scope user cdutil -- "$env:LOCALAPPDATA\CdUtil\mcp\CdUtil.Mcp.exe"
```

The person runs the registration, or asks for it: the app never edits an
assistant's settings.

## Decisions & Alternatives

| Decision | Chosen | Alternatives Considered | Rationale |
|----------|--------|------------------------|-----------|
| How the assistant reaches the app | A helper over standard input and output, talking to the app over a named pipe | The app serving MCP over HTTP on this PC's own address, with a secret token | Windows itself limits a pipe to one account, with no port, token or web page to guard against; and the helper can say "not running" where a closed port only fails to connect |
| Where the helper lives | A separate small program, installed outside the build folders | The app's own executable with a switch | A running helper locks its files; locking the app's would break rebuilding it |
| MCP code | Written here, for the few messages needed | The official MCP library | The project takes no new third-party packages, and a tools-only server is small |
| Source of answers | The view already made for the window | Asking Session on its thread; reading the disc records | Asking costs the reading thread time; records on disk lag behind and miss what is happening now |
| Log lines | Read by Diagnostics, which owns the files | The helper reading the files itself | A second reader could get in the way of the log rolling over |
| When the app is closed | Say so | Answer from the saved disc records | What is wanted is the running app; a second reader of the records would have to be kept in step with the app's |
| Controlling the app | Never: the channel only reads | Questions and commands on one channel, with the commands guarded | A wrong command could spoil a rip that took hours, and a channel with no commands cannot send one |
