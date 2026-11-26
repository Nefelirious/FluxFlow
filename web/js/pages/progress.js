// Progress page: the XP counter, the stuck alert and the progress report.
import { act } from '../bridge.js';
import { store } from '../store.js';
import { clock, duration } from '../format.js';
import { button, card, el, pageHeader, row, stepper, textField, toggle } from '../ui.js';

const number = (n) => Number(n ?? 0).toLocaleString('en-US');
const DOT = ' · ';

export function build(root) {
  pageHeader(root, 'Progress', 'Count your XP and get warned when something stops working.');
  root.append(xpCard(), stuckCard(), reportCard());
}

// --- XP counter: the same lines V1.5 showed ---
function xpCard() {
  const { el: c, body } = card({
    title: 'XP counter',
    tool: 'xp',
    help: 'Counts the XP you gain by reading the EXP line on your screen. It only works while the game is in front.',
  });
  const total = el('div', 'xp-total', '+0 XP');
  const details = el('div', 'xp-details');
  const reset = button('Reset', 'xp.reset');
  const line = el('div', 'xp-row');
  line.append(total, details, reset);
  body.append(line);

  store.subscribe((state) => {
    const xp = state.xp ?? {};
    const counter = state.tools?.xp ?? {};
    set(total, `+${number(xp.gained)} XP`);
    if (!counter.on) { setLines(details, ['Switched off.']); return; }
    if (!xp.hasReading) { setLines(details, [counter.status ?? '']); return; }

    const rate = xp.recentPerHour > 0 ? `${number(xp.recentPerHour)} XP/h now (last 10 min)` : 'XP/h shows after 1 minute';
    const average = xp.perHour > 0 ? `${number(xp.perHour)} XP/h average` : '';
    const levels = xp.levelUps === 1 ? '1 level-up' : `${xp.levelUps ?? 0} level-ups`;
    const next = xp.nextLevelSeconds == null ? 'next level: no recent XP' : `next level in ${duration(xp.nextLevelSeconds)}`;
    setLines(details, [
      [clock(xp.elapsedSeconds), rate, average, levels].filter(Boolean).join(DOT),
      [`EXP ${number(xp.current)} / ${number(xp.max)}`, next, counter.status].filter(Boolean).join(DOT),
    ]);
  });
  return c;
}

function set(node, text) {
  if (node.textContent !== text) node.textContent = text;
}

function setLines(node, lines) {
  if (node.children.length === lines.length && lines.every((l, i) => node.children[i].textContent === l)) return;
  node.replaceChildren(...lines.map((l) => el('div', null, l)));
}

// --- Stuck alert and the Discord webhook ---
function stuckCard() {
  const { el: c, body } = card({
    title: 'Stuck alert',
    tool: 'stuck',
    help: "Warns you when Auto-fish or Auto-attack has stopped doing anything, so you don't come back to a wasted night.",
  });
  const ping = textField('alerts.pingId', { placeholder: 'Discord user ID' });
  ping.querySelector('input').inputMode = 'numeric';   // digits only; the app refuses anything else

  body.append(
    row('Alert after', stepper('alerts.stuckMinutes', { suffix: ' min' })),
    row('Also when no XP comes in', toggle('alerts.noXp'), 'while Auto-attack or Auto-walk is on (needs the XP counter)'),
    row('No XP for', stepper('alerts.noXpMinutes', { suffix: ' min' })),
    row('Beep on this PC', toggle('alerts.beep')),
    row('Discord webhook', webhook(), 'Saved encrypted; it is never shown again.'),
    row('Discord user ID to ping (optional)', ping),
    row('Try it', button('Send test alert', 'alerts.test')),
    el('p', 'note', 'Phone alerts: in Discord open Server Settings > Integrations > Webhooks > New Webhook, copy its ' +
      'address and paste it above. To be pinged as well, turn on Developer Mode (Settings > Advanced), right-click your ' +
      'name and choose Copy User ID. The webhook is saved encrypted. Alerts name the Roblox account when you opened that ' +
      'window from FluxFlow. You get one alert, then up to 3 reminders 15 minutes apart.'),
  );
  return c;
}

/** The webhook address is write-only: the page never gets it, so the field starts empty and is emptied after a save. */
function webhook() {
  const root = el('div', 'webhook');
  root.id = 'webhook';
  const state = el('span', 'webhook-state', 'Not set');
  const input = el('input');
  input.type = 'password';
  input.placeholder = 'Discord webhook address';
  input.autocomplete = 'off';
  input.spellcheck = false;
  const save = sender('Save', 'secondary');
  const remove = sender('Remove', 'ghost');

  // Both send {url}: a new address, or an empty one to remove it.
  const doSave = () => {
    const url = input.value.trim();
    if (!url) return;
    act('alerts.webhook', { url });
    input.value = '';
  };
  save.addEventListener('click', doSave);
  input.addEventListener('keydown', (e) => { if (e.key === 'Enter') doSave(); });
  remove.addEventListener('click', () => { input.value = ''; act('alerts.webhook', { url: '' }); });

  root.append(state, input, save, remove);
  store.subscribe((s) => {
    const saved = s.webhookSaved === true;
    set(state, saved ? 'Saved' : 'Not set');
    state.classList.toggle('saved', saved);
    remove.disabled = !saved;
  });
  return root;
}

function sender(label, kind) {
  const b = el('button', `btn ${kind}`, label);
  b.type = 'button';
  b.dataset.action = 'alerts.webhook';
  return b;
}

// --- Progress report ---
function reportCard() {
  const { el: c, body } = card({
    title: 'Progress report',
    tool: 'report',
    help: 'Sends a short Discord message with your XP, XP per hour and what is running, so you can check from your phone.',
  });
  body.append(
    row('Every', stepper('report.minutes', { suffix: ' min' })),
    row('Add a picture of the game', toggle('alerts.shot')),
    row('Try it', button('Send a report now', 'report.now')),
    el('p', 'note', "Uses the Discord webhook from the stuck alert above. Reports don't beep or ping you; alerts still " +
      'do. The picture shows only the Roblox window (it is also added to stuck alerts when switched on).'),
  );
  return c;
}
