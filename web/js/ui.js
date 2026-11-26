// The controls every page is built from. A bound control shows the app's value from the latest state, sends a change
// with setSetting() or act(), and never overwrites a field that has the focus (the person may be typing in it).
//
// What the page tests (and so every page) rely on:
//   - a control's root element has data-setting="<name>"; every element that sends an action has data-action="<name>"
//   - a card with a tool has id="card-<tool>"; its on/off switch has class "switch" and data-action="tool.set"
//   - stepper: .minus and .plus buttons around an <input> (disabled at the limits); segmented: one <button> per choice;
//     keyField: one <button>; textField: one <input>; status pill: class "pill" plus its kind (ok, warn, off or busy)
import { act, setSetting } from './bridge.js';
import { store } from './store.js';
import { icon } from './icons.js';

const KINDS = ['ok', 'warn', 'off', 'busy'];
const PENDING_MS = 1500;   // a value just picked shows this long when no new state comes (the app said no)
const LISTEN_MS = 6000;    // a key field stops waiting for a key after this long, as in V1.5

let lastId = 0;
const newId = (prefix) => `${prefix}-${++lastId}`;

/** A new element, with an optional class and text. */
export function el(tag, className, text) {
  const e = document.createElement(tag);
  if (className) e.className = className;
  if (text != null) e.textContent = text;
  return e;
}

/** Puts a status kind (ok, warn, off, busy) on an element as a class; an unknown kind becomes `fallback`. */
function setKind(e, kind, fallback = 'off') {
  const k = KINDS.includes(kind) ? kind : fallback;
  if (k && e.classList.contains(k)) return;
  e.classList.remove(...KINDS);
  if (k) e.classList.add(k);
}

/** The schema entry of a setting ({name, kind, min, max, step, maxLength, choices}), once init has come. */
function schemaOf(name) {
  return store.init?.schema?.find((s) => s.name === name) ?? null;
}

const settingOf = (name) => store.state?.settings?.[name];

/**
 * Keeps a control in step with the app. render(value, own) draws a value; own is true for a value the person just
 * picked, which may go into the field they are in. A picked value shows until the next state says what the app did,
 * or for PENDING_MS when no state comes. render can run before bind() returns, so it must not use the result.
 */
function bind(read, render) {
  let picked;
  let waiting = false;
  let timer = 0;
  const fromApp = () => {
    waiting = false;
    clearTimeout(timer);
    render(read(), false);
  };
  store.subscribe(fromApp);
  return {
    /** What the control stands for now: the value just picked while the app answers, else the app's. */
    get value() { return waiting ? picked : read(); },
    pick(value) {
      picked = value;
      waiting = true;
      clearTimeout(timer);
      timer = setTimeout(fromApp, PENDING_MS);
      render(value, true);
    },
  };
}

// --- Page parts ---

/** The title and subtitle at the top of a page. Returns the header, so a page can add a status pill or buttons. */
export function pageHeader(root, title, subtitle) {
  const head = el('header', 'page-head');
  const titles = el('div');
  titles.append(el('h1', null, title), el('p', 'subtitle', subtitle));
  head.append(titles);
  root.append(head);
  return head;
}

/**
 * A card: title (with its hotkey), a short help line, and with a tool its on/off switch and status line.
 * Returns { el, body }; the card's controls go into body.
 */
export function card({ title, hotkey, help, tool } = {}) {
  const root = el('section', 'card');
  const head = el('div', 'card-head');
  const titles = el('div', 'card-titles');
  const h2 = el('h2', null, title);
  if (hotkey) h2.append(' ', el('span', 'chip', hotkey));
  titles.append(h2);
  if (help) titles.append(el('p', 'help', help));
  head.append(titles);
  root.append(head);

  if (tool) {
    root.id = `card-${tool}`;
    const on = switchButton(() => store.state?.tools?.[tool]?.on, (value) => act('tool.set', { tool, on: value }));
    on.dataset.action = 'tool.set';
    on.setAttribute('aria-label', title);
    head.append(on);

    const status = el('p', 'status off');
    const text = el('span');
    status.append(el('span', 'dot'), text);
    root.append(status);
    store.subscribe((state) => {
      const t = state.tools?.[tool];
      const s = t?.status ?? '';
      if (text.textContent !== s) text.textContent = s;
      setKind(status, t?.kind);
    });
  }

  const body = el('div', 'card-body');
  root.append(body);
  return { el: root, body };
}

/** A setting's row: its name (and a hint under it) on the left, the control on the right. */
export function row(label, control, hint) {
  const r = el('div', 'row');
  const text = el('div', 'row-text');
  const field = control.matches('input, select') ? control : control.querySelector('input, select');
  const name = el(field ? 'label' : 'span', 'row-label', label);
  name.id = newId('label');
  const target = field ?? (control.matches('button, [role="group"]') ? control : control.querySelector('button'));
  if (field) {
    field.id ||= newId('field');
    name.htmlFor = field.id;
  } else if (target?.matches('.switch, [role="group"]')) {
    target.setAttribute('aria-labelledby', name.id);
  } else if (target) {
    target.id ||= newId('control');
    target.setAttribute('aria-labelledby', `${name.id} ${target.id}`);   // "Custom key, Key: Q"
  }
  for (const [cls, word] of [['.minus', 'Less'], ['.plus', 'More']]) {
    control.querySelector?.(cls)?.setAttribute('aria-label', `${word}: ${label}`);
  }
  text.append(name);
  if (hint) {
    const h = el('div', 'row-hint', hint);
    h.id = newId('hint');
    text.append(h);
    target?.setAttribute('aria-describedby', h.id);
  }
  r.append(text, control);
  return r;
}

/** A big number with a label over it and a line under it. set(value, sub, kind): no value shows "–"; sub is text or
 *  an element (a link) and is hidden when empty; kind colours it. */
export function stat(label) {
  const root = el('div', 'stat');
  const value = el('div', 'value', '–');
  const sub = el('div', 'sub');
  sub.hidden = true;
  root.append(el('div', 'label', label), value, sub);
  return {
    el: root,
    set(v, s, kind) {
      const text = v == null || v === '' ? '–' : String(v);
      if (value.textContent !== text) value.textContent = text;
      value.classList.toggle('empty', text === '–');
      value.classList.toggle('long', text.length > 8);
      if (s instanceof Node) {
        if (sub.firstChild !== s || sub.childNodes.length !== 1) sub.replaceChildren(s);
      } else {
        const t = s == null ? '' : String(s);
        if (sub.textContent !== t || sub.firstElementChild) sub.textContent = t;
      }
      sub.hidden = s == null || s === '';
      setKind(sub, kind, null);
    },
  };
}

/** A rounded status badge. set(text, kind): kind (ok, warn, off, busy) picks the colour. */
export function statusPill() {
  const root = el('div', 'pill off');
  const text = el('span', 'pill-text');
  root.append(el('span', 'dot'), text);
  return {
    el: root,
    set(t, kind) {
      const s = t == null ? '' : String(t);
      if (text.textContent !== s) text.textContent = s;
      setKind(root, kind);
    },
  };
}

// --- Controls bound to a setting ---

/** The switch button behind toggle() and a card's on/off. */
function switchButton(read, send) {
  const b = el('button', 'switch');
  b.type = 'button';
  b.setAttribute('role', 'switch');
  b.setAttribute('aria-checked', 'false');
  b.append(el('span', 'knob'));
  const view = bind(read, (on) => {
    const v = String(on === true);
    if (b.getAttribute('aria-checked') !== v) b.setAttribute('aria-checked', v);
  });
  b.addEventListener('click', () => {
    const on = view.value !== true;
    view.pick(on);
    send(on);
  });
  return b;
}

/** An on/off switch for a true/false setting. */
export function toggle(setting) {
  const b = switchButton(() => settingOf(setting), (on) => setSetting(setting, on));
  b.dataset.setting = setting;
  return b;
}

/**
 * A whole-number setting: − and + buttons around a field, the unit after the number. Limits and step come from the
 * schema. Typing is sent on Enter or when leaving the field, fitted to the limits and step first (the app checks again).
 */
export function stepper(setting, { suffix = '' } = {}) {
  const root = el('div', 'stepper');
  root.dataset.setting = setting;
  const minus = stepButton('minus', 'Less');
  const input = el('input');
  input.type = 'text';   // not 'number': a number field changes on the mouse wheel (a V1.5 bug), and scrolling must scroll
  input.inputMode = 'numeric';
  input.autocomplete = 'off';
  input.spellcheck = false;
  const plus = stepButton('plus', 'More');
  root.append(minus, input);
  if (suffix.trim()) root.append(el('span', 'suffix', suffix.trim()));
  root.append(plus);

  let typed = false;   // typed into, and not sent yet
  let sized = false;

  const limits = () => {
    const s = schemaOf(setting);
    return { min: s?.min ?? -Infinity, max: s?.max ?? Infinity, step: s?.step > 0 ? s.step : 1 };
  };
  const fit = (v) => {
    const { min, max, step } = limits();
    const base = Number.isFinite(min) ? min : 0;
    return Math.min(max, Math.max(min, base + Math.round((v - base) / step) * step));
  };

  function render(v, own) {
    if (!sized) sized = sizeField(input, schemaOf(setting));
    if (own || !typed || document.activeElement !== input) {   // only a field being typed in is protected
      const text = v == null ? '' : String(v);
      if (input.value !== text) input.value = text;
    }
    const { min, max } = limits();
    minus.disabled = !(v > min);
    plus.disabled = !(v < max);
  }
  const view = bind(() => settingOf(setting), render);

  function send(v) {
    if (v === view.value) { render(v, true); return; }   // nothing new; tidies the field ("08" shows as 8)
    view.pick(v);
    setSetting(setting, v);
  }
  function commit() {
    if (!typed) return;
    typed = false;
    const n = typedNumber(input.value);
    if (n == null) render(view.value, true);   // not a number: the value comes back
    else send(fit(n));
  }
  function step(direction) {
    const v = view.value;
    if (typeof v === 'number') send(fit(v + direction * limits().step));
  }

  minus.addEventListener('click', () => step(-1));
  plus.addEventListener('click', () => step(1));
  input.addEventListener('input', () => { typed = true; });
  input.addEventListener('keydown', (e) => {
    if (e.key === 'Enter') commit();
    else if (e.key === 'Escape' && typed) { typed = false; render(view.value, true); }
  });
  input.addEventListener('blur', () => { commit(); render(view.value, true); });
  return root;
}

function stepButton(name, label) {
  const b = el('button', name);
  b.type = 'button';
  b.setAttribute('aria-label', label);
  b.append(icon(name));
  return b;
}

/** The number typed in a field, or null when it isn't one ("", "abc", "1,5"). */
function typedNumber(text) {
  const t = String(text).trim();
  return /^-?\d+(\.\d+)?$/.test(t) ? Number(t) : null;
}

/** Makes a number field as wide as the longest value its setting allows. False while the schema isn't known. */
function sizeField(input, def) {
  if (!def) return false;
  const digits = Math.max(String(def.min).length, String(def.max).length);
  input.style.width = `${digits + 1}ch`;
  return true;
}

/** One button per choice (from the schema); the setting's value is the index of the chosen one. */
export function segmented(setting) {
  const root = el('div', 'segmented');
  root.dataset.setting = setting;
  root.setAttribute('role', 'group');
  const view = bind(() => settingOf(setting), (v) => {
    if (!root.firstChild) addChoices();
    [...root.children].forEach((b, i) => {
      const on = String(i === v);
      if (b.getAttribute('aria-pressed') !== on) b.setAttribute('aria-pressed', on);
    });
  });
  function addChoices() {
    (schemaOf(setting)?.choices ?? []).forEach((label, i) => {
      const b = el('button', null, label);
      b.type = 'button';
      b.addEventListener('click', () => {
        if (view.value === i) return;
        view.pick(i);
        setSetting(setting, i);
      });
      root.append(b);
    });
  }
  return root;
}

/** A text setting, sent on Enter or when leaving the field. secret: the text shows as dots. */
export function textField(setting, { placeholder = '', secret = false } = {}) {
  const root = el('div', 'textfield');
  root.dataset.setting = setting;
  const input = el('input');
  input.type = secret ? 'password' : 'text';
  input.placeholder = placeholder;
  input.autocomplete = 'off';
  input.spellcheck = false;
  root.append(input);

  let typed = false;
  function render(v, own) {
    const max = schemaOf(setting)?.maxLength;
    if (max > 0 && input.maxLength !== max) input.maxLength = max;
    if (own || !typed || document.activeElement !== input) {   // only a field being typed in is protected
      const text = v == null ? '' : String(v);
      if (input.value !== text) input.value = text;
    }
  }
  const view = bind(() => settingOf(setting), render);

  function commit() {
    if (!typed) return;
    typed = false;
    if (input.value === view.value) return;
    view.pick(input.value);
    setSetting(setting, input.value);
  }
  input.addEventListener('input', () => { typed = true; });
  input.addEventListener('keydown', (e) => {
    if (e.key === 'Enter') commit();
    else if (e.key === 'Escape' && typed) { typed = false; render(view.value, true); }
  });
  input.addEventListener('blur', () => { commit(); render(view.value, true); });
  return root;
}

/** A key setting: a button showing "Key: Q". Click it and press a key to change it; Escape cancels. */
export function keyField(setting) {
  const root = el('div', 'keyfield');
  root.dataset.setting = setting;
  const b = el('button', 'btn secondary', 'Key: –');
  b.type = 'button';
  root.append(b);

  let listening = false;
  let giveUp = 0;
  function render(label) {
    if (listening) return;
    const text = `Key: ${label ?? '–'}`;
    if (b.textContent !== text) b.textContent = text;
  }
  const view = bind(() => settingOf(setting), render);

  function stop() {
    listening = false;
    clearTimeout(giveUp);
    b.classList.remove('listening');
  }
  b.addEventListener('click', () => {
    listening = true;
    b.classList.add('listening');
    b.textContent = 'Press a key (Escape cancels)';
    b.focus();
    clearTimeout(giveUp);
    giveUp = setTimeout(() => { stop(); render(view.value); }, LISTEN_MS);
  });
  b.addEventListener('keydown', (e) => {
    if (!listening) {
      if (e.repeat && (e.key === 'Enter' || e.key === ' ')) e.preventDefault();   // a held key doesn't start it again
      return;
    }
    if (e.key === 'Tab') return;   // Tab is not a key to pick: focus moves on as usual, and the blur cancels
    e.preventDefault();   // Enter and Space are keys like any other here
    if (e.repeat || !e.code) return;
    stop();
    if (e.code === 'Escape') { render(view.value); return; }
    view.pick(keyLabel(e));
    setSetting(setting, e.code);
  });
  b.addEventListener('blur', () => {
    if (!listening) return;
    stop();
    render(view.value);
  });
  return root;
}

/** The label the app shows for a key, for the moment until the next state brings the real one. */
function keyLabel(e) {
  const c = e.code;
  if (/^Key[A-Z]$/.test(c)) return c.slice(3);
  if (/^Digit\d$/.test(c)) return c.slice(5);
  if (/^Numpad\d$/.test(c)) return `Num ${c.slice(6)}`;
  if (/^F\d+$/.test(c) || c === 'Space') return c;
  return e.key.length === 1 ? e.key.toUpperCase() : e.key;
}

// --- Buttons and lists ---

/** A button that asks the app to do something: act(action, args). kind: primary, secondary, ghost or danger. */
export function button(label, action, { kind = 'secondary', args = {} } = {}) {
  const b = el('button', `btn ${kind}`, label);
  b.type = 'button';
  b.dataset.action = action;
  b.addEventListener('click', () => act(action, args));
  return b;
}

/**
 * A native drop-down in the app's style. set(labels, index) shows the choices and the chosen one; onPick(index) runs
 * when the person picks one. While it has the focus it is left alone, and it catches up when the focus leaves.
 */
export function select(options, onPick) {
  const root = el('div', 'select');
  const s = el('select');
  root.append(s, icon('chevron'));
  let want = { labels: options ?? [], index: -1 };
  function render() {
    const labels = want.labels.map(String);
    if (s.options.length !== labels.length || labels.some((l, i) => s.options[i].text !== l)) {
      s.replaceChildren(...labels.map((l) => el('option', null, l)));
    }
    if (s.selectedIndex !== want.index) s.selectedIndex = want.index;
  }
  // A pick with the mouse is sent at once. Arrowing through the choices only moves the selection: it is sent on Enter
  // or when the focus leaves, so the app doesn't act on every choice passed on the way.
  let arrowing = false;
  const commit = () => {
    if (!arrowing) return;
    arrowing = false;
    if (s.selectedIndex !== want.index) onPick(s.selectedIndex);
  };
  s.addEventListener('keydown', (e) => {
    if (['ArrowUp', 'ArrowDown', 'ArrowLeft', 'ArrowRight', 'Home', 'End', 'PageUp', 'PageDown'].includes(e.key)) {
      arrowing = true;
    } else if (e.key === 'Enter') commit();
  });
  s.addEventListener('change', () => {
    if (arrowing) return;
    onPick(s.selectedIndex);
  });
  s.addEventListener('blur', () => { commit(); arrowing = false; render(); });
  render();
  return {
    el: root,
    set(labels, index) {
      want = { labels: labels ?? [], index: index ?? -1 };
      if (document.activeElement !== s) render();
    },
  };
}
