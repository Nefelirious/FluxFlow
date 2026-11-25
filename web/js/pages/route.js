// Route page: saved routes, scanning markers and the route map (filled in a later step).
export function build(root) {
  const head = root.appendChild(document.createElement('header'));
  head.className = 'page-head';
  const titles = head.appendChild(document.createElement('div'));
  titles.appendChild(document.createElement('h1')).textContent = 'Route';
  const subtitle = titles.appendChild(document.createElement('p'));
  subtitle.className = 'subtitle';
  subtitle.textContent = 'Your map markers are the stops Auto-walk follows.';
}
