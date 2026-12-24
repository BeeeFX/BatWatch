// Are my PCs on? One plate per PC with its light, its time and its loads, read from the BatWatch relay.
const SOURCE = "__VIEW_URL__";
const FULL = { maxWidth: "infinity", maxHeight: "infinity" }, LEFT = { maxWidth: "infinity", frameAlign: "leading" };
const HOUR = 3600000, OLD = 35 * 60000, GAP = 8;
const P = (light, dark) => ({ light, dark });
const GROUND = P("#24262B", "#17181B"), PLATE = P("#34373F", "#282A30"), INK = "#F4F5F7", GRAY = "#F4F5F7B8", TRACK = "#F4F5F72E", GREEN = "#4ADE80", AMBER = "#F9BE45";
const STATES = {
  on: { word: "Allumé", color: GREEN }, off: { word: "Éteint", color: GRAY }, sleep: { word: "En veille", color: GRAY },
  unreachable: { word: "Injoignable", color: AMBER },
};
const GAPS = { shutdown: "Arrêt", sleep: "Veille", crash: "Arrêt brutal", internet: "Internet coupé" };
const of = pc => STATES[pc.state] ?? STATES.unreachable;
const settingsOf = ctx => ctx.settings ?? Object.fromEntries(Object.entries(widget.settings).map(([key, s]) => [key, s.default]));

const FORMATS = new Map(), formatOf = (locale, options) => { const key = locale + JSON.stringify(options); if (!FORMATS.has(key)) FORMATS.set(key, new Intl.DateTimeFormat(locale, options)); return FORMATS.get(key); };
const clock = (ctx, ms) => formatOf("fr-FR", { hour: "2-digit", minute: "2-digit", hourCycle: "h23", timeZone: ctx.timeZone }).format(new Date(ms));
const day = (ctx, ms) => formatOf("fr-FR", { day: "2-digit", month: "2-digit", timeZone: ctx.timeZone }).format(new Date(ms));
const when = (ctx, ms, at = "à ") => (day(ctx, ms) === day(ctx, ctx.now) ? at + clock(ctx, ms) : "le " + day(ctx, ms));
const span = ms => (ms < HOUR ? "< 1 h" : ms < 48 * HOUR ? Math.floor(ms / HOUR) + " h" : Math.floor(ms / HOUR / 24) + " j");

// The PCs in order: the one named in Edit Widget, then those that are on.
const pcsOf = ctx => {
  const name = String(settingsOf(ctx).name ?? "").trim().toLowerCase(), rank = p => (name && p.name.toLowerCase() === name ? 0 : p.state === "on" ? 1 : 2);
  return ctx.state.pcs.map((p, i) => ({ p, i })).sort((a, b) => rank(a.p) - rank(b.p) || a.i - b.i).map(x => x.p);
};
const quality = n => (n?.ping == null ? null : n.loss < 1 && n.ping < 40 && n.jitter < 15 ? "Excellente" : n.loss < 4 && n.ping < 90 && n.jitter < 40 ? "Bonne" : n.loss < 15 && n.ping < 180 ? "Moyenne" : "Faible");
const used = d => Math.round(100 * (1 - d.freeGb / d.totalGb));
const loads = pc => { const d = [...(pc.disks ?? [])].sort((a, b) => used(b) - used(a))[0]; return [["CPU", pc.cpu], ["RAM", pc.ram], ["GPU", pc.gpu?.load], [d?.name, d && used(d)]].filter(l => l[0] && l[1] != null); };
// A PC can keep its stats to itself (the settings of BatWatch): then its last 24 hours take their place.
const shows = pc => pc.state === "on" && loads(pc).length > 0;
const pairs = (list, n) => Array.from({ length: Math.ceil(list.length / n) }, (_, i) => list.slice(i * n, i * n + n));
const old = ctx => ctx.now - ctx.state.at > OLD;

const t = (s, font, weight, o = {}) => Text(String(s), { font, weight, color: INK, lineLimit: 1, ...o });
const second = (s, font = 13, o = {}) => t(s, font, "regular", { color: GRAY, ...o });
// The light: a solid square when on, hollow when off, a bar for sleep, a triangle for no news. So it reads with no color too.
const light = pc => { const { color, word } = of(pc), o = { width: 12, height: 12, label: word };
  return pc.state === "on" ? RoundedRectangle({ radius: 4, fill: color, accentable: true, ...o }) : pc.state === "off" ? RoundedRectangle({ radius: 4, stroke: color, lineWidth: 2, ...o })
    : pc.state === "sleep" ? Capsule({ fill: color, ...o, height: 6 }) : Path({ d: [["M", 0.5, 0], ["L", 1, 1], ["L", 0, 1], ["Z"]], fill: color, ...o }); };
const hot = v => (v >= 90 ? AMBER : INK);
const bar = (value, w, h = 6) => ZStack({ align: "leading", width: w, height: h }, Capsule({ fill: TRACK, width: w, height: h }), Capsule({ fill: value >= 90 ? AMBER : GREEN, width: Math.max(h, w * Math.min(100, value) / 100), height: h }));
const load = ([name, value], w, bars = true, unit = "%") => VStack({ align: "leading", spacing: 4, width: w }, HStack({ spacing: 0, width: w }, second(name, 13, LEFT), t(value + unit, 13, "semibold", { monospacedDigit: true, fixedSize: true, color: hot(value) })), bars ? bar(value, w) : null);
// The last 24 hours, 1 mark each: solid when the PC was on.
const strip = (pc, w) => Dots({ data: (pc.hours ?? []).map(v => v ?? 0), columns: 24, gap: 0.3, shape: "rounded", color: GREEN, empty: TRACK, width: w, height: w / 24, label: "Heures allumées sur les dernières 24 h" });
const hoursOn = pc => Math.round((pc.hours ?? []).reduce((s, v) => s + (v ?? 0), 0));
const history = (pc, w) => VStack({ align: "leading", spacing: 8, width: w }, HStack({ width: w }, second("Dernières 24 h", 13, LEFT), t(hoursOn(pc) + " h allumé", 13, "semibold", { fixedSize: true })), strip(pc, w));
const since = (ctx, pc) => "depuis " + when(ctx, pc.since, "");
const net = pc => { const q = quality(pc.net); return pc.state === "on" && q ? q + ", " + pc.net.ping + " ms" : null; };
const refresh = Button({ action: "refresh" }, Icon("arrow-clockwise", { label: "Actualiser", font: 17, style: "bold", color: GRAY, width: 32, height: 32, frameAlign: "topTrailing" }));
// Small and medium have no room for a button: a touch anywhere asks for new data.
const touch = (o, ...kids) => Button({ action: "refresh", ...FULL }, VStack({ align: "leading", spacing: GAP, ...FULL, ...o }, kids));

// How long, or when the PC was last heard of if the widget itself has old data.
const time = (ctx, pc) => (old(ctx) ? "vu " + clock(ctx, ctx.state.at) : span(ctx.now - pc.since));
const name = (pc, font = 13, o = {}) => t(pc.name, font, "semibold", { minScale: 0.7, ...LEFT, ...o });
const plate = (w, h, ...kids) => VStack({ align: "leading", spacing: 0, width: w, height: h, padding: { horizontal: 12, vertical: 10 }, background: PLATE, cornerRadius: h < 50 ? 10 : 16 }, kids);
const gap = () => Spacer({ minLength: 0 });
// 1 line: light, name, time.
const slim = (ctx, pc, w, h) => HStack({ spacing: 6, width: w, height: h, padding: { horizontal: 8 }, background: PLATE, cornerRadius: 10 }, light(pc), name(pc), second(old(ctx) ? clock(ctx, ctx.state.at) : span(ctx.now - pc.since), 13, { fixedSize: true, color: old(ctx) ? AMBER : GRAY }));
// 2 lines: name, then state and time.
const brief = (ctx, pc, w, h, line) => plate(w, h, HStack({ spacing: 8, ...LEFT }, light(pc), name(pc), line ? second(time(ctx, pc), 13, { fixedSize: true }) : null), gap(), second(line && pc.state === "on" ? line : line ? of(pc).word : of(pc).word + " " + time(ctx, pc), 13, { minScale: 0.8, ...LEFT }));
// The same where the name needs the whole width.
const mini = (ctx, pc, w, h) => plate(w, h, name(pc), gap(), HStack({ spacing: 6, ...LEFT }, light(pc), second(time(ctx, pc), 13, LEFT)));
// A narrow column: name, state, and a small table.
const column = (ctx, pc, w, h) => plate(w, h, name(pc), HStack({ spacing: 6, padding: { top: 6 }, ...LEFT }, light(pc), second(time(ctx, pc), 13, LEFT)), gap(),
  shows(pc) ? loads(pc).map(([label, value]) => HStack({ spacing: 0, maxWidth: "infinity" }, second(label, 13, LEFT), t(value + "%", 13, "semibold", { monospacedDigit: true, fixedSize: true, color: hot(value) }))) : second(of(pc).word, 13, { minScale: 0.8, ...LEFT }));
// Half a widget wide: the loads in 2 x 2.
const half = (ctx, pc, w, h) => { const iw = w - 24;
  return plate(w, h, HStack({ spacing: 8, ...LEFT }, light(pc), name(pc), pc.state === "on" ? second(time(ctx, pc), 13, { fixedSize: true }) : null), gap(),
    shows(pc) ? VStack({ align: "leading", spacing: h < 100 ? 4 : 8, width: iw }, pairs(loads(pc), 2).map(r => HStack({ spacing: 6, width: iw, frameAlign: "leading" }, r.map(x => load(x, (iw - 6) / 2, h >= 100)))))
      : [second(of(pc).word + " " + time(ctx, pc), 13, { minScale: 0.8, ...LEFT }), gap(), strip(pc, iw)]); };
// The whole width: 1 line of state, the connection if there is room, the 4 loads side by side, the last 24 hours if there is more room.
const wide = (ctx, pc, w, h) => { const iw = w - 24, on = shows(pc), cw = (iw - 30) / 4;
  return plate(w, h, HStack({ spacing: 8, ...LEFT }, light(pc), name(pc), t(of(pc).word + " " + time(ctx, pc), 13, "semibold", { fixedSize: true, color: of(pc).color })),
    h >= 84 ? [HStack({ spacing: 8, padding: { leading: 20, top: 6 }, ...LEFT }, second(since(ctx, pc), 13, LEFT), net(pc) ? second(net(pc), 13, { fixedSize: true }) : null)] : null, gap(),
    on ? HStack({ spacing: 10, width: iw, frameAlign: "leading" }, loads(pc).map(x => load(x, cw))) : null, on && h >= 112 ? gap() : null, !on || h >= 112 ? strip(pc, iw) : null); };

const tile = ([label, value], w, h) => plate(w, h, second(label, w < 120 && h > 66 ? 13 : 15, LEFT), gap(), t(value + "%", w < 120 && h > 66 ? 13 : 17, "bold", { color: hot(value), contentTransition: "numericText", ...LEFT }), h >= 66 ? [gap(), bar(value, w - 24)] : null);
const tiles = (pc, w, h) => VStack({ spacing: GAP, align: "leading", width: w, height: h }, pairs(loads(pc), 2).map(r => HStack({ spacing: GAP }, r.map(x => tile(x, (w - GAP) / 2, (h - GAP) / 2)))));
const disks = (pc, w, h) => { const list = (pc.disks ?? []).slice(0, 3);
  return list.length ? plate(w, h ?? 40 + list.length * 24, second("Disques", 13, LEFT), list.map(d => [gap(), HStack({ spacing: 8, width: w - 24 }, t(d.name, 13, "semibold", { width: 24, frameAlign: "leading" }), bar(used(d), w - 176), second(d.freeGb + " Go libres", 13, { width: 112, frameAlign: "trailing" }))])) : null; };
const cut = (ctx, pc, w, who) => { const g = pc.lastGap; return plate(w, 60, second(who ? "Dernière coupure, " + pc.name : "Dernière coupure", 13, { minScale: 0.7, ...LEFT }), gap(), t(g ? (GAPS[g.kind] ?? "Coupure") + " " + when(ctx, g.start) + ", " + span(g.end - g.start) : "Aucune pour le moment", 13, "semibold", LEFT)); };
// 1 PC alone: its state in large, then its loads.
const hero = (ctx, pc, size) => VStack({ align: "leading", spacing: 4, padding: { leading: 4 }, ...LEFT }, t(of(pc).word, size, "bold", { color: pc.state === "off" || pc.state === "sleep" ? INK : of(pc).color, accentable: true, minScale: 0.6, ...LEFT }),
  second(old(ctx) ? time(ctx, pc) : since(ctx, pc), 15, { minScale: 0.7, color: old(ctx) ? AMBER : GRAY, ...LEFT }));
const alone = (ctx, pc, w, again) => VStack({ align: "leading", spacing: GAP, width: w, height: 326 },
  HStack({ spacing: 8, width: w, height: 32, padding: { leading: 4 } }, light(pc), name(pc, w < 300 ? 15 : 17), again),
  HStack({ spacing: 8, height: 64, width: w, align: "bottom" }, hero(ctx, pc, 34), net(pc) ? VStack({ align: "trailing", spacing: 6, padding: { trailing: 4 } }, t(quality(pc.net), 15, "semibold", { fixedSize: true }), second("Ping " + pc.net.ping + " ms", 15, { fixedSize: true })) : null),
  shows(pc) ? tiles(pc, w, 146) : disks(pc, w, 146) ?? [cut(ctx, pc, w), gap()], plate(w, 60, history(pc, w - 24)));

widget = {
  layout: 2,
  settings: { name: { title: "Nom du PC à afficher", type: "text", default: "" } },
  initialState: { pcs: [], at: 0 },
  refreshMinutes: 15,
  async load(ctx) {
    const r = await fetch(SOURCE);
    if (!r.ok) throw new Error("HTTP " + r.status + " for the relay: " + (await r.text()).slice(0, 200));
    const j = await r.json();
    if (!Array.isArray(j.pcs)) throw new Error("no list of PCs");
    ctx.state.pcs = j.pcs.filter(p => p && p.name && p.since > 0).slice(0, 6);
    ctx.state.at = ctx.now;
  },
  // The hours on move on by themselves, and old data says so, also when iOS comes late.
  timeline: ctx => [ctx.state.at + OLD + 1000, ...[1, 2, 3, 4, 6, 8, 12].map(h => ctx.now + h * HOUR)].filter(at => at > ctx.now).sort((a, b) => a - b).map(at => ({ at, state: {} })),
  actions: { async refresh(ctx) { await widget.load(ctx); } },
  render(ctx) {
    const pcs = pcsOf(ctx), f = ctx.family, w = ctx.width - 32, H = ctx.height - 32, pc = pcs[0], n = pcs.length, on = pcs.filter(p => p.state === "on").length;
    const root = { containerBackground: { linear: [GROUND, GROUND] }, tint: GREEN, color: INK, align: "leading", spacing: 0, ...FULL };
    if (!pc) return VStack({ ...root, align: "center", spacing: 8 }, Icon("desktop-tower", { font: 40, style: "duotone", color: INK, fill: GREEN, label: "" }),
      t(ctx.loadError ? "Relais injoignable" : ctx.state.at ? "Aucun PC installé" : "Recherche des PC", f === "small" ? 13 : 20, "semibold"), refresh);
    // Every PC shows at once: rows and columns share the room that the size has.
    const grid = (cols, room, width, draw) => { const rows = pairs(pcs, cols), h = (room - GAP * (rows.length - 1)) / rows.length, cw = (width - GAP * (cols - 1)) / cols;
      return VStack({ align: "leading", spacing: GAP, width, height: room }, rows.map(r => HStack({ spacing: GAP, width, height: h, frameAlign: "leading" }, r.map(p => draw(ctx, p, cw, h))))); };
    const top = n === 1 ? HStack({ spacing: 8, height: 20, padding: { leading: 4 }, ...LEFT }, light(pc), name(pc, 15)) : null, ping = pc.state === "on" && pc.net?.ping != null ? "Ping " + pc.net.ping + " ms" : "";
    // 1 PC in the small size: state, ping, since when, and its 4 loads.
    if (f === "small" && n === 1 && shows(pc)) return VStack(root, touch({ spacing: 0 }, top, gap(),
      HStack({ spacing: 4, align: "baseline", padding: { horizontal: 4 }, ...LEFT }, t(of(pc).word, 20, "bold", { color: of(pc).color, accentable: true, ...LEFT }), pc.net?.ping != null ? second(pc.net.ping + " ms", 13, { fixedSize: true }) : null),
      second(old(ctx) ? time(ctx, pc) : since(ctx, pc), 13, { color: old(ctx) ? AMBER : GRAY, padding: { leading: 4 }, ...LEFT }), gap(),
      VStack({ align: "leading", spacing: 4, padding: { leading: 4, bottom: 4 } }, pairs(loads(pc), 2).map(r => HStack({ spacing: 10 }, r.map(x => load(x, (w - 18) / 2, true, "")))))));
    if (f === "small") return VStack(root, n === 1 ? touch({ spacing: 0 }, top, gap(), hero(ctx, pc, 28), gap(), VStack({ padding: { leading: 4, bottom: 4 }, ...LEFT }, ping ? second(ping, 15, LEFT) : second(hoursOn(pc) + " h allumé / 24", 13, LEFT)))
      : touch({}, grid(1, H, w, n === 2 ? brief : (c, p, pw, ph) => slim(c, p, pw, ph))));
    if (f === "medium") return VStack(root, touch({}, n === 1 ? HStack({ spacing: 12, ...FULL }, VStack({ align: "leading", spacing: 0, ...FULL }, top, gap(), hero(ctx, pc, 28), gap(), second(ping, 15, { padding: { leading: 4, bottom: 4 }, ...LEFT })),
        shows(pc) ? tiles(pc, 160, H) : VStack({ spacing: GAP }, cut(ctx, pc, 180), plate(180, H - 68, second(hoursOn(pc) + " h allumé sur 24", 13, LEFT), gap(), strip(pc, 156))))
      : n === 2 ? grid(2, H, w, half) : n === 3 ? grid(3, H, w, column) : grid(n > 4 ? 3 : 2, H, w, n > 4 ? mini : (c, p, pw, ph) => brief(c, p, pw, ph, loads(p).slice(0, 2).map(([label, value]) => label + " " + value + "%").join("  ") || of(p).word))));
    if (n === 1) {
      const c = f === "extraWide" ? (w - 16) / 2 : w, before = pc.state === "on" ? [disks(pc, c), shows(pc) || f === "extraWide" ? cut(ctx, pc, c) : null] : !loads(pc).length ? [f === "extraWide" ? cut(ctx, pc, c) : null] : [f === "extraWide" ? cut(ctx, pc, c) : null, second("Avant la coupure", 13, { padding: { leading: 4 }, ...LEFT }), tiles(pc, c, 126)];
      if (f === "extraWide") return HStack({ ...root, spacing: 16, align: "top" }, alone(ctx, pc, c, null), VStack({ align: "trailing", spacing: GAP, width: c }, refresh, before));
      return f === "large" ? VStack(root, alone(ctx, pc, w, refresh)) : VStack({ ...root, spacing: GAP }, alone(ctx, pc, w, refresh), before, gap());
    }
    if (f === "extraWide" && n < 4) { const c = (w - 16 * (n - 1)) / n; return HStack({ ...root, spacing: 16, align: "top" }, pcs.map((p, i) => alone(ctx, p, c, i === n - 1 ? refresh : null))); }
    const head = HStack({ height: 32, spacing: 8, padding: { leading: 4 }, maxWidth: "infinity" }, t(old(ctx) ? "Vu à " + clock(ctx, ctx.state.at) : on + (on > 1 ? " allumés sur " : " allumé sur ") + n, 17, "semibold", { color: old(ctx) ? AMBER : INK, ...LEFT }), refresh), room = H - 32;
    if (f === "extraWide") return VStack(root, head, grid(n > 4 ? 3 : 2, room, w, n > 4 ? half : wide));
    if (f === "extraLarge" && n === 2) return VStack({ ...root, spacing: GAP }, head, grid(1, 330, w, wide), pcs.map(p => cut(ctx, p, w, true)), gap());
    return VStack(root, head, grid(n > 4 ? 2 : 1, room, w, n > 4 ? half : wide));
  },
  extraWide: ctx => widget.render(ctx),
  lockScreen: {
    circular: ctx => { const pcs = pcsOf(ctx), on = pcs.filter(p => p.state === "on").length;
      return pcs.length > 1 ? VStack({ spacing: 0 }, Icon("power", { font: 17, style: "bold", label: "" }), Text(on + "/" + pcs.length, { font: 17, weight: "bold", lineLimit: 1, minScale: 0.6 }))
        : VStack({ spacing: 0 }, Icon(pcs[0] ? of(pcs[0]).icon : "power", { font: 20, style: "bold", label: "" }), Text(!pcs[0] ? "PC" : pcs[0].state === "on" ? "On" : "Off", { font: 15, weight: "semibold", lineLimit: 1, minScale: 0.6 })); },
    rectangular: ctx => { const pcs = pcsOf(ctx), say = p => p.name + " : " + of(p).word.toLowerCase(), o = { font: 15, lineLimit: 1, minScale: 0.7, ...LEFT };
      if (pcs.length > 3) { const on = pcs.filter(p => p.state === "on"), off = pcs.filter(p => p.state !== "on"), names = l => l.length > 2 ? l[0].name + " +" + (l.length - 1) : l.map(p => p.name).join(", ");
        return VStack({ align: "leading", spacing: 0, ...LEFT }, Text(on.length + " sur " + pcs.length + " allumés", { ...o, weight: "semibold" }), on.length ? Text("On : " + names(on), { ...o, minScale: 0.5 }) : null, off.length ? Text("Off : " + names(off), { ...o, minScale: 0.5 }) : null); }
      return VStack({ align: "leading", spacing: 0, ...LEFT }, Text(pcs[0] ? say(pcs[0]) : "Mes PC", { ...o, weight: "semibold" }),
        pcs.length > 1 ? pcs.slice(1, 3).map(p => Text(say(p), o)) : Text(pcs[0] ? "depuis " + when(ctx, pcs[0].since, "") : "Aucun PC installé", o),
        pcs.length === 1 && pcs[0].state === "on" ? Text(loads(pcs[0]).slice(0, 2).map(([label, value]) => label + " " + value + " %").join(" · ") || "En ligne", o) : null); },
    inline: ctx => { const pcs = pcsOf(ctx), on = pcs.filter(p => p.state === "on").length;
      return Text(!pcs.length ? "Aucun PC installé" : pcs.length > 1 ? on + " PC sur " + pcs.length + " allumés" : "PC " + of(pcs[0]).word.toLowerCase()); },
  },
};
