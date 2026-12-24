// Makes a new version of BatWatch, as an MSI, and puts it on GitHub Releases, where every installed PC finds it.
//   node release.mjs            build and sign into dist/
//   node release.mjs --publish  the same, then create the GitHub release (needs `gh`)
// The version comes from agent/BatWatch.csproj. Raise it first.
import { execFileSync } from "node:child_process";
import { createHash, createPublicKey, generateKeyPairSync, sign } from "node:crypto";
import { copyFileSync, existsSync, mkdirSync, readFileSync, writeFileSync } from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const root = path.dirname(fileURLToPath(import.meta.url)), at = (...p) => path.join(root, ...p);
const run = (cmd, ...args) => execFileSync(cmd, args, { cwd: root, stdio: "inherit" });

// The private key never leaves secrets/. PCs accept only versions signed with it, whoever controls the download.
const keyFile = at("secrets", "update-key.pem"), publicFile = at("agent", "UpdateKey.cs");
if (!existsSync(keyFile)) {
  if (existsSync(publicFile) && !process.argv.includes("--new-key"))
    throw new Error("secrets/update-key.pem is missing. Installed PCs trust only that key: restore it from a backup. With --new-key they must all be installed again.");
  mkdirSync(at("secrets"), { recursive: true });
  writeFileSync(keyFile, generateKeyPairSync("rsa", { modulusLength: 3072 }).privateKey.export({ type: "pkcs8", format: "pem" }));
}
const key = readFileSync(keyFile, "utf8"), jwk = createPublicKey(key).export({ format: "jwk" }), b64 = s => Buffer.from(s, "base64url").toString("base64");
writeFileSync(publicFile, `namespace BatWatch
{
    /// <summary>Written by release.mjs: the public half of the key that signs updates.</summary>
    internal static class UpdateKey
    {
        public const string Modulus = "${b64(jwk.n)}";
        public const string Exponent = "${b64(jwk.e)}";
    }
}
`);

const version = readFileSync(at("agent", "BatWatch.csproj"), "utf8").match(/<Version>(\d+\.\d+\.\d+)<\/Version>/)[1];
run("dotnet", "build", "agent", "-c", "Release", "-o", "agent/bin/out", "--nologo", "-v", "q", "--no-incremental");
run("dotnet", "build", "installer", "-c", "Release", "-o", "installer/bin/out", "--nologo", "-v", "q", "--no-incremental",
  `-p:AppVersion=${version}`, `-p:AppExe=${at("agent", "bin", "out", "BatWatch.exe")}`);
mkdirSync(at("dist"), { recursive: true });
const setup = at("dist", "BatWatch-Setup.msi");
copyFileSync(at("installer", "bin", "out", "BatWatch-Setup.msi"), setup);
const sha256 = createHash("sha256").update(readFileSync(setup)).digest("hex");
const signature = sign("sha256", Buffer.from(`BatWatch ${version} ${sha256}`), key).toString("base64");
writeFileSync(at("dist", "update.json"), JSON.stringify({ version, sha256, signature }, null, 2) + "\n");
console.log(`Version ${version}: dist/BatWatch-Setup.msi`);
if (process.argv.includes("--publish"))
  run("gh", "release", "create", "v" + version, "dist/BatWatch-Setup.msi", "dist/update.json", "--title", "BatWatch " + version, "--generate-notes");
