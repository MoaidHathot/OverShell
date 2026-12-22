-- Optional Neovim >= 0.10 bridge. Copy to lua/overshell.lua and require('overshell').setup().
-- Each call uses argv, never a shell command string. The terminal relay supplies the source ID.
local M = { exe = 'overshell' }

function M.call(args, callback)
  return vim.system(vim.list_extend({ M.exe }, args), { text = true, cwd = vim.fn.getcwd() }, vim.schedule_wrap(function(result)
    local ok, value = pcall(vim.json.decode, result.stdout or '')
    if result.code == 3 then
      if callback then callback({ cancelled = true }) end
    elseif result.code ~= 0 or not ok then
      local message = (ok and type(value) == 'table' and value.error) or result.stderr
      if not message or message == '' then message = result.stdout or 'OverShell is unavailable' end
      vim.notify(message, vim.log.levels.ERROR)
    elseif callback then callback(value) end
  end))
end

function M.mode(id, input, callback)
  local args = { 'mode', id }
  if input then vim.list_extend(args, { '--input', vim.json.encode(input) }) end
  return M.call(args, callback)
end

function M.setup(opts)
  opts = opts or {}
  M.exe = opts.exe or M.exe
  vim.api.nvim_create_user_command('OverShellMode', function(cmd) M.mode(cmd.args) end, { nargs = 1 })
  vim.api.nvim_create_user_command('OverShellToggle', function(cmd) M.call({ 'app', 'toggle', cmd.args }) end, { nargs = 1 })
  vim.api.nvim_create_user_command('OverShellOpen', function(cmd)
    local args = { 'open', cmd.args ~= '' and cmd.args or vim.api.nvim_buf_get_name(0), '--right', '--background' }
    M.call(args)
  end, { nargs = '?', complete = 'file' })
  vim.api.nvim_create_user_command('OverShellPick', function()
    M.call({ 'pick', 'files', '--json', '--multiple' }, function(result)
      if result.cancelled or not result.paths or #result.paths == 0 then return end
      for _, path in ipairs(result.paths) do vim.fn.bufadd(path) end
      vim.api.nvim_set_current_buf(vim.fn.bufadd(result.paths[1]))
    end)
  end, {})
  if opts.follow_markdown then
    vim.api.nvim_create_autocmd('BufEnter', {
      group = vim.api.nvim_create_augroup('OverShellDocument', { clear = true }),
      pattern = { '*.md', '*.markdown' },
      callback = function(ev)
        if vim.env.OVERSHELL_BLOCK_ID then
          M.call({ 'block', 'emit', '--event', 'file.changed', '--data', vim.json.encode({ path = vim.api.nvim_buf_get_name(ev.buf) }) })
        end
      end,
    })
  end
end
return M
