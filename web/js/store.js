// What C# last told the page: store.init (setting schema, action and tool names, version) and store.state (everything
// the page shows, about 4 times a second). Pages subscribe and redraw from the state.
import { onMessage } from './bridge.js';

const listeners = new Set();

export const store = {
  init: null,
  state: null,

  /** Call fn(state) on every new state, and right away if one has arrived. Returns a function that stops it. */
  subscribe(fn) {
    listeners.add(fn);
    if (store.state) call(fn, store.state);
    return () => listeners.delete(fn);
  },
};

function call(fn, state) {
  try { fn(state); } catch (err) { console.error('FluxFlow: showing the new state failed', err); }
}

onMessage('init', (m) => { store.init = m; });
onMessage('state', (m) => {
  store.state = m.state;
  for (const fn of [...listeners]) call(fn, m.state);
});
