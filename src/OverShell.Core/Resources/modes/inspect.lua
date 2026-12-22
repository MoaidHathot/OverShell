local shell = overshell
shell.mode.register {
  version = 1, id = 'inspect', name = 'Inspect project',
  description = 'Browse project files next to the shell or editor you already have open',
  run = function(ctx)
    shell.companion.open {key='tree', intent='files.browse', title='Files',
      input={path=ctx.cwd}, presentation={mode='split',direction='right',size='35%'}}
  end
}
