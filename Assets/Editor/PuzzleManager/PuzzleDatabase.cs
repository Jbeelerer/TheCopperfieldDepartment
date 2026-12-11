using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Copperfield.PuzzleManager
{
    public enum IssueSeverity
    {
        Error,
        Warning,
        Info
    }

    public class PuzzleIssue
    {
        public IssueSeverity severity;
        public string message;
        public Object target;
        public int day;

        public PuzzleIssue(IssueSeverity severity, string message, Object target = null, int day = -1)
        {
            this.severity = severity;
            this.message = message;
            this.target = target;
            this.day = day;
        }
    }

    /// <summary>Everything the game loads for one entry of GameManager.dayOrder.</summary>
    public class DayData
    {
        public int index;          // index in GameManager.dayOrder == in-game day number
        public string folder = ""; // Resources folder name
        public string rootPath;    // e.g. Assets/Resources/7MurderMistery

        public readonly List<Case> cases = new List<Case>();
        public readonly List<SocialMediaPost> posts = new List<SocialMediaPost>();
        public readonly List<Mail> mails = new List<Mail>();
        public readonly List<Connections> connections = new List<Connections>();
        public readonly List<DMConversation> conversations = new List<DMConversation>();
        public readonly List<ArchiveData> archives = new List<ArchiveData>();

        // filled by Reindex
        public List<Person> suspects = new List<Person>();

        public Case CaseAsset => cases.Count > 0 ? cases[0] : null;

        public string CaseName
        {
            get
            {
                var c = CaseAsset;
                return c != null && !string.IsNullOrWhiteSpace(c.caseName) ? c.caseName : "";
            }
        }

        public Person Guilty
        {
            get
            {
                var c = CaseAsset;
                return c != null ? c.guiltyPerson as Person : null;
            }
        }

        public string Label => "Day " + index + "  ·  " + (CaseName != "" ? CaseName + "  (" + folder + ")" : folder);
        public string ShortLabel => "Day " + index + " · " + (CaseName != "" ? CaseName : folder);
    }

    /// <summary>Reads the puzzle data the same way GameManager does (Resources/&lt;dayOrder[day]&gt;/...).</summary>
    public class PuzzleDatabase
    {
        public readonly List<string> dayOrder = new List<string>();
        public string dayOrderSource = "";
        public SerializedObject gameManager; // only when a GameManager is in an open scene
        public int endDay = -1;

        public readonly List<DayData> days = new List<DayData>();
        public readonly List<Person> people = new List<Person>();
        public readonly List<SocialMediaUser> users = new List<SocialMediaUser>();
        public readonly List<ArchiveData> archives = new List<ArchiveData>();
        public readonly List<Case> allCases = new List<Case>();
        public readonly List<KeyValuePair<string, Case>> unlistedFolders = new List<KeyValuePair<string, Case>>();

        public readonly Dictionary<Person, List<int>> suspectDays = new Dictionary<Person, List<int>>();
        public readonly Dictionary<Person, int> arrestDay = new Dictionary<Person, int>();
        public readonly Dictionary<SocialMediaUser, List<KeyValuePair<int, SocialMediaPost>>> postsByUser =
            new Dictionary<SocialMediaUser, List<KeyValuePair<int, SocialMediaPost>>>();
        public readonly Dictionary<SocialMediaUser, List<KeyValuePair<int, DMConversation>>> dmsByUser =
            new Dictionary<SocialMediaUser, List<KeyValuePair<int, DMConversation>>>();

        public List<PuzzleIssue> issues = new List<PuzzleIssue>();

        public PuzzleNotes notes;
        /// <summary>Day on which each post is loaded (first day whose folder contains it).</summary>
        public readonly Dictionary<SocialMediaPost, int> postDay = new Dictionary<SocialMediaPost, int>();
        /// <summary>Post / archive document -> days that list it as a clue.</summary>
        public readonly Dictionary<Object, List<int>> clueUsedOn = new Dictionary<Object, List<int>>();

        public PuzzleNote Note(DayData d) => notes != null && d != null ? notes.Find(d.folder) : null;

        public List<int> ClueDays(Object asset) => asset != null && clueUsedOn.TryGetValue(asset, out var l) ? l : new List<int>();

        public int PostDay(SocialMediaPost p) => p != null && postDay.TryGetValue(p, out int d) ? d : -1;

        // ------------------------------------------------------------------ loading

        public static PuzzleDatabase Load()
        {
            var db = new PuzzleDatabase();
            db.ReadDayOrder();
            for (int i = 0; i < db.dayOrder.Count; i++)
                db.days.Add(new DayData { index = i, folder = db.dayOrder[i] ?? "" });

            db.people.AddRange(FindAll<Person>());
            db.users.AddRange(FindAll<SocialMediaUser>());
            db.archives.AddRange(FindAll<ArchiveData>());
            db.allCases.AddRange(FindAll<Case>());
            var posts = FindAll<SocialMediaPost>();
            var mails = FindAll<Mail>();
            var connections = FindAll<Connections>();
            var conversations = FindAll<DMConversation>();

            foreach (var d in db.days)
            {
                if (string.IsNullOrEmpty(d.folder)) continue;
                string prefix = d.folder.TrimEnd('/') + "/";
                Collect(db.allCases, prefix, d.cases, d);
                Collect(posts, prefix + "Posts/", d.posts, d);
                Collect(mails, prefix + "Mails/", d.mails, d);
                Collect(connections, prefix + "Connections/", d.connections, d);
                Collect(conversations, prefix + "Conversations/", d.conversations, d);
                if (d.rootPath == null) d.rootPath = "Assets/Resources/" + d.folder.TrimEnd('/');
                foreach (var a in db.archives)
                    if (a != null && a.startDay <= d.index && d.index <= a.endDay)
                        d.archives.Add(a);
            }

            // Resources folders that contain a Case but are not part of the day order
            var listed = new HashSet<string>(db.dayOrder.Where(f => !string.IsNullOrEmpty(f)).Select(f => f.TrimEnd('/')));
            var seen = new HashSet<string>();
            foreach (var c in db.allCases)
            {
                string rel = ResourcesRelative(AssetDatabase.GetAssetPath(c), out _);
                if (rel == null) continue;
                int slash = rel.IndexOf('/');
                if (slash <= 0) continue;
                string top = rel.Substring(0, slash);
                if (listed.Contains(top) || !seen.Add(top)) continue;
                db.unlistedFolders.Add(new KeyValuePair<string, Case>(top, c));
            }

            db.people.Sort((a, b) => EditorUtility.NaturalCompare(Name(a), Name(b)));
            db.users.Sort((a, b) => EditorUtility.NaturalCompare(Name(a), Name(b)));
            db.notes = PuzzleNotes.FindExisting();
            db.Reindex();
            return db;
        }

        /// <summary>Recomputes the cross references and checks without searching the project again.</summary>
        public void Reindex()
        {
            suspectDays.Clear();
            arrestDay.Clear();
            postsByUser.Clear();
            dmsByUser.Clear();
            postDay.Clear();
            clueUsedOn.Clear();

            foreach (var d in days)
            {
                d.cases.RemoveAll(x => x == null);
                d.posts.RemoveAll(x => x == null);
                d.mails.RemoveAll(x => x == null);
                d.connections.RemoveAll(x => x == null);
                d.conversations.RemoveAll(x => x == null);

                d.suspects = new List<Person>();
                var c = d.CaseAsset;
                if (c != null && c.people != null)
                {
                    foreach (var o in c.people)
                    {
                        var p = o as Person;
                        if (p != null && !d.suspects.Contains(p)) d.suspects.Add(p);
                    }
                }

                foreach (var p in d.suspects)
                {
                    if (!suspectDays.TryGetValue(p, out var list)) suspectDays[p] = list = new List<int>();
                    list.Add(d.index);
                }

                var g = d.Guilty;
                if (g != null && !arrestDay.ContainsKey(g)) arrestDay[g] = d.index;

                foreach (var post in d.posts)
                {
                    if (!postDay.ContainsKey(post)) postDay[post] = d.index;
                    if (post.author == null) continue;
                    if (!postsByUser.TryGetValue(post.author, out var list)) postsByUser[post.author] = list = new List<KeyValuePair<int, SocialMediaPost>>();
                    list.Add(new KeyValuePair<int, SocialMediaPost>(d.index, post));
                }

                foreach (var conv in d.conversations)
                {
                    AddDm(conv.conversationMember1, d.index, conv);
                    if (conv.conversationMember2 != conv.conversationMember1) AddDm(conv.conversationMember2, d.index, conv);
                }
            }

            foreach (var d in days)
            {
                var n = Note(d);
                if (n == null) continue;
                foreach (var c in (n.earlierPosts ?? new List<ClueRef>()).Concat(n.archiveDocs ?? new List<ClueRef>()))
                {
                    if (c == null || c.asset == null) continue;
                    if (!clueUsedOn.TryGetValue(c.asset, out var list)) clueUsedOn[c.asset] = list = new List<int>();
                    if (!list.Contains(d.index)) list.Add(d.index);
                }
            }

            issues = PuzzleChecks.Run(this);
        }

        void AddDm(SocialMediaUser u, int day, DMConversation conv)
        {
            if (u == null) return;
            if (!dmsByUser.TryGetValue(u, out var list)) dmsByUser[u] = list = new List<KeyValuePair<int, DMConversation>>();
            list.Add(new KeyValuePair<int, DMConversation>(day, conv));
        }

        // ------------------------------------------------------------------ day order

        void ReadDayOrder()
        {
            // 1) a GameManager in an open scene: read (and later edit) it directly
            foreach (var gm in Object.FindObjectsByType<GameManager>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (gm == null || EditorUtility.IsPersistent(gm)) continue;
                var so = new SerializedObject(gm);
                var prop = so.FindProperty("dayOrder");
                if (prop == null || !prop.isArray) continue;
                for (int i = 0; i < prop.arraySize; i++) dayOrder.Add(prop.GetArrayElementAtIndex(i).stringValue);
                var end = so.FindProperty("endDay");
                if (end != null) endDay = end.intValue;
                gameManager = so;
                dayOrderSource = "GameManager in open scene '" + gm.gameObject.scene.name + "' (order editable here)";
                return;
            }

            // 2) parse the scene file (build scenes first)
            var scenes = new List<string>();
            foreach (var s in EditorBuildSettings.scenes)
                if (s.enabled && !string.IsNullOrEmpty(s.path)) scenes.Add(s.path);
            foreach (var g in AssetDatabase.FindAssets("t:Scene", new[] { "Assets" }))
            {
                string p = AssetDatabase.GUIDToAssetPath(g);
                if (!scenes.Contains(p) && !p.Contains("_Recovery")) scenes.Add(p);
            }

            foreach (var path in scenes)
            {
                if (!File.Exists(path)) continue;
                string text;
                try { text = File.ReadAllText(path); }
                catch { continue; }
                if (!text.Contains("dayOrder")) continue;
                if (ParseDayOrder(text))
                {
                    dayOrderSource = "GameManager in " + path + "  (open that scene to re-order days here)";
                    return;
                }
            }

            // 3) fallback: every Resources folder with a Case
            var folders = new SortedSet<string>(System.StringComparer.Ordinal);
            foreach (var c in FindAll<Case>())
            {
                string rel = ResourcesRelative(AssetDatabase.GetAssetPath(c), out _);
                if (rel == null || rel.IndexOf('/') <= 0) continue;
                folders.Add(rel.Substring(0, rel.IndexOf('/')));
            }
            var sorted = folders.ToList();
            sorted.Sort(EditorUtility.NaturalCompare);
            dayOrder.Add("");
            dayOrder.AddRange(sorted);
            dayOrderSource = "No GameManager found – showing every Resources folder that contains a Case";
        }

        bool ParseDayOrder(string text)
        {
            var data = new SortedDictionary<int, string>();
            int size = -1;

            // prefab-instance overrides:  propertyPath: dayOrder.Array.data[3] \n value: 3Spiritual
            foreach (Match m in Regex.Matches(text, @"propertyPath: '?dayOrder\.Array\.data\[(\d+)\]'?[ \t]*\r?\n[ \t]*value: ?(.*)"))
                data[int.Parse(m.Groups[1].Value)] = Unquote(m.Groups[2].Value.TrimEnd('\r'));
            var sm = Regex.Match(text, @"propertyPath: '?dayOrder\.Array\.size'?[ \t]*\r?\n[ \t]*value: ?(\d+)");
            if (sm.Success) size = int.Parse(sm.Groups[1].Value);

            // plain serialized list:  dayOrder:\n  - 1Intro
            if (data.Count == 0)
            {
                var lm = Regex.Match(text, @"\n( *)dayOrder:[ \t]*\r?\n((?:\1- .*\r?\n)+)");
                if (lm.Success)
                {
                    int i = 0;
                    foreach (var line in lm.Groups[2].Value.Split('\n'))
                    {
                        string t = line.Trim();
                        if (t.StartsWith("- ")) data[i++] = Unquote(t.Substring(2));
                        else if (t == "-") data[i++] = "";
                    }
                }
            }

            if (data.Count == 0) return false;
            int count = size >= 0 ? size : data.Keys.Max() + 1;
            for (int i = 0; i < count; i++) dayOrder.Add(data.TryGetValue(i, out var v) ? v : "");

            var em = Regex.Match(text, @"propertyPath: endDay[ \t]*\r?\n[ \t]*value: ?(-?\d+)");
            if (!em.Success) em = Regex.Match(text, @"\n *endDay: (-?\d+)");
            if (em.Success) endDay = int.Parse(em.Groups[1].Value);
            return true;
        }

        static string Unquote(string s)
        {
            s = s.Trim();
            if (s.Length >= 2 && s[0] == '\'' && s[s.Length - 1] == '\'') return s.Substring(1, s.Length - 2).Replace("''", "'");
            if (s.Length >= 2 && s[0] == '"' && s[s.Length - 1] == '"') return s.Substring(1, s.Length - 2).Replace("\\\"", "\"");
            return s;
        }

        // ------------------------------------------------------------------ helpers

        static List<T> FindAll<T>() where T : Object
        {
            var list = new List<T>();
            var seen = new HashSet<string>();
            foreach (var guid in AssetDatabase.FindAssets("t:" + typeof(T).Name, new[] { "Assets" }))
            {
                if (!seen.Add(guid)) continue;
                var asset = AssetDatabase.LoadAssetAtPath<T>(AssetDatabase.GUIDToAssetPath(guid));
                if (asset != null) list.Add(asset);
            }
            return list;
        }

        static void Collect<T>(List<T> all, string prefix, List<T> into, DayData d) where T : Object
        {
            foreach (var a in all)
            {
                string rel = ResourcesRelative(AssetDatabase.GetAssetPath(a), out string root);
                if (rel == null || !rel.StartsWith(prefix, System.StringComparison.Ordinal)) continue;
                into.Add(a);
                if (d.rootPath == null) d.rootPath = root + d.folder.TrimEnd('/');
            }
            into.Sort((x, y) => EditorUtility.NaturalCompare(AssetDatabase.GetAssetPath(x), AssetDatabase.GetAssetPath(y)));
        }

        /// <summary>"Assets/Resources/7MurderMistery/Posts/a.asset" -> "7MurderMistery/Posts/a.asset", root "Assets/Resources/".</summary>
        public static string ResourcesRelative(string path, out string root)
        {
            root = null;
            if (string.IsNullOrEmpty(path)) return null;
            const string key = "/Resources/";
            int i = path.LastIndexOf(key, System.StringComparison.Ordinal);
            if (i < 0) return null;
            root = path.Substring(0, i + key.Length);
            return path.Substring(i + key.Length);
        }

        public DayData Day(int index) => index >= 0 && index < days.Count ? days[index] : null;

        public List<DayData> VisibleDays => days.Where(d => d.index > 0 || d.CaseAsset != null).ToList();

        public bool IsAfterEnd(DayData d) => endDay > 0 && d.index >= endDay;

        public List<SocialMediaUser> UsersOf(Person p)
        {
            var list = new List<SocialMediaUser>();
            if (p == null) return list;
            if (p.socialMediaUser != null) list.Add(p.socialMediaUser);
            foreach (var u in users)
                if (u != null && u.realPerson == p && !list.Contains(u)) list.Add(u);
            return list;
        }

        public Person PersonOf(SocialMediaUser u)
        {
            if (u == null) return null;
            if (u.realPerson != null) return u.realPerson;
            foreach (var p in people)
                if (p != null && p.socialMediaUser == u) return p;
            return null;
        }

        public int FirstSuspectDay(Person p) => suspectDays.TryGetValue(p, out var l) && l.Count > 0 ? l[0] : -1;
        public int LastSuspectDay(Person p) => suspectDays.TryGetValue(p, out var l) && l.Count > 0 ? l[l.Count - 1] : -1;
        public int ArrestDay(Person p) => p != null && arrestDay.TryGetValue(p, out int d) ? d : -1;
        public bool IsSuspectOn(Person p, int day) => suspectDays.TryGetValue(p, out var l) && l.Contains(day);

        public static string Name(Object o)
        {
            if (o == null) return "—";
            switch (o)
            {
                case Person p: return string.IsNullOrWhiteSpace(p.personName) ? p.name : p.personName;
                case SocialMediaUser u: return "@" + (string.IsNullOrWhiteSpace(u.username) ? u.name : u.username);
                case SocialMediaPost sp: return "Post “" + (string.IsNullOrWhiteSpace(sp.contentShort) ? sp.name : sp.contentShort) + "”";
                case ArchiveData a: return string.IsNullOrWhiteSpace(a.archivename) ? a.name : a.archivename;
                default: return o.name;
            }
        }
    }
}
