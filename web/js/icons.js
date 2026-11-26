// The page's icons: constant SVG markup, 24×24 drawn in currentColor. These strings are the only markup the page
// ever parses as HTML; everything else is built with createElement and textContent.

const svg = (body, width = 2) =>
  `<svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="${width}" ` +
  `stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">${body}</svg>`;

export const icons = Object.freeze({
  logo: svg('<path d="M4 7c4-4 8 4 12 0M4 13c4-4 8 4 12 0M4 19c4-4 8 4 12 0"/>', 2.2),

  // Sidebar, one per page
  accounts: svg('<circle cx="9" cy="8" r="3.5"/><path d="M3 20c0-3.5 2.7-6 6-6s6 2.5 6 6M16 4.5a3.5 3.5 0 0 1 0 7M21 20c0-3-1.7-5.3-4-5.9"/>'),
  windows: svg('<rect x="3" y="4" width="18" height="14" rx="2"/><path d="M3 8h18"/>'),
  grind: svg('<path d="M14 4l6 0 0 6-9 9-6-6zM4 20l4-4M7 13l4 4"/>'),
  route: svg('<circle cx="6" cy="18" r="2.5"/><circle cx="18" cy="6" r="2.5"/><path d="M8.5 18H15a3 3 0 0 0 0-6H9a3 3 0 0 1 0-6h6.5"/>'),
  fish: svg('<path d="M3 12c3-4 7-5 11-5 3 0 5 2 7 5-2 3-4 5-7 5-4 0-8-1-11-5zM3 12l-1-3M3 12l-1 3"/><circle cx="16" cy="11" r="1"/>'),
  online: svg('<path d="M12 3l7 3v6c0 4.5-3 7.5-7 9-4-1.5-7-4.5-7-9V6z"/><path d="M9 12l2 2 4-4"/>'),
  progress: svg('<path d="M4 20V10M10 20V4M16 20v-7M22 20H2"/>'),
  settings: svg('<circle cx="12" cy="12" r="3"/><path d="M12 2v3M12 19v3M2 12h3M19 12h3M4.9 4.9l2.1 2.1M17 17l2.1 2.1M4.9 19.1L7 17M17 7l2.1-2.1"/>'),

  // Controls
  chevron: svg('<path d="M6 9l6 6 6-6"/>'),
  minus: svg('<path d="M5 12h14"/>', 2.4),
  plus: svg('<path d="M12 5v14M5 12h14"/>', 2.4),
  close: svg('<path d="M6 6l12 12M18 6L6 18"/>', 2.2),

  // Dialog kinds
  info: svg('<circle cx="12" cy="12" r="9"/><path d="M12 11v5M12 8h.01"/>'),
  warn: svg('<path d="M10.3 4.3 2.6 17.6A2 2 0 0 0 4.3 20.6h15.4a2 2 0 0 0 1.7-3L13.7 4.3a2 2 0 0 0-3.4 0z"/><path d="M12 9.5v4M12 17h.01"/>'),
  question: svg('<circle cx="12" cy="12" r="9"/><path d="M9.6 9.4a2.5 2.5 0 1 1 3.4 2.4c-.6.3-1 .8-1 1.5v.4M12 17h.01"/>'),
});

/** A new <svg> element for one of the icons above. */
export function icon(name) {
  if (!Object.hasOwn(icons, name)) throw new Error(`FluxFlow: no icon called "${name}"`);
  const t = document.createElement('template');
  t.innerHTML = icons[name];
  return t.content.firstElementChild;
}
