# Planetarium pour N.I.N.A.

Plugin pour N.I.N.A. **3.2** : les cibles enregistrées sur [planetarium.konzy.space](https://planetarium.konzy.space),
à envoyer dans l'assistant de cadrage avec leurs coordonnées et leur rotation.

## Installer

1. Dans N.I.N.A. : **Options > General > Plugin Repositories**, ajouter cette adresse (sans `/` à la fin) :

   `https://raw.githubusercontent.com/konzy2/planetarium-nina/main`
2. Onglet **Plugins** : chercher **Planetarium** parmi les plugins disponibles, l'installer, puis relancer N.I.N.A.
3. Ouvrir la page du plugin (onglet **Plugins** > **Planetarium**) et **Se connecter** : vérifier que le code est le même
   dans le navigateur, puis **Autoriser**.

La page du plugin a deux onglets : **Cibles** et **Configuration** (compte, déconnexion, envoi de la position du télescope). La liste existe aussi en panneau
dans l'onglet **Imaging**, à activer avec les boutons en haut à droite.

Les nouvelles versions apparaissent ensuite dans l'onglet **Plugins**.

Il faut un compte sur le site (connexion Discord).

## Utiliser

- **Cadrer** ouvre l'assistant de cadrage sur la cible. Ajouter ensuite à la séquence avec le bouton de N.I.N.A.
- La petite courbe montre l'altitude de la cible du coucher au lever du Soleil, avec le lieu et l'horizon du profil N.I.N.A. :
  nuit astronomique en fond, repère à 30°, heure actuelle en trait vertical. Détails en passant la souris dessus.
- Une cible sans rotation garde le dernier angle utilisé dans le cadrage.
- La liste est relue toutes les 5 minutes. Sans Internet, la dernière reste disponible.

## Télescope dans le planétarium

Page du plugin > **Configuration** > **Envoyer la position du télescope** (désactivé par défaut). Le site montre alors en direct
où pointe la monture, avec le champ de la caméra, l'angle, la cible et le filtre en cours. Visible par toi seul, sans historique.

- Lecture seule : le plugin n'envoie aucune commande au matériel et n'agit pas sur la séquence.
- Angle : celui du rotateur s'il a été synchronisé par une résolution d'image, sinon celui prévu pour la cible de la séquence.
  Caméra fixe : saisir son angle dans **Configuration** (propre au profil). Sinon, le dernier angle connu est repris, et le cadre est en pointillé.
- La position disparaît du site quand la monture est déconnectée, l'option désactivée ou N.I.N.A. fermé.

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
./pack.sh           # compile et met à jour plugins/
```

Publier une version : augmenter `AssemblyVersion` et `AssemblyFileVersion` dans `src/AssemblyInfo.cs`, puis
`./pack.sh`, puis commit et push : N.I.N.A. lit directement le dossier `plugins/` de la branche `main`.

## Licence

[Mozilla Public License 2.0](LICENSE), comme N.I.N.A. Projet indépendant, non affilié à l'équipe de N.I.N.A.
