// Route page: saved routes, scanning markers, and the map where you click the markers in the order to walk.
import { act } from '../bridge.js';
import { store } from '../store.js';
import { compact } from '../format.js';
import { button, card, el, pageHeader, textField } from '../ui.js';

// The svg is drawn in real pixels (its viewBox is the size it is shown at), so pins, lines and numbers keep their size
// at every window width; only the positions are fitted to the box. The box's height is fixed in the css.
const SVG = 'http://www.w3.org/2000/svg';
const PAD = 26;         // space kept free around the outermost marker, as in V1.5
const PIN_R = 11;       // a 22 px circle
const RING_R = 8;
const EMPTY = 'No markers yet. In the game, stand where your map markers show on the minimap, then press Scan markers.';

const svg = (tag, attrs = {}) => {
  const e = document.createElementNS(SVG, tag);
  for (const [k, v] of Object.entries(attrs)) e.setAttribute(k, v);
  return e;
};

export function build(root) {
  pageHeader(root, 'Route', 'Your map markers are the stops Auto-walk follows.');
  const { el: c, body } = card({
    title: 'Route',
    help: 'Your map markers are the stops. In the game, stand where markers show on the minimap and press F10. Walk a bit so some ' +
      'of the same markers stay on the minimap and scan again to add more. Then click the dots below in the order to walk.',
  });

  const slots = savedRoutes();
  const stats = el('p', 'route-stats');
  const reset = button("Reset this route's XP/h", 'route.resetStats', { kind: 'ghost' });
  const statsRow = el('div', 'route-statsrow');
  statsRow.append(stats, reset);

  const scan = button('Scan markers (F10)', 'route.scan', { kind: 'primary' });
  scan.id = 'scan';
  const info = el('p', 'route-info');
  const buttons = el('div', 'route-buttons');
  buttons.append(
    scan,
    button('Order by distance', 'route.order'),
    button('Clear order', 'route.clearOrder'),
    button('Clear markers', 'route.clearMarkers', { kind: 'danger' }),
    info,
  );

  const map = routeMap();
  // Saved routes and the name share one line, so the whole map fits in a 700 px high window.
  slots.el.setAttribute('aria-label', 'Saved routes');
  const name = textField('route.name');
  name.querySelector('input').setAttribute('aria-label', 'Name of this route');
  const top = el('div', 'route-top');
  const slotsBox = el('div', 'route-field');
  slotsBox.append(el('span', 'route-cap', 'Saved routes'), slots.el);
  const nameBox = el('div', 'route-field grow');
  nameBox.append(el('span', 'route-cap', 'Name'), name);
  top.append(slotsBox, nameBox);
  body.append(
    top,
    statsRow,
    buttons,
    map.el,
  );
  root.append(c);

  store.subscribe((state) => {
    const r = state.route ?? { slots: [], pins: [], order: [] };
    slots.set(r.slots, r.active);
    setText(stats, 'XP per hour: ' + r.slots.map((s) => (s.perHour > 0
      ? `${s.name} ${compact(s.perHour)} (${(s.hours ?? 0).toFixed(1)} h)`
      : `${s.name} not measured yet`)).join(' · '));
    setText(info, r.pins.length === 0 ? 'No markers yet.' : `${r.order.length} of ${r.pins.length} markers in the route`);
    if (scan.disabled !== !!r.scanning) scan.disabled = !!r.scanning;
    map.set(r);
  });
}

function setText(e, text) {
  if (e.textContent !== text) e.textContent = text;
}

// --- The saved routes: one button per slot, the active one pressed ---
function savedRoutes() {
  const root = el('div', 'segmented');
  root.id = 'route-slots';
  root.setAttribute('role', 'group');
  let names = '';
  return {
    el: root,
    set(slots, active) {
      const key = JSON.stringify(slots.map((s) => s.name));
      if (key !== names) {   // the buttons are only rebuilt when a name changed, so a focused one stays focused
        names = key;
        root.replaceChildren(...slots.map((s, i) => {
          const b = el('button', null, s.name);
          b.type = 'button';
          b.addEventListener('click', () => { if (store.state?.route?.active !== i) act('route.slot', { index: i }); });
          return b;
        }));
      }
      [...root.children].forEach((b, i) => {
        const on = String(i === active);
        if (b.getAttribute('aria-pressed') !== on) b.setAttribute('aria-pressed', on);
      });
    },
  };
}

// --- The map: the markers as seen on the minimap, scaled to fit (as V1.5's RouteMapPanel.Fit) ---
function routeMap() {
  const root = el('div', 'route-map');
  root.id = 'route-map';
  const empty = el('p', 'route-empty', EMPTY);
  const canvas = svg('svg', { class: 'route-svg', role: 'group', 'aria-label': 'Route map' });
  const lines = svg('g');
  const ring = svg('circle', { class: 'scan', r: RING_R, visibility: 'hidden' });   // shown once the map is drawn
  const pinsLayer = svg('g');
  canvas.append(lines, ring, pinsLayer);
  root.append(empty, canvas);

  let W = 0;
  let H = 0;
  let last = null;
  let layout = '';   // where the markers and the scan point are; the pin elements are only rebuilt when this changes
  let pins = [];

  function fit(points) {
    const xs = points.map((p) => p.x);
    const ys = points.map((p) => p.y);
    const x0 = Math.min(...xs), x1 = Math.max(...xs), y0 = Math.min(...ys), y1 = Math.max(...ys);
    const bw = Math.max(40, x1 - x0), bh = Math.max(40, y1 - y0);
    const scale = Math.min(3, Math.max(0.05, Math.min((W - 2 * PAD) / bw, (H - 2 * PAD) / bh)));
    return {
      scale,
      ox: (W - bw * scale) / 2 - x0 * scale + (bw - (x1 - x0)) * scale / 2,
      oy: (H - bh * scale) / 2 - y0 * scale + (bh - (y1 - y0)) * scale / 2,
    };
  }

  function makePin(i) {
    const g = svg('g', { class: 'pin', 'data-pin': i, 'data-action': 'route.toggleStop', role: 'button', tabindex: '0', 'aria-label': `Marker ${i + 1}` });
    g.append(svg('circle', { r: PIN_R }), svg('text', { 'text-anchor': 'middle', 'dominant-baseline': 'central' }));
    const toggle = () => act('route.toggleStop', { pin: i });
    g.addEventListener('click', toggle);
    g.addEventListener('keydown', (e) => {
      if (e.key !== 'Enter' && e.key !== ' ') return;
      e.preventDefault();
      if (!e.repeat) toggle();
    });
    return g;
  }

  // Measures the box (without its border, which the svg doesn't cover): the viewBox follows it. True when it changed.
  function measure() {
    const w = root.clientWidth, h = root.clientHeight;
    if (w === W && h === H) return false;
    W = w;
    H = h;
    canvas.setAttribute('viewBox', `0 0 ${W} ${H}`);
    return true;
  }
  // The map is drawn again when the box changes size, and the first time it is shown (while its page is hidden it has none).
  new ResizeObserver(() => { if (measure() && last) api.set(last); }).observe(root);

  const api = {
    el: root,
    set(r) {
      last = r;
      const has = r.pins.length > 0;
      empty.hidden = has;
      canvas.hidden = !has;
      if (!has) { layout = ''; pins = []; pinsLayer.replaceChildren(); lines.replaceChildren(); ring.setAttribute('visibility', 'hidden'); return; }

      measure();   // drawn at once when the box already has a size; else the observer draws it when it gets one
      if (!W || !H) return;
      const now = JSON.stringify([r.pins, r.scan, W, H]);
      const f = fit(r.scan ? [...r.pins, r.scan] : r.pins);
      const at = (p) => [p.x * f.scale + f.ox, p.y * f.scale + f.oy];
      if (now !== layout) {
        layout = now;
        pins = r.pins.map((p, i) => {
          const g = makePin(i);
          const [x, y] = at(p);
          g.setAttribute('transform', `translate(${x.toFixed(1)} ${y.toFixed(1)})`);
          return g;
        });
        pinsLayer.replaceChildren(...pins);
        if (r.scan) {
          const [x, y] = at(r.scan);
          ring.setAttribute('cx', x.toFixed(1));
          ring.setAttribute('cy', y.toFixed(1));
        }
        ring.setAttribute('visibility', r.scan ? 'visible' : 'hidden');
      }

      // the walking order: lines between the stops, and a dashed one from the last back to the first
      const route = r.order.filter((i) => r.pins[i]).map((i) => at(r.pins[i]));
      const parts = [];
      for (let i = 1; i < route.length; i++) {
        parts.push(svg('line', { class: 'leg', x1: route[i - 1][0], y1: route[i - 1][1], x2: route[i][0], y2: route[i][1] }));
      }
      if (route.length > 1) {
        parts.push(svg('line', { class: 'leg back', x1: route.at(-1)[0], y1: route.at(-1)[1], x2: route[0][0], y2: route[0][1] }));
      }
      lines.replaceChildren(...parts);

      pins.forEach((g, i) => {
        const stop = r.order.indexOf(i);
        g.classList.toggle('on', stop >= 0);
        const label = stop >= 0 ? String(stop + 1) : '';
        const text = g.querySelector('text');
        if (text.textContent !== label) text.textContent = label;
      });
    },
  };
  return api;
}
