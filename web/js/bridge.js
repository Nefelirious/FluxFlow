// The one way the page talks to C#: WebView2's message channel (window.chrome.webview), JSON messages both ways.
//   page → C#: {t:'ready'}, {t:'set', name, value}, {t:'do', name, args}
//   C# → page: {t:'init', …}, {t:'state', state}, {t:'toast', text}, {t:'dialog', dialog}

const webview = window.chrome?.webview;
const handlers = new Map();   // message type → functions to call
let known = null;             // the setting and action names C# listed in init

if (!webview) console.error('FluxFlow: window.chrome.webview is missing, so nothing reaches the app.');

webview?.addEventListener('message', (e) => {
  let m = e.data;
  if (typeof m === 'string') {
    try { m = JSON.parse(m); } catch { console.error('FluxFlow: a message from the app that is not JSON', e.data); return; }
  }
  if (!m || typeof m.t !== 'string') { console.error('FluxFlow: a message from the app without a type', m); return; }
  if (m.t === 'init') {
    known = { settings: new Set((m.schema ?? []).map((s) => s.name)), actions: new Set(m.actions ?? []) };
  }
  const fns = handlers.get(m.t);
  if (!fns) { console.error(`FluxFlow: nothing handles "${m.t}" messages`); return; }
  for (const fn of fns) {
    try { fn(m); } catch (err) { console.error(`FluxFlow: showing a "${m.t}" message failed`, err); }
  }
});

/** Call fn(message) for every message of this type from C#. */
export function onMessage(type, fn) {
  if (!handlers.has(type)) handlers.set(type, []);
  handlers.get(type).push(fn);
}

/** Ask C# to change a setting (it checks the value; the next state shows what it kept). */
export function setSetting(name, value) {
  if (known && !known.settings.has(name)) console.error(`FluxFlow: "${name}" is not a setting the app knows`);
  post({ t: 'set', name, value });
}

/** Ask C# to do something, e.g. act('tool.set', { tool: 'walk', on: true }). */
export function act(name, args = {}) {
  if (known && !known.actions.has(name)) console.error(`FluxFlow: "${name}" is not an action the app knows`);
  post({ t: 'do', name, args });
}

/** Tell C# the page is built and listening; it answers with init, then the current state. */
export function ready() {
  post({ t: 'ready' });
}

function post(message) {
  webview?.postMessage(message);
}
