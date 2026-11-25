// Accounts page: the account list and the launch card (filled in a later step).
export function build(root) {
  const head = root.appendChild(document.createElement('header'));
  head.className = 'page-head';
  const titles = head.appendChild(document.createElement('div'));
  titles.appendChild(document.createElement('h1')).textContent = 'Accounts';
  const subtitle = titles.appendChild(document.createElement('p'));
  subtitle.className = 'subtitle';
  subtitle.textContent = 'Tick the accounts you want to launch.';
}
