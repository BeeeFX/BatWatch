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

// The install code lets a PC in, the view id lets the widget read. Two ways to have them:
// as secrets of the Worker (setup.mjs), or made here once, for the first installer that asks (/v1/claim).

// Routes:
//   GET    /                 a page for the person who has just put this relay online
//   POST   /v1/claim         nobody      -> the two codes, only once and only if there are none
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
    const allowed = async (code, given) => same(given, env[code] ?? (await hub.codes())?.[code]);
    try {
      if (req.method === "GET" && pathname.startsWith("/s/")) {
        if (!(await allowed("VIEW_ID", pathname.slice(3)))) return json({ error: "not found" }, 404);
        return json(await hub.status());
      }
      if (req.method === "GET" && pathname === "/") return welcome(new URL(req.url).origin, !env.INSTALL_CODE && !(await hub.codes()));
      if (req.method === "POST" && pathname === "/v1/claim") {
        const codes = env.INSTALL_CODE ? null : await hub.claim();
        return codes ? json(codes) : json({ error: "already claimed" }, 409);
      }
      const installer = () => allowed("INSTALL_CODE", bearer(req));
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

      if (pathname === "/v1/enroll") {
        const viewId = env.VIEW_ID ?? (await hub.codes())?.VIEW_ID;
        return json({ ...(await hub.enroll(cleanName(body?.name) ?? "PC")), viewId });
      }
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

const welcome = (origin, free) => new Response(`<!doctype html><html lang="fr"><meta charset="utf-8"><meta name="viewport" content="width=device-width">
<meta name="robots" content="noindex"><title>Relais PowerTracker</title>
<style>body{margin:0;min-height:100vh;display:grid;place-items:center;background:#24262b;color:#f4f5f7;font:17px/1.5 system-ui}
main{max-width:30rem;padding:2rem}h1{font-size:1.6rem;margin:0 0 .5rem}p{color:#c9ccd4}
input{width:100%;box-sizing:border-box;padding:.8rem;border:0;border-radius:10px;background:#34373f;color:#fff;font:inherit}
button{margin-top:.8rem;padding:.7rem 1.2rem;border:0;border-radius:10px;background:#4ade80;color:#0b2a17;font:600 1rem system-ui;cursor:pointer}</style>
<main>${free ? `<h1>Ton relais est prêt</h1><p>Copie cette adresse, puis colle-la dans l'installateur de PowerTracker, sur ton PC.</p>
<input readonly value="${origin}" onfocus="this.select()" aria-label="Adresse du relais">
<button onclick="navigator.clipboard.writeText('${origin}');this.textContent='Copiée'">Copier l'adresse</button>`
: `<h1>Ce relais est déjà relié</h1><p>Pour ajouter un PC, utilise ton code d'installation.</p>`}</main></html>`,
{ headers: { "content-type": "text/html; charset=utf-8", "cache-control": "no-store" } });

export class Hub extends DurableObject {
  constructor(ctx, env) {
    super(ctx, env);
    this.sql = ctx.storage.sql;
    this.sql.exec(`
      CREATE TABLE IF NOT EXISTS devices (
        id TEXT PRIMARY KEY, key_hash TEXT UNIQUE NOT NULL, name TEXT NOT NULL, created INTEGER NOT NULL,
        last_seen INTEGER NOT NULL DEFAULT 0, on_since INTEGER NOT NULL DEFAULT 0,
        down_kind TEXT, down_at INTEGER, stats TEXT);
      CREATE TABLE IF NOT EXISTS codes (name TEXT PRIMARY KEY, value TEXT NOT NULL);
      CREATE TABLE IF NOT EXISTS gaps (device TEXT NOT NULL, start INTEGER NOT NULL, end INTEGER NOT NULL, kind TEXT NOT NULL);
      CREATE INDEX IF NOT EXISTS gaps_by_device ON gaps (device, end);`);
  }
  one(query, ...args) { return this.sql.exec(query, ...args).toArray()[0]; }

  /** The codes made by claim(), or null. */
  codes() {
    const rows = this.sql.exec("SELECT name, value FROM codes").toArray();
    return rows.length ? Object.fromEntries(rows.map(r => [r.name, r.value])) : null;
  }

  claim() {
    if (this.codes()) return null;
    for (const name of ["INSTALL_CODE", "VIEW_ID"]) this.sql.exec("INSERT INTO codes (name, value) VALUES (?, ?)", name, randomHex(24));
    return this.codes();
  }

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
