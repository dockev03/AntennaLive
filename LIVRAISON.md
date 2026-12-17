# Correctif CI de l'étape 10a

À ajouter sur la branche de la PR 10a : `feature/etape-10a-mixage-interne`. 3 fichiers à copier en conservant leurs chemins relatifs. Ne pas copier ce fichier.

- `tests/AntennaLive.App.Tests/RundownWindowTests.cs` : le test des fenêtres réelles ne tourne plus en même temps que les autres. Limite de 60 s par phase, avec le nom de la phase en cas de dépassement, au lieu de 60 s pour l'ensemble.
- `tests/AntennaLive.App.Tests/FaderStartWindowChecks.cs` : attend que le départ au fader soit publié, au lieu d'un délai fixe de 100 ms.
- `src/AntennaLive.App/FaderStartService.cs` : lecture du départ publié (`PlanOf`), sans changement de comportement.

Vérifications : build Release sans avertissement, 582 tests réussis, format vert. Sous charge (2 cœurs, machine saturée, rendu logiciel), le test des fenêtres passe 6 fois sur 6.

Fragilité connue, non traitée : `LinkedPairStartsOnlyThePlayerOfTheOddChannel` (pause fixe de 150 ms) a échoué 1 fois sur 6 sous cette charge.

Message de commit proposé : `test(app): isoler le test des fenêtres réelles et attendre le départ au fader`
