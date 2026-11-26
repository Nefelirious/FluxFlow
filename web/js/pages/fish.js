// Fish page: Auto-fish with its keys and reaction lead.
import { store } from '../store.js';
import { card, el, pageHeader, row, segmented, statusPill, stepper, toggle } from '../ui.js';

export function build(root) {
  const head = pageHeader(root, 'Fish', 'Plays the fishing minigame for you.');
  const pill = statusPill();
  head.append(pill.el);
  store.subscribe((state) => {
    const t = state.tools?.fish;
    if (t?.on) pill.set(t.status, t.kind);
    else pill.set('Off', 'off');
  });

  const { el: c, body } = card({
    title: 'Auto-fish',
    hotkey: 'F8',
    tool: 'fish',
    help: 'Plays the fishing minigame by watching the screen. F8 turns it on or off from anywhere.',
  });
  body.append(
    row('Reel with', segmented('fish.reelKey')),
    row('Also cast', toggle('fish.autoCast'), 'Presses the cast key whenever a prompt box like "Cast" is on screen, so only use it at your fishing spot.'),
    row('Cast with', segmented('fish.castKey')),
    row('Reaction lead', stepper('fish.lead', { suffix: ' ms' })),
    el('p', 'note', 'It ties itself to the first Roblox window you bring to the front after turning it on, and ignores ' +
      'your other windows. If something doesn\'t work, press F9 in the game to save a debug screenshot.'),
  );
  root.append(c);
}
