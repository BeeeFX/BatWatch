<img src="docs/icon.png" width="96" alt="">

# BatWatch

See from a Claude widget on your iPhone whether your Windows PCs are on and online: since when, how good the
connection is, and the load of the CPU, RAM, GPU and disks.

![The widget with 1, 2, 3 and 4 PCs](docs/widget.png)

    PC (Windows service)  --every minute-->  relay (Cloudflare Worker)  <--reads--  Claude widget

The relay answers when a PC is off. Everyone has their own, so nobody else sees your PCs.

## Install
### [⬇ Download the Windows installer](https://github.com/BeeeFX/BatWatch/releases/latest/download/BatWatch-Setup.exe)

Run `BatWatch-Setup.exe` and follow it. The exe is not signed with a Microsoft-trusted certificate, so Windows may show a warning
("More info", then "Run anyway"). The installer and the widget are in French for now.

<img src="docs/installer.png" width="430" alt="The installer: first installation, or I already have a code">

### First installation
You need Windows 10 or 11, an iPhone with iOS 26.4 or later and the Claude app, and free Cloudflare and GitHub accounts.

1. Choose **Première installation**. The installer opens Cloudflare, which creates your own relay. Keep the suggested choices.
2. Paste the address of that relay into the installer. It links itself to it.
3. Copy the request for Claude and paste it into the Claude app, which makes the widget with your address.

<a id="ajouter-un-pc"></a>
### Add a PC
On a PC that has BatWatch, open it from the Start menu and click **Copier le code d'installation**. On the new one, run the
installer, choose **J'ai déjà un code** and paste it. Keep this code to yourself.

### Without the installer
With Node.js, `wrangler` and a clone of this repository:

    wrangler login
    node relay/setup.mjs      # puts the relay online and creates secrets/, with the install code
    node widget/fill.mjs      # writes widget/widget.js with the address of that relay

## Reading the widget
| Mark | State |
|---|---|
| Solid green square | On |
| Hollow square | Shut down |
| Gray bar | Asleep |
| Amber triangle | Unreachable: no news for 3 minutes |

A PC announces a shutdown or a sleep before it happens. When an unreachable PC comes back, its uptime tells whether only the
internet was cut (it stayed on) or it went down abruptly (it started again). The rules are in `relay/src/logic.js`.

iOS decides when a widget refreshes, usually every 15 to 60 minutes. Touch the widget to refresh it at once.

## Updates
Each PC looks for a new version on GitHub 5 minutes after it starts, then every 6 hours. It installs only a version signed with
the key in `secrets/update-key.pem`. If the new version does not start, the old one is put back.

BatWatch was called PowerTracker up to version 1.2. The installer takes over its settings and replaces it.

## What is where
| Folder | Content |
|---|---|
| `agent/` | The Windows service, its icon by the clock and its installer, in one small exe (C#, .NET Framework 4.8, already part of Windows 10 and 11) |
| `relay/` | The relay: last state of each PC, and the history of its interruptions |
| `widget/` | The iPhone widget, without the address of a relay |
| `secrets/` | Created on your machine and never committed: install code, address that the widget reads, key that signs the updates |

## Develop
- `cd relay && npm test` checks the rules for the states.
- `BatWatch-Setup.exe probe | more` prints what a PC can measure.
- To release a version, raise `<Version>` in `agent/BatWatch.csproj`, commit, push, then run `node release.mjs --publish`.

**Keep a backup of `secrets/update-key.pem`.** Without it, installed PCs accept no more updates. A fork must change the address in
`agent/Updater.cs` and make its own key with `node release.mjs --new-key`.
