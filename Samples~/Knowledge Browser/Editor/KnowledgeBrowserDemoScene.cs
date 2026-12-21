using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace MToolKit.Knowledge.Demo
{
    public static class KnowledgeBrowserDemoScene
    {
        private const string ScenePath = "Assets/Knowledge Workshop.unity";

        [MenuItem("Tools/MToolKit/Knowledge/Open Workshop Demo")]
        public static void Open()
        {
            if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                CreateOrOpen();
        }

        public static void CreateOrOpen()
        {
            if (File.Exists(ScenePath))
            {
                EditorSceneManager.OpenScene(ScenePath);
                return;
            }

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var root = new GameObject("Knowledge Workshop");
            root.AddComponent<KnowledgeBrowserDemo>();
            EditorSceneManager.SaveScene(scene, ScenePath);
        }
    }
}
