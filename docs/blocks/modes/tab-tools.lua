-- Install in modes/tab-tools.lua. The leader is the one configured in OverShell.
local s = overshell
if (s.apiLevel or 1) < 2 then return end

s.commands.register {
  id = 'sidecar', name = 'Tabs: New sidecar', keys = '<leader>vn',
  description = 'Open a shell beside this tab and leave the keyboard here',
  allowControl = false,
  run = function(ctx)
    local here = s.tabs.get(ctx.id)
    if not here then return s.ui.notify('Start from a tab in the strip.') end
    s.tabs.open {cwd = ctx.cwd, label = 'Sidecar', position = {after = here.id}, activate = false}
  end
}

-- Two live page IDs, even if you drag a tab or give two tabs the same name.
local current, previous
local function remember(id)
  if id ~= current then previous, current = current, id end
end
s.events.on('workspace.ready', function(ctx) remember(ctx.tab) end)
s.tabs.on('focused', function(event) remember(event.tab) end)
s.commands.register {
  id = 'last-page', name = 'Tabs: Back to previous tab', keys = '<leader>vb',
  allowControl = false,
  run = function(ctx)
    remember(ctx.tab)
    if previous and s.tabs.get(previous) then s.tabs.focus(previous)
    else s.ui.notify('No previous tab is still open.') end
  end
}

-- Reuse a native picker. The user's keybindings.jsonc still wins.
s.keymap.set('<leader>vm', 'tab.move')
