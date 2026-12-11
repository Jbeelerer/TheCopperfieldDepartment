using System.IO;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Copperfield.PuzzleManager
{
    /// <summary>Small helpers for creating / moving / deleting puzzle assets.</summary>
    public static class PuzzleAssetUtil
    {
        public static void EnsureFolder(string folder)
        {
            folder = folder.Replace('\\', '/').TrimEnd('/');
            if (string.IsNullOrEmpty(folder) || AssetDatabase.IsValidFolder(folder)) return;
            string parent = Path.GetDirectoryName(folder)?.Replace('\\', '/');
            string leaf = Path.GetFileName(folder);
            if (!string.IsNullOrEmpty(parent)) EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, leaf);
        }

        public static T Create<T>(string folder, string baseName, System.Action<T> init = null) where T : ScriptableObject
        {
            EnsureFolder(folder);
            var asset = ScriptableObject.CreateInstance<T>();
            init?.Invoke(asset);
            string path = AssetDatabase.GenerateUniqueAssetPath(folder.TrimEnd('/') + "/" + baseName + ".asset");
            AssetDatabase.CreateAsset(asset, path);
            AssetDatabase.SaveAssets();
            return asset;
        }

        public static Object Duplicate(Object asset)
        {
            string path = AssetDatabase.GetAssetPath(asset);
            if (string.IsNullOrEmpty(path)) return null;
            string newPath = AssetDatabase.GenerateUniqueAssetPath(path);
            if (!AssetDatabase.CopyAsset(path, newPath)) return null;
            return AssetDatabase.LoadMainAssetAtPath(newPath);
        }

        /// <summary>Moves an asset into folder (creating it). Returns an error string or empty on success.</summary>
        public static string MoveTo(Object asset, string folder)
        {
            string path = AssetDatabase.GetAssetPath(asset);
            if (string.IsNullOrEmpty(path)) return "Asset has no path";
            EnsureFolder(folder);
            string target = AssetDatabase.GenerateUniqueAssetPath(folder.TrimEnd('/') + "/" + Path.GetFileName(path));
            return AssetDatabase.MoveAsset(path, target);
        }

        public static bool DeleteWithConfirm(Object asset)
        {
            string path = AssetDatabase.GetAssetPath(asset);
            if (string.IsNullOrEmpty(path)) return false;
            if (!EditorUtility.DisplayDialog("Delete asset?",
                    "Move this asset to the trash?\n\n" + path + "\n\n(You can still get it back from git.)",
                    "Delete", "Cancel"))
                return false;
            return AssetDatabase.MoveAssetToTrash(path);
        }

        public static void Ping(Object asset)
        {
            if (asset == null) return;
            Selection.activeObject = asset;
            EditorGUIUtility.PingObject(asset);
        }
    }
}
