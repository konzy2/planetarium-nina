# Planetarium pour N.I.N.A.

Plugin privé pour N.I.N.A. **3.2** : les cibles enregistrées sur [planetarium.konzy.space](https://planetarium.konzy.space),
à envoyer dans l'assistant de cadrage avec leurs coordonnées et leur rotation.

## Installer

1. Fermer N.I.N.A.
2. Clic droit sur le zip > Propriétés > **Débloquer** (si la case est là), puis OK.
3. Dans l'Explorateur, ouvrir `%LOCALAPPDATA%\NINA\Plugins\3.0.0` et y extraire le zip.
   Résultat attendu : `…\Plugins\3.0.0\Planetarium\Planetarium.Nina.dll`
4. Lancer N.I.N.A. > onglet **Imaging** > activer le panneau **Planetarium** (boutons en haut à droite).
5. **Se connecter**, vérifier que le code est le même dans le navigateur, puis **Autoriser**.

Mise à jour : mêmes étapes, en remplaçant la DLL. Désinstaller : supprimer le dossier `Planetarium`.

## Utiliser

- **Cadrer** ouvre l'assistant de cadrage sur la cible. Ajouter ensuite à la séquence avec le bouton de N.I.N.A.
- Une cible sans rotation garde le dernier angle utilisé dans le cadrage.
- La liste est relue toutes les 5 minutes. Sans Internet, la dernière reste disponible.

## Angles

La rotation est l'angle du cadre sur le ciel, du nord vers l'est, entre 0 et 360° : la même convention que
`RotationPositionAngle` dans N.I.N.A. Elle est donnée à la cible **avant** `SetCoordinates`, sinon N.I.N.A. la remet à zéro
en chargeant l'image.

## Sécurité

- Chaque installation a sa clé, limitée à la lecture des cibles (et, plus tard, à l'envoi de la position du télescope).
- Sur le PC, elle est chiffrée pour l'utilisateur Windows (DPAPI), dans `%LOCALAPPDATA%\NINA\Planetarium`.
- Sur le site, seule son empreinte est gardée. On la retire dans « Setups et lieux » > « Appareils reliés ».
- Le plugin ne pilote aucun matériel.

## Développer

```bash
dotnet test tests   # sans N.I.N.A. ni Windows
./pack.sh           # compile et crée dist/Planetarium-NINA-<version>.zip
```

Le côté serveur est dans le dépôt `planetarium` : `src/devices.js`, `public/connect.html`, `migrations/012_devices.sql`.
