using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace MovieGraph.EditorTools
{
    /// <summary>
    /// Construit l'exécutable Windows (PC VR via Quest Link / Air Link) dans Builds/MovieGraphVR/.
    /// Menu : Tools > Movie Graph > Construire l'exécutable Windows.
    /// </summary>
    [InitializeOnLoad]
    public static class MovieGraphBuild
    {
        public const string OutputDir = "Builds/MovieGraphVR";
        public const string ExeName = "MovieGraphVR.exe";

        /// <summary>Fichier "demande de build" : s'il existe au rechargement des scripts, le build est lancé automatiquement.</summary>
        const string RequestFile = "Library/MovieGraphBuildRequest";

        static MovieGraphBuild()
        {
            if (!File.Exists(RequestFile) || Application.isBatchMode) return;
            EditorApplication.delayCall += () =>
            {
                if (!File.Exists(RequestFile) || EditorApplication.isPlayingOrWillChangePlaymode) return;
                File.Delete(RequestFile);
                BuildWindows();
            };
        }

        static void EnsureAlwaysIncluded(string shaderName)
        {
            var shader = Shader.Find(shaderName);
            if (shader == null) { Debug.LogWarning($"[MovieGraph] Shader introuvable : {shaderName}"); return; }
            var settings = AssetDatabase.LoadAssetAtPath<Object>("ProjectSettings/GraphicsSettings.asset");
            var so = new SerializedObject(settings);
            var list = so.FindProperty("m_AlwaysIncludedShaders");
            for (int i = 0; i < list.arraySize; i++)
                if (list.GetArrayElementAtIndex(i).objectReferenceValue == shader) return;
            list.InsertArrayElementAtIndex(list.arraySize);
            list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = shader;
            so.ApplyModifiedProperties();
            AssetDatabase.SaveAssets();
            Debug.Log($"[MovieGraph] Shader ajouté aux Always Included Shaders : {shaderName}");
        }

        [MenuItem("Tools/Movie Graph/Construire l'exécutable Windows")]
        public static void BuildWindows()
        {
            string root = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string outDir = Path.Combine(root, OutputDir);
            Directory.CreateDirectory(outDir);

            // Scripting backend Mono : le navigateur intégré (UnityWebBrowser) ne supporte pas IL2CPP
            PlayerSettings.SetScriptingBackend(UnityEditor.Build.NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);

            // Les matériaux sont créés par le code (Shader.Find) : Unity ne voit pas ces shaders et les retire du build.
            // On les ajoute aux "Always Included Shaders" pour qu'ils soient toujours présents dans l'exécutable.
            EnsureAlwaysIncluded("Universal Render Pipeline/Unlit");
            EnsureAlwaysIncluded("Sprites/Default");

            var options = new BuildPlayerOptions
            {
                scenes = new[] { "Assets/Scenes/SampleScene.unity" },
                locationPathName = Path.Combine(outDir, ExeName),
                target = BuildTarget.StandaloneWindows64,
                targetGroup = BuildTargetGroup.Standalone,
                options = BuildOptions.None,
            };

            Debug.Log($"[MovieGraph] Construction de l'exécutable Windows → {options.locationPathName}");
            BuildReport report = BuildPipeline.BuildPlayer(options);
            var sum = report.summary;
            Debug.Log($"[MovieGraph] Build {sum.result} : {sum.totalErrors} erreur(s), {sum.totalWarnings} avertissement(s), " +
                      $"{sum.totalSize / (1024f * 1024f):0} Mo, {sum.totalTime.TotalSeconds:0} s");
            if (sum.result == BuildResult.Succeeded) EditorUtility.RevealInFinder(options.locationPathName);
        }
    }
}
