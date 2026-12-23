-- Public Lua facade. Every read is a fresh copy of the invocation snapshot;
-- every mutation goes through the host's validated, bounded action queue.
local read, emit, placement = ...
local s = overshell
local function list(key) return read(key) or {} end
local function find(key, id)
  for _, item in ipairs(list(key)) do
    if item.id == id then return item end
  end
end
local function options(value)
  local result = {}
  for k,v in pairs(value or {}) do result[k] = v end
  return result
end
local function target(id, opts)
  assert(type(id) == 'string' and #id > 0, 'Expected a live ID')
  local t = options(opts)
  t.id = id
  return t
end
local function manage(action, id, opts)
  local t = options(opts)
  t.block, t.action = id or t.block or read('id'), action
  s.manage(t)
end

s.apiLevel = 2
s.tabs = {
  list = function() return list('tabs') end,
  current = function() return read('current') end,
  get = function(id)
    if not id then return nil end
    for _, page in ipairs(list('tabs')) do
      if page.id == id or page.block == id then return page end
      for _, pane in ipairs(page.panes or {}) do
        if pane == id then return page end
      end
    end
    return nil
  end,
  open = function(opts) emit('tabs.open', options(opts)) end,
  duplicate = function(id, opts) emit('tabs.duplicate', target(id, opts)) end,
  move = function(opts) emit('tabs.move', target(opts.id, opts)) end,
  focus = function(id) emit('tabs.focus', target(id)) end,
  rename = function(id, name) emit('tabs.rename', target(id, {name=name or ''})) end,
  group = function(id, group) emit('tabs.group', target(id, {group=group or ''})) end,
  placement = placement,
  on = function(name, fn)
    assert(({opened=true, focused=true, activated=true, moved=true, grouped=true, renamed=true, closed=true})[name], 'Unknown tab event: '..tostring(name))
    s.on('tab.' .. (name=='activated' and 'focused' or name), fn)
  end,
}
s.panes = {
  list = function(tab)
    local ret = {}
    for _,p in ipairs(list('blocks')) do
      if not tab or p.tab == tab then table.insert(ret,p) end
    end
    return ret
  end,
  current = function() return find('blocks', read('id')) end,
  get = function(id) return find('blocks', id) end,
  split = function(opts)
    local t = options(opts)
    if not t.app and not t.intent then t.app = 'terminal' end
    t.presentation = {mode='split',direction=t.direction or 'right',size=t.size or '50%'}
    t.direction, t.size, t.new = nil, nil, true
    s.open(t)
  end,
  resize = function(id, size) manage('resize', id, {size=size}) end,
  move = function(opts) manage('move', opts.id, opts) end,
  stack = function(id, to) manage('stack', id, {to=to}) end,
  swap = function(id, direction) manage('swap', id, {direction=direction}) end,
  on = s.on,
}
for _,op in ipairs({'focus','balance','maximize','hide','show','float','detach','promote'}) do
  local action = op
  s.panes[action] = function(id) manage(action, id) end
end
s.windows = {
  list = function() return list('windows') end,
  current = function() return find('windows',read('window')) end,
  get = function(id) return find('windows', id) end,
  focus = function(id) emit('windows.focus',target(id)) end,
  open = function() emit('commands.run',{id='tab.newWindow'}) end,
  detach = s.panes.detach,
}
s.workspaces = {
  current = function() return read('instance') end,
  list = function() return list('workspaces') end,
  recipes = function() return list('recipes') end,
  open = function(name) emit('workspaces.open',target(name)) end,
  focus = function(id) emit('workspaces.focus',target(id)) end,
}
s.agents = {
  list = function() return list('agents') end,
  current = function() return find('agents',read('id')) end,
  get = function(id) return find('agents',id) end,
  focus = function(id) manage('focus', id) end,
  open = function(opts) emit('agents.open',options(opts)) end,
  on = function(name, fn)
    assert(name=='stateChanged' or name=='completed', 'Unknown agent event: '..tostring(name))
    s.on('agent.' .. name, fn)
  end,
}
s.projects = {
  current = function() return find('projects',read('projectRoot')) end,
  list = function() return list('projects') end,
  task = s.task, open = s.project,
  tasks = function() return list('projectTasks') end,
  workspaces = function() return list('projectWorkspaces') end,
}
s.commands = {
  register = s.command,
  list = function() return list('commands') end,
  get = function(id) return find('commands',id) end,
  run = function(id,args) emit('commands.run',target(id,{arguments=args})) end,
}
s.keymap.get = function(id) local cmd=s.commands.get(id); return cmd and cmd.keys end
s.events = { on = s.on }
s.settings = {
  list = function() return list('settings') end,
  get = function(path) return list('settings')[path] end,
  set = function(path, value) emit('settings.set',{path=path,value=value}) end,
  on = function(name, fn) assert(name=='changed', 'Unknown settings event'); s.on('settings.changed', fn) end,
}
local panel = s.ui
s.ui = {
  open = panel, panel = panel, notify = s.notify, pick = s.pick, feedback = s.feedback,
  view = function(id) emit('ui.view',target(id)) end,
}
-- The host sets this as the table's __call to keep v1 overshell.ui {...} valid.
return function(_, req) panel(req) end
