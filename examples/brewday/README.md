# Brewday · change a checkout with OverShell

Should this $42 basket qualify for free delivery? Try both answers on a local
storefront. A scripted MCP client plays the part of an agent, so there's no
model, API key or online shop involved.

**Windows x64 · OverShell 0.13.1 or later · Node.js 22+ · Edge WebView2 Runtime**

From an ordinary terminal tab, type `overshell --demo` (OverShell 0.14.0+ on
PATH). Press **Enter** to open the separate sample workspace. The
[42-second walkthrough](https://moaidhathot.github.io/OverShell/#tour) starts
at the PowerShell prompt. To edit the example, use the source below instead.

From this directory, with OverShell on PATH:

```powershell
node start.mjs
```

Using a ZIP build? Pass the path to the unpacked application, for example
`node start.mjs 'C:\Tools\OverShell\OverShell.exe'`. The example uses Node's
built-in modules. There's no `npm install` step.

1. Start with the live checkout. The two items cost $42, plus $4 for shipping.
2. Press **Enter** in the terminal. [policy.jsonc](policy.jsonc) puts the brief
   beside the prompt. Press **Enter** again.
3. Choose a threshold in the **Delivery options** tab. It has no shell. The
   client created the buttons with `overshell_show_ui` and reads the selection
   back through `overshell_list_blocks`.
4. Check the new total: **$42** at the $40 threshold, **$46** at $50. Select
   **Tests** to see the three cases the sample ran. `overshell_mode` called the
   bundled Lua Review mode with the preview URL and JUnit report.
5. Click back in the terminal and press **Enter**. [receipt.lua](receipt.lua)
   builds a tab from the result. Select **Brewday** to return to the same process.

Close the sample window to stop the local server. Each run uses a fresh
`OverShell-Brewday-*` directory under `%TEMP%` with its own settings, host,
terminal profile and state. You can delete the sample directory after closing.
Change [Shipping.md](Shipping.md), the [checkout](checkout.html) or either mode
and relaunch to try your own design. [flow.mjs](flow.mjs) is the complete stdio
MCP exchange. [pricing.mjs](pricing.mjs) contains the rule and the tests.
