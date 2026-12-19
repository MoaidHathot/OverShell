// Child of a disposable OverShell terminal. Only the local integration endpoint
// of this tab is used. Requests and responses are synthetic, never model prompts.
import { writeFileSync, renameSync, existsSync } from 'node:fs'
import { join } from 'node:path'
import { setTimeout as delay } from 'node:timers/promises'
import { once } from 'node:events'

const [role, name, folder, seed, rows] = process.argv.slice(2)
const { OVERSHELL_TAB_ID: tab, OVERSHELL_ENDPOINT: endpoint, OVERSHELL_TOKEN: token } = process.env
if (!tab || !/^http:\/\/127\.0\.0\.1:\d+$/.test(endpoint) || !token || !existsSync(join(folder, 'fixture'))) throw Error('Missing fixture')
const status = { pid: process.pid, tab, role, ticks: 0, lines: 0, replies: 0, transfers: 0, seq: 0 }
let random = Number(seed) >>> 0
function next(max) {
  random = (Math.imul(random, 1664525) + 1013904223) >>> 0
  return random % max
}
function checkpoint() {
  const file = join(folder, `${name}.json`)
  writeFileSync(file + '.tmp', JSON.stringify(status))
  try { renameSync(file + '.tmp', file) }
  catch (error) {
    // A short-lived external reader (for example, an indexer) can still deny
    // replacement. Retry with the next sample; persistent errors fail the run.
    if (!['EBUSY', 'EPERM'].includes(error.code) || ++skipped > 3) throw error
    return
  }
  skipped = 0
}
async function request(path, data) {
  const response = await fetch(endpoint + path, {
    method: data ? 'POST' : 'GET', signal: AbortSignal.timeout(8000),
    headers: { authorization: `Bearer ${token}`, 'content-type': 'application/json' },
    body: data ? JSON.stringify(data) : undefined,
  })
  if (!response.ok) throw Error(`Fixture endpoint: ${response.status}`)
  return response.json()
}
function report(state, extra = {}) {
  return request('/v1/report', { tab, state, source: 'load-fixture', harness: 'fixture', seq: ++status.seq,
    session: { id: name, title: name }, ...extra })
}
async function output(text) {
  if (!process.stdout.write(text)) await once(process.stdout, 'drain')
}

if (role === 'job' && name === 'job1') {
  // The UI's paste path, across the 64 KiB input-frame boundary. No commands
  // or shell interpretation: count each character and acknowledge the delimiter.
  let received = 0
  process.stdin.setRawMode(true)
  process.stdin.on('data', bytes => {
    for (const byte of bytes) {
      if (byte === 90) received++
      if (byte === 33) {
        if (received !== 70000) status.error = `paste length ${received}`
        else status.transfers++
        received = 0
      }
    }
  })
}

async function run() {
  let cursor = 0
  let turn = 0
  while (!existsSync(join(folder, 'stop'))) {
    status.ticks++
    if (role === 'agent') {
      await report('working')
      await output(`\x1b[36m${name} turn ${turn}\x1b[0m\r\n`)
      await delay(350 + next(650))
      const kind = turn % 2 ? 'question' : 'permission'
      const id = `fixture-${tab}-${turn++}`
      await report('blocked', { requestId: id, requestKind: kind, message: `Synthetic ${kind}` })
      for (;;) {
        if (existsSync(join(folder, 'stop'))) return
        const { commands } = await request(`/v1/tabs/${tab}/commands?after=${cursor}&holdMs=500`)
        if (!commands.length) continue
        if (commands.length !== 1 || commands[0].requestId !== id || commands[0].kind !== kind ||
          commands[0].response !== (kind === 'question' ? id : 'deny')) throw Error('Duplicate or misdirected response')
        cursor = commands[0].seq
        status.replies++
        break
      }
      await report('done')
      await delay(300 + next(500))
    } else if (role === 'stream') {
      const count = Number(rows) + next(50)
      const line = `${name} ${status.ticks} ${'0123456789'.repeat(8)} 🗃\r\n`
      await output(line.repeat(count))
      status.lines += count
      await delay(300 + next(500))
    } else {
      await output(`job ${name} ${status.ticks}\r\n`)
      await delay(250 + next(200))
    }
  }
}

let skipped = 0
const timer = setInterval(checkpoint, 400)
try { checkpoint(); await run() }
catch (error) {
  if (!existsSync(join(folder, 'stop'))) { status.error = error.message; process.exitCode = 1 }
}
finally { clearInterval(timer); checkpoint(); process.stdin.pause() }
