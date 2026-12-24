// Fills the address of your own relay into the widget: widget.template.* -> widget.js and widget.json (never committed).
import { readFileSync, writeFileSync } from "node:fs";
const url = readFileSync(new URL("../secrets/adresse-widget.txt", import.meta.url), "utf8").trim();
for (const [from, to] of [["widget.template.js", "widget.js"], ["widget.template.json", "widget.json"]])
  writeFileSync(new URL(to, import.meta.url), readFileSync(new URL(from, import.meta.url), "utf8").replaceAll("__VIEW_URL__", url).replaceAll("__RELAY_HOST__", new URL(url).host));
