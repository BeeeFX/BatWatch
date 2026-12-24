import test from "node:test";
import assert from "node:assert/strict";
import { HOUR, MINUTE, cleanStats, gapBefore, onByHour, stateOf } from "../src/logic.js";

const now = 1_800_000_000_000 - (1_800_000_000_000 % HOUR) + 30 * MINUTE;
const pc = o => ({ created: now - 48 * HOUR, last_seen: now - MINUTE, on_since: now - 5 * HOUR, down_kind: null, down_at: null, ...o });

test("state: on, unreachable, off, sleep", () => {
  assert.deepEqual(stateOf(pc(), now), { state: "on", since: now - 5 * HOUR });
  assert.deepEqual(stateOf(pc({ last_seen: now - 10 * MINUTE }), now), { state: "unreachable", since: now - 10 * MINUTE });
  assert.equal(stateOf(pc({ down_kind: "shutdown", down_at: now - HOUR }), now).state, "off");
  assert.equal(stateOf(pc({ down_kind: "sleep", down_at: now - HOUR }), now).state, "sleep");
});
test("a normal minute is no gap", () => assert.equal(gapBefore(pc(), now - 5 * HOUR, now), null));
test("first report is no gap", () => assert.equal(gapBefore(pc({ last_seen: 0 }), now, now), null));
test("silence while the PC stayed on is the internet", () => {
  assert.equal(gapBefore(pc({ last_seen: now - HOUR }), now - 5 * HOUR, now).kind, "internet");
});
test("silence with a new start is a crash, and ends at the start", () => {
  const g = gapBefore(pc({ last_seen: now - HOUR }), now - 10 * MINUTE, now);
  assert.deepEqual(g, { start: now - HOUR, end: now - 10 * MINUTE, kind: "crash" });
});
test("announced shutdown", () => {
  const g = gapBefore(pc({ down_kind: "shutdown", down_at: now - 2 * HOUR }), now - 5 * MINUTE, now);
  assert.deepEqual(g, { start: now - 2 * HOUR, end: now - 5 * MINUTE, kind: "shutdown" });
});
test("a report after an aborted shutdown leaves no negative gap", () => {
  const g = gapBefore(pc({ down_kind: "shutdown", down_at: now - MINUTE }), now - 5 * HOUR, now);
  assert.equal(g.end, g.start);
});
test("hours: off time counts, internet cuts do not, unknown is null", () => {
  const h = onByHour([
    { start: now - 90 * MINUTE, end: now - 30 * MINUTE, kind: "shutdown" }, // the whole hour before this one
    { start: now - 210 * MINUTE, end: now - 150 * MINUTE, kind: "internet" },
  ], pc(), now);
  assert.equal(h.length, 24);
  assert.equal(h[23], 1); assert.equal(h[22], 0); assert.equal(h[20], 1);
  assert.equal(onByHour([], pc({ created: now - 2 * HOUR }), now)[0], null);
});
test("stats are clamped and unknown fields dropped", () => {
  const s = cleanStats({ cpu: 250, ram: "x", evil: 1, disks: [{ name: "C:", freeGb: 46.4, totalGb: 930 }, { name: "" }], net: { ping: 12.6, loss: -3 } });
  assert.equal(s.cpu, 100); assert.equal(s.ram, null); assert.equal(s.evil, undefined);
  assert.equal(s.disks.length, 1); assert.equal(s.net.ping, 13); assert.equal(s.net.loss, 0); assert.equal(s.gpu, null);
});
