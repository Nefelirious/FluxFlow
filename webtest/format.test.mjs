import { test } from 'node:test'; import assert from 'node:assert/strict';
import { compact, duration, clock, presence } from '../web/js/format.js';
test('compact', () => { assert.equal(compact(0), '0'); assert.equal(compact(950), '950'); assert.equal(compact(12500), '12.5k'); assert.equal(compact(1240000), '1.24M'); assert.equal(compact(3100000), '3.1M'); });
test('compact shows a missing value as a dash, not a real 0', () => { assert.equal(compact(null), '–'); assert.equal(compact(undefined), '–'); assert.equal(compact(NaN), '–'); });
test('duration', () => { assert.equal(duration(59), 'less than a minute'); assert.equal(duration(2700), '45m'); assert.equal(duration(8040), '2h 14m'); assert.equal(duration(400000), '99h+'); });
test('clock', () => assert.equal(clock(9060), '2:31:00'));
test('presence', () => { assert.deepEqual(presence(2), { label: 'In game', cls: 'in-game' }); assert.equal(presence(-1).label, ''); });
