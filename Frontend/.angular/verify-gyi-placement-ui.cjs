const { spawn } = require('node:child_process');
const { mkdtemp, readFile, writeFile } = require('node:fs/promises');
const { join } = require('node:path');
const assert = require('node:assert/strict');

const origin = 'http://127.0.0.1:4200';
const pause = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
async function until(check, label) {
  for (let attempt = 0; attempt < 120; attempt++) {
    const value = await check().catch(() => null);
    if (value) return value;
    await pause(125);
  }
  throw new Error(label);
}

async function connect(url) {
  const socket = new WebSocket(url);
  const pending = new Map();
  const exceptions = [];
  let id = 0;
  await new Promise((resolve, reject) => {
    socket.addEventListener('open', resolve, { once: true });
    socket.addEventListener('error', reject, { once: true });
  });
  socket.addEventListener('message', ({ data }) => {
    const message = JSON.parse(data);
    if (message.method === 'Runtime.exceptionThrown') {
      exceptions.push(message.params.exceptionDetails.exception?.description ?? message.params.exceptionDetails.text);
    }
    const task = pending.get(message.id);
    if (!task) return;
    pending.delete(message.id);
    if (message.error) task.reject(new Error(message.error.message));
    else task.resolve(message.result);
  });
  socket.addEventListener('close', () => {
    for (const { reject } of pending.values()) reject(new Error('Browser connection closed.'));
    pending.clear();
  });
  return {
    exceptions,
    send(method, params = {}) {
      return new Promise((resolve, reject) => {
        const request = ++id;
        pending.set(request, { resolve, reject });
        socket.send(JSON.stringify({ id: request, method, params }));
      });
    },
    close: () => socket.close(),
  };
}

async function main() {
  const output = await mkdtemp(join(__dirname, 'gyi-placement-ui-'));
  const profile = join(output, 'profile');
  const chrome = spawn('C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe', [
    '--headless=new',
    '--disable-background-networking',
    '--disable-component-update',
    '--disable-sync',
    '--no-first-run',
    '--no-default-browser-check',
    '--remote-debugging-address=127.0.0.1',
    '--remote-debugging-port=0',
    '--user-data-dir=' + profile,
    'about:blank',
  ], { windowsHide: true, stdio: 'ignore' });
  let browser;
  let page;
  try {
    const [port, path] = (await until(() => readFile(join(profile, 'DevToolsActivePort'), 'utf8'), 'Chrome did not start.')).trim().split(/\r?\n/);
    const endpoint = 'http://127.0.0.1:' + port;
    browser = await connect('ws://127.0.0.1:' + port + path);
    const tabs = await (await fetch(endpoint + '/json/list')).json();
    page = await connect(tabs.find(({ type }) => type === 'page').webSocketDebuggerUrl);
    const { send } = page;
    const evaluate = async (expression) => {
      const result = await send('Runtime.evaluate', { expression, returnByValue: true, awaitPromise: true });
      if (result.exceptionDetails) throw new Error(result.exceptionDetails.exception?.description ?? result.exceptionDetails.text);
      return result.result.value;
    };
    const element = (selector) => until(() => evaluate('Boolean(document.querySelector(' + JSON.stringify(selector) + '))'), 'Missing ' + selector);
    const navigate = async (path) => {
      await send('Page.navigate', { url: origin + path });
      await until(() => evaluate('location.origin === ' + JSON.stringify(origin) + ' && document.readyState === "complete"'), 'Page did not load.');
    };
    const login = async (username) => {
      const body = JSON.stringify({ username, password: username });
      const status = await evaluate('fetch("/api/session", {method:"POST", headers:{"Content-Type":"application/json"}, body:' + JSON.stringify(body) + '}).then((r) => r.status)');
      assert.equal(status, 200);
    };
    const changeSelect = (selector) => evaluate('(() => { const select = document.querySelector(' + JSON.stringify(selector) + '); select.selectedIndex = 1; select.dispatchEvent(new Event("change", { bubbles: true })); })()');
    const fill = (selector, value) => evaluate('(() => { const input = document.querySelector(' + JSON.stringify(selector) + '); input.value = ' + JSON.stringify(value) + '; input.dispatchEvent(new Event("input", { bubbles: true })); })()');
    const screenshot = async (filename) => {
      const { data } = await send('Page.captureScreenshot', { format: 'png' });
      await writeFile(join(output, filename), Buffer.from(data, 'base64'));
    };
    const viewport = (width, height) => send('Emulation.setDeviceMetricsOverride', { width, height, deviceScaleFactor: 1, mobile: false });
    await send('Runtime.enable');
    await send('Page.enable');
    await send('Network.enable');
    await send('Network.setBlockedURLs', { urls: ['https://tile.openstreetmap.org/*'] });

    await viewport(1360, 960);
    await navigate('/home');
    await login('economicoperator');
    await navigate('/operatore');
    await element('#economic-itinerary option:nth-child(2)');
    await changeSelect('#economic-itinerary');
    await element('#economic-segment option:nth-child(2)');
    await changeSelect('#economic-segment');
    await element('.segment-preview');
    assert.equal(await evaluate('Boolean(document.querySelector(".route-map__marker--proposal"))'), false);
    await fill('#economic-name', 'Visita con degustazione');
    const point = await until(() => evaluate('(() => { const markers = [...document.querySelectorAll(".route-map__marker:not(.route-map__marker--context)")]; if (markers.length !== 2) return null; const [a,b] = markers.map((node) => node.getBoundingClientRect()); return { x: (a.left+b.left+a.width)/2, y: (a.top+b.top+a.height)/2 - 35 }; })()'), 'Segment endpoints did not appear.');
    await send('Input.dispatchMouseEvent', { type: 'mousePressed', ...point, button: 'left', clickCount: 1 });
    await send('Input.dispatchMouseEvent', { type: 'mouseReleased', ...point, button: 'left', clickCount: 1 });
    await element('.route-map__marker--proposal');
    assert.equal(await evaluate('Boolean(document.querySelector(".placement-panel path[stroke-dasharray]"))'), true);
    assert.equal(await evaluate('document.querySelector(".segment-preview .intermediate strong").textContent.trim()'), 'Visita con degustazione');
    const location = await evaluate('Array.from(document.querySelectorAll("#economic-latitude, #economic-longitude"), (field) => field.value)');
    assert(location.every(Boolean));
    await screenshot('operator-desktop.png');
    await fill('#economic-longitude', '181');
    await until(() => evaluate('!document.querySelector(".route-map__marker--proposal")'), 'Invalid point stayed visible.');
    await fill('#economic-longitude', location[1]);
    await element('.route-map__marker--proposal');
    await viewport(390, 844);
    await pause(300);
    assert.equal(await evaluate('(() => { const segment = document.querySelector(".segment-fields").getBoundingClientRect(); const map = document.querySelector(".placement-panel").getBoundingClientRect(); const details = document.querySelector(".experience-fields").getBoundingClientRect(); return segment.bottom < map.top && map.bottom < details.top && document.documentElement.scrollWidth <= innerWidth; })()'), true);
    await evaluate('document.querySelector(".placement-panel").scrollIntoView({block:"start"})');
    await screenshot('operator-mobile.png');

    await viewport(1360, 960);
    let itinerary;
    for (const username of ['editor','editor2']) {
      await login(username);
      itinerary = await evaluate('(async () => { const list = await fetch("/api/itineraries/mine").then((response) => response.json()); for (const {id} of list) { const detail = await fetch("/api/itineraries/" + id).then((response) => response.json()); const proposal = detail.proposals?.find(({status}) => status === "approved"); if (proposal) return {id, name:proposal.stop.name}; } return null; })()');
      if (itinerary) break;
    }
    assert(itinerary, 'No approved proposal was available for visual verification.');
    await navigate('/editor/' + itinerary.id);
    await element('app-proposal-review .remove');
    await evaluate('document.querySelector("app-proposal-review .remove").scrollIntoView({block:"center"})');
    await screenshot('editor-review.png');
    await evaluate('document.querySelector("app-proposal-review .remove").click()');
    await element('.removal-dialog[open]');
    assert((await evaluate('document.querySelector(".removal-dialog").textContent')).includes(itinerary.name));
    await screenshot('editor-confirmation.png');
    await evaluate('document.querySelector(".removal-dialog .secondary").click()');
    assert.equal(await evaluate('Boolean(document.querySelector(".removal-dialog[open]"))'), false);
    assert.equal(await evaluate('Boolean(document.querySelector("app-proposal-review .remove"))'), true);
    assert.deepEqual(page.exceptions, []);
    process.stdout.write(JSON.stringify({ output, desktop: true, mobile: true, clickPlacement: true, invalidPosition: true, removalDialog: true }) + '\n');
  } finally {
    try { if (browser) await browser.send('Browser.close'); }
    catch { /* The browser may close the socket before responding. */ }
    page?.close();
    browser?.close();
    if (chrome.exitCode === null) chrome.kill();
  }
}

main().catch((error) => {
  process.stderr.write(error.stack + '\n');
  process.exitCode = 1;
});
