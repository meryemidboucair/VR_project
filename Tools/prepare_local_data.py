"""
Prépare les données de la version LOCALE de Movie Graph VR (aucune connexion nécessaire ensuite).

Télécharge depuis TMDB, une seule fois :
  - les 250 films les mieux notés (titres et résumés en français),
  - pour chaque film, ses 8 acteurs principaux,
  - toutes les affiches et photos (petite taille, w185),
et écrit le tout dans Assets/StreamingAssets/LocalData/ :
  - movies.json       : films, personnes, liens, sélection du menu de départ
  - img/m<id>.jpg     : affiches
  - img/p<id>.jpg     : photos

Usage (depuis la racine du projet) :
    py -3 Tools/prepare_local_data.py              # démo : 60 films les plus célèbres parmi les 250 mieux notés
    py -3 Tools/prepare_local_data.py --keep 0     # les 250 films

La clé TMDB est lue dans Assets/StreamingAssets/tmdb_key.txt (jamais affichée ni versionnée).
"""
import argparse
import concurrent.futures as cf
import datetime
import json
import os
import sys
import time
import urllib.parse
import urllib.request

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT = os.path.join(ROOT, "Assets", "StreamingAssets", "LocalData")
IMG = os.path.join(OUT, "img")
KEY_FILE = os.path.join(ROOT, "Assets", "StreamingAssets", "tmdb_key.txt")
API = "https://api.themoviedb.org/3"
IMAGE_BASE = "https://image.tmdb.org/t/p/w185"
BACKDROP_BASE = "https://image.tmdb.org/t/p/w780"
LANG = "fr-FR"
CAST_PER_MOVIE = 8
MENU_MOVIES = 7
MENU_PEOPLE = 7


def read_key():
    with open(KEY_FILE, encoding="utf-8") as f:
        return f.read().strip()


def api_get(key, path, **params):
    params["language"] = LANG
    headers = {"Accept": "application/json", "User-Agent": "MovieGraphVR-local-data"}
    if key.startswith("eyJ"):
        headers["Authorization"] = "Bearer " + key
    else:
        params["api_key"] = key
    url = f"{API}{path}?{urllib.parse.urlencode(params)}"
    for attempt in range(5):
        try:
            req = urllib.request.Request(url, headers=headers)
            with urllib.request.urlopen(req, timeout=20) as r:
                return json.loads(r.read().decode("utf-8"))
        except Exception as e:  # limite de requêtes ou réseau : on réessaie
            if attempt == 4:
                raise RuntimeError(f"{path} : {e}")
            time.sleep(1.5 * (attempt + 1))


def download(url, dest):
    if os.path.exists(dest) and os.path.getsize(dest) > 0:
        return True
    for attempt in range(4):
        try:
            req = urllib.request.Request(url, headers={"User-Agent": "MovieGraphVR-local-data"})
            with urllib.request.urlopen(req, timeout=30) as r:
                data = r.read()
            with open(dest, "wb") as f:
                f.write(data)
            return True
        except Exception:
            time.sleep(1.0 * (attempt + 1))
    return False


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--count", type=int, default=250, help="films les mieux notés à parcourir (défaut 250)")
    ap.add_argument("--keep", type=int, default=60, help="films gardés pour la démo : les plus célèbres (défaut 60, 0 = tous)")
    args = ap.parse_args()

    key = read_key()
    os.makedirs(IMG, exist_ok=True)

    # 1) Les films les mieux notés
    movies = []
    page = 1
    while len(movies) < args.count:
        data = api_get(key, "/movie/top_rated", page=page)
        for m in data.get("results", []):
            if m.get("poster_path") and len(movies) < args.count:
                movies.append(m)
        if page >= data.get("total_pages", page):
            break
        page += 1
    print(f"{len(movies)} films les mieux notés récupérés")
    if args.keep and args.keep < len(movies):
        # Démo : on garde les plus célèbres (nombre de votes) parmi les mieux notés
        movies = sorted(movies, key=lambda m: m.get("vote_count", 0), reverse=True)[:args.keep]
        print(f"{len(movies)} films gardés pour la démo (les plus célèbres)")

    # 2) Casting de chaque film (en parallèle)
    def credits(m):
        c = api_get(key, f"/movie/{m['id']}/credits")
        cast = sorted(c.get("cast", []), key=lambda p: p.get("order", 999))[:CAST_PER_MOVIE]
        return m["id"], cast

    people = {}
    cast_by_movie = {}
    with cf.ThreadPoolExecutor(max_workers=8) as ex:
        for mid, cast in ex.map(credits, movies):
            cast_by_movie[mid] = cast
            for p in cast:
                if p["id"] not in people:
                    people[p["id"]] = {
                        "id": p["id"],
                        "name": p.get("name", ""),
                        "profile": f"img/p{p['id']}.jpg" if p.get("profile_path") else "",
                        "profile_path": p.get("profile_path") or "",
                        "popularity": p.get("popularity", 0.0),
                        "known_for_department": p.get("known_for_department", ""),
                    }
    print(f"{len(people)} personnes")

    # 3) Images (affiches + photos)
    jobs = [(IMAGE_BASE + m["poster_path"], os.path.join(IMG, f"m{m['id']}.jpg")) for m in movies]
    jobs += [(IMAGE_BASE + p["profile_path"], os.path.join(IMG, f"p{p['id']}.jpg"))
             for p in people.values() if p["profile_path"]]
    # Images de fond des films (ciel immersif), en plus grand
    jobs += [(BACKDROP_BASE + m["backdrop_path"], os.path.join(IMG, f"b{m['id']}.jpg"))
             for m in movies if m.get("backdrop_path")]
    ok = 0
    with cf.ThreadPoolExecutor(max_workers=12) as ex:
        for i, res in enumerate(ex.map(lambda j: download(*j), jobs), 1):
            ok += 1 if res else 0
            if i % 200 == 0:
                print(f"  images : {i}/{len(jobs)}")
    print(f"{ok}/{len(jobs)} images téléchargées")
    for p in people.values():
        if p["profile"] and not os.path.exists(os.path.join(OUT, p["profile"])):
            p["profile"] = ""
        p.pop("profile_path", None)

    # 4) Sélection du menu de départ : les films les plus connus, et les acteurs présents dans le plus de films
    menu_movies = [m["id"] for m in sorted(movies, key=lambda m: m.get("vote_count", 0), reverse=True)[:MENU_MOVIES]]
    appearances = {}
    for cast in cast_by_movie.values():
        for p in cast:
            appearances[p["id"]] = appearances.get(p["id"], 0) + 1
    menu_people = [pid for pid, _ in sorted(appearances.items(), key=lambda kv: (kv[1], people[kv[0]]["popularity"]), reverse=True)
                   if people[pid]["profile"] and people[pid]["known_for_department"] == "Acting"][:MENU_PEOPLE]

    # 5) Écriture
    out = {
        "generated": datetime.date.today().isoformat(),
        "source": "The Movie Database (TMDB) - ce produit utilise l'API TMDB mais n'est ni approuvé ni certifié par TMDB",
        "menuMovies": menu_movies,
        "menuPeople": menu_people,
        "movies": [{
            "id": m["id"],
            "title": m.get("title", ""),
            "release_date": m.get("release_date", ""),
            "poster": f"img/m{m['id']}.jpg",
            "backdrop": f"img/b{m['id']}.jpg" if os.path.exists(os.path.join(IMG, f"b{m['id']}.jpg")) else "",
            "overview": m.get("overview", ""),
            "vote_average": m.get("vote_average", 0.0),
            "vote_count": m.get("vote_count", 0),
            "popularity": m.get("popularity", 0.0),
            "cast": [{"id": p["id"], "character": p.get("character", ""), "order": p.get("order", 0)}
                     for p in cast_by_movie[m["id"]]],
        } for m in movies],
        "people": list(people.values()),
    }
    path = os.path.join(OUT, "movies.json")
    # Garde les bandes-annonces déjà téléchargées (download_local_trailers.py) pour les films toujours présents
    try:
        with open(path, encoding="utf-8") as f:
            old = json.load(f)
        ids = {m["id"] for m in movies}
        out["trailers"] = [i for i in old.get("trailers", []) if i in ids]
    except Exception:
        out["trailers"] = []
    with open(path, "w", encoding="utf-8") as f:
        json.dump(out, f, ensure_ascii=False, indent=1)

    # Supprime les images qui ne servent plus (ex : passage de 250 à 60 films)
    used = {f"m{m['id']}.jpg" for m in movies} | {f"b{m['id']}.jpg" for m in movies} \
        | {os.path.basename(p["profile"]) for p in people.values() if p["profile"]}
    for n in os.listdir(IMG):
        if n not in used:
            os.remove(os.path.join(IMG, n))
    size = sum(os.path.getsize(os.path.join(IMG, n)) for n in os.listdir(IMG))
    print(f"OK : {path}")
    print(f"Menu : {len(menu_movies)} films, {len(menu_people)} personnes ; images : {size / 1e6:.1f} Mo")
    titles = {m["id"]: m["title"] for m in movies}
    print("Films du menu : " + " | ".join(titles[i] for i in menu_movies))


if __name__ == "__main__":
    sys.exit(main())
