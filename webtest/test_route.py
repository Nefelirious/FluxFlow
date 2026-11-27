def test_pins_and_order_are_drawn(app):
    a = app.open('busy'); a.goto('route'); a.wait_for('#route-map .scan'); a.wait_for('#route-map .pin')   # the map draws once it has its size
    assert a.count('#route-map .pin') == 6 and a.texts('#route-map .pin.on text') == ['1', '2', '3', '4'] and a.has('#route-map .scan')
def test_clicking_a_pin_toggles_it(app):
    a = app.open('busy'); a.goto('route'); a.wait_for('#route-map .pin[data-pin="1"]'); a.click('#route-map .pin[data-pin="1"]')
    assert a.sent[-1] == {'t': 'do', 'name': 'route.toggleStop', 'args': {'pin': 1}}
def test_switching_slots_sends_the_index(app):
    a = app.open('busy'); a.goto('route'); a.click('#route-slots button:nth-child(2)')
    assert a.sent[-1] == {'t': 'do', 'name': 'route.slot', 'args': {'index': 1}}
def test_empty_route_explains_what_to_do(app):
    a = app.open('idle'); a.goto('route'); assert 'press Scan markers' in a.text('#route-map')
def test_scan_button_is_disabled_while_scanning(app):
    a = app.open('busy'); a.goto('route'); a.push_change('route.scanning', True); assert a.disabled('#scan')
def test_route_fits_small_windows(app):
    a = app.open('busy', size=(880, 640)); a.goto('route'); assert a.no_sideways_scroll()
def test_a_refused_name_goes_back_to_the_apps_after_enter(app):
    a = app.open('idle'); a.goto('route'); f = '[data-setting="route.name"] input'
    a.fill_without_leaving(f, 'Mine'); a.press(f, 'Enter')
    assert a.sent[-1] == {'t': 'set', 'name': 'route.name', 'value': 'Mine'}
    a.push_scenario('idle'); assert a.value(f) == 'Route 1'
def test_pins_are_22_px_and_the_map_height_is_capped(app):
    for size in [(1000, 700), (880, 640)]:
        a = app.open('busy', size=size); a.goto('route'); a.wait_for('#route-map .pin[data-pin="5"]')
        boxes = a.page.locator('#route-map .pin circle').evaluate_all('els => els.map(e => e.getBoundingClientRect().width)')
        assert len(boxes) == 6 and all(abs(w - 22) <= 1 for w in boxes), boxes
        assert a.page.locator('#route-map').bounding_box()['height'] <= 320
def test_scan_ring_stays_hidden_until_the_map_is_drawn(app):
    a = app.open('busy')   # the Route page isn't shown yet, so its map has no size and isn't drawn
    assert a.attr('#route-map .scan', 'visibility') == 'hidden'
