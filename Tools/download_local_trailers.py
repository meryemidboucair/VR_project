"""
Télécharge les bandes-annonces des films du MENU DE DÉPART de la version locale, pour tester hors-ligne.

  - lit Assets/StreamingAssets/LocalData/movies.json (préparé par prepare_local_data.py),
  - cherche la bande-annonce YouTube de chaque film du menu sur TMDB (VF de préférence),
  - la télécharge avec yt-dlp (vidéo H.264 ≤ 720p + son AAC, assemblés en MP4 par ffmpeg :
    YouTube ne propose plus de fichier unique image + son),
  - l'enregistre dans LocalData/trailers/<id>.mp4 et met à jour la liste "trailers" de movies.json.

Usage (depuis la racine du projet) :
    py -3 -m pip install --user yt-dlp imageio-ffmpeg
    py -3 Tools/download_local_trailers.py

Les vidéos sont ignorées par git (lourdes, et soumises aux droits d'auteur) : usage de test local uniquement.
"""
import argparse
import json
import os
import subprocess
import sys
import urllib.parse
import urllib.request

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
DATA = os.path.join(ROOT, "Assets", "StreamingAssets", "LocalData")
DB = os.path.join(DATA, "movies.json")
OUT = os.path.join(DATA, "trailers")
KEY_FILE = os.path.join(ROOT, "Assets", "StreamingAssets", "tmdb_key.txt")


def api_get(key, path, **params):
    params["language"] = "fr-FR"
    headers = {"Accept": "application/json", "User-Agent": "MovieGraphVR-local-data"}
    if key.startswith("eyJ"):
        headers["Authorization"] = "Bearer " + key
    else:
        params["api_key"] = key
    url = f"https://api.themoviedb.org/3{path}?{urllib.parse.urlencode(params)}"
    with urllib.request.urlopen(urllib.request.Request(url, headers=headers), timeout=20) as r:
        return json.loads(r.read().decode("utf-8"))


def trailer_keys(key, movie_id):
    vids = api_get(key, f"/movie/{movie_id}/videos", include_video_language="fr,en,null").get("results", [])
    scored = []
    for v in vids:
        if v.get("site") != "YouTube" or v.get("type") not in ("Trailer", "Teaser") or not v.get("key"):
            continue
        score = (100 if v.get("iso_639_1") == "fr" else 0) + (10 if v.get("type") == "Trailer" else 0) + (1 if v.get("official") else 0)
        scored.append((score, v["key"], v.get("name", "")))
    scored.sort(reverse=True)
    return scored


def ffmpeg_path():
    """ffmpeg fourni par le paquet Python imageio-ffmpeg (aucune installation système nécessaire)."""
    try:
        import imageio_ffmpeg
        return imageio_ffmpeg.get_ffmpeg_exe()
    except Exception:
        return None


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--max", type=int, default=3, help="nombre de bandes-annonces (films du menu, dans l'ordre ; défaut 3)")
    args = ap.parse_args()
    with open(KEY_FILE, encoding="utf-8") as f:
        key = f.read().strip()
    with open(DB, encoding="utf-8") as f:
        db = json.load(f)
    os.makedirs(OUT, exist_ok=True)
    ffmpeg = ffmpeg_path()
    if ffmpeg is None:
        print("ffmpeg introuvable : lance d'abord  py -3 -m pip install --user imageio-ffmpeg")
        return
    titles = {m["id"]: m["title"] for m in db["movies"]}

    done = []
    for mid in db.get("menuMovies", [])[:args.max]:
        dest = os.path.join(OUT, f"{mid}.mp4")
        if os.path.exists(dest) and os.path.getsize(dest) > 100_000:
            print(f"[déjà là] {titles[mid]}")
            done.append(mid)
            continue
        ok = False
        for score, ykey, name in trailer_keys(key, mid)[:4]:   # on essaie jusqu'à 4 vidéos
            print(f"[téléchargement] {titles[mid]} : {name}")
            # Vidéo H.264 (lisible partout, Quest compris) ≤ 720p + son AAC, assemblés en un seul MP4
            r = subprocess.run([sys.executable, "-m", "yt_dlp", "--no-playlist", "--quiet", "--no-warnings",
                                "--ffmpeg-location", ffmpeg,
                                "-f", "bv*[vcodec^=avc1][height<=720]+ba[ext=m4a]/b[ext=mp4]",
                                "--merge-output-format", "mp4",
                                "-o", dest, f"https://www.youtube.com/watch?v={ykey}"])
            if r.returncode == 0 and os.path.exists(dest) and os.path.getsize(dest) > 100_000:
                ok = True
                break
            if os.path.exists(dest):
                os.remove(dest)
        print(("  OK " if ok else "  ÉCHEC ") + f"{titles[mid]}")
        if ok:
            done.append(mid)

    db["trailers"] = done
    with open(DB, "w", encoding="utf-8") as f:
        json.dump(db, f, ensure_ascii=False, indent=1)
    size = sum(os.path.getsize(os.path.join(OUT, n)) for n in os.listdir(OUT))
    print(f"{len(done)}/{min(args.max, len(db.get('menuMovies', [])))} bandes-annonces ; {size / 1e6:.0f} Mo dans {OUT}")


if __name__ == "__main__":
    main()
