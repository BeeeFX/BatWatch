// Puts the relay online on the Cloudflare account that wrangler is signed in to.
// The first run makes the two secrets and keeps them in ../secrets (never committed). Later runs reuse them.
import { execSync } from "node:child_process";
import { randomBytes } from "node:crypto";
import { existsSync, mkdirSync, readFileSync, writeFileSync } from "node:fs";
import { fileURLToPath } from "node:url";
import path from "node:path";

const here = path.dirname(fileURLToPath(import.meta.url));
const dir = path.join(here, "..", "secrets");
const file = path.join(dir, "relay.json");
mkdirSync(dir, { recursive: true });
if (!existsSync(file)) {
  const id = () => randomBytes(24).toString("base64url");
  writeFileSync(file, JSON.stringify({ INSTALL_CODE: id(), VIEW_ID: id() }));
}
// A relay that is online under another name than the one in wrangler.jsonc keeps it, and so its address and its data.
const nameFile = path.join(dir, "worker-name.txt");
const name = existsSync(nameFile) ? " --name " + readFileSync(nameFile, "utf8").trim() : "";
const run = cmd => execSync(cmd, { cwd: here, encoding: "utf8", stdio: ["ignore", "pipe", "inherit"] });
const out = run("wrangler deploy" + name);
console.log(out);
run(`wrangler secret bulk "${file}"${name}`);
const url = out.match(/https:\/\/\S+\.workers\.dev/)?.[0];
if (!url) throw new Error("Pas d'adresse workers.dev dans la réponse de wrangler");
const { INSTALL_CODE, VIEW_ID } = JSON.parse(readFileSync(file, "utf8"));
writeFileSync(path.join(dir, "code-installation.txt"), `${url}/#${INSTALL_CODE}\n`);
writeFileSync(path.join(dir, "adresse-widget.txt"), `${url}/s/${VIEW_ID}\n`);
console.log("Code d'installation des PC : secrets/code-installation.txt");
