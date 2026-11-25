// Fish page: Auto-fish (filled in a later step).
export function build(root) {
  const head = root.appendChild(document.createElement('header'));
  head.className = 'page-head';
  const titles = head.appendChild(document.createElement('div'));
  titles.appendChild(document.createElement('h1')).textContent = 'Fish';
  const subtitle = titles.appendChild(document.createElement('p'));
  subtitle.className = 'subtitle';
  subtitle.textContent = 'Plays the fishing minigame for you.';
}
