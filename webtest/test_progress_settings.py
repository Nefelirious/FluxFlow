def test_webhook_is_write_only(app):
    a = app.open('busy'); a.goto('progress')
    assert 'Saved' in a.text('#webhook') and a.value('#webhook input') == ''
    a.fill('#webhook input', 'https://discord.com/api/webhooks/1/abc'); a.click('#webhook button:has-text("Save")')
    assert a.sent[-1] == {'t': 'do', 'name': 'alerts.webhook', 'args': {'url': 'https://discord.com/api/webhooks/1/abc'}} and a.value('#webhook input') == ''
def test_report_minutes_step_by_15(app):
    a = app.open('idle'); a.goto('progress'); a.click('[data-setting="report.minutes"] .plus')
    assert a.sent[-1] == {'t': 'set', 'name': 'report.minutes', 'value': 75}
def test_update_available_offers_the_install(app):
    a = app.open('busy'); a.goto('settings'); assert 'V2.1 is available' in a.text('#updates')
    a.click('#updates button:has-text("Update now")'); assert a.sent[-1]['name'] == 'update.install'
def test_theme_choice_sends_the_setting(app):
    a = app.open('idle'); a.goto('settings'); a.click('[data-setting="app.theme"] button:has-text("Light")')
    assert a.sent[-1] == {'t': 'set', 'name': 'app.theme', 'value': 1}
def test_every_control_and_button_uses_a_name_cs_knows(app):
    a = app.open('busy')
    for p in ['accounts', 'windows', 'grind', 'route', 'fish', 'online', 'progress', 'settings']: a.goto(p)
    assert set(a.bound_settings()) <= set(a.init['schema_names']) and set(a.bound_actions()) <= set(a.init['actions'])
    assert set(a.init['schema_names']) - set(a.bound_settings()) == set()   # every setting has a control somewhere
def test_xp_counter_shows_the_v15_lines_and_resets(app):
    a = app.open('busy'); a.goto('progress')
    assert '+3,100,000 XP' in a.text('#card-xp .xp-total')
    t = a.text('#card-xp .xp-details')
    assert '2:31:00' in t and '1,240,000 XP/h now (last 10 min)' in t and '2 level-ups' in t and 'EXP 620,000 / 1,000,000' in t
    a.click('#card-xp button:has-text("Reset")'); assert a.sent[-1]['name'] == 'xp.reset'
def test_webhook_remove_and_not_set(app):
    a = app.open('busy'); a.goto('progress'); a.click('#webhook button:has-text("Remove")')
    assert a.sent[-1] == {'t': 'do', 'name': 'alerts.webhook', 'args': {'url': ''}}
    assert 'Not set' in app.open('idle').goto('progress').text('#webhook')
def test_check_now_waits_while_checking_and_links_open_outside(app):
    a = app.open('busy'); a.goto('settings')
    assert not a.disabled('#updates button:has-text("Check now")')
    assert a.attr('#updates a', 'target') == '_blank' and 'github.com' in a.attr('a:has-text("GitHub")', 'href')
    a.push_change('update.checking', True); assert a.disabled('#updates button:has-text("Checking")')
def test_progress_and_settings_fit_small_windows(app):
    for p in ['progress', 'settings']: assert app.open('busy', size=(880, 640)).goto(p).no_sideways_scroll()
