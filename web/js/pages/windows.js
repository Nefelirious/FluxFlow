// Windows page: running Roblox windows, multiple windows and the background saver.
import { act } from '../bridge.js';
import { store } from '../store.js';
import { button, card, el, pageHeader, row, segmented } from '../ui.js';

const two = (n) => String(n).padStart(2, '0');

export function build(root) {
  const head = pageHeader(root, 'Windows', '');
  const subtitle = head.querySelector('.subtitle');
  const closeAll = button('Close all', 'windows.closeAll', { kind: 'danger' });
  head.append(closeAll);

  const list = el('ul', 'windows');
  list.id = 'windows';
  const empty = el('p', 'windows-empty', 'No Roblox windows are running.');
  const { el: listCard, body } = card({ title: 'Running windows' });
  body.append(list, empty);

  const multi = card({
    title: 'Allow multiple Roblox windows',
    help: 'Keeps older windows open when you start another one. Start FluxFlow before the first Roblox window.',
    tool: 'multi',
  });
  const saver = card({
    title: 'Background saver',
    help: "Keeps the Roblox window you're using at full speed and slows the others, so many accounts take less from your PC.",
    tool: 'saver',
  });
  saver.body.append(row('Strength', segmented('saver.level'), 'Light lowers CPU priority. Strong also uses Windows efficiency mode and low memory priority.'));
  root.append(listCard, multi.el, saver.el);

  let key = '';
  store.subscribe((state) => {
    const windows = state.windows ?? [];
    const text = windows.length === 0 ? 'No Roblox windows are running'
      : windows.length === 1 ? '1 Roblox window running' : `${windows.length} Roblox windows running`;
    if (subtitle.textContent !== text) subtitle.textContent = text;
    if (closeAll.disabled !== (windows.length === 0)) closeAll.disabled = windows.length === 0;
    empty.hidden = windows.length > 0;
    const now = JSON.stringify(windows);
    if (now === key) return;
    key = now;
    list.replaceChildren(...windows.map(windowRow));
  });
}

function windowRow(w) {
  const li = el('li', 'window');
  const text = el('div', 'window-text');
  const name = el('div', 'window-name', w.account || 'Not started here');
  name.title = name.textContent;
  const when = w.startedUnixMs == null ? '' : (() => {
    const d = new Date(w.startedUnixMs);
    return `started ${two(d.getHours())}:${two(d.getMinutes())} · `;
  })();
  text.append(name, el('div', 'window-sub', `${when}PID ${w.pid}`));
  const close = el('button', 'btn secondary close', 'Close');
  close.type = 'button';
  close.dataset.action = 'windows.close';
  close.setAttribute('aria-label', `Close window ${w.pid}`);
  close.addEventListener('click', () => act('windows.close', { pid: w.pid }));
  li.append(text, close);
  return li;
}
