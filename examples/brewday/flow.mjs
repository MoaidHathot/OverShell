// A deterministic MCP client standing in for the agent. Everything the user
// sees (including the choice, test report and checkout) is live.
import { spawn } from 'node:child_process';
import { readFileSync, writeFileSync } from 'node:fs';
import { createServer } from 'node:http';
import { join } from 'node:path';
import { createInterface } from 'node:readline/promises';
import { setTimeout as delay } from 'node:timers/promises';
import { money, order, testReport } from './pricing.mjs';

const source = process.env.OVERSHELL_TAB_ID;
if (!source || !process.argv[2]) throw Error('Use node start.mjs to open the sample workspace.');
const cwd = import.meta.dirname;
const prompt = createInterface({ input: process.stdin, output: process.stdout, prompt: '' });
const mcp = spawn(process.argv[2], ['mcp'], { stdio: ['pipe', 'pipe', 'inherit'], windowsHide: true });
const replies = createInterface({ input: mcp.stdout })[Symbol.asyncIterator]();
let id = 0;
function send(message) { mcp.stdin.write(JSON.stringify({ jsonrpc: '2.0', ...message }) + '\n'); }
async function request(method, params) {
  send({ id: ++id, method, params });
  const timeout = setTimeout(() => mcp.kill(), 30000);
  try {
    for (;;) {
      const { value, done } = await replies.next();
      if (done) throw Error('OverShell MCP disconnected');
      const message = JSON.parse(value);
      if (message.id !== id) continue;
      if (message.error) throw Error(message.error.message);
      return message.result;
    }
  } finally { clearTimeout(timeout); }
}
async function call(tool, args = {}) {
  const response = await request('tools/call', { name: `overshell_${tool}`, arguments: args });
  const text = response.content[0].text;
  if (response.isError) throw Error(`${tool}: ${text}`);
  return JSON.parse(text);
}
const mode = (id, input) => call('mode', { id, input, source, cwd });
const focus = block => call('manage_block', { block, action: 'focus' });
const accent = text => `\x1b[38;2;150;176;255m${text}\x1b[0m`;
const mint = text => `\x1b[38;2;99;227;185m${text}\x1b[0m`;
const next = text => prompt.question(`\n  ${accent('↵')}  ${text}  `);
const log = text => console.log(`  ${text}`);

const template = readFileSync(join(cwd, 'checkout.html'), 'utf8');
let threshold = 5000;
const web = createServer((req, res) => {
  if (req.url !== '/checkout') return res.writeHead(404).end();
  const { delivery, total } = order(4200, threshold);
  res.writeHead(200, { 'Content-Type': 'text/html; charset=utf-8', 'Cache-Control': 'no-store' });
  res.end(template.replace('{{total}}', money(total)).replace('{{fee}}', delivery ? money(delivery) : '<em>Free</em>')
    .replace('{{message}}', delivery ? 'Free delivery from $50' : 'You saved $4 on delivery'));
});

async function run() {
  console.clear();
  log(accent('BREWDAY') + '   /   Storefront                     ' + mint('● local'));
  console.log();
  log('A free delivery weekend');
  log('What changes for a customer with a $42 basket?');
  console.log();
  log('Daybreak Blend                     $18.00');
  log('Studio Mug                         $24.00');
  log('Delivery                            $4.00');
  log('─────────────────────────────────────────');
  log('Today                              ' + mint('$46.00'));
  console.log();
  log('Guided example · scripted MCP client');
  await request('initialize', { protocolVersion: '2025-06-18', capabilities: {}, clientInfo: { name: 'Brewday', version: '1' } });
  send({ method: 'notifications/initialized' });
  await new Promise((ok, fail) => web.once('error', fail).listen(0, '127.0.0.1', ok));
  const url = `http://127.0.0.1:${web.address().port}/checkout`;
  const before = await call('open', { source, intent: 'web.browse', input: { url }, title: 'Checkout',
    presentation: { mode: 'split', direction: 'right', size: '46%' }, activate: false });
  await next('Press Enter to read the brief');
  await call('manage_block', { block: before.id, action: 'close' });
  const policy = await mode('policy', { document: join(cwd, 'Shipping.md') });
  await next('Press Enter to choose the delivery rule');
  const choice = await call('show_ui', { source, title: 'Delivery options', activate: true,
    presentation: { mode: 'tab' }, content: { type: 'stack', children: [
      { type: 'caption', text: 'BREWDAY    /    STOREFRONT    /    DELIVERY' },
      { type: 'heading', text: 'When should delivery be free?' },
      { type: 'text', text: 'Compare the two rules on the same $42 basket.' },
      { type: 'card', children: [
        { type: 'caption', text: 'WEEKEND OFFER' }, { type: 'heading', text: '$42.00  ·  Free delivery' },
        { type: 'button', text: 'Try the $40 threshold', style: 'primary', id: 'weekend' },
      ] },
      { type: 'card', children: [
        { type: 'caption', text: 'CURRENT RULE' }, { type: 'heading', text: '$46.00  ·  Includes $4 delivery' },
        { type: 'button', text: 'Keep the $50 threshold', id: 'current' },
      ] },
      { type: 'caption', text: 'This choice only changes your local sample checkout.' },
    ] } });
  for (;;) {
    await delay(450);
    const panel = (await call('list_blocks')).blocks.find(item => item.id === choice.id);
    if (!panel) return;
    if (['weekend', 'current'].includes(panel.result?.button)) {
      threshold = panel.result.button === 'weekend' ? 4000 : 5000;
      break;
    }
  }
  const total = money(order(4200, threshold).total);
  const tests = join(cwd, 'delivery.xml');
  writeFileSync(tests, testReport(threshold));
  await call('update_ui', { block: choice.id, content: { type: 'stack', children: [
    { type: 'caption', text: 'BREWDAY    /    DELIVERY' }, { type: 'heading', text: `Free from ${money(threshold)}` },
    { type: 'text', text: `The customer pays ${total}. Check the preview and test results in the Brewday tab.` },
  ] } });
  await focus(source);
  await call('manage_block', { block: policy.blocks[0], action: 'close' });
  console.log();
  log(`${mint('✓')}  Free from ${money(threshold)}`);
  log(`${mint('✓')}  Delivery tests                  3 passed`);
  log(`${mint('✓')}  Customer pays                     ${mint(total)}`);
  await mode('review', { url, tests, plan: 'Check the total. Inspect **Tests** for the threshold case.' });
  await next('Inspect Tests. Enter here for a receipt');
  const receipt = await mode('receipt', { total, threshold: money(threshold) });
  await focus(receipt.blocks[0]);
  log('Done. Close the demo window to stop the preview.');
  await new Promise(resolve => prompt.once('close', resolve));
}

try { await run(); } catch (error) {
  console.error(`Brewday: ${error.message}`);
  await next('Press Enter to exit');
  process.exitCode = 1;
} finally {
  web.close();
  prompt.close();
  mcp.stdin.end();
}
