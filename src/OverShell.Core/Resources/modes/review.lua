-- This file can be replaced by modes/review.lua in the user configuration root.
-- All UI and actions use SDK v1, just like a local mode.
local shell = overshell
shell.mode.register {
  version = 1, id = 'review', name = 'Review changes', keys = 'ctrl+shift+semicolon e',
  description = 'Check a live preview, changes and tests. Send notes back to this conversation.',
  inputs = {
    url = {type='url', label='Preview URL', description='Leave blank to use the detected development server'},
    tests = {type='path', label='Test results', description='JUnit XML or TRX report'},
    before = {type='path', label='Before', description='Baseline image'},
    after = {type='path', label='After', description='Updated image'},
    plan = {type='string', label='Review plan', multiline=true, description='Checklist or plan, in Markdown'}
  },
  run = function(ctx)
    -- Running the shortcut again inside a preview should update the same conversation.
    local source = ctx.owner or ctx
    if (ctx.input.before == nil) ~= (ctx.input.after == nil) then
      error('Choose both a before and an after image.')
    end
    local function pane(key, intent, title, input, content)
      shell.companion.open { key = key, source = source.id, cwd = source.cwd, intent = intent, title = title, input = input,
        content = content, activate = false }
    end
    local url = ctx.input.url or source.url
    if url then pane('preview', 'web.browse', 'Preview', {url = url}) end
    pane('changes', 'git.diff', 'Changes')
    pane('tests', 'tests.inspect', 'Tests', {path = ctx.input.tests})
    if ctx.input.before and ctx.input.after then
      pane('compare', 'image.compare', 'Before / after', {before = ctx.input.before, after = ctx.input.after})
    end
    pane('review', 'ui.show', 'Review', nil, { type = 'stack', private = true, children = {
      {type='caption', text='REVIEW   /   ' .. source.title},
      {type='heading', text='Ready for a look?'},
      {type='card', children={
        {type='caption', text='PLAN'},
        {type='markdown', text=ctx.input.plan or source.summary or 'Review the working tree and check the test report.'}
      }},
      {type='input', id='comment', label='Review notes', multiline=true, placeholder='What should change?'},
      {type='row', children={
        {type='button', id='review.accept', text='Accept', style='primary'},
        {type='button', id='review.changes', text='Request changes'},
        {type='button', id='review.history', text='History'}
      }},
      {type='caption', text='You can edit your feedback before sending.'}
    }})
  end
}

shell.on('submit', function(event)
  if event.key ~= 'review' then return end
  local answer = event.data.button
  if answer == 'review.history' then shell.feedback {history=true} end
  if answer == 'review.accept' or answer == 'review.changes' then
    local decision = answer == 'review.accept' and 'Accepted' or 'Changes requested'
    local note = event.data.comment or ''
    shell.feedback {text = note == '' and decision or decision .. ': ' .. note}
  end
end)
