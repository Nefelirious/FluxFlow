// Windows page: running Roblox windows, multiple windows and the background saver (filled in a later step).
export function build(root) {
  const head = root.appendChild(document.createElement('header'));
  head.className = 'page-head';
  const titles = head.appendChild(document.createElement('div'));
  titles.appendChild(document.createElement('h1')).textContent = 'Windows';
  const subtitle = titles.appendChild(document.createElement('p'));
  subtitle.className = 'subtitle';
  subtitle.textContent = 'The Roblox windows running on this PC.';
}
