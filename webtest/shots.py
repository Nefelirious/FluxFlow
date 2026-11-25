"""Screenshots of every page, in both themes, at the normal (1000x700) and the smallest (880x640) window size.

Run from the FluxFlow folder:  python3 webtest/shots.py [scenario]     (scenario: idle, busy, paused or many; default busy)
Writes webtest/shots/<page>-<theme>-<w>x<h>.png and lists any error the page showed while it was shot.
"""
import sys

from conftest import PAGES, SCENARIOS, SHOTS, App, MissingFixtures, load_messages, start_chromium

THEMES = {'dark': 0, 'light': 1}
SIZES = [(1000, 700), (880, 640)]


def main(scenario='busy'):
    if scenario not in SCENARIOS:
        sys.exit(f'Unknown scenario {scenario!r}; pick one of {", ".join(SCENARIOS)}.')
    try:
        messages = load_messages()
    except MissingFixtures as e:
        sys.exit(str(e))

    playwright, browser = start_chromium()
    problems = []
    try:
        app = App(browser, messages)
        for theme, value in THEMES.items():
            for w, h in SIZES:
                page = app.open(scenario, theme=value, size=(w, h))
                for p in PAGES:
                    page.goto(p).shot(f'{p}-{theme}-{w}x{h}')
                problems += [f'{theme} {w}x{h}: {e}' for e in page.console_errors]
                problems += [f'{theme} {w}x{h}: loaded from outside: {u}' for u in page.outside_requests]
        app.close()
    finally:
        browser.close()
        playwright.stop()

    print(f'{len(PAGES) * len(THEMES) * len(SIZES)} screenshots of "{scenario}" in {SHOTS}')
    for problem in problems:
        print('  problem:', problem)
    return 1 if problems else 0


if __name__ == '__main__':
    sys.exit(main(*sys.argv[1:2]))
