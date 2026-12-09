using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.Networking;

namespace MovieGraph
{
    /// <summary>
    /// Source de données du graphe : en ligne (TMDB, <see cref="TmdbClient"/>) ou locale (<see cref="LocalMovieSource"/>).
    /// Mêmes méthodes dans les deux cas : le reste du jeu ne sait pas d'où viennent les données.
    /// </summary>
    public interface IMovieSource
    {
        bool IsLocal { get; }
        /// <summary>Chargement initial (lecture du fichier local, rien à faire en ligne). Renvoie l'erreur éventuelle.</summary>
        IEnumerator Init(Action<string> onError);

        IEnumerator SearchMovie(string title, Action<TmdbMovie> onResult);
        IEnumerator SearchPerson(string name, Action<TmdbPerson> onResult);
        IEnumerator GetTrendingMovies(Action<List<TmdbMovie>> onResult);
        IEnumerator GetTrendingPeople(Action<List<TmdbPerson>> onResult);
        IEnumerator GetMovieCast(int movieId, Action<List<TmdbPerson>> onResult);
        IEnumerator GetPersonMovies(int personId, Action<List<TmdbMovie>> onResult);
        IEnumerator GetImage(string imagePath, string size, Action<Texture2D> onResult);

        /// <summary>Bande-annonce enregistrée localement (null si aucune).</summary>
        string LocalTrailerPath(int movieId);
    }

    // ------------------------------------------------------------------ Format du fichier movies.json

    [Serializable] class LocalCast { public int id; public string character; public int order; }

    [Serializable] class LocalMovie
    {
        public int id;
        public string title, release_date, poster, overview, backdrop;
        public float vote_average, popularity;
        public int vote_count;
        public List<LocalCast> cast;
    }

    [Serializable] class LocalPerson
    {
        public int id;
        public string name, profile, known_for_department;
        public float popularity;
    }

    [Serializable] class LocalDb
    {
        public string generated;
        public List<int> menuMovies, menuPeople, trailers;
        public List<LocalMovie> movies;
        public List<LocalPerson> people;
    }

    /// <summary>
    /// Version LOCALE : les 250 films les mieux notés, leurs acteurs et toutes les images sont dans
    /// Assets/StreamingAssets/LocalData (préparés par Tools/prepare_local_data.py). Aucune connexion nécessaire :
    /// fonctionne aussi installé seul sur le Quest. Bandes-annonces : LocalData/trailers/&lt;id&gt;.mp4.
    /// </summary>
    public class LocalMovieSource : IMovieSource
    {
        public const string Folder = "LocalData";

        LocalDb db;
        readonly Dictionary<int, LocalMovie> movies = new Dictionary<int, LocalMovie>();
        readonly Dictionary<int, LocalPerson> people = new Dictionary<int, LocalPerson>();
        readonly Dictionary<int, List<LocalMovie>> moviesByPerson = new Dictionary<int, List<LocalMovie>>();
        readonly HashSet<int> trailers = new HashSet<int>();
        readonly Dictionary<string, Texture2D> textureCache = new Dictionary<string, Texture2D>();

        public bool IsLocal => true;
        public int MovieCount => movies.Count;

        /// <summary>URL lisible par UnityWebRequest / VideoPlayer, y compris sur Android (fichiers dans l'APK).</summary>
        public static string FileUrl(string relative)
        {
            string root = Application.streamingAssetsPath;
            string full = root + "/" + Folder + "/" + relative;
            return root.Contains("://") ? full : "file://" + full;
        }

        public IEnumerator Init(Action<string> onError)
        {
            using (var req = UnityWebRequest.Get(FileUrl("movies.json")))
            {
                yield return req.SendWebRequest();
                if (req.result != UnityWebRequest.Result.Success)
                {
                    onError?.Invoke($"Données locales introuvables ({req.error}). Lance : py -3 Tools/prepare_local_data.py");
                    yield break;
                }
                db = JsonUtility.FromJson<LocalDb>(req.downloadHandler.text);
            }

            if (db?.movies == null || db.movies.Count == 0) { onError?.Invoke("Fichier movies.json vide ou invalide."); yield break; }

            foreach (var p in db.people) people[p.id] = p;
            foreach (var m in db.movies)
            {
                movies[m.id] = m;
                foreach (var c in m.cast ?? new List<LocalCast>())
                {
                    if (!moviesByPerson.TryGetValue(c.id, out var list)) moviesByPerson[c.id] = list = new List<LocalMovie>();
                    list.Add(m);
                }
            }
            foreach (var id in db.trailers ?? new List<int>()) trailers.Add(id);

            Debug.Log($"[MovieGraph] Version locale : {movies.Count} films, {people.Count} personnes, {trailers.Count} bande(s)-annonce(s) (données du {db.generated}).");
        }

        // ------------------------------------------------------------------ Conversions

        static TmdbMovie ToMovie(LocalMovie m, string character = null) => new TmdbMovie
        {
            id = m.id, title = m.title, release_date = m.release_date, poster_path = m.poster, backdrop_path = m.backdrop,
            overview = m.overview, popularity = m.popularity, vote_average = m.vote_average,
            vote_count = m.vote_count, character = character
        };

        TmdbPerson ToPerson(int id, string character = null, int order = 0)
        {
            people.TryGetValue(id, out var p);
            return new TmdbPerson
            {
                id = id, name = p?.name ?? "?", profile_path = p?.profile ?? "", character = character,
                order = order, popularity = p?.popularity ?? 0f, known_for_department = p?.known_for_department
            };
        }

        // ------------------------------------------------------------------ IMovieSource

        public IEnumerator SearchMovie(string title, Action<TmdbMovie> onResult)
        {
            var m = db.movies.FirstOrDefault(x => x.title != null && x.title.IndexOf(title, StringComparison.OrdinalIgnoreCase) >= 0)
                    ?? db.movies[0];
            onResult(ToMovie(m));
            yield break;
        }

        public IEnumerator SearchPerson(string name, Action<TmdbPerson> onResult)
        {
            var p = db.people.FirstOrDefault(x => x.name != null && x.name.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0);
            onResult(p != null ? ToPerson(p.id) : null);
            yield break;
        }

        public IEnumerator GetTrendingMovies(Action<List<TmdbMovie>> onResult)
        {
            onResult((db.menuMovies ?? new List<int>()).Where(movies.ContainsKey).Select(id => ToMovie(movies[id])).ToList());
            yield break;
        }

        public IEnumerator GetTrendingPeople(Action<List<TmdbPerson>> onResult)
        {
            onResult((db.menuPeople ?? new List<int>()).Where(people.ContainsKey).Select(id => ToPerson(id)).ToList());
            yield break;
        }

        public IEnumerator GetMovieCast(int movieId, Action<List<TmdbPerson>> onResult)
        {
            onResult(movies.TryGetValue(movieId, out var m) && m.cast != null
                ? m.cast.Select(c => ToPerson(c.id, c.character, c.order)).ToList()
                : new List<TmdbPerson>());
            yield break;
        }

        /// <summary>Films de la personne PARMI les 250 (univers fermé : c'est ce qui crée les connexions).</summary>
        public IEnumerator GetPersonMovies(int personId, Action<List<TmdbMovie>> onResult)
        {
            onResult(moviesByPerson.TryGetValue(personId, out var list)
                ? list.Select(m => ToMovie(m, m.cast.FirstOrDefault(c => c.id == personId)?.character)).ToList()
                : new List<TmdbMovie>());
            yield break;
        }

        public IEnumerator GetImage(string imagePath, string size, Action<Texture2D> onResult)
        {
            if (string.IsNullOrEmpty(imagePath)) { onResult(null); yield break; }
            if (textureCache.TryGetValue(imagePath, out var cached)) { onResult(cached); yield break; }

            using (var req = UnityWebRequestTexture.GetTexture(FileUrl(imagePath)))
            {
                yield return req.SendWebRequest();
                if (req.result != UnityWebRequest.Result.Success) { onResult(null); yield break; }
                var tex = DownloadHandlerTexture.GetContent(req);
                tex.wrapMode = TextureWrapMode.Clamp;
                textureCache[imagePath] = tex;
                onResult(tex);
            }
        }

        public string LocalTrailerPath(int movieId)
        {
            if (!trailers.Contains(movieId)) return null;
            string relative = $"trailers/{movieId}.mp4";
            // Sur PC on vérifie que le fichier est bien là (les vidéos ne sont pas dans le dépôt git)
            string root = Application.streamingAssetsPath;
            if (!root.Contains("://") && !File.Exists(Path.Combine(root, Folder, relative))) return null;
            return root + "/" + Folder + "/" + relative;
        }
    }
}
