# OverShell · Positioning and creative direction

**OverShell is a programmable, AI-native terminal and local multiplexer for Windows.**
Start with the shell you already use. Give a browser, a test report or a panel you
designed its own tab. Teach the workspace a routine once, then run it from a key,
a script or an agent.

**Lead line:** Start with a shell. Build a workspace.

**Short description:** A native Windows terminal with persistent sessions, tabs for
tools as well as shells, Lua and JSONC modes, and an MCP interface for agents.

**In one picture:** a developer is changing a checkout. On the left, the command that
started the work. On the right, the checkout itself, with the test report a click
away. A tab across the top leads to a native panel built for this project.

## Who should recognise themselves?

| Arriving with… | First win | Where the story goes next |
|---|---|---|
| PowerShell, WSL or a favourite Windows Terminal profile | Open a familiar prompt, split it, find a command by name. | Leave a job running and reconnect to that same process. |
| A local project | Read a document, inspect data or preview a site beside the command that produced it. | Turn the layout into a repeatable project workflow. |
| A keyboard-driven setup or a team convention | Bind a JSONC mode to a key. Keep Alt for the window manager and Space for the editor. | Use Lua to decide what to open, where it goes and how a panel responds. |
| One agent, several agents, or an MCP client | Ask a tool to show its work in the workspace. | Answer a request in context, review the actual result and send feedback. |

These are entry points into one product. A new user can start with one ordinary
shell and zero integrations. Someone with an existing workflow should see how to
extend it without first adopting another editor, agent or programming language.

## The promises, in order

1. **A terminal that stays with you.** Windows Terminal's rendering engine, your
   profiles, splits, keyboard navigation and a local session host. Show a build
   advancing while the UI is disconnected. Reconnecting to a live host preserves
   the process. History and a host restart open new processes; explain the difference.
2. **A tab can be a tool.** Open a file, browser, Git diff, test report or form as
   a first-class view. Split it, stack it, float it, or keep it beside its source.
   Show an entire tab with no shell in it. Explain *block* and *companion* after
   the reader has seen one.
3. **Program the workspace itself.** A theme changes appearance. A mode changes
   what happens. JSONC describes a repeatable arrangement. Lua can inspect context,
   place tabs, react to events, publish controls and handle a click. Commands and
   project recipes connect existing tools; a compiled extension is optional.
4. **AI belongs in the workflow.** AI-native means agents can use the same tools
   as people. An MCP client can call an installed mode, present a choice as native
   UI and update it in place. No bundled model or agent subscription is implied.
   Tracking is one useful part: inspect why a request is waiting and reply where
   the integration supports it. A quiet terminal alone is never a request.

## What we learned from Rex

Superlogical's [Rex home page](https://www.superlogical.com/rex) opens with a broad
terminal promise, makes working across machines concrete, then demonstrates its
protocol and CLI through a sequence of related actions. [Its introduction](https://www.superlogical.com/rex/docs/what-is-rex)
separates a concise mental model from the details of administering a server.
The [launch article](https://www.superlogical.com/updates/rex-available-to-everyone)
puts the architecture in service of that same experience.

Take the editorial lesson: one human task explains the technology. Our task is
**turning the terminal into the right interface for the work at hand**. Our
examples should make this tangible on Windows. Use our own words, mark, footage
and interaction patterns. Describe local persistence precisely; leave remote
roaming, unsupported platforms and hypothetical integrations out of the pitch.

## The signature demonstration · Brewday

**Brief:** A customer has $42 in their basket. Delivery is $4. Should we offer
free delivery from $40? Follow one decision all the way to the customer's total.

| Time | What the viewer sees | What actually drives it |
|---|---|---|
| 0–5 s | A developer starts with a familiar prompt. The checkout shows $46. | Real local project, shell and browser. |
| 5–11 s | The shipping policy opens beside the work. | A small JSONC mode opens a document; the shell stays live. |
| 11–19 s | A project-specific tab asks which threshold to use. The developer chooses $40. | A client publishes a native form over MCP. Show the choice being made. |
| 19–28 s | The checkout now shows free delivery and $42. | The client uses the choice, runs tests and opens the bundled Lua Review mode via MCP. |
| 28–35 s | Inspect the threshold case in Tests. The preview is still one click away. | A real test report, tied to the same work. |
| 35–40 s | A small panel built in Lua gives an overview. Return to the project. | A reusable mode or command, with source the viewer can open. |

Edit for comprehension. Keep the task and numbers legible at laptop size. Use
captions for the decision and its consequence; put protocol and source details in
the accompanying walkthrough. A scripted MCP client is useful for reproducibility:
label it as such. Only describe a recording as a live model run when it was one.
No fake latency, approval, benchmark or generated imitation of the application.

Two other stories for continued use: a maintainer reconnects to a long-running
build and opens the failure report; an analyst turns a CSV and its README into a
two-pane inspection mode. Both make sense without AI. Agent-specific stories can
then go deep on Inbox, worktrees, activity and conversation-aware feedback.

## Identity and voice

**Orbit** is the signature: an open O, the prompt and a single point of activity.
It connects a terminal with a workspace in motion. At small sizes the silhouette
has to carry the mark. Use the wordmark **OverShell**, including the capital S.
“Overseer Shell” belongs in the origin story. *Signal* and *Focus* are useful
visual studies; Orbit has the closest link to the product's actual behaviour.

- Pair ink and warm paper with electric blue. Keep amber for an action that needs
  a person and mint for a result. Preserve text and shape cues independent of colour.
- Give interface captures room to breathe. Use real fixtures with readable type,
  consistent project names, clean paths and no customer material. Support dark and
  light surfaces, captions, still alternatives and reduced motion.
- Sound like the colleague who knows the shortcut. A little wit belongs in a
  headline or an empty state. Keep instructions, permissions and recovery literal.
  Say “Open the failing test beside your shell” before explaining a provider.
- Lead each change note with what a person can do or what stopped breaking. Link
  exact versions, release evidence and engineering notes for readers who want them.

## One story across surfaces

| Surface | Job |
|---|---|
| GitHub About, social card and package metadata | Name the category, the platform and a concrete difference. |
| README | One compelling scene, a reliable install, one small win, then routes into deeper workflows. |
| NuGet | A shorter package-specific introduction, embedded icon, absolute image and guide links. |
| Website | Let people watch the workflow, walk it step by step, download a signed build or copy the recipe. |
| Guides | Separate the first session, task-oriented recipes, reference and explanations. Include setup, expected result and how to back out. |
| Product | Recognisable mark, searchable commands and help that takes people directly to a working example. |
| Release notes and community | Tell the user-visible story, document limitations, provide reproducible issue forms and a clear path to contributing. |

Measure the experience with people unfamiliar with OverShell. Can they explain
it in ten seconds, find a download in fifteen, see something useful in the first
minute and reproduce a workflow in five? Ask one regular terminal user, one
customizer and one agent user to demonstrate it. These are targets to test, not
claims. Check links, real commands, packages, screenshots and responsive layouts
at release time. Prefer that evidence to badge counts or made-up usage metrics.
