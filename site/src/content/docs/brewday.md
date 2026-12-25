---
title: A $4 decision
description: Run a local checkout, choose a delivery rule and inspect its effect in a real OverShell workspace.
---

Start at a PowerShell prompt. Type `overshell --demo` and press **Enter**.
OverShell opens the sample in a separate workspace. A scripted MCP client
walks you through a decision: should a shopper with a $42 basket pay $4 for delivery?

<video controls playsinline preload="none" poster="/OverShell/generated/images/brewday/00-prompt.png" src="/OverShell/brewday.mp4" aria-label="Brewday walkthrough, 42 seconds, silent with captions"><track kind="captions" src="/OverShell/brewday.vtt" srclang="en" label="English" /></video>

## Run the sample

Use [OverShell 0.14.0 or newer](/OverShell/download/), [Node.js 22+](https://nodejs.org/)
and WebView2. From an extracted ZIP, run `.\OverShell.exe --demo` in its folder.
You can also launch the demo directly with the .NET SDK:

```powershell
dotnet dnx OverShell -- --demo
```

To edit the example or use OverShell 0.13.1, [download Brewday](/OverShell/generated/brewday.zip)
and extract it. From the extracted `brewday` directory:

```powershell
node start.mjs
```

If OverShell isn't on PATH, pass the full path: `node start.mjs 'C:\Tools\OverShell\OverShell.exe'`.
Each run has its own files. No model, key or subscription is required.

## 1. Read the brief

Your prompt and the browser show the same order. Press **Enter** in the terminal.
[policy.jsonc](https://github.com/MoaidHathot/OverShell/blob/main/examples/brewday/policy.jsonc)
opens the policy document beside the running process.

![The shipping brief appears in the right pane](/OverShell/generated/images/brewday/02-policy.png)

## 2. Pick a rule

Press **Enter** again. The client uses `overshell_show_ui` to present two choices
in a tab of their own. Choose **Try the $40 threshold**. The client reads the
result and runs three boundary cases against the same pricing function as the preview.

![The two delivery options in a native OverShell tab](/OverShell/generated/images/brewday/03-choice.png)

## 3. Review what changed

The client calls `overshell_mode` with the new preview URL and a JUnit file.
The bundled [Lua Review mode](https://github.com/MoaidHathot/OverShell/blob/main/src/OverShell.Core/Resources/modes/review.lua)
brings those tools together. Check the **$42** total, then choose **Tests**.

![Delivery boundary checks passing below, at and above the threshold](/OverShell/generated/images/brewday/05-tests.png)

## 4. Give the result a home

Click the terminal and press **Enter**. [receipt.lua](https://github.com/MoaidHathot/OverShell/blob/main/examples/brewday/receipt.lua)
builds the summary tab. Select **Brewday** to return to the original terminal.
Close the sample window to stop the local server. You can delete the sample's
`OverShell-Brewday-*` directory under `%TEMP%` after closing.

![A native Lua tab shows the $4 saving](/OverShell/generated/images/brewday/06-receipt.png)

Run it again and keep the $50 rule. Expect **$46**. To try your own copy, edit
`Shipping.md` or `receipt.lua` in the extracted directory before relaunching.
[See the full client](https://github.com/MoaidHathot/OverShell/blob/main/examples/brewday/flow.mjs).
