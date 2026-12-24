<img src="docs/icone.png" width="96" alt="">

# BatWatch

Voir depuis un widget Claude sur iPhone si mes PC Windows sont allumés et en ligne : depuis quand, qualité de la
connexion, CPU, RAM, GPU et disques.

![Le widget avec 1, 2, 3 et 4 PC](docs/apercu.png)

    PC (service Windows)  --chaque minute-->  relais (Cloudflare Worker)  <--lecture--  widget Claude

| Dossier | Contenu |
|---|---|
| `agent/` | Le service Windows, son icône près de l'horloge et son installateur, en un seul exe (C#, .NET Framework 4.8, déjà présent dans Windows 10 et 11) |
| `relay/` | Le relais : dernier état de chaque PC et historique des coupures |
| `widget/` | Le widget iPhone, sans l'adresse du relais |
| `secrets/` | Créé sur ta machine, jamais publié : code d'installation, adresse lue par le widget, clé qui signe les mises à jour |

## Installer
### [⬇ Télécharger l'installateur Windows](https://github.com/BeeeFX/BatWatch/releases/latest/download/BatWatch-Setup.exe)

Lance `BatWatch-Setup.exe` : il te guide. L'exe n'est pas signé auprès de Microsoft, donc Windows peut afficher un
avertissement (« Informations complémentaires », puis « Exécuter quand même »).

<img src="docs/installateur.png" width="430" alt="L'installateur : première installation, ou j'ai déjà un code">

**Première installation.** Il faut Windows 10 ou 11, un iPhone avec iOS 26.4 ou plus et l'app Claude, un compte Cloudflare et un compte
GitHub (gratuits).
1. L'installateur ouvre Cloudflare, qui crée ton relais personnel. Garde les choix proposés.
2. Colle l'adresse de ce relais dans l'installateur. Il s'y relie tout seul.
3. Copie la demande pour Claude et colle-la dans l'app Claude : elle crée le widget avec ton adresse.

Chacun a son propre relais : personne d'autre ne voit tes PC.

### Ajouter un PC
Sur un PC déjà installé, ouvre BatWatch dans le menu Démarrer et clique sur « Copier le code d'installation ». Sur le nouveau,
lance l'installateur, choisis « J'ai déjà un code » et colle-le. Garde ce code pour toi.

### Sans l'installateur, en ligne de commande
Avec Node.js, `wrangler` et ce dépôt cloné :

    wrangler login
    node relay/setup.mjs      # met le relais en ligne et crée secrets/, avec le code d'installation
    node widget/fill.mjs      # écrit widget/widget.js avec l'adresse de ce relais

## Mises à jour
BatWatch s'appelait PowerTracker jusqu'à la version 1.2 : l'installateur reprend ses réglages et le remplace.

Chaque PC cherche une nouvelle version sur GitHub 5 minutes après le démarrage, puis toutes les 6 heures. Il n'installe
qu'une version signée par la clé de `secrets/update-key.pem`. Si la nouvelle version ne démarre pas, l'ancienne est remise.

Publier une version : augmenter `<Version>` dans `agent/BatWatch.csproj`, valider et pousser, puis

    node release.mjs --publish

**Garder une copie de `secrets/update-key.pem`.** Sans elle, les PC installés n'acceptent plus aucune mise à jour.
Un fork doit changer l'adresse dans `agent/Updater.cs` et créer sa propre clé (`node release.mjs --new-key`).

## Comment l'état est décidé (`relay/src/logic.js`)
- Le PC prévient avant un arrêt ou une veille : « Éteint » ou « En veille ».
- Plus de nouvelles depuis 3 minutes : « Injoignable ». À son retour, la durée de fonctionnement dit si c'était
  internet (le PC est resté allumé) ou un arrêt brutal (il a redémarré).

## Tests
`cd relay && npm test` vérifie ces règles. `BatWatch.exe probe | more` affiche ce que le PC sait mesurer.
