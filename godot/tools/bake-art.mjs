// Bake the procedural Canvas art for Godot. A Chromium browser is required only by this tool.
import { spawn } from 'node:child_process';
import { mkdtemp, mkdir, readFile, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join } from 'node:path';

const browser = process.argv[2];
if (!browser) throw new Error('Pass the path to Chrome or Edge.');
const folder = await mkdtemp(join(tmpdir(), 'tos-bake-art-'));
const profile = spawn(browser, ['--headless=new', '--disable-extensions', '--no-first-run',
  '--use-angle=swiftshader', '--disable-gpu-sandbox', '--disable-background-networking',
  ...(process.env.TOS_CHROMIUM_NO_SANDBOX === '1' ? ['--no-sandbox'] : []),
  '--remote-debugging-port=0', `--user-data-dir=${folder}`, 'about:blank'], { stdio: 'ignore', windowsHide: true });
let socket;
try {
  let port;
  for (let i = 0; i < 100 && !port; i++) {
    port = await readFile(join(folder, 'DevToolsActivePort'), 'utf8').then(text => text.split(/\s/)[0], () => null);
    if (!port) await new Promise(resolve => setTimeout(resolve, 100));
  }
  if (!port) throw new Error('Chromium did not open its local debugging port.');
  const pages = await (await fetch(`http://127.0.0.1:${port}/json/list`)).json();
  socket = new WebSocket(pages.find(page => page.type === 'page').webSocketDebuggerUrl);
  await new Promise((resolve, reject) => {
    socket.addEventListener('open', resolve, { once: true });
    socket.addEventListener('error', reject, { once: true });
  });
  const source = await readFile(new URL('../../lobby/dover-scenery.mjs', import.meta.url), 'utf8');
  const expression = `(() => {
    ${source.replaceAll(/^export function /gm, 'function ')}
    const atlas = createAtlas(new Map());
    const targets = document.createElement('canvas');
    targets.width = 5 * GROUND_SITE_SIZE; targets.height = 3 * GROUND_SITE_SIZE;
    const ctx = targets.getContext('2d');
    const order = ['pantsir', 'adats', 'cannon', 'relay', 'depot'];
    for (const [col, kind] of order.entries()) {
      for (const row of [0, 1]) ctx.drawImage(strikeSiteSprite(kind, row === 1), col * GROUND_SITE_SIZE, row * GROUND_SITE_SIZE);
      if (col < 3) {
        ctx.save(); ctx.translate((col + .5) * GROUND_SITE_SIZE, 2.5 * GROUND_SITE_SIZE);
        paintStrikeTurret(ctx, kind); ctx.restore();
      }
    }
    return [atlas.toDataURL('image/png'), targets.toDataURL('image/png')];
  })()`;
  const response = await new Promise((resolve, reject) => {
    const timeout = setTimeout(() => reject(new Error('Chromium did not finish baking the atlas.')), 12000);
    socket.addEventListener('message', ({ data }) => { clearTimeout(timeout); resolve(JSON.parse(data)); }, { once: true });
    socket.send(JSON.stringify({ id: 1, method: 'Runtime.evaluate', params: { expression, returnByValue: true } }));
  });
  if (response.result?.exceptionDetails) throw new Error(response.result.exceptionDetails.exception.description);
  const art = new URL('../art/', import.meta.url);
  await mkdir(art, { recursive: true });
  for (const [index, name] of ['dover-atlas.png', 'ground-sites.png'].entries()) {
    const encoded = response.result.result.value[index].split(',')[1];
    await writeFile(new URL(name, art), Buffer.from(encoded, 'base64'));
  }
} finally {
  socket?.close();
  profile.kill();
}
