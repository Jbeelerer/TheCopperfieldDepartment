using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Copperfield.PuzzleManager
{
    public enum PuzzleStatus
    {
        Idea,
        Writing,
        Implemented,
        Testing,
        Polished,
        Done,
        Cut
    }

    [Serializable]
    public class PuzzleTodo
    {
        public bool done;
        public string text = "";
    }

    /// <summary>A link from a puzzle to something outside its own folder that is needed to solve it.</summary>
    [Serializable]
    public class ClueRef
    {
        public ScriptableObject asset;
        public string why = "";
    }

    [Serializable]
    public class PuzzleNote
    {
        public string folder = "";
        public PuzzleStatus status = PuzzleStatus.Implemented;
        public string owner = "";
        [TextArea(3, 12)] public string notes = "";
        public List<PuzzleTodo> todos = new List<PuzzleTodo>();

        /// <summary>Posts from earlier days the player has to look up again (via the previous-day buttons in the feed).</summary>
        public List<ClueRef> earlierPosts = new List<ClueRef>();

        /// <summary>Archive documents (ArchiveData) needed for this puzzle.</summary>
        public List<ClueRef> archiveDocs = new List<ClueRef>();

        public int ClueCount => (earlierPosts?.Count ?? 0) + (archiveDocs?.Count ?? 0);
    }

    /// <summary>
    /// Team notes per puzzle day (status, owner, notes, todos). Editor-only, lives in git next to the tool,
    /// keyed by the Resources folder name so re-ordering days does not lose notes.
    /// </summary>
    public class PuzzleNotes : ScriptableObject
    {
        public const string DefaultPath = "Assets/Editor/PuzzleManager/PuzzleNotes.asset";

        public List<PuzzleNote> entries = new List<PuzzleNote>();

        public PuzzleNote Find(string folder)
        {
            if (string.IsNullOrEmpty(folder)) return null;
            foreach (var e in entries)
                if (e != null && e.folder == folder) return e;
            return null;
        }

        public static PuzzleNotes FindExisting()
        {
            foreach (var guid in AssetDatabase.FindAssets("t:PuzzleNotes"))
            {
                var n = AssetDatabase.LoadAssetAtPath<PuzzleNotes>(AssetDatabase.GUIDToAssetPath(guid));
                if (n != null) return n;
            }
            return null;
        }

        public static PuzzleNotes LoadOrCreate()
        {
            var existing = FindExisting();
            if (existing != null) return existing;
            PuzzleAssetUtil.EnsureFolder(Path.GetDirectoryName(DefaultPath).Replace('\\', '/'));
            var notes = CreateInstance<PuzzleNotes>();
            AssetDatabase.CreateAsset(notes, DefaultPath);
            AssetDatabase.SaveAssets();
            return notes;
        }
    }
}
