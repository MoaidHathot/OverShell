-- Install in modes/pulse.lua. No shell command or external provider required.
local s = overshell
if (s.apiLevel or 1) < 2 then return end
local key = 'workspace-pulse'

local function metric(label, value)
  return {type = 'card', children = {
    {type = 'caption', text = label}, {type = 'heading', text = tostring(value)}
  }}
end

---@param ctx OverShellContext
local function panel(ctx)
  local self = ctx.key == key and ctx.id or ctx.companions[key]
  local tabs, panes, agents, waiting, working = 0, 0, s.agents.list(), {}, {}
  for _, tab in ipairs(s.tabs.list()) do
    if tab.block ~= self then tabs = tabs + 1 end
  end
  for _, pane in ipairs(s.panes.list()) do
    if pane.id ~= self then panes = panes + 1 end
  end
  for _, agent in ipairs(agents) do
    if agent.state == 'Working' then table.insert(working, agent.title) end
    if agent.needsAttention then table.insert(waiting, agent.title) end
  end
  local function names(items, empty)
    if #items == 0 then return empty end
    local text = table.concat(items, '    ·    ', 1, math.min(#items, 5))
    if #items > 5 then text = text .. '   +' .. (#items - 5) end
    return text
  end
  return {type = 'stack', children = {
    {type = 'caption', text = 'WORKSPACE    /    ' .. string.upper(ctx.workspace)},
    {type = 'heading', text = 'Workspace pulse'},
    {type = 'row', children = {
      metric('TABS', tabs), metric('PANES', panes), metric('AGENTS', #agents),
      metric('WORKING', #working), metric('NEED YOU', #waiting)
    }},
    {type = 'card', children = {
      {type = 'heading', text = #waiting > 0 and 'Your move.' or 'All clear.'},
      {type = 'text', text = names(waiting, 'Nobody needs an answer right now.')},
      {type = 'caption', text = 'Working now   /   ' .. names(working, 'No active turns')}
    }},
    {type = 'row', children = {
      {type = 'button', id = 'pulse.refresh', text = 'Refresh snapshot', style = 'primary'}
    }}
  }}
end

---@param ctx OverShellContext
local function refresh(ctx)
  s.manage {action = 'ui.update', block = ctx.id, content = panel(ctx)}
end

s.commands.register {
  id = 'pulse', name = 'Workspace pulse', keys = '<leader>vp', allowControl = false,
  description = 'See agent activity and waiting work in a native Lua panel',
  run = function(ctx)
    if ctx.key == key then return refresh(ctx) end
    s.ui.panel {title = 'Workspace pulse', presentation = {mode = 'tab'}, position = 'afterCurrent',
      companion = {key = key, follow = false}, content = panel(ctx)}
  end
}
s.events.on('submit', function(ctx)
  if ctx.key == key and ctx.data.button == 'pulse.refresh' and not ctx.controlled then refresh(ctx) end
end)
