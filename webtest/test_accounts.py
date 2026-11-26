def test_names_are_plain_text(app):
    a = app.open('busy'); a.goto('accounts')
    assert '<img src=x onerror=alert(1)>' in a.text('#accounts') and not a.has('#accounts img') and a.console_errors == []
def test_long_names_do_not_break_the_row(app):
    a = app.open('busy', size=(880, 640)); a.goto('accounts'); assert a.no_sideways_scroll() and a.all_rows_same_height('#accounts .account')
def test_presence_and_login_check_are_shown(app):
    a = app.open('busy'); a.goto('accounts')
    assert a.has('#accounts .account .presence.in-game') and 'Login expired' in a.text('#accounts')
def test_ticking_and_removing_send_actions(app):
    a = app.open('busy'); a.goto('accounts'); a.click('#accounts .account:nth-child(3) input[type=checkbox]')
    assert a.sent[-1]['name'] == 'accounts.select' and a.sent[-1]['args']['on'] is True
    a.click('#accounts .account:nth-child(1) .remove'); assert a.sent[-1]['name'] == 'accounts.remove'
def test_launch_button_counts_the_ticked_accounts(app):
    a = app.open('busy'); a.goto('accounts'); assert a.text('#launch') == 'Launch 2 accounts'
def test_cancel_only_while_launching(app):
    assert not app.open('busy').goto('accounts').visible('#launch-cancel')
    assert app.open('paused').goto('accounts').visible('#launch-cancel')
def test_forty_accounts_scroll_inside_the_card(app):
    a = app.open('many', size=(880, 640)); a.goto('accounts'); assert a.count('#accounts .account') == 40 and a.no_sideways_scroll()
def test_windows_list_and_close(app):
    a = app.open('busy'); a.goto('windows')
    assert a.text('#page-windows .subtitle') == '2 Roblox windows running' and 'Not started here' in a.text('#windows')
    a.click('#windows .window:nth-child(1) .close'); assert a.sent[-1]['name'] == 'windows.close'
