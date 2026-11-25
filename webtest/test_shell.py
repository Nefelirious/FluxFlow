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

def dialog(id, buttons):
    return {'t': 'dialog', 'dialog': {'id': id, 'title': 'Remove', 'text': 'Remove Bob?', 'buttons': buttons, 'kind': 'question'}}
def answers(a):
    return [m['args'] for m in a.sent if m.get('name') == 'dialog.answer']
def test_a_double_click_answers_only_the_dialog_it_was_meant_for(app):
    a = app.open('idle'); a.push(dialog(1, ['Remove', 'Cancel'])); a.push(dialog(2, ['Remove', 'Cancel']))
    a.dblclick('.dialog button:has-text("Remove")')
    assert answers(a) == [{'id': 1, 'button': 'Remove'}] and a.has('.dialog')
def test_a_held_enter_answers_only_the_dialog_it_was_pressed_on(app):
    a = app.open('idle'); a.push(dialog(1, ['Close'])); a.push(dialog(2, ['Close']))
    a.wait_for('.dialog button:focus'); a.key_down('Enter')    # answers dialog 1
    a.wait_for('.dialog button:focus'); a.key_down('Enter')    # the held key repeats while dialog 2 shows
    a.key_up('Enter')
    assert answers(a) == [{'id': 1, 'button': 'Close'}]
    a.keyboard('Enter')                                        # a new press answers dialog 2
    assert answers(a) == [{'id': 1, 'button': 'Close'}, {'id': 2, 'button': 'Close'}]
def test_the_second_click_of_a_double_click_never_answers(app):
    a = app.open('idle'); a.push(dialog(4, ['OK'])); a.wait_for('.dialog[data-armed]')
    a.page.dispatch_event('.dialog button', 'click', {'detail': 2})    # as when a slow double-click ends after the wait
    assert answers(a) == [] and a.has('.dialog')
def test_a_quick_second_press_does_not_answer_the_next_dialog(app):
    a = app.open('idle'); a.push(dialog(1, ['Close'])); a.push(dialog(2, ['Close']))
    a.wait_for('.dialog[data-armed]'); a.keyboard('Enter'); a.keyboard('Enter')
    assert answers(a) == [{'id': 1, 'button': 'Close'}]
def test_a_shown_dialog_answers_a_normal_click(app):
    a = app.open('idle'); a.push(dialog(3, ['OK']))
    a.wait_for('.dialog[data-armed]'); a.click('.dialog button:has-text("OK")')
    assert answers(a) == [{'id': 3, 'button': 'OK'}] and not a.has('.dialog')
def test_the_xp_counter_puts_a_dot_on_progress(app):
    assert app.open('busy').has('nav a[href="#progress"] .dot')
    assert not app.open('idle').has('nav a[href="#progress"] .dot')
