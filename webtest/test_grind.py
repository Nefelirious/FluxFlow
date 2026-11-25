def test_stats_come_from_the_state(app):
    a = app.open('busy'); a.goto('grind')
    assert a.text('#stat-rate .value') == '1.24M' and a.text('#stat-next .value') == '2h 14m' and a.text('#stat-session .value') == '+3.1M'
def test_switching_auto_attack_sends_the_tool_action(app):
    a = app.open('idle'); a.goto('grind'); a.click('#card-attack .switch')
    assert a.sent[-1] == {'t': 'do', 'name': 'tool.set', 'args': {'tool': 'attack', 'on': True}}
def test_stepper_plus_sends_the_next_value_and_stops_at_the_limit(app):
    a = app.open('idle'); a.goto('grind'); a.click('[data-setting="attack.cps"] .plus')
    assert a.sent[-1] == {'t': 'set', 'name': 'attack.cps', 'value': 9}
    a.push_setting('attack.cps', 20); assert a.disabled('[data-setting="attack.cps"] .plus')
def test_typing_is_not_overwritten_by_new_states(app):
    a = app.open('idle'); a.goto('grind'); f = '[data-setting="walk.dwell"] input'
    a.fill_without_leaving(f, '12'); a.push_scenario('idle'); a.push_scenario('idle')
    assert a.value(f) == '12'
    a.press(f, 'Enter'); assert a.sent[-1] == {'t': 'set', 'name': 'walk.dwell', 'value': 12}
def test_a_refused_value_snaps_back_on_the_next_state(app):
    a = app.open('idle'); a.goto('grind'); f = '[data-setting="walk.dwell"] input'
    a.fill(f, '9999'); a.press(f, 'Tab'); a.push_scenario('idle')
    assert a.value(f) == '3'
def test_key_field_sends_the_key_code_and_escape_cancels(app):
    a = app.open('idle'); a.goto('grind'); k = '[data-setting="skill1.key"] button'
    a.click(k); a.keyboard('KeyR'); assert a.sent[-1] == {'t': 'set', 'name': 'skill1.key', 'value': 'KeyR'}
    n = len(a.sent); a.click(k); a.keyboard('Escape'); assert len(a.sent) == n and 'Press a key' not in a.text(k)
def test_learned_monsters_are_listed(app):
    a = app.open('busy'); a.goto('grind')
    assert a.count('#learned .kind') == 3 and 'still learning' in a.text('#learned')
def test_walk_status_pill_shows_the_reason_in_warning_colour(app):
    a = app.open('paused'); a.goto('grind')
    assert 'keeps getting stuck' in a.text('#page-grind .pill') and a.has('#page-grind .pill.warn')
def test_grind_fits_small_windows(app):
    for size in [(1000, 700), (880, 640)]:
        a = app.open('busy', size=size); a.goto('grind'); assert a.no_sideways_scroll()

def test_with_the_xp_counter_off_the_numbers_say_so_and_link_to_progress(app):
    a = app.open('idle'); a.goto('grind')
    assert a.texts('#page-grind .stat .value') == ['–'] * 4
    assert a.texts('#page-grind .stat .sub a[href="#progress"]') == ['XP counter is off'] * 4
def test_an_empty_learned_list_says_nothing_is_learned_yet(app):
    assert 'Nothing learned yet' in app.open('idle').goto('grind').text('#page-grind .learned')
    assert 'Nothing learned yet' not in app.open('busy').goto('grind').text('#page-grind .learned')
def test_the_pill_shows_the_attack_status_when_not_walking_and_off_when_neither_runs(app):
    a = app.open('busy'); a.goto('grind'); a.push_change('tools.walk.on', False)
    assert a.text('#page-grind .pill') == 'Attacking with 1 skill' and a.has('#page-grind .pill.ok')
    a.push_change('tools.attack.on', False); assert a.text('#page-grind .pill') == 'Off' and a.has('#page-grind .pill.off')
def test_a_switch_the_app_did_not_take_goes_back(app):
    a = app.open('idle'); a.goto('grind'); s = '[data-setting="walk.hunt"]'
    a.click(s); assert a.attr(s, 'aria-checked') == 'true'    # the click shows at once
    a.wait_for(s + '[aria-checked="false"]')                   # no new state came (the app said no): back to its value
