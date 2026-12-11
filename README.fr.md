# Cranberry Skin Test Server

[English](README.md) · [简体中文](README.zh-CN.md) · **Français**

**Un environnement H1Z1 local pour créer, équiper et valider des skins personnalisés dans le véritable client du jeu.**

Cranberry Skin Test Server est une version modifiée, maintenue indépendamment, du projet [H1Z1 Pre-Season 5 / Cranberry de Mixcria](https://github.com/Mixcria/h1z1-pre-season-5-project). Elle cible le client H1Z1: King of the Kill d'août 2017, avant la Combat Update, et constitue le complément de [H1Z1 Asset Studio](https://github.com/diggerkeeper/h1z1-asset-studio) pour les essais locaux en jeu.

[Asset Studio](https://github.com/diggerkeeper/h1z1-asset-studio) · [Guide de déploiement](https://github.com/diggerkeeper/h1z1-asset-studio/blob/main/CRANBERRY.md) · [Modifications techniques](MODIFICATIONS.md) · [Guide du joueur](PLAYER-GUIDE.txt)

## Concept

Un skin correctement affiché dans Blender ne l'est pas nécessairement dans le moteur d'origine. Le client doit résoudre les modèles, textures, effets de matériaux, identifiants d'objets et données d'apparence correspondants, aussi bien dans la garde-robe qu'en partie.

Ce projet fournit un environnement local isolé permettant aux créateurs d'inspecter ces résultats sur leur personnage, leurs armes et des mannequins, sous différentes conditions météorologiques et lumineuses. L'objectif est une boucle reproductible entre création artistique et rendu réel en jeu, et non un service de matchmaking public ou un substitut au jeu officiel.

| Composant | Rôle |
| --- | --- |
| H1Z1 Asset Studio | Explorer les ressources originales, éditer modèles, textures et effets dans Blender, générer les ressources compatibles et les enregistrements de skins. |
| Cranberry Skin Test Server | Charger les enregistrements et données d'apparence personnalisés, rendre les skins accessibles aux comptes locaux et fournir les outils de test en jeu. |
| Client H1Z1 compatible | Effectuer le rendu réel des ressources et des effets, vérifier l'apparence, l'ajustement, la visibilité et le comportement. |

**Chaîne de travail :** ressource originale → édition Blender → importation et génération dans Asset Studio → déploiement Cranberry local → inspection en jeu → nouvelle itération.

## Fonctionnalités principales

- **Garde-robe personnalisée :** enregistrer les skins et maillages compatibles à partir des données de mods générées ; rendre les objets personnalisés accessibles aux comptes locaux en complément du catalogue original.
- **Skins en partie :** conserver les alias de textures personnalisés lorsque les objets compatibles sont portés ou tenus ; appliquer des skins aux armes transportées. Les objets modifiés héritent, lorsque cela s'applique, du menu et des associations de données de l'objet de base.
- **Matériaux et apparence :** charger les lignes d'apparence dynamique et les effets générés tout en préservant la table de compatibilité originale.
- **Présentation du personnage :** quatre mannequins montrent la tenue actuelle de face, de gauche, de droite et de dos. Ils suivent les changements de vêtements, d'arme et de posture.
- **Mannequins d'essai :** créer des personnages de test avec un équipement prédéfini ou la tenue actuelle du joueur, y compris les skins importés et les skins d'armes compatibles.
- **Environnement :** changer ciel, nuages, pluie et brouillard pendant une session locale ; sélectionner le ciel d'août 2017 avec nuages comme préréglage initial.
- **Jeu local :** le lanceur amont gère comptes locaux, garde-robe, Solo/Duos/Fives et essais de partie contrôlés par l'administrateur. Les comptes et sauvegardes sont indépendants des comptes en ligne.
- **Correctifs de compatibilité :** correction d'une ambiguïté de lecture de longueur de sous-paquet de 255 octets, liée à une déconnexion observée lors du ramassage d'armes ; prise en charge des commandes applicables dans la zone d'attente avant la partie.

## Commandes de test en jeu

Ces commandes sont des outils de développement et d'inspection locaux, et non des commandes destinées aux serveurs publics. Leur disponibilité dépend des permissions de console et de l'état du jeu.

| Commande | Fonction |
| --- | --- |
| `/skins [filter] [page]` | Parcourir le catalogue des skins. |
| `/wear <item>` | Équiper un objet ou appliquer un skin d'arme compatible. |
| `/wear off <item\|category>` | Retirer un équipement. |
| `/model [distance]` | Afficher quatre mannequins avec la tenue actuelle du joueur. |
| `/model refresh` / `/model clear` | Actualiser ou retirer les mannequins. |
| `/dummies [count] [spread] [rank] [me]` | Créer des cibles locales ; l'option `me` reproduit la tenue actuelle. |
| `/dummies dress me\|kit` / `/dummies clear` | Modifier l'équipement des mannequins ou les retirer. |
| `/sky clear\|cloudy\|rain\|fog\|vivid\|none\|<preset>\|list\|reset` | Modifier ou consulter les préréglages du ciel. |
| `/startmatch` | Démarrer une partie locale en tant qu'administrateur. |

Voir [MODIFICATIONS.md](MODIFICATIONS.md) pour les détails d'implémentation. Toutes les commandes ne sont pas accessibles dans tous les états du jeu.

## Intégration avec Asset Studio

1. Configurer une installation Cranberry Local compatible et sauvegarder ses données locales.
2. Ouvrir un modèle original dans Blender via Asset Studio, puis modifier la géométrie, les textures ou les effets compatibles.
3. Importer l'asset ou le package dans Asset Studio, vérifier le modèle de référence, fermer le jeu et le serveur, puis générer le contenu Cranberry.
4. Démarrer le serveur modifié compatible et le client. Inspecter le skin dans la garde-robe, sur le personnage et en partie locale.
5. Revenir dans Blender pour affiner la création et reconstruire le contenu selon le besoin.

Le chargeur de mods utilise `CRANBERRY_SKIN_MODS` pour localiser `skins.json`, accompagné de `models.json` et `appearance.bin`. Asset Studio génère ces fichiers et les ressources client associées. Les ressources d'origine et les surcouches générées doivent correspondre au client installé.

Définir `CRANBERRY_SKY=Aug2017Clear` pour le ciel d'origine avec nuages pris en charge. Consulter le [guide complet d'intégration et de restauration](https://github.com/diggerkeeper/h1z1-asset-studio/blob/main/CRANBERRY.md) et la [documentation des packages](https://github.com/diggerkeeper/h1z1-asset-studio/blob/main/docs/ASSET_PIPELINE.md).

## Installation et jeu local

Le package Cranberry Local amont cible Windows 10/11 x64. Les [versions amont](https://github.com/Mixcria/h1z1-pre-season-5-project/releases) fournissent le lanceur et le serveur de base, mais pas nécessairement les modifications de ce dépôt.

1. Extraire le ZIP compatible complet du lanceur/serveur et ouvrir `Cranberry.Launcher.exe`.
2. Créer un compte local en conservant l'option administrateur pour le premier compte.
3. Utiliser **Install / repair** pour obtenir le client correspondant, ou sélectionner une installation compatible dans les paramètres. Le guide amont estime le téléchargement à environ 14,6 Go.
4. Pour tester les skins personnalisés, installer le serveur modifié compilé depuis ce dépôt conformément au guide d'intégration.
5. Cliquer sur **Play** et garder le lanceur ouvert pendant la session.

Les comptes, paramètres, sauvegardes et le dossier Game par défaut sont stockés sous `%LOCALAPPDATA%\CranberryCommunity`. La préversion locale écoute uniquement sur l'interface de bouclage ; le jeu LAN/public n'est pas pris en charge. Après installation complète, le jeu local peut fonctionner hors ligne ; les téléchargements et mises à jour nécessitent une connexion.

Les packages joueurs signés en amont prennent en charge la mise à jour automatique et le retour à la version précédente en cas d'échec au démarrage. Les builds de développement ordinaires ne se mettent pas à jour automatiquement. Le flux amont ne contient pas nécessairement les modifications de ce projet. Voir le [guide du joueur](PLAYER-GUIDE.txt) et la [procédure de publication](RELEASING.md).

## Compilation et validation

Windows et le SDK .NET 10 sont nécessaires.

```powershell
./Build-Local.ps1 -Output ./artifacts/Cranberry-Local -Zip
dotnet test ./server/Cranberry.slnx -c Release
```

La version source est `0.2.0-preview.2`, avec des modifications basées sur le commit amont `main` `6156161` (postérieur à cette préversion). Compiler et tester un nouveau package avant le déploiement. La réussite de la compilation et des tests automatisés ne remplace pas un essai dans le client réel.

Documents : [Modifications](MODIFICATIONS.md) · [Contribution](CONTRIBUTING.md) · [Publication](RELEASING.md) · [Mises à jour automatiques](docs/AUTOMATIC-UPDATES.md) · [Restauration](docs/RESTORATION.md).

## Périmètre et limites

Il s'agit d'un environnement local de test en cours de développement pour un client historique précis. Les skins personnalisés dépendent de la compatibilité des maillages, des associations de matériaux, des alias, des formats de textures et des ressources client. La reproduction de tous les shaders, variantes, LOD distants et skins possibles n'est pas garantie. Chaque création doit être vérifiée dans le client réel. Ce projet ne fournit ni intégration aux comptes officiels en ligne, ni matchmaking public, ni nouveau client complet.

## Crédits et licences

Le projet Cranberry original est développé par **Mixcria**, © 2026, sous [licence MIT](LICENSE). Ce dépôt conserve l'historique amont et applique la même licence à ses modifications. Il n'est ni affilié à Mixcria ou H1Z1 ni approuvé officiellement par eux.

La licence MIT du code ne confère pas de droits généraux sur les clients du jeu, cartes, modèles, textures ou données externes de compatibilité. Consulter les [notices tierces](THIRD-PARTY-NOTICES.md) pour leur provenance et leurs restrictions de redistribution. N'utiliser les ressources du jeu qu'avec les droits et autorisations appropriés.

Démonstrations amont : [Gameplay 1](https://www.youtube.com/watch?v=qL_Sh2vITYw) · [Gameplay 2](https://www.youtube.com/watch?v=W2wlguQvdXQ).
