// The window around the pages: sidebar, switching pages, theme, toasts and dialogs. Each page fills itself (pages/*.js).
import { act, onMessage, ready } from './bridge.js';
import { store } from './store.js';
import { icon } from './icons.js';
import * as accounts from './pages/accounts.js';
import * as windows from './pages/windows.js';
import * as grind from './pages/grind.js';
import * as route from './pages/route.js';
import * as fish from './pages/fish.js';
import * as online from './pages/online.js';
import * as progress from './pages/progress.js';
import * as settings from './pages/settings.js';

const PAGES = [
  { id: 'accounts', name: 'Accounts', module: accounts },
  { id: 'windows', name: 'Windows', module: windows },
  { id: 'grind', name: 'Grind', module: grind },
  { id: 'route', name: 'Route', module: route },
  { id: 'fish', name: 'Fish', module: fish },
  { id: 'online', name: 'Stay online', module: online },
  { id: 'progress', name: 'Progress', module: progress },
  { id: 'settings', name: 'Settings', module: settings },
];
const HOME = 'accounts';

// A green dot next to a page while one of these tools is on.
const RUNNING = {
  windows: ['saver'],
  grind: ['attack', 'walk'],
  fish: ['fish'],
  online: ['afk', 'rejoin'],
  progress: ['xp', 'stuck', 'report'],
};

const TOAST_MS = 6000;
const DIALOG_ARM_MS = 400;   // a new dialog's buttons wait this long, so a click or key meant for the last one can't answer it
const links = {};     // page id → its sidebar link
let footer;

function el(tag, className, text) {
  const e = document.createElement(tag);
  if (className) e.className = className;
  if (text != null) e.textContent = text;
  return e;
}

// --- Sidebar ---
function buildSidebar() {
  const inner = el('div', 'side-in');
  const logo = el('div', 'logo');
  const mark = el('div', 'logo-mark');
  mark.append(icon('logo'));
  logo.append(mark, el('div', 'logo-name', 'FluxFlow'));

  const nav = el('nav', 'nav');
  nav.setAttribute('aria-label', 'Pages');
  // Switch at once: the browser's hashchange event only comes a moment later.
  nav.addEventListener('click', (e) => {
    const link = e.target.closest('a');
    if (!link) return;
    e.preventDefault();
    if (location.hash !== link.hash) location.hash = link.hash;
    showPage();
  });
  for (const p of PAGES) {
    const a = el('a');
    a.href = `#${p.id}`;
    a.append(icon(p.id), el('span', 'name', p.name));
    links[p.id] = a;
    nav.append(a);
  }

  footer = el('div', 'side-foot', 'Made by Nefeli');
  inner.append(logo, nav, footer);
  document.getElementById('side').append(inner);
}

function showRunning(state) {
  for (const p of PAGES) {
    const on = (RUNNING[p.id] ?? []).some((tool) => state.tools?.[tool]?.on === true);
    const dot = links[p.id].querySelector('.dot');
    if (on && !dot) {
      const d = el('span', 'dot');
      d.setAttribute('role', 'img');
      d.setAttribute('aria-label', 'running');
      d.title = 'Running';
      links[p.id].append(d);
    } else if (!on && dot) {
      dot.remove();
    }
  }

  const count = Array.isArray(state.windows) ? state.windows.length : 0;
  const link = links.windows;
  let badge = link.querySelector('.badge');
  if (count > 0) {
    if (!badge) {
      badge = el('span', 'badge');
      link.insertBefore(badge, link.querySelector('.dot'));
    }
    badge.textContent = String(count);
    badge.title = count === 1 ? '1 Roblox window' : `${count} Roblox windows`;
  } else if (badge) {
    badge.remove();
  }
}

// --- Pages and switching between them (the address's #page) ---
function buildPages() {
  const main = document.getElementById('main');
  for (const p of PAGES) {
    const section = el('section', 'page');
    section.id = `page-${p.id}`;
    section.hidden = true;
    main.append(section);
    try {
      p.module.build(section);
    } catch (err) {
      console.error(`FluxFlow: the ${p.name} page could not be built`, err);
    }
  }
}

function showPage() {
  const wanted = location.hash.slice(1);
  const current = PAGES.some((p) => p.id === wanted) ? wanted : HOME;
  for (const p of PAGES) {
    const on = p.id === current;
    document.getElementById(`page-${p.id}`).hidden = !on;
    if (on) links[p.id].setAttribute('aria-current', 'page');
    else links[p.id].removeAttribute('aria-current');
  }
  window.scrollTo(0, 0);
}

// --- Theme: app.theme is 0 dark, 1 light, 2 same as Windows ---
const systemDark = matchMedia('(prefers-color-scheme: dark)');
let themeSetting = 0;

function applyTheme() {
  const theme = themeSetting === 1 ? 'light' : themeSetting === 2 && !systemDark.matches ? 'light' : 'dark';
  if (document.documentElement.dataset.theme !== theme) document.documentElement.dataset.theme = theme;
}

// --- Toast: one line at a time; a newer one replaces the older, and it goes 6 s after the last ---
let toastTimer = 0;

function showToast(text) {
  const toast = document.getElementById('toast');
  clearTimeout(toastTimer);
  toast.textContent = text == null ? '' : String(text);
  toast.classList.toggle('show', toast.textContent !== '');
  toastTimer = setTimeout(() => toast.classList.remove('show'), TOAST_MS);
}

// --- Dialogs: shown one at a time, in the order they came; a button answers C#. The next dialog appears in the same
// spot, so a double-click or a held Enter must not answer it unseen: its buttons only work after DIALOG_ARM_MS (then
// the dialog gets data-armed), and the second click of a double-click and repeated keys are ignored. ---
const dialogs = [];
let openDialog = null;
let focusBefore = null;

function queueDialog(d) {
  dialogs.push(d);
  if (!openDialog) showNextDialog();
}

function showNextDialog() {
  const app = document.getElementById('app');
  const d = dialogs.shift();
  if (!d) {
    app.inert = false;
    if (focusBefore?.isConnected) focusBefore.focus();
    focusBefore = null;
    return;
  }
  if (!app.inert) {
    focusBefore = document.activeElement;
    app.inert = true;
  }

  const kind = ['info', 'warn', 'question'].includes(d.kind) ? d.kind : 'info';
  const root = el('div', 'dialog');
  const box = el('div', `dialog-box ${kind}`);
  box.tabIndex = -1;
  box.setAttribute('role', kind === 'info' ? 'dialog' : 'alertdialog');
  box.setAttribute('aria-modal', 'true');
  box.setAttribute('aria-labelledby', 'dialog-title');
  box.setAttribute('aria-describedby', 'dialog-text');

  const title = el('h2');
  title.id = 'dialog-title';
  title.append(icon(kind), el('span', null, d.title ?? ''));
  const text = el('p', 'dialog-text', d.text ?? '');
  text.id = 'dialog-text';

  const row = el('div', 'dialog-buttons');
  const labels = Array.isArray(d.buttons) && d.buttons.length ? d.buttons.map(String) : ['OK'];
  labels.forEach((label, i) => {
    const b = el('button', `btn ${i === 0 ? 'primary' : 'secondary'}`, label);
    b.type = 'button';
    b.disabled = true;
    b.addEventListener('click', (e) => {
      if (e.detail <= 1 && root.hasAttribute('data-armed')) answer(d.id, label);
    });
    b.addEventListener('keydown', (e) => {
      if (e.repeat && (e.key === 'Enter' || e.key === ' ')) e.preventDefault();
    });
    row.append(b);
  });

  box.append(title, text, row);
  root.append(box);
  document.body.append(root);
  openDialog = root;
  box.focus();
  setTimeout(() => armDialog(root), DIALOG_ARM_MS);
}

function armDialog(root) {
  if (!root.isConnected) return;
  for (const b of root.querySelectorAll('button')) b.disabled = false;
  root.toggleAttribute('data-armed', true);
  root.querySelector('button').focus();
}

function answer(id, button) {
  act('dialog.answer', { id, button });
  openDialog.remove();
  openDialog = null;
  showNextDialog();
}

// --- Start ---
buildSidebar();
buildPages();

onMessage('init', (m) => {
  footer.textContent = m.label ? `${m.label} · Made by Nefeli` : 'Made by Nefeli';
});
onMessage('toast', (m) => showToast(m.text));
onMessage('dialog', (m) => { if (m.dialog) queueDialog(m.dialog); });

store.subscribe((state) => {
  themeSetting = state.settings?.['app.theme'];
  applyTheme();
  showRunning(state);
});
systemDark.addEventListener('change', applyTheme);

window.addEventListener('hashchange', showPage);
showPage();
ready();
