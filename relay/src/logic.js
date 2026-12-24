// Pure rules: what state a PC is in, and why it was silent. No I/O, so easy to test.
export const MINUTE = 60_000;
export const HOUR = 60 * MINUTE;
export const SILENT_AFTER = 3 * MINUTE;

/** State of a PC as seen at `now`. d: {last_seen, on_since, down_kind, down_at} */
export function stateOf(d, now) {
  if (d.down_kind) return { state: d.down_kind === "sleep" ? "sleep" : "off", since: d.down_at };
  if (now - d.last_seen > SILENT_AFTER) return { state: "unreachable", since: d.last_seen };
  return { state: "on", since: d.on_since };
}

/** The silence that ends with a report at `now`, or null if there was none. */
export function gapBefore(d, onSince, now) {
  if (!d.last_seen) return null;
  if (d.down_kind) return { start: d.down_at, end: Math.max(d.down_at, Math.min(onSince, now)), kind: d.down_kind };
  if (now - d.last_seen <= SILENT_AFTER) return null;
  // Started again since we last heard it: it went down without a word. Else only the network was gone.
  return onSince > d.last_seen
    ? { start: d.last_seen, end: Math.min(onSince, now), kind: "crash" }
    : { start: d.last_seen, end: now, kind: "internet" };
}

/** Share of each of the last `n` hours (oldest first) that the PC was on: 0..1, null before it was known. */
export function onByHour(gaps, d, now, n = 24) {
  const all = [...gaps];
  const s = stateOf(d, now);
  if (s.state !== "on") all.push({ start: s.since, end: now, kind: s.state });
  const first = Math.floor(now / HOUR) * HOUR - (n - 1) * HOUR;
  return Array.from({ length: n }, (_, i) => {
    const a = Math.max(first + i * HOUR, d.created);
    const b = Math.min(first + (i + 1) * HOUR, now);
    if (b <= a) return null;
    // A cut of the internet alone does not mean that the PC was off.
    const off = all.filter(g => g.kind !== "internet")
      .reduce((sum, g) => sum + Math.max(0, Math.min(b, g.end) - Math.max(a, g.start)), 0);
    return Math.round((1 - Math.min(1, off / (b - a))) * 100) / 100;
  });
}

const num = (v, min, max, digits = 0) => {
  if (typeof v !== "number" || !Number.isFinite(v)) return null;
  const p = 10 ** digits;
  return Math.round(Math.min(max, Math.max(min, v)) * p) / p;
};
const text = (v, max) => (typeof v === "string" ? v.replace(/[\u0000-\u001f\u007f]/g, "").trim().slice(0, max) || null : null);

/** Keeps only the fields we know, within sane limits. */
export function cleanStats(b) {
  const g = b?.gpu, n = b?.net;
  return {
    cpu: num(b?.cpu, 0, 100),
    ram: num(b?.ram, 0, 100),
    ramTotalGb: num(b?.ramTotalGb, 0, 1e5),
    gpu: g ? { name: text(g.name, 60), load: num(g.load, 0, 100), temp: num(g.temp, -50, 200), mem: num(g.mem, 0, 100) } : null,
    disks: (Array.isArray(b?.disks) ? b.disks : []).slice(0, 12).map(x => ({
      name: text(x?.name, 8), freeGb: num(x?.freeGb, 0, 1e7), totalGb: num(x?.totalGb, 0, 1e7),
    })).filter(x => x.name && x.totalGb),
    net: n ? { ping: num(n.ping, 0, 1e5), jitter: num(n.jitter, 0, 1e5), loss: num(n.loss, 0, 100), type: text(n.type, 12) } : null,
  };
}
export const cleanName = v => text(v, 32);
