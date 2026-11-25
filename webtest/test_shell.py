def test_sidebar_has_the_eight_pages_in_order(app):
    a = app.open('idle')
    assert a.texts('nav a') == ['Accounts', 'Windows', 'Grind', 'Route', 'Fish', 'Stay online', 'Progress', 'Settings']
def test_clicking_a_page_shows_it_and_sets_the_hash(app):
    a = app.open('idle'); a.click('nav a[href="#grind"]')
    assert a.visible('#page-grind') and not a.visible('#page-accounts') and a.hash() == '#grind'
def test_ready_is_sent_once(app):
    a = app.open('idle'); assert [m['t'] for m in a.sent].count('ready') == 1
def test_running_tools_put_dots_in_the_sidebar(app):
    a = app.open('busy'); assert a.has('nav a[href="#grind"] .dot') and not a.has('nav a[href="#fish"] .dot') and a.text('nav a[href="#windows"] .badge') == '2'
def test_theme_follows_the_setting_and_windows(app):
    assert app.open('idle', theme=0).attr('html', 'data-theme') == 'dark'
    assert app.open('idle', theme=1).attr('html', 'data-theme') == 'light'
    assert app.open('idle', theme=2, color_scheme='light').attr('html', 'data-theme') == 'light'
def test_a_toast_shows_the_newest_text(app):
    a = app.open('idle'); a.push({'t': 'toast', 'text': 'One'}); a.push({'t': 'toast', 'text': 'Two'})
    assert a.text('.toast') == 'Two'
def test_a_dialog_answers_with_the_clicked_button(app):
    a = app.open('idle'); a.push({'t': 'dialog', 'dialog': {'id': 7, 'title': 'Remove', 'text': 'Remove Bob?', 'buttons': ['Remove', 'Cancel'], 'kind': 'question'}})
    a.click('.dialog button:has-text("Remove")')
    assert a.sent[-1] == {'t': 'do', 'name': 'dialog.answer', 'args': {'id': 7, 'button': 'Remove'}} and not a.has('.dialog')
def test_nothing_is_loaded_from_outside_and_nothing_breaks(app):
    a = app.open('busy')
    for p in ['accounts', 'windows', 'grind', 'route', 'fish', 'online', 'progress', 'settings']: a.goto(p)
    assert a.outside_requests == [] and a.console_errors == []
