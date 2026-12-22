-- Install as modes/studio.lua in your OverShell configuration directory.
local shell = overshell
assert(shell.version == 1)
local welcome = 'Start with the files on the right.'

shell.intent.register {
  id = 'studio.summary', name = 'Project summary', default = 'studio.info',
  inputs = { note = { type = 'string', default = welcome } }
}
shell.app.register {
  id = 'studio.info', name = 'Studio notes', host = 'ui', provides = {'studio.summary'},
  input = { note = welcome }, -- Also works from Apps & modes, without resolving an intent.
  content = { type = 'card', children = {
    {type = 'caption', text = 'PROJECT'},
    {type = 'heading', text = '{context.project}'},
    {type = 'text', text = '{input.note}'}
  } }
}

shell.mode.register {
  version = 1, id = 'studio', name = 'Studio', keys = '<leader>vs',
  description = 'Browse a project with a shared notes pane',
  inputs = { note = {type='string', description='Optional note for the project'} },
  run = function(ctx)
    shell.mode.open {id='inspect'}
    shell.companion.open {key='studio', title='Notes', intent='studio.summary',
      input={note=ctx.input.note}, activate=false}
  end
}

shell.command {
  id = 'choose-document', name = 'Studio: Choose a document',
  run = function() shell.pick {intent='files.pick', key='studio-document'} end
}
shell.on('pick.result', function(ctx)
  if ctx.data.key == 'studio-document' and ctx.data.path then
    shell.smart {target=ctx.data.path, presentation={mode='split', direction='below', size='40%'}}
  end
end)
