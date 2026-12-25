local s = overshell
local function report(id, cwd)
  s.companion.open {
    key = 'receipt', intent = 'tests.inspect', source = id, cwd = cwd,
    title = 'Test receipt', activate = false,
    input = { path = s.plugin.options().report }
  }
end

s.command {
  id = 'test-receipt.open', name = 'Show test receipt', allowControl = false,
  run = function(ctx) report(ctx.id, ctx.cwd) end
}

s.on('command.finished', function(ctx)
  local result = ctx.data
  if not (result.command or ''):lower():match('^%s*dotnet%s+test%f[%W]') then return end
  s.notify('Tests · exit ' .. tostring(result.exitCode) .. ' · ' .. result.durationMs .. ' ms')
  if s.plugin.options().openReport then report(ctx.id, ctx.cwd) end
end)
