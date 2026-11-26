"""FluxFlow's page in a headless browser, with a pretend C# side.

`app.open('busy')` loads https://fluxflow.local/ (answered from web/ with the same rules as the real window),
waits for the page's `ready`, answers with init.json and the scenario (as C# does), and returns a Page with
small helpers for what a test reads and does. Chromium starts once per test session; every open() is a fresh page.
The sample states come from the real C# types (tests/UiFixtures.cs) and are not kept in git.
"""
import copy
import json
import pathlib

import pytest
from playwright.sync_api import Error as PlaywrightError, sync_playwright

HERE = pathlib.Path(__file__).resolve().parent
WEB = HERE.parent / 'web'
FIXTURES = HERE / 'fixtures'
SHOTS = HERE / 'shots'
ORIGIN = 'https://fluxflow.local/'
PAGES = ['accounts', 'windows', 'grind', 'route', 'fish', 'online', 'progress', 'settings']
SCENARIOS = ['idle', 'busy', 'paused', 'many']
FIXTURES_COMMAND = 'cd tests && dotnet run -c Release -- fixtures ../webtest/fixtures'
TIMEOUT_MS = 5000

# The file types the real window serves (Ui/WebAssets.cs); anything else is a 404 there, so it is here too.
TYPES = {
    '.html': 'text/html; charset=utf-8',
    '.css': 'text/css; charset=utf-8',
    '.js': 'text/javascript; charset=utf-8',
    '.json': 'application/json',
    '.svg': 'image/svg+xml',
    '.png': 'image/png',
    '.ico': 'image/x-icon',
    '.woff2': 'font/woff2',
    '.txt': 'text/plain; charset=utf-8',
}

# Stands in for WebView2's window.chrome.webview: keeps what the page posts, and delivers what "C#" sends.
FAKE_WEBVIEW = """
(() => {
  const target = new EventTarget();
  const sent = [];
  window.chrome = window.chrome || {};
  window.chrome.webview = {
    postMessage(message) { sent.push(JSON.parse(JSON.stringify(message))); },
    addEventListener: (type, fn, options) => target.addEventListener(type, fn, options),
    removeEventListener: (type, fn, options) => target.removeEventListener(type, fn, options),
  };
  Object.defineProperty(window, '__ff', { value: Object.freeze({
    sent,
    deliver(message) { target.dispatchEvent(new MessageEvent('message', { data: message })); },
  }) });
})();
"""

# Load every bundled font face up front, so sizes measured by a test don't depend on font timing.
FONTS_LOADED = """
async () => {
  await Promise.all(['16px Inter', '500 16px "JetBrains Mono"', '600 16px "JetBrains Mono"'].map(f => document.fonts.load(f)));
  await document.fonts.ready;
}
"""

NO_SIDEWAYS_SCROLL = """
() => {
  const doc = document.documentElement;
  if (doc.scrollWidth > doc.clientWidth) return false;
  for (const el of document.querySelectorAll('body *')) {
    const x = getComputedStyle(el).overflowX;
    if ((x === 'auto' || x === 'scroll') && el.scrollWidth > el.clientWidth) return false;
  }
  return true;
}
"""


class MissingFixtures(Exception):
    pass


def load_messages():
    """init.json and the scenario states, as the C# fixture generator wrote them."""
    missing = [n for n in ['init'] + SCENARIOS if not (FIXTURES / f'{n}.json').is_file()]
    if missing:
        raise MissingFixtures(
            f'The sample states are missing from webtest/fixtures ({", ".join(missing)}). '
            f'Make them first, from the FluxFlow folder: {FIXTURES_COMMAND}')
    return {n: json.loads((FIXTURES / f'{n}.json').read_text(encoding='utf-8')) for n in ['init'] + SCENARIOS}


def web_file(url):
    """(path, content type) for a https://fluxflow.local/ address, or None where the real window answers 404."""
    path = url[len(ORIGIN) - 1:].split('#', 1)[0].split('?', 1)[0]
    if '\\' in path or '..' in path or '//' in path or '%' in path:
        return None
    rel = 'index.html' if path == '/' else path[1:]
    file = WEB / rel
    kind = TYPES.get(file.suffix.lower())
    return (file, kind) if kind and file.is_file() else None


class Page:
    """One open page. Selectors are Playwright selectors; where one picks several elements, the first is used."""

    def __init__(self, context, page, messages, theme):
        self.context, self.page = context, page
        self._messages, self._theme, self._state = messages, theme, None
        self._console_errors, self._outside_requests = [], []
        init = messages['init']
        self.init = dict(copy.deepcopy(init), schema_names=[s['name'] for s in init['schema']])

    # --- what the page sent, and what went wrong ---
    @property
    def sent(self):
        """Every message the page posted to C#, oldest first."""
        return self.page.evaluate('window.__ff.sent')

    @property
    def console_errors(self):
        """Every console.error and uncaught error in the page."""
        self._catch_up()
        return list(self._console_errors)

    @property
    def outside_requests(self):
        """Every address the page asked for that isn't https://fluxflow.local/. None is let through; a link that
        leaves the page is cancelled and the page stays, as in the real window (which opens it in the browser)."""
        self._catch_up()
        return list(self._outside_requests)

    def _catch_up(self):
        try:
            self.page.evaluate('0')   # one round trip, so events from before now have arrived
        except PlaywrightError:
            pass

    # --- what "C#" sends ---
    def push(self, message):
        """Deliver one message to the page, like C#'s PostWebMessageAsJson."""
        if message.get('t') == 'state':
            self._state = copy.deepcopy(message['state'])
        self.page.evaluate('m => window.__ff.deliver(m)', message)

    def push_scenario(self, name):
        """Send a sample state (with the theme given to open(), if any)."""
        state = copy.deepcopy(self._messages[name]['state'])
        if self._theme is not None:
            state['settings']['app.theme'] = self._theme
        self.push({'t': 'state', 'state': state})

    def push_setting(self, name, value):
        """Send the current state again with one setting changed, e.g. push_setting('attack.cps', 20)."""
        state = copy.deepcopy(self._state)
        if name not in state['settings']:
            raise KeyError(f'no setting {name!r} in the state')
        state['settings'][name] = value
        self.push({'t': 'state', 'state': state})

    def push_change(self, path, value):
        """Send the current state again with one field changed, e.g. push_change('route.scanning', True).
        Numbers pick list items ('accounts.0.presence'); settings go through push_setting (their names have dots)."""
        state = copy.deepcopy(self._state)
        *parents, last = path.split('.')
        node = state
        for part in parents:
            node = node[int(part)] if isinstance(node, list) else node[part]
        if isinstance(node, list):
            node[int(last)] = value
        elif last in node:
            node[last] = value
        else:
            raise KeyError(f'no field {path!r} in the state')
        self.push({'t': 'state', 'state': state})

    # --- doing things ---
    def goto(self, page_id):
        """Click the page in the sidebar and wait until it shows."""
        self.page.click(f'nav a[href="#{page_id}"]')
        self.page.wait_for_selector(f'#page-{page_id}', state='visible')
        return self

    def click(self, sel):
        self.page.click(sel)

    def dblclick(self, sel):
        self.page.dblclick(sel)

    def fill(self, sel, text):
        """Type text into a field, then leave it (as when clicking somewhere else)."""
        self.page.fill(sel, text)
        self.page.locator(sel).first.blur()

    def fill_without_leaving(self, sel, text):
        """Type text into a field and stay in it."""
        self.page.fill(sel, text)

    def press(self, sel, key):
        """Focus an element and press a key on it, e.g. press(sel, 'Enter')."""
        self.page.press(sel, key)

    def keyboard(self, code):
        """Press a key on whatever has the focus, e.g. keyboard('KeyR')."""
        self.page.keyboard.press(code)

    def key_down(self, code):
        """Hold a key down on whatever has the focus. Again before key_up, it sends an auto-repeat (event.repeat)."""
        self.page.keyboard.down(code)

    def key_up(self, code):
        self.page.keyboard.up(code)

    def wheel(self, sel, dy):
        """Turn the mouse wheel by dy pixels with the pointer over the element."""
        box = self.page.locator(sel).first.bounding_box()
        self.page.mouse.move(box['x'] + box['width'] / 2, box['y'] + box['height'] / 2)
        self.page.mouse.wheel(0, dy)

    def scroll_y(self):
        """How far the page is scrolled down."""
        return self.page.evaluate('window.scrollY')

    def wait_for(self, sel):
        """Wait until an element matching sel is shown (as long as the 5 s timeout)."""
        self.page.wait_for_selector(sel)

    # --- reading ---
    def text(self, sel):
        return self.page.inner_text(sel).strip()

    def texts(self, sel):
        # an SVG element has no innerText, so its textContent is used
        return self.page.locator(sel).evaluate_all('els => els.map(e => (e.innerText ?? e.textContent).trim())')

    def value(self, sel):
        return self.page.input_value(sel)

    def attr(self, sel, name):
        return self.page.get_attribute(sel, name)

    def visible(self, sel):
        return self.page.is_visible(sel)

    def has(self, sel):
        return self.page.locator(sel).count() > 0

    def count(self, sel):
        return self.page.locator(sel).count()

    def disabled(self, sel):
        return self.page.is_disabled(sel)

    def hash(self):
        return self.page.evaluate('location.hash')

    def no_sideways_scroll(self):
        """Neither the page nor any scrolling box in it can scroll sideways."""
        return self.page.evaluate(NO_SIDEWAYS_SCROLL)

    def all_rows_same_height(self, sel):
        """At least one shown element matches, and all of them are equally tall."""
        heights = self.page.eval_on_selector_all(sel, 'els => els.map(e => e.getBoundingClientRect().height)')
        return bool(heights) and min(heights) > 0 and max(heights) - min(heights) < 0.5

    def bound_settings(self):
        """Every data-setting name in the page (all pages, shown or not)."""
        return sorted(set(self.page.eval_on_selector_all('[data-setting]', 'els => els.map(e => e.dataset.setting)')))

    def bound_actions(self):
        """Every data-action name in the page (all pages, shown or not)."""
        return sorted(set(self.page.eval_on_selector_all('[data-action]', 'els => els.map(e => e.dataset.action)')))

    def shot(self, name):
        """Save what the window shows as webtest/shots/<name>.png."""
        SHOTS.mkdir(exist_ok=True)
        path = SHOTS / f'{name}.png'
        self.page.screenshot(path=str(path), animations='disabled')
        return path

    def close(self):
        self.context.close()

    # --- setup, used by App.open ---
    def _serve(self, route):
        url = route.request.url
        if not url.startswith(ORIGIN):
            self._outside_requests.append(url)
            if route.request.is_navigation_request():
                return route.fulfill(status=204)   # "No Content": the browser stays on the page
            return route.abort()
        found = web_file(url)
        if found is None:
            return route.fulfill(status=404, content_type='text/plain; charset=utf-8', body='Not found')
        file, kind = found
        return route.fulfill(status=200, headers={'Content-Type': kind}, body=file.read_bytes())

    def _start(self, scenario):
        self.context.route('**/*', self._serve)
        self.page.on('console', lambda m: m.type == 'error' and self._console_errors.append(m.text))
        self.page.on('pageerror', lambda e: self._console_errors.append(f'{e.name}: {e.message}'))
        self.page.goto(ORIGIN)
        try:
            self.page.wait_for_function("() => window.__ff.sent.some(m => m && m.t === 'ready')")
        except PlaywrightError:
            raise AssertionError(f'The page never sent ready. Errors in the page: {self.console_errors}') from None
        self.push(self._messages['init'])
        self.push_scenario(scenario)
        self.page.evaluate(FONTS_LOADED)


class App:
    """Opens pages: one fresh browser page per open()."""

    def __init__(self, browser, messages):
        self._browser, self._messages, self._open = browser, messages, []

    def open(self, scenario='idle', theme=None, size=(1000, 700), color_scheme='dark'):
        """A fresh page showing a sample state. theme: a value for the app.theme setting (None keeps the scenario's)."""
        if scenario not in SCENARIOS:
            raise ValueError(f'unknown scenario {scenario!r}; there are {SCENARIOS}')
        context = self._browser.new_context(viewport={'width': size[0], 'height': size[1]}, color_scheme=color_scheme)
        context.set_default_timeout(TIMEOUT_MS)
        context.add_init_script(FAKE_WEBVIEW)
        page = Page(context, context.new_page(), self._messages, theme)
        self._open.append(page)
        page._start(scenario)
        return page

    def close(self):
        for page in self._open:
            page.close()
        self._open.clear()


def start_chromium():
    """(playwright, browser). Scrollbars stay on, as in the real window, so they count when a page is measured."""
    playwright = sync_playwright().start()
    return playwright, playwright.chromium.launch(ignore_default_args=['--hide-scrollbars'])


@pytest.fixture(scope='session')
def _messages():
    try:
        return load_messages()
    except MissingFixtures as e:
        pytest.exit(str(e), returncode=1)


@pytest.fixture(scope='session')
def _chromium():
    playwright, browser = start_chromium()
    yield browser
    browser.close()
    playwright.stop()


@pytest.fixture
def app(_chromium, _messages):
    opener = App(_chromium, _messages)
    yield opener
    opener.close()
