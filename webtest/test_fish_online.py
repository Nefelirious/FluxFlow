def test_fish_settings_are_bound(app):
    a = app.open('idle'); a.goto('fish'); a.click('[data-setting="fish.reelKey"] button:has-text("E")')
    assert a.sent[-1] == {'t': 'set', 'name': 'fish.reelKey', 'value': 1}
def test_custom_key_only_for_custom_key_action(app):
    a = app.open('idle'); a.goto('online'); assert not a.visible('[data-setting="afk.key"]')
    a.push_setting('afk.action', 2); assert a.visible('[data-setting="afk.key"]')
    a.push_setting('afk.action', 0); assert not a.visible('[data-setting="afk.key"]')
def test_test_now_and_rejoin_switch(app):
    a = app.open('idle'); a.goto('online'); a.click('button:has-text("Test now")'); assert a.sent[-1]['name'] == 'afk.test'
    a.click('#card-rejoin .switch'); assert a.sent[-1]['args'] == {'tool': 'rejoin', 'on': True}
def test_pages_fit_small_windows(app):
    for p in ['fish', 'online']: assert app.open('busy', size=(880, 640)).goto(p).no_sideways_scroll()
