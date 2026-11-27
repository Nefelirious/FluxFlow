// Settings page: theme, tray, protect shared login, updates and files.
import { store } from '../store.js';
import { button, card, el, pageHeader, row, segmented, toggle } from '../ui.js';

const label = () => store.init?.label ?? '';
const REPO = 'https://github.com/Nefelirious/FluxFlow';

export function build(root) {
  pageHeader(root, 'Settings', 'Options and where your files are kept.');

  const look = card({ title: 'Appearance' });
  look.body.append(row('Theme', segmented('app.theme')));

  const away = card({ title: "While you're away" });
  away.body.append(row('Minimizing FluxFlow hides it to the tray (next to the clock)', toggle('app.tray')));

  const protect = card({
    title: 'Protect shared login (experimental)',
    tool: 'protect',
    help: 'All Roblox windows share two login files, which can cause teleport error 773. This locks them while FluxFlow ' +
      'is open. Turn it on before you start Roblox.',
  });

  root.append(look.el, away.el, protect.el, updatesCard(), filesCard(), about());
}

function updatesCard() {
  const { el: c, body } = card({
    title: 'Updates',
  });
  c.id = 'updates';
  const help = el('p', 'help');
  c.querySelector('.card-titles').append(help);
  store.subscribe(() => {
    const t = `You have FluxFlow ${label()}. When a new version is on GitHub, FluxFlow tells you and only updates if ` +
      'you say yes. Every download is checked against its checksum first.';
    if (help.textContent !== t) help.textContent = t;
  });

  const check = button('Check now', 'update.check');
  const install = button('Update now', 'update.install', { kind: 'primary' });
  const news = el('a', null, "What's new");
  news.target = '_blank';
  news.rel = 'noopener';
  const message = el('p');
  const line = el('div', 'update-line');
  line.hidden = true;
  line.append(message, news, install);

  body.append(row('Look for new versions by itself', toggle('app.checkUpdates')), el('div', 'button-row'), line);
  body.children[1].append(check);

  store.subscribe((state) => {
    const u = state.update ?? {};
    check.disabled = u.checking === true;
    check.textContent = u.checking ? 'Checking...' : 'Check now';
    line.hidden = !u.available;
    if (!u.available) return;
    const text = `FluxFlow ${u.available} is available`;
    if (message.textContent !== text) message.textContent = text;
    install.disabled = u.installing === true;
    news.hidden = !u.pageUrl;
    if (u.pageUrl && news.getAttribute('href') !== u.pageUrl) news.href = u.pageUrl;
  });
  return c;
}

function filesCard() {
  const { el: c, body } = card({
    title: 'Files',
    help: 'Saved accounts (encrypted), settings and logs are kept in %LOCALAPPDATA%\\FluxFlow.',
  });
  const buttons = el('div', 'button-row');
  buttons.append(
    button('Open data folder', 'files.openData'),
    button('Open debug pictures', 'files.openDebug'),
    button('Save debug pictures now (F9)', 'debug.snapshot'),
  );
  body.append(buttons);
  return c;
}

function about() {
  const p = el('p', 'about');
  const link = el('a', null, 'GitHub');
  link.href = REPO;
  link.target = '_blank';
  link.rel = 'noopener';
  const text = el('span');
  p.append(text, ' · ', link);
  store.subscribe(() => {
    const t = `FluxFlow ${label()} · Made by Nefeli`;
    if (text.textContent !== t) text.textContent = t;
  });
  return p;
}
