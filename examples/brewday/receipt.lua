-- A mode can create a whole tab without a shell. Try editing this in the demo.
local s = overshell
s.mode.register {
  version = 1, id = 'receipt', name = 'Delivery summary',
  inputs = {
    total = { type = 'string', required = true },
    threshold = { type = 'string', required = true }
  },
  run = function(ctx)
    local function metric(label, value)
      return {type = 'card', children = {
        {type = 'caption', text = label}, {type = 'heading', text = value}
      }}
    end
    s.ui.panel {
      title = 'Delivery summary', presentation = {mode = 'tab'}, activate = true,
      content = {type = 'stack', children = {
        {type = 'caption', text = 'BREWDAY    /    CHECKOUT    /    RESULTS'},
        {type = 'heading', text = 'Free delivery weekend'},
        {type = 'row', children = {
          metric('FREE FROM', ctx.input.threshold), metric('BEFORE', '$46.00'),
          metric('CUSTOMER PAYS', ctx.input.total), metric('TESTS', '3 passed')
        }},
        {type = 'card', children = {
          {type = 'heading', text = ctx.input.total == '$42.00' and 'A $4 saving.' or 'Same delivery fee.'},
          {type = 'text', text = 'Return to Brewday to inspect the checkout and the test report.'}
        }},
        {type = 'caption', text = 'This tab is a Lua mode. Open Apps & modes to explore its source.'}
      }}
    }
  end
}
