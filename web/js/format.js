// Numbers and times the way the page shows them. Pure functions, no page access (tested with node --test).

const UNITS = ['', 'k', 'M', 'B', 'T'];

/** 3 significant digits with k / M / B, trailing zeros dropped: 950, 12.5k, 1.24M, 3.1M. No value gives "–", so a
 *  missing number never looks like a real 0. */
export function compact(n) {
  if (n == null) return '–';
  let v = Number(n);
  if (!Number.isFinite(v)) return '–';
  if (v === 0) return '0';
  const sign = v < 0 ? '-' : '';
  v = Number(Math.abs(v).toPrecision(3));   // round first, so 999,950 becomes 1M and not 1000k
  let unit = 0;
  while (v >= 1000 && unit < UNITS.length - 1) { v /= 1000; unit++; }
  return sign + String(Number(v.toPrecision(3))) + UNITS[unit];
}

/** How long something will take: "less than a minute", "45m", "2h 14m", "99h+". No value gives "–". */
export function duration(seconds) {
  if (seconds == null || !Number.isFinite(Number(seconds)) || seconds < 0) return '–';
  if (seconds < 60) return 'less than a minute';
  if (seconds >= 99 * 3600) return '99h+';
  const minutes = Math.floor(seconds / 60);
  const h = Math.floor(minutes / 60), m = minutes % 60;
  return h > 0 ? `${h}h ${m}m` : `${m}m`;
}

/** A running time as h:mm:ss, e.g. 9060 → "2:31:00". */
export function clock(seconds) {
  const t = Math.max(0, Math.floor(Number(seconds) || 0));
  const two = (x) => String(x).padStart(2, '0');
  return `${Math.floor(t / 3600)}:${two(Math.floor(t / 60) % 60)}:${two(t % 60)}`;
}

// Roblox presence codes, as in Presence.cs: label to show and CSS class for the dot.
const PRESENCE = {
  0: { label: 'Offline', cls: 'offline' },
  1: { label: 'Online', cls: 'online' },
  2: { label: 'In game', cls: 'in-game' },
  3: { label: 'In Studio', cls: 'studio' },
};

/** {label, cls} for a presence code; anything unknown (-1) has no label. */
export function presence(code) {
  const p = PRESENCE[code] ?? { label: '', cls: 'unknown' };
  return { label: p.label, cls: p.cls };
}
