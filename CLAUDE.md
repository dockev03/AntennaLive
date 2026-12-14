# CLAUDE.md

**AntennaLive** : logiciel studio radio pour le direct (Windows 11). Conducteur A/B, cart wall, cartoucheur au fader start Behringer X32, liens AzuraCast (H24) et OnAir-Desk (écran studio maison).

## Démarrage de session (économie de contexte)
Lire : ce fichier, la note mémoire d'avancement, la ligne de l'étape en cours dans `docs/ROADMAP.md`, puis **uniquement** le fichier `docs/features/<module>.md` concerné et le doc de référence touché. Ne jamais relire tout `docs/` ni les sources xlsx/pdf.

| Doc | Quand |
|---|---|
| `docs/ARCHITECTURE.md` | projets, threads audio, modèle de données |
| `docs/UI.md` | écrans (maquette : l'UI finale doit y ressembler) |
| `docs/INTEGRATIONS.md` | X32 OSC, AzuraCast, OnAir-Desk, webhooks |
| `docs/DECISIONS.md` | ADR + questions ouvertes |
| `docs/GLOSSARY.md` | vocabulaire radio |

Conflit : règles ci-dessous > ADR > ARCHITECTURE > ce fichier. Signaler, ne pas trancher seul.

## Stack
.NET 10, C#, WPF + CommunityToolkit.Mvvm, NAudio (ASIO, WASAPI secours), SQLite WAL + Dapper, Serilog, xUnit. Appli **légère** : pas de framework lourd.

## Règles non négociables
1. **L'antenne d'abord** : rien (UI, réseau, base, logs) ne bloque le thread audio. Pas d'alloc, IO ni lock long dans le callback.
2. **Intégrations optionnelles** (X32, AzuraCast, OnAir-Desk) : panne = voyant d'état + mode dégradé, jamais d'impact antenne. Chacune a un simulateur pour les tests.
3. Secrets chiffrés DPAPI, jamais en clair, jamais dans un log ni un commit.
4. **Aucun nouveau paquet NuGet sans accord** (justification + licence dans le plan).

## Conventions
- Code et identifiants en anglais ; commits, PR et `docs/` en français. Pas de tiret cadratin dans la doc.
- Nullable, `TreatWarningsAsErrors`, `async` + `CancellationToken` partout hors moteur audio.
- Temps : `TimeSpan`/échantillons, horloge injectée (`IClock`). Un test par règle de timing.
- Citer les IDs de fonctionnalité (`CON-05`) dans commits et PR. Textes UI en `.resx`.

## Méthode
1. Étape = ligne de `docs/ROADMAP.md`, ≤ 3 fonctionnalités, une session, une PR. Trop gros : proposer un redécoupage.
2. **Avant de coder** : plan court (fichiers, tests, paquets) et attendre l'accord.
3. Petits commits, build vert, pas de refactor hors périmètre, pas d'anticipation.
4. Info manquante : demander, ne pas inventer. Question ouverte de `DECISIONS.md` touchée : la poser à ce moment-là.
5. **OnAir-Desk** : si une étape exige de modifier OnAir-Desk (🔗), donner un **prompt prêt à coller** dans une session sur son dépôt (contexte, contrat d'API exact, critères d'acceptation), et tenir le contrat à jour dans `docs/api/`.
6. **Fin d'étape** : `dotnet build`, `dotnet test`, `dotnet format --verify-no-changes` verts ; ROADMAP cochée ; docs/ADR mis à jour si décision ; puis en bref :
   - **fait / reste** ;
   - **conso** via `get_session` (durée, tokens, coût, contexte) + demander le % de quota (cible : 10 % du quota hebdo par jour) ; suivi en mémoire, jamais dans le dépôt ;
   - **modèle recommandé** pour l'étape suivante (économique : UI, CRUD, doc ; plus capable : étapes 🧠, bugs difficiles) ;
   - **prompt de l'étape suivante** prêt à coller.
7. **Continuité** : mettre à jour la note mémoire d'avancement (étape, branche, PR, décisions, prochaine action).

## Git
- Branches `feature/etape-NNx-sujet`, `fix/sujet`, `docs/sujet` ; jamais réutilisées après fusion.
- Conventional Commits en français. **Aucune mention d'IA** (ni `Co-Authored-By`, ni session).
- Claude ouvre la PR vers `main` et la fusionne (squash) quand toutes les vérifications sont vertes. Jamais de test désactivé ni de fusion forcée.
- Tag `v0.N.0` à la fin de chaque lot MVP fusionné (`v1.0.0` après la recette 09).

## Commandes
```bash
dotnet build
dotnet test
dotnet run --project src/AntennaLive.App
```
