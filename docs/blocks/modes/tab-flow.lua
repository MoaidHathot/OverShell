-- modes/tab-flow.lua · One placement rule per workspace.
local s = overshell
if (s.apiLevel or 1) < 2 then return end

s.tabs.placement(function(ctx)
  local request, here = ctx.new, ctx.current
  -- Use the setting for integrations and explicit groups.
  if ctx.controlled or request.group ~= nil then return nil end
  if request.scratch or request.oneShot then return 'end' end
  if not here then return nil end
  -- Keep the project together when pairing with an agent.
  if here.isAgent then return 'projectEnd' end
  return {after = here.id}
end)
