// Stay online page: Anti-AFK, Auto-rejoin and keeping the PC awake.
import { store } from '../store.js';
import { button, card, el, keyField, pageHeader, row, segmented, statusPill, stepper, toggle } from '../ui.js';

export function build(root) {
  const head = pageHeader(root, 'Stay online', "Keeps you in the game while you're away.");
  const pill = statusPill();
  head.append(pill.el);
  store.subscribe((state) => {
    const on = ['afk', 'rejoin'].map((k) => state.tools?.[k]).filter((t) => t?.on);
    const warn = on.find((t) => t.kind === 'warn') ?? on[0];
    if (warn) pill.set(warn.status, warn.kind);
    else pill.set('Off', 'off');
  });

  const cards = el('div', 'cards');
  cards.append(afkCard(), rejoinCard());
  root.append(cards, awakeCard());
}

function afkCard() {
  const { el: c, body } = card({
    title: 'Anti-AFK',
    tool: 'afk',
    help: 'Roblox kicks idle windows after about 20 minutes. This briefly focuses each window and presses a key.',
  });
  const key = row('Key', keyField('afk.key'));
  key.hidden = true;   // only for Custom key; the first state shows it
  store.subscribe((state) => {
    const hidden = state.settings?.['afk.action'] !== 2;
    if (key.hidden !== hidden) key.hidden = hidden;
  });
  body.append(
    row('Press every', stepper('afk.minutes', { suffix: ' min' })),
    row('Action', segmented('afk.action')),
    key,
    row('Try it', button('Test now', 'afk.test')),
  );
  return c;
}

function rejoinCard() {
  const { el: c, body } = card({
    title: 'Auto-rejoin',
    tool: 'rejoin',
    help: 'If a Roblox window crashes, or is stuck on "Disconnected", the account joins the same server again by itself.',
  });
  body.append(el('p', 'note', "Works for windows started from FluxFlow's Accounts page. It notices a disconnect from " +
    "Roblox's own log files and waits 40 seconds first, because a teleport looks the same for a moment. Windows you " +
    'close in FluxFlow, or games you leave with Leave, are not rejoined. At most 6 times an hour per account. You get a ' +
    'Discord message each time (if a webhook is set). After a rejoin you may have to turn Shift-Lock on again.'));
  return c;
}

function awakeCard() {
  const { el: c, body } = card({ title: 'Keep the PC awake' });
  body.append(
    row('Keep the PC and screen awake while a tool is on', toggle('app.keepAwake')),
    el('p', 'note', 'A sleeping PC or a dark screen stops every tool. This asks Windows to stay awake only while ' +
      'Anti-AFK, Auto-fish, Auto-attack, Auto-walk or Auto-rejoin is on; your power settings are not changed.'),
  );
  return c;
}
