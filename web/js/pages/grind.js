// Grind page: this session's XP numbers, Auto-attack with its skills, Auto-walk, and what smart hunting learned.
import { act } from '../bridge.js';
import { store } from '../store.js';
import { icon } from '../icons.js';
import { clock, compact, duration } from '../format.js';
import { button, card, el, keyField, pageHeader, row, segmented, select, stat, statusPill, stepper, toggle } from '../ui.js';

const SKILLS = 6;
const STAGES = {
  learning: 'still learning',
  skipped: 'skipped when something better is around',
};

export function build(root) {
  const head = pageHeader(root, 'Grind', "Fight and walk on their own while you're away.");
  const pill = statusPill();
  head.append(pill.el);

  const cards = el('div', 'cards');
  cards.append(attackCard(), walkCard());
  root.append(stats(), cards, learnedCard());

  // The walk status while walking (it says why it waits), else the attack status.
  store.subscribe((state) => {
    const { walk, attack } = state.tools ?? {};
    if (walk?.on) pill.set(walk.status, walk.kind);
    else if (attack?.on) pill.set(attack.status, attack.kind);
    else pill.set('Off', 'off');
  });
}

// --- XP per hour, next level, this session, level ups ---
function stats() {
  const section = el('section', 'stats');
  section.setAttribute('aria-label', 'This session');
  const rate = stat('XP per hour');
  const next = stat('Next level');
  const session = stat('This session');
  const levels = stat('Level ups');
  const all = [rate, next, session, levels];
  rate.el.id = 'stat-rate';
  next.el.id = 'stat-next';
  session.el.id = 'stat-session';
  levels.el.id = 'stat-levelups';
  rate.el.classList.add('accent');

  const bar = el('div', 'bar');
  const fill = el('div', 'fill');
  bar.append(fill);
  bar.setAttribute('role', 'progressbar');
  bar.setAttribute('aria-label', 'EXP to the next level');
  bar.setAttribute('aria-valuemin', '0');
  bar.setAttribute('aria-valuemax', '100');
  next.el.querySelector('.value').after(bar);

  // With the counter off, every number says so and links to its switch on Progress.
  const offLinks = all.map(() => {
    const a = el('a', null, 'XP counter is off');
    a.href = '#progress';
    return a;
  });

  section.append(...all.map((s) => s.el));
  store.subscribe((state) => {
    const xp = state.xp ?? {};
    const counter = state.tools?.xp ?? {};
    bar.hidden = !(counter.on && xp.hasReading);
    if (!counter.on) {
      all.forEach((s, i) => s.set(null, offLinks[i]));
      return;
    }
    if (!xp.hasReading) {   // no EXP read yet: no numbers, and the counter says why
      rate.set(null, counter.status, counter.kind);
      for (const s of [next, session, levels]) s.set(null);
      return;
    }

    const recent = xp.recentPerHour > 0 ? compact(xp.recentPerHour) : null;
    if (counter.kind === 'warn') rate.set(recent, counter.status, 'warn');
    else rate.set(recent, recent ? 'last 10 min' : 'after 1 min');

    next.set(duration(xp.nextLevelSeconds), xp.nextLevelSeconds == null ? 'no recent XP' : null);
    const part = xp.max > 0 ? Math.min(1, Math.max(0, xp.current / xp.max)) : 0;
    const width = `${Math.round(part * 1000) / 10}%`;   // as CSSOM writes it back ("62%", "61.5%")
    if (fill.style.width !== width) fill.style.width = width;
    const percent = String(Math.round(part * 100));
    if (bar.getAttribute('aria-valuenow') !== percent) bar.setAttribute('aria-valuenow', percent);
    const title = `EXP ${number(xp.current)} / ${number(xp.max)}`;
    if (bar.title !== title) bar.title = title;

    session.set(`+${compact(xp.gained)}`, `in ${clock(xp.elapsedSeconds)}`);
    levels.set(String(xp.levelUps ?? 0));
  });
  return section;
}

const number = (n) => Number(n ?? 0).toLocaleString('en-US');

// --- Auto-attack ---
function attackCard() {
  const { el: c, body } = card({
    title: 'Auto-attack',
    hotkey: 'F7',
    tool: 'attack',
    help: 'Clicks the left mouse button over and over to kill monsters. F7 turns it on or off from anywhere.',
  });

  const head = el('div', 'group-head');
  head.append(
    el('div', 'group-title', 'Skills'),
    el('p', 'note', "Each skill you switch on is pressed whenever its cooldown has passed, between the clicks. It can't " +
      'see whether a skill is ready, so add a second or two if one sometimes fails.'),
  );
  const skills = el('div', 'skills');
  for (let n = 1; n <= SKILLS; n++) skills.append(skillSlot(n));

  body.append(
    row('Clicks', stepper('attack.cps', { suffix: ' per second' })),
    head,
    skills,
    el('p', 'note', 'It only works while a Roblox window is in front and your mouse pointer is inside it. On its own it ' +
      "doesn't walk or aim, so stand where monsters come to you. It can't run together with Auto-fish: turning one on " +
      'turns the other off.'),
  );
  return c;
}

function skillSlot(n) {
  const slot = el('div', 'skill');
  const name = el('span', 'skill-name', `Skill ${n}`);
  name.id = `skill-${n}-name`;
  const on = toggle(`skill${n}.on`);
  on.setAttribute('aria-labelledby', name.id);
  const top = el('div', 'skill-top');
  top.append(name, on);

  const key = keyField(`skill${n}.key`);
  const keyButton = key.querySelector('button');
  keyButton.id = `skill-${n}-key`;
  keyButton.setAttribute('aria-labelledby', `${name.id} ${keyButton.id}`);

  const cooldown = stepper(`skill${n}.cooldown`, { suffix: ' s' });
  cooldown.querySelector('input').setAttribute('aria-label', `Skill ${n} cooldown in seconds`);
  cooldown.querySelector('.minus').setAttribute('aria-label', `Less: skill ${n} cooldown`);
  cooldown.querySelector('.plus').setAttribute('aria-label', `More: skill ${n} cooldown`);
  const every = el('div', 'skill-every');
  every.append(el('span', null, 'Every'), cooldown);

  slot.append(top, key, every);
  return slot;
}

// --- Auto-walk ---
function walkCard() {
  const { el: c, body } = card({
    title: 'Auto-walk',
    hotkey: 'F6',
    tool: 'walk',
    help: 'Walks your route and/or chases monsters. F6 turns it on or off from anywhere. The Roblox window must be in front.',
  });

  const route = select([], (index) => act('route.slot', { index }));
  route.el.querySelector('select').dataset.action = 'route.slot';
  store.subscribe((state) => route.set((state.route?.slots ?? []).map((s) => s.name), state.route?.active ?? -1));

  body.append(
    row('Route', route.el),
    row('Walk the stops', segmented('walk.mode')),
    row('Wait at each stop', stepper('walk.dwell', { suffix: ' s' })),
    row('Hunt monsters I can see', toggle('walk.hunt'), 'Walks up to them. Use this in Purgatory.'),
    row('Turn on Auto-attack too', toggle('walk.attackToo'), 'It only clicks when a monster is close, also at the stops.'),
    row('Smart hunting', toggle('walk.smart'), 'Best XP per second first. Only while Hunt is on.'),
    row('Back out of lava', toggle('walk.avoidLava'),
      'When "The lava burns!" shows, it backs out and learns a way around. Off: it runs straight through, which hurts ' +
      'less when your route has to cross lava.'),
    row('Dash', toggle('walk.dash'),
      'Presses the dash key on long walks and to cross lava. It remembers where lava burned you and dashes just before ' +
      'it next time. Never while fighting.'),
    row('Take the weapon out again', toggle('walk.keepWeapon'),
      'After dying the weapon is put away: it presses the weapon key (1) when slot 1 is not in hand, and checks it worked.'),
    row('Keep sprint on', toggle('walk.keepSprint'),
      'After dying sprint is off: it presses the sprint key (Shift) once when walking is clearly slower than usual, and ' +
      'presses it again if that did not help.'),
    fineTuning(),
    el('p', 'note', 'Shift-Lock must be on: the character turns with the camera, and the minimap arrow shows where it ' +
      'faces. Where monsters come to you, make a route with just one marker where you want to stand and turn on Hunt: ' +
      'it turns to the monsters and walks back to the marker when it gets knocked away.'),
  );
  return c;
}

function fineTuning() {
  const more = el('details', 'more');
  const summary = el('summary');
  summary.append(icon('chevron'), el('span', null, 'Fine tuning'));
  const body = el('div', 'more-body');
  body.append(
    row('Stop at', stepper('walk.stopY')),
    row('Aim at', stepper('walk.aimX')),
    row('Stop is reached within', stepper('walk.reach', { suffix: ' px' })),
    row('Turn with the mouse', toggle('walk.mouseTurn'),
      'Much faster turning. If the camera does not follow the mouse, it uses the arrow keys. Takes effect when Auto-walk starts.'),
    row('Dash key', keyField('walk.dashKey')),
    row('Weapon key', keyField('walk.weaponKey')),
    row('Sprint key', keyField('walk.sprintKey')),
    row('Dash at most every', stepper('walk.dashEvery', { suffix: ' s' })),
    el('p', 'note', 'A higher Stop at stops closer to a monster. Aim at is where on the screen a monster straight ahead ' +
      'shows. Measured for a 2560x1440 window. At the start it turns the camera a little to learn how fast the arrow keys ' +
      'turn (with the mouse, else the arrow keys); it only looks at the screen, moves the mouse sideways and presses W, S, ' +
      'Space, the arrow keys, and (when needed) the dash, weapon and sprint keys. Dash at ' +
      'most every: the shadow lasts about 3 s and needs about 3 s to be ready again, so 6 s. If it does something odd, press F9 ' +
      'in the game and send the pictures from the debug folder.'),
  );
  more.append(summary, body);
  return more;
}

// --- What smart hunting learned ---
function learnedCard() {
  const { el: c, body } = card({ title: 'What smart hunting learned' });
  c.classList.add('learned');
  c.querySelector('.card-head').append(button('Forget', 'smart.forget', { kind: 'ghost' }));

  const list = el('div', 'kinds');
  list.id = 'learned';
  const empty = el('p', 'empty-note', 'Nothing learned yet: turn on Hunt and the XP counter, and let it fight a few monsters.');
  empty.hidden = true;
  body.append(list, empty, el('p', 'note', 'With Smart hunting on, Hunt goes for the monster that gives the most XP per ' +
    'second, counting the walk there, instead of the nearest one. It learns this by itself while you hunt (it needs the ' +
    "XP counter on). It tells monster types apart by the width and colour of their name; it doesn't read the text."));

  let shown = null;
  store.subscribe((state) => {
    const kinds = state.walk?.learned ?? [];
    const key = JSON.stringify(kinds);
    if (key === shown) return;
    shown = key;
    list.replaceChildren(...kinds.map(kindRow));
    list.hidden = kinds.length === 0;
    empty.hidden = kinds.length > 0;
  });
  return c;
}

function kindRow(k) {
  const known = k.stage === 'known';
  const seconds = Number(k.secondsPerKill);
  const r = el('div', 'kind');
  const text = el('div', 'kind-text');
  text.append(
    el('div', 'kind-name', `${k.warm ? 'Orange' : 'Cream'} name · ${Math.round(k.width)} px`),
    el('div', 'kind-sub', k.kills === 1 ? '1 kill' : `${k.kills} kills`),
    el('div', 'kind-sub', known ? `${compact(k.xpPerKill)} XP per kill · ${seconds.toFixed(1)} s` : STAGES[k.stage] ?? ''),
  );
  const perSecond = known && seconds > 0 ? `${compact(k.xpPerKill / seconds)}/s` : null;
  const rate = el('div', perSecond ? 'kind-rate' : 'kind-rate empty', perSecond ?? '–');
  rate.title = 'XP per second of fighting';
  r.append(el('span', k.warm ? 'kind-dot warm' : 'kind-dot'), text, rate);
  return r;
}
