// Accounts page: the account list and the launch card.
import { act } from '../bridge.js';
import { store } from '../store.js';
import { presence } from '../format.js';
import { button, card, el, pageHeader, stepper, textField } from '../ui.js';
import { icon } from '../icons.js';

const EMPTY = 'No accounts yet. Click "Add account" and sign in to Roblox.';
const CHECKS = {
  checking: { text: 'Checking…', cls: '' },
  ok: { text: 'Logged in', cls: 'good' },
  expired: { text: 'Login expired', cls: 'bad' },
  error: { text: 'Error', cls: 'bad' },
};

export function build(root) {
  const head = pageHeader(root, 'Accounts', 'Tick the accounts you want to launch.');
  const check = button('Check logins', 'accounts.check');
  const add = button('Add account', 'accounts.add', { kind: 'primary' });
  const buttons = el('div', 'head-buttons');
  buttons.append(check, add);
  head.append(buttons);

  const list = accountList();
  const { el: listCard, body: listBody } = card({ title: 'Your accounts' });
  listBody.append(list.el);
  const launch = launchCard();
  root.append(listCard, launch.el);

  store.subscribe((state) => {
    const accounts = state.accounts ?? [];
    const l = state.launch ?? {};
    if (check.disabled !== !!l.checking) check.disabled = !!l.checking;
    list.set(accounts);
    launch.set(accounts.filter((a) => a.selected).length, !!l.busy);
  });
}

function setText(e, text) {
  if (e.textContent !== text) e.textContent = text;
}

function setClass(e, cls) {
  if (e.className !== cls) e.className = cls;
}

// --- The list: one row per account, kept and updated in place so a focused checkbox stays focused ---
function accountList() {
  const root = el('ul', 'accounts');
  root.id = 'accounts';
  const empty = el('p', 'accounts-empty', EMPTY);
  const wrap = el('div', 'accounts-wrap');
  wrap.append(root, empty);
  let ids = '';
  let rows = new Map();

  function makeRow(a) {
    const li = el('li', 'account');
    const box = el('input');
    box.type = 'checkbox';
    box.dataset.action = 'accounts.select';
    box.addEventListener('click', () => act('accounts.select', { userId: a.userId, on: box.checked }));
    const avatar = el('span', 'avatar');
    const letter = el('span', 'letter');
    const dot = el('span', 'presence');
    avatar.append(letter, dot);
    const text = el('div', 'account-text');
    const name = el('div', 'account-name');
    const sub = el('div', 'account-sub');
    text.append(name, sub);
    const chip = el('span', 'check');
    const remove = el('button', 'remove');
    remove.type = 'button';
    remove.dataset.action = 'accounts.remove';
    remove.append(icon('close'));
    remove.addEventListener('click', () => act('accounts.remove', { userId: a.userId }));
    li.append(box, avatar, text, chip, remove);
    return { li, box, letter, dot, name, sub, chip, remove };
  }

  return {
    el: wrap,
    set(accounts) {
      empty.hidden = accounts.length > 0;
      const key = accounts.map((a) => a.userId).join(',');
      if (key !== ids) {
        ids = key;
        const old = rows;
        rows = new Map(accounts.map((a) => [a.userId, old.get(a.userId) ?? makeRow(a)]));
        root.replaceChildren(...accounts.map((a) => rows.get(a.userId).li));
      }
      for (const a of accounts) {
        const r = rows.get(a.userId);
        const shown = a.displayName || a.username;
        const p = presence(a.presence);
        const c = CHECKS[a.check];
        if (r.box.checked !== !!a.selected) r.box.checked = !!a.selected;
        r.box.setAttribute('aria-label', `Launch ${a.username}`);
        setText(r.letter, (a.username ?? '?').charAt(0).toUpperCase());
        setClass(r.dot, `presence ${p.cls}`);
        if (r.dot.title !== p.label) r.dot.title = p.label;
        setText(r.name, shown);
        r.name.title = shown;
        setText(r.sub, `@${a.username}${p.label ? ` · ${p.label}` : ''}`);
        r.chip.hidden = !c;
        if (c) {
          setText(r.chip, c.text);
          setClass(r.chip, `check ${c.cls}`.trim());
        }
        r.remove.setAttribute('aria-label', `Remove ${a.username}`);
      }
    },
  };
}

// --- Where to go and how: the launch card ---
function launchCard() {
  const { el: c, body } = card({ title: 'Launch' });
  const field = (setting, label) => {
    const f = textField(setting, { placeholder: label });
    f.querySelector('input').setAttribute('aria-label', label);
    return f;
  };
  const fields = el('div', 'launch-fields');
  fields.append(
    field('launch.place', 'Place ID or roblox.com/games/... link'),
    field('launch.private', 'Private server link (optional)'),
    field('launch.job', 'Public server (job) ID (optional)'),
  );
  const delay = el('div', 'launch-delay');
  const label = el('label', 'route-cap', 'Delay between launches');
  const step = stepper('launch.delay', { suffix: ' s' });
  const input = step.querySelector('input');
  input.id = 'launch-delay';
  label.htmlFor = input.id;
  delay.append(label, step);
  fields.append(delay);

  const go = el('button', 'btn primary', 'Launch');
  go.type = 'button';
  go.id = 'launch';
  go.dataset.action = 'launch.start';
  go.addEventListener('click', () => act('launch.start'));
  const cancel = button('Cancel', 'launch.cancel');
  cancel.id = 'launch-cancel';
  cancel.hidden = true;
  const buttons = el('div', 'launch-buttons');
  buttons.append(cancel, go);
  body.append(fields, buttons);

  return {
    el: c,
    set(count, busy) {
      setText(go, count === 0 ? 'Launch' : count === 1 ? 'Launch 1 account' : `Launch ${count} accounts`);
      if (go.disabled !== busy) go.disabled = busy;
      cancel.hidden = !busy;
    },
  };
}
