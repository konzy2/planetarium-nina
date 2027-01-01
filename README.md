# Planetarium pour N.I.N.A.

Plugin privé pour N.I.N.A. **3.2** : les cibles enregistrées sur [planetarium.konzy.space](https://planetarium.konzy.space),
à envoyer dans l'assistant de cadrage avec leurs coordonnées et leur rotation.

## Installer

1. Dans N.I.N.A. : **Options > General > Plugin Repositories**, ajouter cette adresse (sans `/` à la fin) :

   `https://planetarium.konzy.space/nina`
2. Onglet **Plugins** : chercher **Planetarium** parmi les plugins disponibles, l'installer, puis relancer N.I.N.A.
3. Onglet **Imaging** : activer le panneau **Planetarium** (boutons en haut à droite).
4. **Se connecter**, vérifier que le code est le même dans le navigateur, puis **Autoriser**.

Les nouvelles versions apparaissent ensuite dans l'onglet **Plugins**.

L'adresse est celle du site, pas de ce dépôt : N.I.N.A. lit les dépôts de plugins sans s'identifier, il ne peut donc pas
ouvrir un dépôt GitHub privé. Le code reste privé ; seule la DLL compilée est téléchargeable. Elle ne contient aucune clé.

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
./pack.sh           # compile et crée dist/nina
```

Publier une version : augmenter `AssemblyVersion` et `AssemblyFileVersion` dans `src/AssemblyInfo.cs`, puis

```bash
./pack.sh ../planetarium/public/nina   # puis commit et push dans le dépôt planetarium
```

Le côté serveur est dans le dépôt `planetarium` : `src/devices.js`, `public/connect.html`, `migrations/012_devices.sql`.
