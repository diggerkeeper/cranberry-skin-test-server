<p align="center">
  <img src="docs/images/hero.webp" alt="Cranberry Skin Test Server" width="100%">
</p>

<p align="center"><a href="README.md">English</a> &nbsp;·&nbsp; <a href="README.zh-CN.md">简体中文</a> &nbsp;·&nbsp; <b>Français</b></p>

<h2 align="center">Vérifiez le rendu de vos créations en mouvement</h2>

<p align="center">Comparez l’aperçu du vestiaire et le rendu en partie sur votre PC avec le client H1Z1: King of the Kill d’août 2017, avant la Combat Update.</p>

<p align="center"><a href="https://github.com/diggerkeeper/cranberry-skin-test-server/releases/latest"><b>Télécharger le serveur</b></a> &nbsp; / &nbsp; <a href="https://github.com/diggerkeeper/h1z1-studio-hub/releases/latest">Studio Hub</a> &nbsp; / &nbsp; <a href="PLAYER-GUIDE.txt">Guide de jeu</a> &nbsp; / &nbsp; <a href="MODIFICATIONS.md">Modifications</a></p>

---

C’est une version modifiée du [Cranberry de Mixcria](https://github.com/Mixcria/h1z1-pre-season-5-project) et la partie en jeu de [H1Z1 Asset Studio](https://github.com/diggerkeeper/h1z1-asset-studio-releases/blob/main/README.fr.md) : Studio crée l’apparence, ce serveur la charge, le client d’origine la dessine.

## Pourquoi

Une apparence correcte dans Blender peut être fausse en jeu : le client doit trouver le bon modèle, les bonnes textures, l’effet de matériau, les identifiants d’objet et les données d’apparence. Le seul test fiable, c’est le jeu lui-même. Ce serveur vous offre un endroit privé et reproductible pour ce test : sur votre personnage, sur des mannequins et sur des cibles d’entraînement, par tous les temps.

C’est un outil de test, pas un service de jeu public.

## Fonctionnalités

| | |
| --- | --- |
| **Vos apparences dans la garde-robe** | Les apparences et maillages créés par Asset Studio apparaissent à côté du catalogue d’origine, possédés par chaque compte local. |
| **Portées et tenues en partie** | Les textures personnalisées restent en place quand les objets sont portés ou tenus en partie ; les apparences d’armes s’appliquent aux armes ramassées. |
| **Jouer en un clic** | Le bouton **Jouer** d’Asset Studio se connecte avec le compte propriétaire local et lance le jeu, sans passer par la connexion du lanceur. `Start-Cranberry-FastPlay.cmd` fait de même sans Studio. |
| **Sortie immédiate du lobby** | Quitter le lobby d’avant-partie ramène directement au menu principal, sans compte à rebours de 10 secondes. Le saut et la partie le conservent. |
| **Départ rapide** | Depuis le menu, le lobby ou une partie, un choix vous envoie directement dans une nouvelle partie. Gaz, hauteur de saut et lieu se règlent. |
| **Panneau F8** | Un menu par-dessus la fenêtre du jeu, dirigé avec les flèches : lieux, apparences, météo, bots, véhicules et plus, sans taper de commandes. |
| **Peintures de véhicules** | Chaque véhicule a sa page dans la garde-robe, avec les peintures créées dans Asset Studio. Le parachute choisi est celui du saut. |
| **Encadré d’élimination** | Affiche l’arme de chaque élimination avec son apparence, armes blanches comprises. |
| **Mannequins de présentation** | `/model` affiche quatre copies de votre tenue, de face, de gauche, de droite et de dos, qui suivent chacun de vos changements. |
| **Battle royale de bots** | Une partie entière contre 149 bots au plus, en Solo, Duos ou Fives : ils fouillent, se battent entre eux, se mettent à couvert, conduisent et portent des skins. F8, Battle royale de bots. |
| **Cibles d’entraînement** | `/dummies` fait apparaître des cibles en tenue prédéfinie ou dans votre propre tenue, apparences personnalisées comprises. |
| **Météo à la demande** | Changez le ciel, les nuages, la pluie et le brouillard en cours de session ; démarrez chaque session avec le ciel d’août 2017 si vous voulez. |
| **Jeu local** | Comptes locaux, Solo, Duos et Fives, contrôle des parties par l’administrateur. Votre compte en ligne n’est jamais touché. |

## Commandes de test

Outils de développement locaux. Leur disponibilité dépend de vos droits de console et de l’état du jeu.

| Commande | Effet |
| --- | --- |
| `/skins [filtre] [page]` | Parcourir le catalogue d’apparences. |
| `/wear <objet>` | Porter un objet ou appliquer une apparence d’arme. |
| `/wear off <objet\|catégorie>` | Retirer un équipement. |
| `/model [distance]` · `/model refresh` · `/model clear` | Afficher, actualiser ou retirer les quatre mannequins. |
| `/dummies [nombre] [écart] [rang] [me]` | Faire apparaître des cibles ; `me` leur met votre tenue. |
| `/dummies dress me\|kit` · `/dummies clear` | Changer la tenue des cibles ou les retirer. |
| `/sky clear\|cloudy\|rain\|fog\|vivid\|none\|<préréglage>\|list\|reset` | Changer ou afficher le ciel. |
| `/time dawn\|noon\|dusk\|night` · `/time 6:30` · `/time flow 60` | Régler l’heure du jour ou la laisser avancer. |
| `/startmatch` | Lancer une partie locale en tant qu’administrateur. |

## Bien démarrer

**Avec Asset Studio (recommandé).** Ouvrez la page **Cranberry** de Studio et suivez **Démarrer** : Studio télécharge ce serveur, ouvre le lanceur pour installer le client correspondant et prépare la bibliothèque d’assets. Ensuite, chaque apparence importée n’est qu’à un clic sur **Jouer**.

**Seul.**

1. Téléchargez la [dernière version](https://github.com/diggerkeeper/cranberry-skin-test-server/releases/latest), décompressez tout le ZIP et lancez `Cranberry.Launcher.exe` (Windows 10/11 x64).
2. Créez un compte local. Laissez l’option administrateur activée pour le premier.
3. Appuyez sur **Install / Repair** pour télécharger le client correspondant (environ 14,6 Go), ou indiquez une installation compatible dans les réglages.
4. Appuyez sur **Play** et laissez le lanceur ouvert pendant la partie.

Les comptes, sauvegardes et le dossier de jeu par défaut se trouvent dans `%LOCALAPPDATA%\CranberryCommunity`. Le serveur n’écoute que sur ce PC (pas de LAN ni de jeu public). Une fois installé, il fonctionne sans Internet.

**Mise à jour.** Fermez le lanceur et le jeu, puis copiez la nouvelle version par-dessus votre dossier Cranberry Local. Vos comptes et votre garde-robe sont conservés.

## Réglages

Définissez ces variables d’environnement avant de lancer le lanceur.

| Variable | Par défaut | Effet |
| --- | --- | --- |
| `CRANBERRY_SKIN_MODS` | défini par Studio | Dossier des données de mod (`skins.json`, `models.json`, `appearance.bin`). |
| `CRANBERRY_SKY` | ciel d’origine | `Aug2017Clear` démarre avec le ciel et les nuages d’août 2017. |
| `CRANBERRY_WORN_EFFECTS` | activé | `0` désactive les effets de matériau (reflets animés) des objets portés ; l'arme en main garde le sien. |
| `CRANBERRY_LOBBY_EXIT_COUNTDOWN` | désactivé | `1` rétablit le compte à rebours de 10 secondes dans le lobby d’avant-partie. |
| `CRANBERRY_WARDROBE_RESTORE` | activé | `0` démarre les personnages dans la tenue de départ au lieu de leur garde-robe enregistrée. |

## Compilation

Windows avec le SDK .NET 10.

```powershell
./Build-Local.ps1 -Output ./artifacts/Cranberry-Local -Zip
dotnet test ./server/Cranberry.slnx -c Release
```

Basé sur la version amont `0.2.0-preview.2` (commit `6156161`). Des tests réussis ne remplacent pas une partie : vérifiez toujours une nouvelle compilation dans le vrai client. Voir [Modifications techniques](MODIFICATIONS.md) · [Contribuer](CONTRIBUTING.md) · [Publication](RELEASING.md) · [Mises à jour automatiques](docs/AUTOMATIC-UPDATES.md) · [Restauration](docs/RESTORATION.md).

## Limites

Un environnement de test en cours de développement pour un client historique précis. Les apparences personnalisées dépendent d’une géométrie, de liaisons de matériaux, de formats de texture et de fichiers client compatibles. La parité complète des shaders, toutes les variantes de modèles et les LOD lointains ne sont pas garantis. Ni intégration aux comptes officiels, ni matchmaking public, ni nouveau client de jeu.

## Crédits et licence

Cranberry d’origine par **Mixcria**, © 2026, sous [licence MIT](LICENSE). Ce dépôt conserve l’historique amont et publie ses modifications sous la même licence. Il n’est ni affilié à Mixcria ou aux propriétaires de H1Z1, ni approuvé par eux.

La licence MIT ne couvre que le code. Elle n’accorde aucun droit sur les clients de jeu, cartes, modèles, textures ou autres données du jeu : voir les [Mentions tierces](THIRD-PARTY-NOTICES.md). N’utilisez les ressources du jeu que si vous en avez le droit.
