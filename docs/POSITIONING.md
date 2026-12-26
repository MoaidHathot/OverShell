# OverShell · Positioning and creative direction

**OverShell is a programmable terminal and local multiplexer for Windows.**
Start with the shell you already use. Give a browser, a test report or a panel you
designed its own tab. Teach the workspace a routine once, then run it from a key,
a script or an agent.

**Lead line:** A terminal your AI knows how to use.

**Short description:** A native Windows terminal with persistent sessions, tabs for
tools as well as shells, Lua and JSONC modes, and an MCP interface for agents.

**First picture:** one ordinary PowerShell tab with a waiting prompt. Show the
command before cutting to the checkout it opens. Let the reader follow the
change into the test report and the project’s native Lua panel.

## Who should recognise themselves?

| Arriving with… | First win | Where the story goes next |
|---|---|---|
| PowerShell, WSL or a favourite Windows Terminal profile | Open a familiar prompt, split it and [find a line across terminals](OUTPUT.md). | Leave a job running and reconnect to that same process. |
| A long-running build | Inspect the command, its output and exit code together. | [Run it once from another tab](AUTOMATION.md) and collect the result by ID. |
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
   Show the single-use program review only for a cold start. A live shell can
   outlast the window's command blocks, input previews and run receipts.
2. **A tab can be a tool.** Open a file, browser, Git diff, test report or form as
   a first-class view. Split it, stack it, float it, or keep it beside its source.
   Show an entire tab with no shell in it. Explain *block* and *companion* after
   the reader has seen one.
3. **Program the workspace itself.** A theme changes appearance. A mode changes
   what happens. JSONC describes a repeatable arrangement. Lua can inspect context,
   place tabs, react to events, publish controls and handle a click. Commands and
   project recipes connect existing tools; a compiled extension is optional.
4. **AI belongs in the workflow.** Connect your AI registers a local MCP server
   with a client you already use. The server describes its tools at connection
   time. A client can discover and run an installed mode, present a choice as native
   UI and update it in place. No bundled model or agent subscription is implied.
   Tracking is one useful part: inspect why a request is waiting and reply where
   the integration supports it. A quiet terminal alone is never a request. A
   program status report can ask for attention without granting permission to
   reply. Show the destination and editable draft before sharing failed output.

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
| 0–5 s | PowerShell is waiting. Type `overshell --demo`. | A real tab with the sample files. Cut to the separate demo workspace at Enter. |
| 5–11 s | The checkout shows $46. | Real local project, terminal and browser. |
| 11–16 s | The shipping policy opens beside the work. | A small JSONC mode opens a document. |
| 16–23 s | A tab asks which threshold to use. Choose $40. | A scripted client publishes a native form over MCP. |
| 23–30 s | The checkout now shows free delivery and $42. | The client applies the choice, runs tests and opens the bundled Lua Review mode via MCP. |
| 30–36 s | Inspect the threshold case in Tests. | A real test report, tied to the same work. |
| 36–42 s | A small panel built in Lua gives an overview. | A reusable mode with source the viewer can open. |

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

**Orbit** spells out the name: an O over a shell prompt. A small mint dot follows
the same circle. The prompt and its white cursor must stay distinct at 16 px.
Use the wordmark **OverShell**, including the capital S. “Overseer Shell” belongs
in the origin story.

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
