# Movie Graph VR

Graphe 3D interactif **Films ↔ Acteurs** en réalité virtuelle (Meta Quest), alimenté par TMDB.

Au lancement, deux modes :

| Mode | Données | Connexion |
|---|---|---|
| **Démo** | 60 films célèbres (parmi les 250 mieux notés), leurs acteurs, images ; 3 bandes-annonces locales | Aucune (fonctionne aussi installé seul sur le Quest) |
| **En ligne** | TMDB en direct : tendances de la semaine, toutes les bandes-annonces YouTube | Internet + clé TMDB |

## Expérience

- Ambiance « constellation » : étoiles, nébuleuses, poussière dorée, sol sombre à grille
- **Ciel du film** : l'image du film ouvert s'affiche tout autour, et ses couleurs teintent l'ambiance
- Musique d'ambiance et sons spatialisés (générés par le code)
- Mode focus : seuls le chemin parcouru (fil d'Ariane doré) et les voisins de la carte ouverte restent affichés
- Viser une carte l'isole : les autres s'effacent, sa description s'affiche à côté
- **Séance de cinéma** pour les bandes-annonces : noir, rideaux de velours, fauteuils, brouhaha, compte à rebours 3-2-1,
  puis écran **IMAX incurvé** avec lumière « ambilight » ; fin de séance automatique

## Prérequis

- Unity **6000.1.14f1**
- Meta Quest + Quest Link (ou Air Link) sur PC Windows
- Mode En ligne : une clé API TMDB gratuite (https://www.themoviedb.org/settings/api)

## Installation

1. Cloner le dépôt et l'ouvrir avec Unity 6000.1.14f1.
2. Mode Démo : rien à faire, les données sont dans `Assets/StreamingAssets/LocalData/`.
3. Mode En ligne : créer **`Assets/StreamingAssets/tmdb_key.txt`** contenant uniquement la clé TMDB
   (ignoré par git : ne jamais versionner la clé).
4. Ouvrir `Assets/Scenes/SampleScene.unity`, lancer Quest Link, puis **Play**.

### Données de la démo (déjà incluses)

```
py -3 Tools/prepare_local_data.py              # 60 films les plus célèbres parmi les 250 mieux notés
py -3 Tools/prepare_local_data.py --keep 0     # les 250 films
```

### Bandes-annonces locales (non incluses : droits d'auteur et taille)

```
py -3 -m pip install --user yt-dlp imageio-ffmpeg
py -3 Tools/download_local_trailers.py         # 3 films du menu, MP4 720p dans LocalData/trailers/
```

## Commandes (manettes)

| Action | Bouton |
|---|---|
| Choisir un mode, ouvrir une carte | Gâchette droite |
| Attraper une carte | Grip droit |
| Bande-annonce du film visé | X |
| Retour | A |
| Tout fermer (encore : menu, puis choix du mode) / quitter la séance | B |
| Tourner / zoomer le graphe | Joystick droit |
| **Pendant la séance** : taille de l'écran / luminosité | Joystick droit haut-bas / gauche-droite |
| Pause / lecture (pendant la séance) | Gâchette sur l'écran |
| Recentrer | Y |

Éditeur : souris, `T` (bande-annonce), `Z` (retour), `Retour arrière` (tout fermer), flèches / molette, `R`.

## Code

Tout le code est dans `Assets/MovieGraph/` :

- `MovieGraphManager` : graphe, menus, choix du mode, mode focus, disposition 3D
- `IMovieSource` → `TmdbClient` (en ligne) / `LocalMovieSource` (démo)
- `MovieGraphNode`, `MovieGraphEdge`, `MovieGraphPointer` : cartes, liens, pointeur
- `MovieGraphTrailer` : écran de bande-annonce (vidéo locale ou YouTube via UnityWebBrowser), IMAX, ambilight
- `MovieGraphTheater` : salle de cinéma ; `MovieGraphAtmosphere` : ciel du film, sol, musique
- `MovieGraphEnvironment`, `MovieGraphFeedback`, `MovieGraphVisuals`, `MovieGraphModeSelect`

Ce produit utilise l'API TMDB mais n'est ni approuvé ni certifié par TMDB.
