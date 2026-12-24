import { DurableObject } from "cloudflare:workers";
import { HOUR, cleanName, cleanStats, gapBefore, onByHour, stateOf } from "./logic.js";

const json = (body, status = 200) => new Response(JSON.stringify(body), {
  status,
  headers: { "content-type": "application/json; charset=utf-8", "cache-control": "no-store", "x-robots-tag": "noindex" },
});
const enc = new TextEncoder();
const sha = async s => new Uint8Array(await crypto.subtle.digest("SHA-256", enc.encode(s)));
const hex = u8 => [...u8].map(b => b.toString(16).padStart(2, "0")).join("");
const randomHex = n => hex(crypto.getRandomValues(new Uint8Array(n)));
async function same(a, b) {
  if (!a || !b) return false;
  const [x, y] = await Promise.all([sha(a), sha(b)]);
  return crypto.subtle.timingSafeEqual(x, y);
}
const bearer = req => (req.headers.get("authorization") ?? "").replace(/^Bearer /, "");

// Routes:
//   POST   /v1/enroll        install code -> a key for this PC
//   POST   /v1/report        PC key       -> stats, each minute
//   POST   /v1/down          PC key       -> "I am shutting down / going to sleep"
//   POST   /v1/leave         PC key       -> uninstalled: forget this PC
//   DELETE /v1/devices/:id   install code -> forget a PC (lost, broken)
//   GET    /s/:viewId        what the widget reads
export default {
  async fetch(req, env) {
    const { pathname } = new URL(req.url);
    const hub = env.HUB.get(env.HUB.idFromName("hub"));
    try {
      if (req.method === "GET" && pathname.startsWith("/s/")) {
        if (!(await same(pathname.slice(3), env.VIEW_ID))) return json({ error: "not found" }, 404);
        return json(await hub.status());
      }
      const installer = async () => same(bearer(req), env.INSTALL_CODE);
      const del = pathname.match(/^\/v1\/devices\/([0-9a-f]{12})$/);
      if (req.method === "DELETE" && del) {
        if (!(await installer())) return json({ error: "bad code" }, 401);
        return json({ removed: await hub.remove(del[1]) });
      }
      if (req.method !== "POST" || !["/v1/enroll", "/v1/report", "/v1/down", "/v1/leave"].includes(pathname)) return json({ error: "not found" }, 404);
      if (pathname === "/v1/enroll" && !(await installer())) return json({ error: "bad code" }, 401);

      const raw = await req.text();
      if (raw.length > 8192) return json({ error: "too large" }, 413);
      let body;
      try { body = JSON.parse(raw); } catch { return json({ error: "bad json" }, 400); }

      if (pathname === "/v1/enroll") return json(await hub.enroll(cleanName(body?.name) ?? "PC"));
      const key = hex(await sha(bearer(req)));
      const ok = pathname === "/v1/report" ? await hub.report(key, cleanName(body?.name), body?.onForSec, cleanStats(body))
        : pathname === "/v1/leave" ? await hub.leave(key)
        : await hub.down(key, body?.kind === "sleep" ? "sleep" : "shutdown");
      return ok ? json({ ok: true }) : json({ error: "unknown device" }, 401);
    } catch (e) {
      console.error(e);
      return json({ error: "server error" }, 500);
    }
  },
};

export class Hub extends DurableObject {
  constructor(ctx, env) {
    super(ctx, env);
    this.sql = ctx.storage.sql;
    this.sql.exec(`
      CREATE TABLE IF NOT EXISTS devices (
        id TEXT PRIMARY KEY, key_hash TEXT UNIQUE NOT NULL, name TEXT NOT NULL, created INTEGER NOT NULL,
        last_seen INTEGER NOT NULL DEFAULT 0, on_since INTEGER NOT NULL DEFAULT 0,
        down_kind TEXT, down_at INTEGER, stats TEXT);
      CREATE TABLE IF NOT EXISTS gaps (device TEXT NOT NULL, start INTEGER NOT NULL, end INTEGER NOT NULL, kind TEXT NOT NULL);
      CREATE INDEX IF NOT EXISTS gaps_by_device ON gaps (device, end);`);
  }
  one(query, ...args) { return this.sql.exec(query, ...args).toArray()[0]; }

  async enroll(name) {
    const id = randomHex(6), key = randomHex(32);
    this.sql.exec("INSERT INTO devices (id, key_hash, name, created) VALUES (?, ?, ?, ?)", id, hex(await sha(key)), name, Date.now());
    return { id, key };
  }

  report(keyHash, name, onForSec, stats) {
    const d = this.one("SELECT * FROM devices WHERE key_hash = ?", keyHash);
    if (!d) return false;
    const now = Date.now();
    // A duration, not a date: the PC's own clock can be wrong. Small drifts keep the known start.
    const said = onForSec >= 0 && onForSec < 1e9 ? now - Math.round(onForSec) * 1000 : d.on_since || now;
    const since = Math.abs(said - d.on_since) < 30_000 ? d.on_since : said;
    const gap = gapBefore(d, since, now);
    if (gap && gap.end > gap.start) {
      this.sql.exec("INSERT INTO gaps (device, start, end, kind) VALUES (?, ?, ?, ?)", d.id, gap.start, gap.end, gap.kind);
      this.sql.exec("DELETE FROM gaps WHERE end < ?", now - 30 * 24 * HOUR);
    }
    this.sql.exec("UPDATE devices SET name = ?, last_seen = ?, on_since = ?, down_kind = NULL, down_at = NULL, stats = ? WHERE id = ?",
      name ?? d.name, now, since, JSON.stringify(stats), d.id);
    return true;
  }

  down(keyHash, kind) {
    const now = Date.now();
    return this.sql.exec("UPDATE devices SET down_kind = ?, down_at = ?, last_seen = ? WHERE key_hash = ?", kind, now, now, keyHash).rowsWritten > 0;
  }

  leave(keyHash) {
    const d = this.one("SELECT id FROM devices WHERE key_hash = ?", keyHash);
    return d ? this.remove(d.id) : false;
  }

  remove(id) {
    this.sql.exec("DELETE FROM gaps WHERE device = ?", id);
    return this.sql.exec("DELETE FROM devices WHERE id = ?", id).rowsWritten > 0;
  }

  status() {
    const now = Date.now();
    const pcs = this.sql.exec("SELECT * FROM devices WHERE last_seen > 0 ORDER BY created").toArray().map(d => {
      const gaps = this.sql.exec("SELECT start, end, kind FROM gaps WHERE device = ? AND end > ? ORDER BY start", d.id, now - 25 * HOUR).toArray();
      const last = this.one("SELECT start, end, kind FROM gaps WHERE device = ? ORDER BY end DESC LIMIT 1", d.id) ?? null;
      return { id: d.id, name: d.name, ...stateOf(d, now), lastSeen: d.last_seen, ...JSON.parse(d.stats ?? "{}"), hours: onByHour(gaps, d, now), lastGap: last };
    });
    return { at: now, pcs };
  }
}
