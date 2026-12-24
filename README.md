# PowerTracker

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

## Mettre en place son propre relais
Il faut Node.js et un compte Cloudflare gratuit.

    npm install -g wrangler
    wrangler login
    node relay/setup.mjs      # met le relais en ligne et crée secrets/
    node widget/fill.mjs      # écrit widget/widget.js avec l'adresse de ce relais

Le widget se publie ensuite depuis Claude, avec `widget.js` et `widget.json`.

## Ajouter un PC
Télécharger `PowerTracker.exe` depuis les [Releases](https://github.com/BeeeFX/PowerTracker/releases/latest), le lancer,
et coller le code de `secrets/code-installation.txt`. L'exe n'est pas signé auprès de Microsoft : Windows peut afficher un avertissement.

## Mises à jour
Chaque PC cherche une nouvelle version sur GitHub 5 minutes après le démarrage, puis toutes les 6 heures. Il n'installe
qu'une version signée par la clé de `secrets/update-key.pem`. Si la nouvelle version ne démarre pas, l'ancienne est remise.

Publier une version : augmenter `<Version>` dans `agent/PowerTracker.csproj`, valider et pousser, puis

    node release.mjs --publish

**Garder une copie de `secrets/update-key.pem`.** Sans elle, les PC installés n'acceptent plus aucune mise à jour.
Un fork doit changer l'adresse dans `agent/Updater.cs` et créer sa propre clé (`node release.mjs --new-key`).

## Comment l'état est décidé (`relay/src/logic.js`)
- Le PC prévient avant un arrêt ou une veille : « Éteint » ou « En veille ».
- Plus de nouvelles depuis 3 minutes : « Injoignable ». À son retour, la durée de fonctionnement dit si c'était
  internet (le PC est resté allumé) ou un arrêt brutal (il a redémarré).

## Tests
`cd relay && npm test` vérifie ces règles. `PowerTracker.exe probe | more` affiche ce que le PC sait mesurer.
