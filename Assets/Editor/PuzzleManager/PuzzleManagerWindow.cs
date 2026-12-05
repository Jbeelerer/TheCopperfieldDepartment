using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Copperfield.PuzzleManager
{
    /// <summary>
    /// Tools ▸ Copperfield ▸ Puzzle Manager
    /// Overview and editing of all puzzle days: cases, suspects, posts, users, DMs, mails, connections,
    /// a suspect/arrest timeline, team notes and consistency checks. Works directly on the ScriptableObjects.
    /// </summary>
    public class PuzzleManagerWindow : EditorWindow
    {
        enum Tab { Timeline, Day, People, Users, Checks }

        [SerializeField] Tab tab = Tab.Timeline;
        [SerializeField] int selectedDay = 1;
        [SerializeField] string search = "";
        [SerializeField] bool sortPostsByTime;
        [SerializeField] bool showUnusedPeople;
        [SerializeField] bool showUnusedUsers;
        [SerializeField] bool showErrors = true, showWarnings = true, showInfos = true;
        [SerializeField] Person selectedPerson;
        [SerializeField] SocialMediaUser selectedUser;
        [SerializeField] string newDayFolder = "";

        PuzzleDatabase db;
        PuzzleNotes notes;
        bool needsReload = true;
        bool needsReindex;

        Vector2 scroll, listScroll;
        readonly HashSet<Object> expanded = new HashSet<Object>();
        readonly Dictionary<Object, SerializedObject> soCache = new Dictionary<Object, SerializedObject>();
        readonly Dictionary<string, bool> foldouts = new Dictionary<string, bool>();

        // styles / colours
        GUIStyle wrap, wrapMini, card, bubble, header, centeredMini, listEntry, badge;
        static readonly Color SuspectColor = new Color(0.27f, 0.52f, 0.9f, 0.9f);
        static readonly Color GuiltyColor = new Color(0.88f, 0.26f, 0.24f, 1f);
        static readonly Color AgainColor = new Color(0.95f, 0.6f, 0.15f, 1f);
        static readonly Color RemovedColor = new Color(0.5f, 0.5f, 0.5f, 0.55f);
        static readonly Color StripeColor = new Color(0.5f, 0.5f, 0.5f, 0.07f);
        static readonly Color AfterEndColor = new Color(0.5f, 0.5f, 0.5f, 0.18f);
        static readonly Color ClueColor = new Color(0.62f, 0.4f, 0.9f, 0.95f);
        static readonly Color SelectedColor = new Color(0.24f, 0.49f, 0.9f, 0.35f);

        [MenuItem("Tools/Copperfield/Puzzle Manager")]
        public static void Open()
        {
            var w = GetWindow<PuzzleManagerWindow>();
            w.titleContent = new GUIContent("Puzzle Manager");
            w.minSize = new Vector2(720, 420);
            w.Show();
        }

        void OnEnable()
        {
            wantsMouseMove = true;
            EditorApplication.projectChanged += MarkReload;
            Undo.undoRedoPerformed += MarkReload;
            EditorSceneManager.sceneOpened += OnSceneOpened;
            EditorSceneManager.sceneClosed += OnSceneClosed;
            needsReload = true;
        }

        void OnDisable()
        {
            EditorApplication.projectChanged -= MarkReload;
            Undo.undoRedoPerformed -= MarkReload;
            EditorSceneManager.sceneOpened -= OnSceneOpened;
            EditorSceneManager.sceneClosed -= OnSceneClosed;
            SaveNotes();
        }

        void OnLostFocus() => SaveNotes();

        void OnSceneOpened(Scene s, OpenSceneMode m) => MarkReload();
        void OnSceneClosed(Scene s) => MarkReload();

        void MarkReload()
        {
            needsReload = true;
            Repaint();
        }

        void SaveNotes()
        {
            if (notes != null) AssetDatabase.SaveAssetIfDirty(notes);
        }

        void Reload()
        {
            db = PuzzleDatabase.Load();
            notes = db.notes;
            foreach (var key in soCache.Keys.Where(k => k == null).ToList()) soCache.Remove(key);
            expanded.RemoveWhere(o => o == null);
            needsReload = false;
            needsReindex = false;
        }

        // ================================================================== GUI

        void OnGUI()
        {
            InitStyles();
            if (db == null || (Event.current.type == EventType.Layout && needsReload)) Reload();
            else if (Event.current.type == EventType.Layout && needsReindex)
            {
                db.Reindex();
                needsReindex = false;
            }

            DrawToolbar();
            switch (tab)
            {
                case Tab.Timeline: DrawTimeline(); break;
                case Tab.Day: DrawDay(); break;
                case Tab.People: DrawPeople(); break;
                case Tab.Users: DrawUsers(); break;
                case Tab.Checks: DrawChecks(); break;
            }
        }

        void InitStyles()
        {
            if (wrap != null) return;
            wrap = new GUIStyle(EditorStyles.label) { wordWrap = true, richText = false };
            wrapMini = new GUIStyle(EditorStyles.miniLabel) { wordWrap = true };
            card = new GUIStyle(EditorStyles.helpBox) { padding = new RectOffset(8, 8, 6, 6), margin = new RectOffset(4, 4, 3, 3) };
            bubble = new GUIStyle(EditorStyles.helpBox) { wordWrap = true, fontSize = 12, padding = new RectOffset(8, 8, 5, 5) };
            header = new GUIStyle(EditorStyles.boldLabel) { fontSize = 14, margin = new RectOffset(4, 4, 10, 4) };
            centeredMini = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleCenter };
            listEntry = new GUIStyle(EditorStyles.label) { alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Clip };
            badge = new GUIStyle(EditorStyles.miniButton) { fixedHeight = 16, padding = new RectOffset(5, 5, 1, 1) };
        }

        void DrawToolbar()
        {
            int errors = db.issues.Count(i => i.severity == IssueSeverity.Error);
            int warnings = db.issues.Count(i => i.severity == IssueSeverity.Warning);
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                var labels = new[] { "Timeline", "Day", "People", "Users", "Checks  " + errors + " ⛔  " + warnings + " ⚠" };
                var newTab = (Tab)GUILayout.Toolbar((int)tab, labels, EditorStyles.toolbarButton, GUILayout.Width(470));
                if (newTab != tab)
                {
                    tab = newTab;
                    scroll = Vector2.zero;
                    GUI.FocusControl(null);
                }
                GUILayout.FlexibleSpace();
                search = EditorGUILayout.TextField(search, EditorStyles.toolbarSearchField, GUILayout.Width(200));
                if (GUILayout.Button(new GUIContent("Refresh", "Re-scan the project"), EditorStyles.toolbarButton)) MarkReload();
                if (GUILayout.Button(new GUIContent("Export .md", "Write PuzzleOverview.md (readable overview of all puzzles) into the project root"), EditorStyles.toolbarButton))
                {
                    string path = PuzzleExport.Write(db, notes);
                    EditorUtility.RevealInFinder(path);
                }
            }
        }

        bool Matches(params string[] texts)
        {
            if (string.IsNullOrWhiteSpace(search)) return true;
            foreach (var t in texts)
                if (!string.IsNullOrEmpty(t) && t.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            return false;
        }

        static string N(Object o) => PuzzleDatabase.Name(o);

        bool Fold(string key, string label, bool defaultOpen = true)
        {
            if (!foldouts.TryGetValue(key, out bool open)) open = defaultOpen;
            bool now = EditorGUILayout.Foldout(open, label, true, EditorStyles.foldoutHeader);
            if (now != open)
            {
                foldouts[key] = now;
                GUIUtility.ExitGUI();
            }
            return now;
        }

        void Header(string text) => GUILayout.Label(text, header);

        void OpenDay(int index)
        {
            selectedDay = index;
            tab = Tab.Day;
            scroll = Vector2.zero;
            GUI.FocusControl(null);
            Repaint();
        }

        void OpenPerson(Person p)
        {
            selectedPerson = p;
            tab = Tab.People;
            scroll = Vector2.zero;
            Repaint();
        }

        void OpenUser(SocialMediaUser u)
        {
            selectedUser = u;
            tab = Tab.Users;
            scroll = Vector2.zero;
            Repaint();
        }

        /// <summary>Run a state change from inside OnGUI and restart the GUI pass (avoids layout mismatch errors).</summary>
        void Do(Action a)
        {
            a();
            Repaint();
            GUIUtility.ExitGUI();
        }

        // ================================================================== TIMELINE

        void DrawTimeline()
        {
            using (var sv = new EditorGUILayout.ScrollViewScope(scroll))
            {
                scroll = sv.scrollPosition;
                EditorGUILayout.LabelField("Day order: " + db.dayOrderSource + (db.endDay > 0 ? "   ·   GameManager.endDay = " + db.endDay : ""), EditorStyles.miniLabel);

                Header("Puzzle days");
                DrawDayTable();
                DrawNewDay();

                Header("Suspect timeline");
                DrawLegend();
                var days = db.VisibleDays;
                var rows = db.suspectDays.Keys
                    .Where(p => p != null && Matches(N(p), p.name))
                    .OrderBy(p => db.FirstSuspectDay(p)).ThenBy(p => N(p)).ToList();
                DrawMatrix(days, rows, true);

                Header("Who enters and leaves when");
                DrawEventLog(days);

                Header("Archive documents  (purple ! = needed for that day's puzzle, red ! = needed but not available)");
                DrawArchiveTimeline(days);
                GUILayout.Space(20);
            }
        }

        void DrawDayTable()
        {
            bool canReorder = db.gameManager != null && db.gameManager.targetObject != null;
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                GUILayout.Label("Day", GUILayout.Width(44));
                GUILayout.Label("Case", GUILayout.Width(170));
                GUILayout.Label("Folder", GUILayout.Width(160));
                GUILayout.Label("Status", GUILayout.Width(80));
                GUILayout.Label("Guilty", GUILayout.Width(140));
                GUILayout.Label(new GUIContent("Sus", "Suspects"), GUILayout.Width(30));
                GUILayout.Label("Posts", GUILayout.Width(38));
                GUILayout.Label(new GUIContent("DMs", "Private message conversations"), GUILayout.Width(34));
                GUILayout.Label("Mails", GUILayout.Width(36));
                GUILayout.Label(new GUIContent("Con", "Pinboard connections"), GUILayout.Width(30));
                GUILayout.Label(new GUIContent("Clues", "Linked posts from earlier days (p) and archive documents (a)"), GUILayout.Width(46));
                GUILayout.Label("Checks", GUILayout.Width(60));
                if (canReorder) GUILayout.Label("Order", GUILayout.Width(50));
                GUILayout.FlexibleSpace();
            }

            int row = 0;
            foreach (var d in db.VisibleDays)
            {
                var n = notes != null ? notes.Find(d.folder) : null;
                if (!Matches(d.folder, d.CaseName, N(d.Guilty), n != null ? n.owner : null, n != null ? n.notes : null)) continue;

                Rect r = EditorGUILayout.BeginHorizontal(GUILayout.Height(20));
                if (Event.current.type == EventType.Repaint)
                {
                    if (row++ % 2 == 0) EditorGUI.DrawRect(r, StripeColor);
                    if (db.IsAfterEnd(d)) EditorGUI.DrawRect(r, AfterEndColor);
                }

                if (GUILayout.Button(d.index.ToString(), EditorStyles.miniButton, GUILayout.Width(40))) Do(() => OpenDay(d.index));
                GUILayout.Space(4);
                GUILayout.Label(new GUIContent(d.CaseName, d.CaseName), listEntry, GUILayout.Width(170));
                GUILayout.Label(new GUIContent(d.folder, d.rootPath), EditorStyles.miniLabel, GUILayout.Width(160));
                var old = GUI.contentColor;
                if (n != null) GUI.contentColor = StatusColor(n.status);
                GUILayout.Label(n != null ? n.status.ToString() : "—", EditorStyles.miniLabel, GUILayout.Width(80));
                GUI.contentColor = old;
                GUILayout.Label(N(d.Guilty), listEntry, GUILayout.Width(140));
                GUILayout.Label(d.suspects.Count.ToString(), GUILayout.Width(30));
                GUILayout.Label(d.posts.Count.ToString(), GUILayout.Width(38));
                GUILayout.Label(d.conversations.Count.ToString(), GUILayout.Width(34));
                GUILayout.Label(d.mails.Count.ToString(), GUILayout.Width(36));
                GUILayout.Label(d.connections.Count.ToString(), GUILayout.Width(30));
                int cp = n != null && n.earlierPosts != null ? n.earlierPosts.Count : 0;
                int ca = n != null && n.archiveDocs != null ? n.archiveDocs.Count : 0;
                GUILayout.Label(cp + ca == 0 ? "" : (cp > 0 ? cp + "p " : "") + (ca > 0 ? ca + "a" : ""), GUILayout.Width(46));
                int e = db.issues.Count(i => i.day == d.index && i.severity == IssueSeverity.Error);
                int w = db.issues.Count(i => i.day == d.index && i.severity == IssueSeverity.Warning);
                GUILayout.Label(e + w == 0 ? "✓" : (e > 0 ? e + "⛔ " : "") + (w > 0 ? w + "⚠" : ""), GUILayout.Width(60));
                if (canReorder)
                {
                    using (new EditorGUI.DisabledScope(d.index <= 1))
                        if (GUILayout.Button("▲", EditorStyles.miniButtonLeft, GUILayout.Width(22))) Do(() => MoveDay(d.index, d.index - 1));
                    using (new EditorGUI.DisabledScope(d.index >= db.days.Count - 1))
                        if (GUILayout.Button("▼", EditorStyles.miniButtonRight, GUILayout.Width(22))) Do(() => MoveDay(d.index, d.index + 1));
                }
                GUILayout.FlexibleSpace();
                EditorGUILayout.EndHorizontal();
            }
            if (db.gameManager == null)
                EditorGUILayout.LabelField("Open the main scene to re-order days from here.", EditorStyles.miniLabel);
        }

        static Color StatusColor(PuzzleStatus s)
        {
            switch (s)
            {
                case PuzzleStatus.Idea: return new Color(0.7f, 0.6f, 0.95f);
                case PuzzleStatus.Writing: return new Color(0.95f, 0.75f, 0.3f);
                case PuzzleStatus.Implemented: return new Color(0.55f, 0.75f, 1f);
                case PuzzleStatus.Testing: return new Color(1f, 0.6f, 0.3f);
                case PuzzleStatus.Polished: return new Color(0.5f, 0.9f, 0.7f);
                case PuzzleStatus.Done: return new Color(0.4f, 0.85f, 0.4f);
                default: return new Color(0.6f, 0.6f, 0.6f);
            }
        }

        void MoveDay(int from, int to)
        {
            var so = db.gameManager;
            if (so == null || so.targetObject == null) return;
            so.Update();
            var prop = so.FindProperty("dayOrder");
            if (prop == null || to < 0 || to >= prop.arraySize) return;
            prop.MoveArrayElement(from, to);
            so.ApplyModifiedProperties();
            var gm = so.targetObject as Component;
            if (gm != null) EditorSceneManager.MarkSceneDirty(gm.gameObject.scene);
            needsReload = true;
        }

        void DrawNewDay()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(new GUIContent("New puzzle folder", "Creates Assets/Resources/<name> with Posts, Mails, Connections, Conversations and a Case. " +
                                                                    "If the main scene is open it is also appended to GameManager.dayOrder."), GUILayout.Width(115));
                newDayFolder = EditorGUILayout.TextField(newDayFolder, GUILayout.Width(200));
                using (new EditorGUI.DisabledScope(string.IsNullOrWhiteSpace(newDayFolder)))
                    if (GUILayout.Button("Create day", EditorStyles.miniButton, GUILayout.Width(90)))
                        Do(() => CreateDay(newDayFolder.Trim()));
                GUILayout.FlexibleSpace();
            }
        }

        void CreateDay(string folder)
        {
            string root = "Assets/Resources/" + folder;
            if (AssetDatabase.IsValidFolder(root) &&
                !EditorUtility.DisplayDialog("Folder exists", root + " already exists. Add missing sub folders / Case anyway?", "Yes", "Cancel"))
                return;
            foreach (var sub in new[] { "Posts", "Mails", "Connections", "Conversations" })
                PuzzleAssetUtil.EnsureFolder(root + "/" + sub);
            Case c = null;
            if (AssetDatabase.FindAssets("t:Case", new[] { root }).Length == 0)
            {
                int nextId = db.allCases.Count == 0 ? 1 : db.allCases.Max(x => x.id) + 1;
                c = PuzzleAssetUtil.Create<Case>(root, "Case" + nextId, x =>
                {
                    x.id = nextId;
                    x.caseName = folder;
                    x.people = new ScriptableObject[0];
                    x.personReasoning = new List<PersonReasoning>();
                });
            }

            bool added = false;
            var so = db.gameManager;
            if (so != null && so.targetObject != null)
            {
                so.Update();
                var prop = so.FindProperty("dayOrder");
                prop.InsertArrayElementAtIndex(prop.arraySize);
                prop.GetArrayElementAtIndex(prop.arraySize - 1).stringValue = folder;
                so.ApplyModifiedProperties();
                var gm = so.targetObject as Component;
                if (gm != null) EditorSceneManager.MarkSceneDirty(gm.gameObject.scene);
                added = true;
            }
            if (!added)
                EditorUtility.DisplayDialog("Puzzle folder created",
                    root + " was created.\n\nThe main scene isn't open, so add \"" + folder + "\" to GameManager ▸ Day Order yourself " +
                    "(or open the scene and create it again from here).", "OK");
            newDayFolder = "";
            if (c != null) PuzzleAssetUtil.Ping(c);
            needsReload = true;
        }

        void DrawLegend()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                LegendItem(SuspectColor, "suspect");
                LegendItem(GuiltyColor, "guilty → arrested");
                LegendItem(AgainColor, "suspect again after arrest");
                LegendItem(RemovedColor, "already arrested");
                LegendItem(AfterEndColor, "after GameManager.endDay");
                GUILayout.FlexibleSpace();
            }
            EditorGUILayout.LabelField("Click a name to open the person, a cell or day number to open that day.", EditorStyles.miniLabel);
        }

        void LegendItem(Color c, string label)
        {
            Rect r = GUILayoutUtility.GetRect(12, 12, GUILayout.Width(12), GUILayout.Height(12));
            r.y += 3;
            EditorGUI.DrawRect(r, c);
            GUILayout.Label(label, EditorStyles.miniLabel, GUILayout.ExpandWidth(false));
            GUILayout.Space(8);
        }

        const float NameW = 190f, CellW = 24f, RowH = 20f, HeadH = 20f, TailW = 170f;

        void DrawMatrix(List<DayData> days, List<Person> rows, bool showHeader)
        {
            float w = NameW + days.Count * CellW + TailW;
            float h = (showHeader ? HeadH : 0) + rows.Count * RowH;
            Rect area = GUILayoutUtility.GetRect(w, h, GUILayout.Width(w), GUILayout.Height(h));
            var e = Event.current;
            bool repaint = e.type == EventType.Repaint;
            float y0 = area.y;

            if (showHeader)
            {
                for (int i = 0; i < days.Count; i++)
                {
                    var d = days[i];
                    var r = new Rect(area.x + NameW + i * CellW, area.y, CellW, HeadH);
                    if (repaint && db.IsAfterEnd(d)) EditorGUI.DrawRect(r, AfterEndColor);
                    GUI.Label(r, new GUIContent(d.index.ToString(), d.Label), centeredMini);
                    if (e.type == EventType.MouseDown && r.Contains(e.mousePosition)) Do(() => OpenDay(d.index));
                }
                GUI.Label(new Rect(area.x + NameW + days.Count * CellW + 8, area.y, TailW, HeadH), "first seen → left", EditorStyles.miniLabel);
                y0 += HeadH;
            }

            for (int row = 0; row < rows.Count; row++)
            {
                var p = rows[row];
                float y = y0 + row * RowH;
                if (repaint && row % 2 == 0) EditorGUI.DrawRect(new Rect(area.x, y, w, RowH), StripeColor);

                var nameRect = new Rect(area.x + 2, y, NameW - 4, RowH);
                GUI.Label(nameRect, new GUIContent(N(p), p.description), listEntry);
                if (e.type == EventType.MouseDown && nameRect.Contains(e.mousePosition)) Do(() => OpenPerson(p));

                int arrested = db.ArrestDay(p);
                for (int i = 0; i < days.Count; i++)
                {
                    var d = days[i];
                    var cell = new Rect(area.x + NameW + i * CellW, y, CellW, RowH);
                    var inner = new Rect(cell.x + 2, cell.y + 2, cell.width - 4, cell.height - 4);
                    bool guilty = d.Guilty == p;
                    bool sus = d.suspects.Contains(p);
                    bool afterArrest = arrested >= 0 && d.index > arrested;
                    string tip = d.ShortLabel;

                    if (repaint)
                    {
                        if (db.IsAfterEnd(d)) EditorGUI.DrawRect(cell, AfterEndColor);
                        if (guilty) EditorGUI.DrawRect(inner, GuiltyColor);
                        else if (sus) EditorGUI.DrawRect(inner, afterArrest ? AgainColor : SuspectColor);
                        else if (afterArrest) EditorGUI.DrawRect(new Rect(cell.x, cell.y + RowH / 2 - 1, cell.width, 2), RemovedColor);
                    }
                    if (guilty)
                    {
                        GUI.Label(inner, "G", centeredMini);
                        tip += "\nGUILTY – arrested";
                    }
                    else if (sus) tip += afterArrest ? "\nSuspect again although arrested on day " + arrested : "\nSuspect";
                    else if (afterArrest) tip += "\nArrested on day " + arrested;
                    else tip = "";

                    if (tip != "") GUI.Label(cell, new GUIContent("", tip), GUIStyle.none);
                    if ((sus || guilty) && e.type == EventType.MouseDown && cell.Contains(e.mousePosition)) Do(() => OpenDay(d.index));
                }

                int first = db.FirstSuspectDay(p);
                string tail = first >= 0 ? "day " + first + " → " + (arrested >= 0 ? "arrested day " + arrested : "last day " + db.LastSuspectDay(p)) : "never a suspect";
                GUI.Label(new Rect(area.x + NameW + days.Count * CellW + 8, y, TailW, RowH), tail, EditorStyles.miniLabel);
            }
        }

        void DrawEventLog(List<DayData> days)
        {
            var seen = new HashSet<Person>();
            foreach (var d in days)
            {
                if (d.CaseAsset == null) continue;
                var introduced = d.suspects.Where(p => !seen.Contains(p)).ToList();
                foreach (var p in d.suspects) seen.Add(p);
                var g = d.Guilty;
                bool arrestedHere = g != null && db.ArrestDay(g) == d.index;
                var again = d.suspects.Where(p => db.ArrestDay(p) >= 0 && db.ArrestDay(p) < d.index).ToList();
                if (!Matches(d.CaseName, d.folder, N(g)) && !introduced.Any(p => Matches(N(p))) && !again.Any(p => Matches(N(p)))) continue;

                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button(d.index.ToString(), EditorStyles.miniButton, GUILayout.Width(40))) Do(() => OpenDay(d.index));
                    using (new EditorGUILayout.VerticalScope())
                    {
                        GUILayout.Label(d.CaseName != "" ? d.CaseName : d.folder, EditorStyles.boldLabel);
                        if (introduced.Count > 0) GUILayout.Label("New suspects: " + string.Join(", ", introduced.Select(N)), wrapMini);
                        var note = db.Note(d);
                        if (note != null && note.ClueCount > 0)
                        {
                            var fromDays = (note.earlierPosts ?? new List<ClueRef>()).Where(c => c != null && c.asset is SocialMediaPost)
                                .Select(c => db.PostDay((SocialMediaPost)c.asset)).Where(x => x >= 0).Distinct().OrderBy(x => x).ToList();
                            var docs = (note.archiveDocs ?? new List<ClueRef>()).Where(c => c != null && c.asset != null).Select(c => N(c.asset)).ToList();
                            string clueText = (fromDays.Count > 0 ? "Uses posts from day " + string.Join(", ", fromDays) : "") +
                                              (fromDays.Count > 0 && docs.Count > 0 ? "  ·  " : "") +
                                              (docs.Count > 0 ? "Archive: " + string.Join(", ", docs) : "");
                            GUILayout.Label(clueText, wrapMini);
                        }
                        if (arrestedHere)
                        {
                            var old = GUI.contentColor;
                            GUI.contentColor = GuiltyColor;
                            GUILayout.Label("Arrested / removed: " + N(g), EditorStyles.miniBoldLabel);
                            GUI.contentColor = old;
                        }
                        else if (g != null)
                            GUILayout.Label("Guilty: " + N(g) + " (already arrested on day " + db.ArrestDay(g) + ")", EditorStyles.miniLabel);
                        if (again.Count > 0)
                        {
                            var old = GUI.contentColor;
                            GUI.contentColor = AgainColor;
                            GUILayout.Label("Back although arrested: " + string.Join(", ", again.Select(p => N(p) + " (day " + db.ArrestDay(p) + ")")), wrapMini);
                            GUI.contentColor = old;
                        }
                    }
                }
            }
        }

        void DrawArchiveTimeline(List<DayData> days)
        {
            var archives = db.archives.Where(a => a != null && Matches(N(a), a.categoryName, a.content)).OrderBy(a => a.startDay).ThenBy(a => N(a)).ToList();
            if (archives.Count == 0)
            {
                GUILayout.Label("No ArchiveData assets.", EditorStyles.miniLabel);
                return;
            }
            float w = NameW + days.Count * CellW + TailW;
            Rect area = GUILayoutUtility.GetRect(w, archives.Count * RowH, GUILayout.Width(w), GUILayout.Height(archives.Count * RowH));
            var e = Event.current;
            for (int row = 0; row < archives.Count; row++)
            {
                var a = archives[row];
                float y = area.y + row * RowH;
                if (e.type == EventType.Repaint && row % 2 == 0) EditorGUI.DrawRect(new Rect(area.x, y, w, RowH), StripeColor);
                var nameRect = new Rect(area.x + 2, y, NameW - 4, RowH);
                GUI.Label(nameRect, new GUIContent(N(a), a.categoryName), listEntry);
                if (e.type == EventType.MouseDown && nameRect.Contains(e.mousePosition)) Do(() => PuzzleAssetUtil.Ping(a));
                for (int i = 0; i < days.Count; i++)
                {
                    var d = days[i];
                    if (d.index < a.startDay || d.index > a.endDay) continue;
                    var cell = new Rect(area.x + NameW + i * CellW, y + RowH / 2 - 3, CellW, 6);
                    if (e.type == EventType.Repaint) EditorGUI.DrawRect(cell, new Color(0.45f, 0.75f, 0.55f, 0.8f));
                    if (db.ClueDays(a).Contains(d.index))
                    {
                        var mark = new Rect(area.x + NameW + i * CellW + 3, y + 2, CellW - 6, RowH - 4);
                        if (e.type == EventType.Repaint) EditorGUI.DrawRect(mark, ClueColor);
                        GUI.Label(mark, new GUIContent("!", "Needed for " + d.ShortLabel), centeredMini);
                        if (e.type == EventType.MouseDown && mark.Contains(e.mousePosition)) Do(() => OpenDay(d.index));
                    }
                }
                foreach (int cd in db.ClueDays(a))
                {
                    if (cd >= a.startDay && cd <= a.endDay) continue;
                    int col = days.FindIndex(x => x.index == cd);
                    if (col < 0) continue;
                    var bad = new Rect(area.x + NameW + col * CellW + 3, y + 2, CellW - 6, RowH - 4);
                    if (e.type == EventType.Repaint) EditorGUI.DrawRect(bad, GuiltyColor);
                    GUI.Label(bad, new GUIContent("!", "Needed for day " + cd + " but not available then"), centeredMini);
                }
                GUI.Label(new Rect(area.x + NameW + days.Count * CellW + 8, y, TailW, RowH),
                    "days " + a.startDay + "–" + (a.endDay >= 100 ? "end" : a.endDay.ToString()), EditorStyles.miniLabel);
            }
        }

        // ================================================================== DAY

        void DrawDay()
        {
            var days = db.VisibleDays;
            if (days.Count == 0)
            {
                EditorGUILayout.HelpBox("No puzzle days found.", MessageType.Info);
                return;
            }
            int pos = days.FindIndex(x => x.index == selectedDay);
            if (pos < 0)
            {
                pos = 0;
                selectedDay = days[0].index;
            }
            var d = days[pos];

            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                using (new EditorGUI.DisabledScope(pos == 0))
                    if (GUILayout.Button("◀", EditorStyles.toolbarButton, GUILayout.Width(26))) Do(() => OpenDay(days[pos - 1].index));
                int newPos = EditorGUILayout.Popup(pos, days.Select(x => x.Label.Replace("/", "∕")).ToArray(), EditorStyles.toolbarPopup, GUILayout.Width(330));
                if (newPos != pos) Do(() => OpenDay(days[newPos].index));
                using (new EditorGUI.DisabledScope(pos >= days.Count - 1))
                    if (GUILayout.Button("▶", EditorStyles.toolbarButton, GUILayout.Width(26))) Do(() => OpenDay(days[pos + 1].index));
                GUILayout.Space(10);
                if (GUILayout.Button("Show folder", EditorStyles.toolbarButton)) PuzzleAssetUtil.Ping(AssetDatabase.LoadMainAssetAtPath(d.rootPath));
                GUILayout.FlexibleSpace();
                GUILayout.Label("New:", EditorStyles.miniLabel);
                if (GUILayout.Button("Post", EditorStyles.toolbarButton)) Do(() => NewPost(d));
                if (GUILayout.Button("DM", EditorStyles.toolbarButton)) Do(() => NewConversation(d));
                if (GUILayout.Button("Mail", EditorStyles.toolbarButton)) Do(() => NewMail(d));
                if (GUILayout.Button("Connection", EditorStyles.toolbarButton)) Do(() => NewConnection(d));
            }

            using (var sv = new EditorGUILayout.ScrollViewScope(scroll))
            {
                scroll = sv.scrollPosition;
                if (db.IsAfterEnd(d))
                    EditorGUILayout.HelpBox("This day is at or after GameManager.endDay (" + db.endDay + ") – players currently never reach it.", MessageType.Info);

                var dayIssues = db.issues.Where(i => i.day == d.index && i.severity != IssueSeverity.Info).ToList();
                foreach (var i in dayIssues)
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        EditorGUILayout.HelpBox(i.message, i.severity == IssueSeverity.Error ? MessageType.Error : MessageType.Warning);
                        if (i.target != null && GUILayout.Button("Select", GUILayout.Width(50), GUILayout.Height(38))) PuzzleAssetUtil.Ping(i.target);
                    }
                }

                DrawNotes(d);
                DrawCase(d);
                DrawEarlierPosts(d);
                DrawArchiveSection(d);

                if (Fold("posts", "Posts (" + d.posts.Count + ")"))
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        GUILayout.Label("Order:", EditorStyles.miniLabel, GUILayout.Width(40));
                        bool byTime = GUILayout.Toggle(sortPostsByTime, sortPostsByTime ? "by date / time" : "by asset name (≈ load order)", EditorStyles.miniButton, GUILayout.Width(180));
                        if (byTime != sortPostsByTime) Do(() => sortPostsByTime = byTime);
                        GUILayout.FlexibleSpace();
                    }
                    IEnumerable<SocialMediaPost> posts = d.posts;
                    if (sortPostsByTime) posts = posts.OrderBy(p => SortableDate(p.date)).ThenBy(p => SortableTime(p.time));
                    foreach (var p in posts.ToList())
                        if (Matches(p.content, p.contentShort, p.name, N(p.author)))
                            DrawPostCard(p, d);
                }

                if (Fold("dms", "Private messages (" + d.conversations.Count + ")"))
                    foreach (var c in d.conversations.ToList())
                        if (Matches(c.name, N(c.conversationMember1), N(c.conversationMember2)) ||
                            (c.messages != null && c.messages.Any(m => m != null && Matches(m.message))))
                            DrawConversation(c, d);

                if (Fold("mails", "Mails (" + d.mails.Count + ")"))
                    foreach (var m in d.mails.ToList())
                        if (Matches(m.title, m.sender, m.message, m.name))
                            DrawMail(m, d);

                if (Fold("connections", "Pinboard connections (" + d.connections.Count + ")"))
                    foreach (var c in d.connections.ToList())
                        DrawConnection(c, d);

                var infos = db.issues.Where(i => i.day == d.index && i.severity == IssueSeverity.Info).ToList();
                if (infos.Count > 0 && Fold("dayinfos", "Notes from checks (" + infos.Count + ")", false))
                    foreach (var i in infos) DrawIssueRow(i, false);

                GUILayout.Space(20);
            }
        }

        static string SortableDate(string date)
        {
            // dd.MM.yyyy -> yyyyMMdd (falls back to the raw string)
            if (string.IsNullOrEmpty(date)) return "";
            var parts = date.Trim().Split('.', '/', '-');
            if (parts.Length == 3 && parts[2].Length == 4) return parts[2] + parts[1].PadLeft(2, '0') + parts[0].PadLeft(2, '0');
            return date;
        }

        static int SortableTime(string time)
        {
            if (string.IsNullOrEmpty(time)) return 0;
            string t = time.Trim().ToUpperInvariant();
            bool pm = t.EndsWith("PM"), am = t.EndsWith("AM");
            t = t.Replace("AM", "").Replace("PM", "").Trim();
            var parts = t.Split(':');
            if (parts.Length < 2 || !int.TryParse(parts[0], out int h) || !int.TryParse(parts[1], out int m)) return 0;
            if (pm && h < 12) h += 12;
            if (am && h == 12) h = 0;
            return h * 60 + m;
        }

        // ---- notes

        void DrawNotes(DayData d)
        {
            if (!Fold("notes", "Team notes", true)) return;
            var n = notes != null ? notes.Find(d.folder) : null;
            using (new EditorGUILayout.VerticalScope(card))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUI.BeginChangeCheck();
                    GUILayout.Label("Status", GUILayout.Width(45));
                    var status = (PuzzleStatus)EditorGUILayout.EnumPopup(n != null ? n.status : PuzzleStatus.Implemented, GUILayout.Width(110));
                    GUILayout.Space(10);
                    GUILayout.Label("Owner", GUILayout.Width(45));
                    string owner = EditorGUILayout.TextField(n != null ? n.owner : "", GUILayout.Width(150));
                    if (EditorGUI.EndChangeCheck())
                    {
                        var e = EditNote(d.folder);
                        e.status = status;
                        e.owner = owner;
                    }
                    GUILayout.FlexibleSpace();
                    if (n == null) GUILayout.Label("(not tracked yet)", EditorStyles.miniLabel);
                }

                EditorGUI.BeginChangeCheck();
                string text = EditorGUILayout.TextArea(n != null ? n.notes : "", new GUIStyle(EditorStyles.textArea) { wordWrap = true }, GUILayout.MinHeight(40));
                if (EditorGUI.EndChangeCheck()) EditNote(d.folder).notes = text;

                if (n != null && n.todos != null)
                {
                    for (int i = 0; i < n.todos.Count; i++)
                    {
                        var t = n.todos[i];
                        if (t == null) continue;
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            EditorGUI.BeginChangeCheck();
                            bool done = EditorGUILayout.Toggle(t.done, GUILayout.Width(16));
                            string tt = EditorGUILayout.TextField(t.text);
                            if (EditorGUI.EndChangeCheck())
                            {
                                EditNote(d.folder);
                                t.done = done;
                                t.text = tt;
                            }
                            int idx = i;
                            if (GUILayout.Button("✕", EditorStyles.miniButton, GUILayout.Width(22)))
                                Do(() => EditNote(d.folder).todos.RemoveAt(idx));
                        }
                    }
                }
                if (GUILayout.Button("+ Todo", EditorStyles.miniButton, GUILayout.Width(70)))
                    Do(() => EditNote(d.folder).todos.Add(new PuzzleTodo()));
            }
        }

        PuzzleNote EditNote(string folder)
        {
            if (notes == null) notes = PuzzleNotes.LoadOrCreate();
            db.notes = notes;
            Undo.RecordObject(notes, "Edit puzzle notes");
            var n = notes.Find(folder);
            if (n == null)
            {
                n = new PuzzleNote { folder = folder };
                notes.entries.Add(n);
            }
            if (n.todos == null) n.todos = new List<PuzzleTodo>();
            if (n.earlierPosts == null) n.earlierPosts = new List<ClueRef>();
            if (n.archiveDocs == null) n.archiveDocs = new List<ClueRef>();
            EditorUtility.SetDirty(notes);
            return n;
        }

        // ---- case

        void DrawCase(DayData d)
        {
            var c = d.CaseAsset;
            if (!Fold("case", "Case & suspects")) return;
            if (c == null)
            {
                EditorGUILayout.HelpBox("No Case asset in " + d.rootPath, MessageType.Error);
                if (GUILayout.Button("Create Case asset", GUILayout.Width(150)))
                    Do(() =>
                    {
                        int id = db.allCases.Count == 0 ? 1 : db.allCases.Max(x => x.id) + 1;
                        PuzzleAssetUtil.Create<Case>(d.rootPath, "Case" + id, x =>
                        {
                            x.id = id;
                            x.caseName = d.folder;
                            x.people = new ScriptableObject[0];
                            x.personReasoning = new List<PersonReasoning>();
                        });
                        needsReload = true;
                    });
                return;
            }

            using (new EditorGUILayout.VerticalScope(card))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label(string.IsNullOrWhiteSpace(c.caseName) ? "(no case name)" : c.caseName, header);
                    GUILayout.Label("id " + c.id + " · " + c.name, EditorStyles.miniLabel);
                    GUILayout.FlexibleSpace();
                    AssetButtons(c, d, null);
                }

                // suspects strip
                const float cardW = 104f;
                int perRow = Mathf.Max(1, (int)((position.width - 40) / (cardW + 6)));
                var suspects = d.suspects;
                for (int start = 0; start < suspects.Count; start += perRow)
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        for (int i = start; i < Mathf.Min(start + perRow, suspects.Count); i++)
                            DrawSuspectCard(suspects[i], d, cardW);
                        GUILayout.FlexibleSpace();
                    }
                }

                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("+ Add suspect", EditorStyles.miniButton, GUILayout.Width(100)))
                    {
                        var menu = new GenericMenu();
                        foreach (var p in db.people.Where(p => p != null && !d.suspects.Contains(p)))
                        {
                            var person = p;
                            string group = db.suspectDays.ContainsKey(p) ? "Used before/" : "Never used/";
                            menu.AddItem(new GUIContent(group + N(p).Replace("/", "∕")), false, () => AddSuspect(d, person));
                        }
                        menu.AddSeparator("");
                        menu.AddItem(new GUIContent("Create new person…"), false, () => NewPerson(d));
                        menu.ShowAsContext();
                    }
                    GUILayout.Label("Right-click a suspect to set guilty or remove.", EditorStyles.miniLabel);
                    GUILayout.FlexibleSpace();
                }

                if (c.incriminatingPost != null)
                    GUILayout.Label("Incriminating post: " + N(c.incriminatingPost), EditorStyles.miniLabel);

                if (c.personReasoning != null && c.personReasoning.Count > 0)
                {
                    GUILayout.Label("Reasoning", EditorStyles.boldLabel);
                    foreach (var r in c.personReasoning)
                    {
                        if (r == null) continue;
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            GUILayout.Label(N(r.person), EditorStyles.miniBoldLabel, GUILayout.Width(150));
                            GUILayout.Label(r.reason, wrapMini);
                        }
                    }
                }

                if (expanded.Contains(c)) DrawInlineEditor(c);
            }
        }

        void DrawSuspectCard(Person p, DayData d, float width)
        {
            bool guilty = d.Guilty == p;
            int arrested = db.ArrestDay(p);
            bool again = arrested >= 0 && arrested < d.index;
            using (new EditorGUILayout.VerticalScope(GUILayout.Width(width)))
            {
                Rect img = GUILayoutUtility.GetRect(width, width, GUILayout.Width(width), GUILayout.Height(width));
                if (Event.current.type == EventType.Repaint)
                {
                    if (guilty) EditorGUI.DrawRect(new Rect(img.x - 2, img.y - 2, img.width + 4, img.height + 4), GuiltyColor);
                    else if (again) EditorGUI.DrawRect(new Rect(img.x - 2, img.y - 2, img.width + 4, img.height + 4), AgainColor);
                }
                DrawSprite(img, p.image);
                GUI.Label(img, new GUIContent("", p.description), GUIStyle.none);

                var e = Event.current;
                if (e.type == EventType.MouseDown && img.Contains(e.mousePosition))
                {
                    if (e.button == 1) SuspectMenu(p, d);
                    else Do(() => OpenPerson(p));
                    e.Use();
                }

                GUILayout.Label(N(p), new GUIStyle(EditorStyles.miniBoldLabel) { wordWrap = true, alignment = TextAnchor.UpperCenter }, GUILayout.Width(width));
                string sub = guilty ? "GUILTY" : again ? "arrested day " + arrested + "!" : "first seen day " + db.FirstSuspectDay(p);
                GUILayout.Label(sub, new GUIStyle(centeredMini) { wordWrap = true }, GUILayout.Width(width));
            }
            GUILayout.Space(6);
        }

        void SuspectMenu(Person p, DayData d)
        {
            var menu = new GenericMenu();
            menu.AddItem(new GUIContent("Open person page"), false, () => OpenPerson(p));
            menu.AddItem(new GUIContent("Select asset"), false, () => PuzzleAssetUtil.Ping(p));
            menu.AddSeparator("");
            menu.AddItem(new GUIContent("Set as guilty"), d.Guilty == p, () => SetGuilty(d, p));
            menu.AddItem(new GUIContent("Remove from this case"), false, () => RemoveSuspect(d, p));
            menu.ShowAsContext();
        }

        void AddSuspect(DayData d, Person p)
        {
            var so = new SerializedObject(d.CaseAsset);
            var prop = so.FindProperty("people");
            int n = prop.arraySize;
            prop.InsertArrayElementAtIndex(n);
            prop.GetArrayElementAtIndex(n).objectReferenceValue = p;
            so.ApplyModifiedProperties();
            needsReindex = true;
            Repaint();
        }

        void RemoveSuspect(DayData d, Person p)
        {
            var so = new SerializedObject(d.CaseAsset);
            var prop = so.FindProperty("people");
            for (int i = prop.arraySize - 1; i >= 0; i--)
            {
                var el = prop.GetArrayElementAtIndex(i);
                if (el.objectReferenceValue != p) continue;
                int before = prop.arraySize;
                el.objectReferenceValue = null;
                prop.DeleteArrayElementAtIndex(i);
                if (prop.arraySize == before) prop.DeleteArrayElementAtIndex(i);
            }
            var guilty = so.FindProperty("guiltyPerson");
            if (guilty.objectReferenceValue == p) guilty.objectReferenceValue = null;
            so.ApplyModifiedProperties();
            needsReindex = true;
            Repaint();
        }

        void SetGuilty(DayData d, Person p)
        {
            var so = new SerializedObject(d.CaseAsset);
            so.FindProperty("guiltyPerson").objectReferenceValue = p;
            so.ApplyModifiedProperties();
            needsReindex = true;
            Repaint();
        }

        // ---- clues (earlier posts / archive)

        void DrawEarlierPosts(DayData d)
        {
            var n = db.Note(d);
            var clues = n != null && n.earlierPosts != null ? n.earlierPosts : new List<ClueRef>();
            if (!Fold("earlier", "Clues from earlier days (" + clues.Count + ")")) return;
            GUILayout.Label("Posts from previous days the player needs again (they can page back with the previous-day buttons in the feed).", wrapMini);

            foreach (var c in clues.ToList())
            {
                if (c == null) continue;
                var post = c.asset as SocialMediaPost;
                int pd = db.PostDay(post);
                using (new EditorGUILayout.VerticalScope(card))
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        bool bad = post == null || pd < 0 || pd >= d.index;
                        var old = GUI.contentColor;
                        if (bad) GUI.contentColor = GuiltyColor;
                        string from = post == null ? "Missing post" : pd < 0 ? "Not in any day!" : pd >= d.index ? "Day " + pd + " – not visible yet!" : "From " + db.Day(pd).ShortLabel;
                        if (pd >= 0)
                        {
                            if (GUILayout.Button(from, EditorStyles.boldLabel, GUILayout.ExpandWidth(false))) Do(() => OpenDay(pd));
                        }
                        else GUILayout.Label(from, EditorStyles.boldLabel, GUILayout.ExpandWidth(false));
                        GUI.contentColor = old;
                        GUILayout.Space(10);
                        GUILayout.Label("Why:", GUILayout.Width(32));
                        EditorGUI.BeginChangeCheck();
                        string why = EditorGUILayout.TextField(c.why ?? "");
                        if (EditorGUI.EndChangeCheck())
                        {
                            EditNote(d.folder);
                            c.why = why;
                        }
                        if (GUILayout.Button("Unlink", EditorStyles.miniButton, GUILayout.Width(50))) Do(() => RemoveClue(d, c));
                    }
                    if (post != null) DrawPostCard(post, db.Day(pd) ?? d);
                }
            }

            if (GUILayout.Button("+ Link post from an earlier day", EditorStyles.miniButton, GUILayout.Width(200)))
            {
                var menu = new GenericMenu();
                foreach (var e in db.VisibleDays.Where(x => x.index < d.index && x.posts.Count > 0))
                {
                    foreach (var p in e.posts)
                    {
                        var post = p;
                        string text = !string.IsNullOrWhiteSpace(p.contentShort) ? p.contentShort : (p.content ?? "");
                        text = text.Replace("\n", " ").Replace("/", "∕");
                        if (text.Length > 60) text = text.Substring(0, 57) + "…";
                        var label = new GUIContent(e.ShortLabel.Replace("/", "∕") + "/" + N(p.author).Replace("/", "∕") + "  –  " + text);
                        if (clues.Any(c => c != null && c.asset == p)) menu.AddDisabledItem(label, true);
                        else menu.AddItem(label, false, () => AddClue(d, post, false));
                    }
                }
                if (menu.GetItemCount() == 0) menu.AddDisabledItem(new GUIContent("No earlier days with posts"), false);
                menu.ShowAsContext();
            }
        }

        void DrawArchiveSection(DayData d)
        {
            var n = db.Note(d);
            var clues = n != null && n.archiveDocs != null ? n.archiveDocs : new List<ClueRef>();
            if (!Fold("archive", "Archive  (" + clues.Count + " needed · " + d.archives.Count + " available this day)")) return;

            foreach (var c in clues.ToList())
            {
                if (c == null) continue;
                var a = c.asset as ArchiveData;
                using (new EditorGUILayout.VerticalScope(card))
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        bool available = a != null && d.index >= a.startDay && d.index <= a.endDay;
                        var old = GUI.contentColor;
                        if (!available) GUI.contentColor = GuiltyColor;
                        GUILayout.Label(a == null ? "Missing document" : available ? "Needed" : "Needed, but not available on day " + d.index + "!", EditorStyles.boldLabel, GUILayout.ExpandWidth(false));
                        GUI.contentColor = old;
                        GUILayout.Space(10);
                        GUILayout.Label("Why:", GUILayout.Width(32));
                        EditorGUI.BeginChangeCheck();
                        string why = EditorGUILayout.TextField(c.why ?? "");
                        if (EditorGUI.EndChangeCheck())
                        {
                            EditNote(d.folder);
                            c.why = why;
                        }
                        if (GUILayout.Button("Unlink", EditorStyles.miniButton, GUILayout.Width(50))) Do(() => RemoveClue(d, c));
                    }
                    if (a != null) DrawArchive(a, true);
                }
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("+ Link archive document", EditorStyles.miniButton, GUILayout.Width(170)))
                {
                    var menu = new GenericMenu();
                    foreach (var a in db.archives.Where(x => x != null).OrderBy(x => x.categoryName).ThenBy(x => N(x)))
                    {
                        var doc = a;
                        bool avail = d.index >= a.startDay && d.index <= a.endDay;
                        string cat = string.IsNullOrWhiteSpace(a.categoryName) ? "Uncategorized" : a.categoryName.Replace("/", "∕").Replace("\n", " ");
                        var label = new GUIContent((avail ? "" : "Not available yet ∕ later/") + cat + "/" + N(a).Replace("/", "∕"));
                        if (clues.Any(c => c != null && c.asset == a)) menu.AddDisabledItem(label, true);
                        else menu.AddItem(label, false, () => AddClue(d, doc, true));
                    }
                    if (menu.GetItemCount() == 0) menu.AddDisabledItem(new GUIContent("No ArchiveData assets"), false);
                    menu.ShowAsContext();
                }
                GUILayout.FlexibleSpace();
            }

            var others = d.archives.Where(a => !clues.Any(c => c != null && c.asset == a)).ToList();
            if (others.Count > 0)
            {
                EditorGUI.indentLevel++;
                if (Fold("archiveavailable", "Also available this day (" + others.Count + ")", false))
                    foreach (var a in others)
                        if (Matches(N(a), a.categoryName, a.content))
                            DrawArchive(a, false, d);
                EditorGUI.indentLevel--;
            }
        }

        void AddClue(DayData d, Object asset, bool archive)
        {
            var so = asset as ScriptableObject;
            if (so == null) return;
            var n = EditNote(d.folder);
            var list = archive ? n.archiveDocs : n.earlierPosts;
            if (!list.Any(c => c != null && c.asset == so)) list.Add(new ClueRef { asset = so });
            needsReindex = true;
            Repaint();
        }

        void RemoveClue(DayData d, ClueRef clue)
        {
            var n = EditNote(d.folder);
            n.earlierPosts.Remove(clue);
            n.archiveDocs.Remove(clue);
            needsReindex = true;
        }

        void RemoveClue(DayData d, Object asset, bool archive)
        {
            var n = EditNote(d.folder);
            (archive ? n.archiveDocs : n.earlierPosts).RemoveAll(c => c != null && c.asset == asset);
            needsReindex = true;
            Repaint();
        }

        // ---- cards

        void DrawPostCard(SocialMediaPost p, DayData d)
        {
            using (new EditorGUILayout.VerticalScope(card))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    Rect av = GUILayoutUtility.GetRect(34, 34, GUILayout.Width(34), GUILayout.Height(34));
                    DrawSprite(av, p.author != null ? p.author.image : null);
                    using (new EditorGUILayout.VerticalScope())
                    {
                        var author = p.author;
                        if (author != null)
                        {
                            if (GUILayout.Button(N(author), EditorStyles.boldLabel)) Do(() => OpenUser(author));
                        }
                        else
                        {
                            var old = GUI.contentColor;
                            GUI.contentColor = GuiltyColor;
                            GUILayout.Label("No author!", EditorStyles.boldLabel);
                            GUI.contentColor = old;
                        }
                        var person = db.PersonOf(author);
                        GUILayout.Label(p.date + "  " + p.time + "   ·   id " + p.id + "   ·   " + p.name +
                                        (person != null ? "   ·   " + N(person) : ""), EditorStyles.miniLabel);
                    }
                    GUILayout.FlexibleSpace();
                    if (p.hiddenInHomeFeed) Badge("hidden in feed", "Only visible on the profile, not in the home feed");
                    if (p.suspicious) Badge("suspicious");
                    if (p.notSuspicious) Badge("not suspicious");
                    if (p.isSmall) Badge("small");
                    if (p.imageInspectionAreaContainer != null) Badge("inspect area", "Has an image inspection area prefab");
                    if (d.CaseAsset != null && d.CaseAsset.incriminatingPost == p) Badge("incriminating");
                    var usedOn = db.ClueDays(p).Where(x => x != d.index).ToList();
                    if (usedOn.Count > 0) Badge("clue on day " + string.Join(", ", usedOn), "Linked as a clue from a later puzzle");
                    AssetButtons(p, d, "Posts");
                }

                if (!string.IsNullOrWhiteSpace(p.contentShort))
                    GUILayout.Label("Pin text: " + p.contentShort, wrapMini);
                if (!string.IsNullOrWhiteSpace(p.content))
                    GUILayout.Label(p.content, wrap);
                if (p.image != null)
                {
                    Rect r = GUILayoutUtility.GetRect(10, 170, GUILayout.ExpandWidth(true), GUILayout.Height(170));
                    r.width = Mathf.Min(r.width, 320);
                    DrawSprite(r, p.image, true);
                    if (Event.current.type == EventType.MouseDown && r.Contains(Event.current.mousePosition) && Event.current.clickCount == 2)
                        PuzzleAssetUtil.Ping(p.image);
                }

                if (expanded.Contains(p)) DrawInlineEditor(p);
            }
        }

        void DrawConversation(DMConversation c, DayData d)
        {
            using (new EditorGUILayout.VerticalScope(card))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    var m1 = c.conversationMember1;
                    var m2 = c.conversationMember2;
                    if (GUILayout.Button(N(m1), EditorStyles.boldLabel, GUILayout.ExpandWidth(false)) && m1 != null) Do(() => OpenUser(m1));
                    GUILayout.Label("↔", GUILayout.ExpandWidth(false));
                    if (GUILayout.Button(N(m2), EditorStyles.boldLabel, GUILayout.ExpandWidth(false)) && m2 != null) Do(() => OpenUser(m2));
                    GUILayout.Label("   " + c.name + " · id " + c.id, EditorStyles.miniLabel);
                    GUILayout.FlexibleSpace();
                    AssetButtons(c, d, "Conversations");
                }

                if (c.messages != null)
                {
                    float maxW = Mathf.Max(200, (position.width - 60) * 0.7f);
                    foreach (var m in c.messages)
                    {
                        if (m == null) continue;
                        bool right = m.sender != null && m.sender == c.conversationMember2;
                        bool stranger = m.sender == null || (m.sender != c.conversationMember1 && m.sender != c.conversationMember2);
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            if (right) GUILayout.FlexibleSpace();
                            using (new EditorGUILayout.VerticalScope(GUILayout.MaxWidth(maxW)))
                            {
                                GUILayout.Label(m.timeStamp + "  " + N(m.sender), new GUIStyle(EditorStyles.miniLabel) { alignment = right ? TextAnchor.MiddleRight : TextAnchor.MiddleLeft });
                                var old = GUI.backgroundColor;
                                if (stranger) GUI.backgroundColor = AgainColor;
                                else if (right) GUI.backgroundColor = new Color(0.7f, 0.85f, 1f);
                                GUILayout.Label(m.message, bubble, GUILayout.MaxWidth(maxW));
                                GUI.backgroundColor = old;
                            }
                            if (!right) GUILayout.FlexibleSpace();
                        }
                    }
                }
                if (expanded.Contains(c)) DrawInlineEditor(c);
            }
        }

        void DrawMail(Mail m, DayData d)
        {
            using (new EditorGUILayout.VerticalScope(card))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label(string.IsNullOrWhiteSpace(m.title) ? "(no title)" : m.title, EditorStyles.boldLabel);
                    GUILayout.Label("from " + m.sender + "   ·   " + m.name, EditorStyles.miniLabel);
                    GUILayout.FlexibleSpace();
                    if (m.isMainCase) Badge("main case");
                    AssetButtons(m, d, "Mails");
                }
                GUILayout.Label(m.message, wrap);
                if (expanded.Contains(m)) DrawInlineEditor(m);
            }
        }

        void DrawConnection(Connections c, DayData d)
        {
            if (!Matches(c.text, c.name) &&
                !(c.from ?? new ScriptableObject[0]).Concat(c.to ?? new ScriptableObject[0]).Any(o => Matches(N(o))))
                return;
            using (new EditorGUILayout.VerticalScope(card))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    string from = c.from == null ? "—" : string.Join(", ", c.from.Select(o => N(o)));
                    string to = c.to == null ? "—" : string.Join(", ", c.to.Select(o => N(o)));
                    GUILayout.Label(from + "   →   " + to, new GUIStyle(EditorStyles.boldLabel) { wordWrap = true });
                    GUILayout.FlexibleSpace();
                    if (c.isContradiction) Badge("contradiction");
                    AssetButtons(c, d, "Connections");
                }
                GUILayout.Label(c.text, wrap);
                if (expanded.Contains(c)) DrawInlineEditor(c);
            }
        }

        void DrawArchive(ArchiveData a, bool full, DayData day = null)
        {
            using (new EditorGUILayout.VerticalScope(card))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label(N(a), EditorStyles.boldLabel);
                    GUILayout.Label(a.type + " · " + a.categoryName + " · days " + a.startDay + "–" + (a.endDay >= 100 ? "end" : a.endDay.ToString()), EditorStyles.miniLabel);
                    GUILayout.FlexibleSpace();
                    var usedOn = db.ClueDays(a);
                    if (usedOn.Count > 0) Badge("needed on day " + string.Join(", ", usedOn));
                    if (day != null && GUILayout.Button("Needed for this puzzle", EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                        Do(() => AddClue(day, a, true));
                    AssetButtons(a, null, null);
                }
                if (full)
                {
                    if (!string.IsNullOrWhiteSpace(a.date)) GUILayout.Label(a.date, EditorStyles.miniLabel);
                    if (!string.IsNullOrWhiteSpace(a.content)) GUILayout.Label(a.content, wrap);
                    else if (!string.IsNullOrWhiteSpace(a.contentShort)) GUILayout.Label(a.contentShort, wrap);
                    if (a.image != null)
                    {
                        Rect r = GUILayoutUtility.GetRect(10, 200, GUILayout.ExpandWidth(true), GUILayout.Height(200));
                        r.width = Mathf.Min(r.width, 360);
                        DrawSprite(r, a.image, true);
                    }
                }
                else if (!string.IsNullOrWhiteSpace(a.contentShort)) GUILayout.Label(a.contentShort, wrapMini);
                if (expanded.Contains(a)) DrawInlineEditor(a);
            }
        }

        void Badge(string text, string tooltip = null)
        {
            GUILayout.Label(new GUIContent(text, tooltip), badge, GUILayout.ExpandWidth(false));
        }

        /// <summary>Edit / select / … buttons. subFolder = the day sub folder the asset type lives in (for "move to day").</summary>
        void AssetButtons(Object o, DayData d, string subFolder)
        {
            bool open = expanded.Contains(o);
            if (GUILayout.Button(open ? "Done" : "Edit", EditorStyles.miniButtonLeft, GUILayout.Width(42)))
                Do(() =>
                {
                    if (open) expanded.Remove(o);
                    else expanded.Add(o);
                });
            if (GUILayout.Button("Select", EditorStyles.miniButtonMid, GUILayout.Width(46))) PuzzleAssetUtil.Ping(o);
            if (GUILayout.Button("⋯", EditorStyles.miniButtonRight, GUILayout.Width(24)))
            {
                var menu = new GenericMenu();
                menu.AddItem(new GUIContent("Duplicate"), false, () =>
                {
                    var copy = PuzzleAssetUtil.Duplicate(o);
                    if (copy != null)
                    {
                        expanded.Add(copy);
                        PuzzleAssetUtil.Ping(copy);
                    }
                    MarkReload();
                });
                if (o is SocialMediaPost clPost && d != null)
                {
                    foreach (var later in db.VisibleDays.Where(x => x.index > d.index))
                    {
                        var t = later;
                        bool linked = db.Note(t)?.earlierPosts?.Any(c => c != null && c.asset == clPost) == true;
                        menu.AddItem(new GUIContent("Use as clue on later day/" + t.ShortLabel.Replace("/", "∕")), linked, () =>
                        {
                            if (linked) RemoveClue(t, clPost, false);
                            else AddClue(t, clPost, false);
                        });
                    }
                }
                if (subFolder != null)
                {
                    foreach (var target in db.VisibleDays)
                    {
                        if (d != null && target.index == d.index) continue;
                        var t = target;
                        menu.AddItem(new GUIContent("Move to day/" + t.ShortLabel.Replace("/", "∕")), false, () =>
                        {
                            string err = PuzzleAssetUtil.MoveTo(o, t.rootPath + "/" + subFolder);
                            if (!string.IsNullOrEmpty(err)) EditorUtility.DisplayDialog("Move failed", err, "OK");
                            MarkReload();
                        });
                    }
                }
                menu.AddSeparator("");
                menu.AddItem(new GUIContent("Delete…"), false, () =>
                {
                    if (PuzzleAssetUtil.DeleteWithConfirm(o)) MarkReload();
                });
                menu.ShowAsContext();
            }
        }

        void DrawInlineEditor(Object o)
        {
            if (o == null) return;
            if (!soCache.TryGetValue(o, out var so) || so == null || so.targetObject == null)
            {
                so = new SerializedObject(o);
                soCache[o] = so;
            }
            so.Update();
            GUILayout.Space(4);
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                float oldLabel = EditorGUIUtility.labelWidth;
                EditorGUIUtility.labelWidth = 150;
                var it = so.GetIterator();
                bool enter = true;
                while (it.NextVisible(enter))
                {
                    enter = false;
                    if (it.propertyPath == "m_Script") continue;
                    EditorGUILayout.PropertyField(it, true);
                }
                EditorGUIUtility.labelWidth = oldLabel;
            }
            if (so.ApplyModifiedProperties()) needsReindex = true;
        }

        // ---- creating

        void NewPost(DayData d)
        {
            int id = d.posts.Count == 0 ? 0 : d.posts.Max(p => p.id) + 1;
            var template = d.posts.LastOrDefault();
            var post = PuzzleAssetUtil.Create<SocialMediaPost>(d.rootPath + "/Posts", "New Post", p =>
            {
                p.id = id;
                p.date = template != null ? template.date : "";
                p.time = "12:00 PM";
                p.content = "";
                p.contentShort = "";
            });
            AfterCreate(post, "posts");
        }

        void NewConversation(DayData d)
        {
            int id = d.conversations.Count == 0 ? 0 : d.conversations.Max(c => c.id) + 1;
            var conv = PuzzleAssetUtil.Create<DMConversation>(d.rootPath + "/Conversations", "New Conversation", c =>
            {
                c.id = id;
                c.messages = new List<DirectMessage>();
            });
            AfterCreate(conv, "dms");
        }

        void NewMail(DayData d)
        {
            int id = d.mails.Count == 0 ? 0 : d.mails.Max(m => m.id) + 1;
            var mail = PuzzleAssetUtil.Create<Mail>(d.rootPath + "/Mails", "New Mail", m =>
            {
                m.id = id;
                m.title = "New mail";
                m.sender = "";
                m.message = "";
            });
            AfterCreate(mail, "mails");
        }

        void NewConnection(DayData d)
        {
            int id = d.connections.Count == 0 ? 0 : d.connections.Max(c => c.id) + 1;
            var con = PuzzleAssetUtil.Create<Connections>(d.rootPath + "/Connections", "New Connection", c =>
            {
                c.id = id;
                c.text = "";
                c.from = new ScriptableObject[0];
                c.to = new ScriptableObject[0];
            });
            AfterCreate(con, "connections");
        }

        void NewPerson(DayData addToDay)
        {
            string folder = "Assets/Resources/People";
            int id = db.people.Count == 0 ? 0 : db.people.Max(p => p.id) + 1;
            var person = PuzzleAssetUtil.Create<Person>(folder, "New Person", p =>
            {
                p.id = id;
                p.personName = "New Person";
                p.description = "";
            });
            if (addToDay != null && addToDay.CaseAsset != null) AddSuspect(addToDay, person);
            expanded.Add(person);
            selectedPerson = person;
            tab = addToDay != null ? Tab.Day : Tab.People;
            needsReload = true;
            Repaint();
        }

        void NewUser(Person forPerson)
        {
            string folder = "Assets/Resources/User";
            int id = db.users.Count == 0 ? 0 : db.users.Max(u => u.id) + 1;
            var user = PuzzleAssetUtil.Create<SocialMediaUser>(folder, "New User", u =>
            {
                u.id = id;
                u.username = "newuser";
                u.realPerson = forPerson;
            });
            if (forPerson != null && forPerson.socialMediaUser == null)
            {
                Undo.RecordObject(forPerson, "Link social media user");
                forPerson.socialMediaUser = user;
                EditorUtility.SetDirty(forPerson);
            }
            expanded.Add(user);
            selectedUser = user;
            tab = Tab.Users;
            needsReload = true;
            Repaint();
        }

        void AfterCreate(Object asset, string foldKey)
        {
            expanded.Add(asset);
            foldouts[foldKey] = true;
            PuzzleAssetUtil.Ping(asset);
            needsReload = true;
        }

        // ================================================================== PEOPLE

        void DrawPeople()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUILayout.VerticalScope(GUILayout.Width(250)))
                {
                    using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
                    {
                        bool show = GUILayout.Toggle(showUnusedPeople, new GUIContent("Show never-used", "Include people that are never a suspect"), EditorStyles.toolbarButton);
                        if (show != showUnusedPeople) Do(() => showUnusedPeople = show);
                        GUILayout.FlexibleSpace();
                        if (GUILayout.Button("+ New", EditorStyles.toolbarButton)) Do(() => NewPerson(null));
                    }
                    using (var sv = new EditorGUILayout.ScrollViewScope(listScroll))
                    {
                        listScroll = sv.scrollPosition;
                        var list = db.people.Where(p => p != null && (showUnusedPeople || db.suspectDays.ContainsKey(p)) && Matches(N(p), p.name, p.description))
                            .OrderBy(p => db.suspectDays.ContainsKey(p) ? 0 : 1).ThenBy(p => db.FirstSuspectDay(p)).ThenBy(p => N(p)).ToList();
                        foreach (var p in list)
                        {
                            int first = db.FirstSuspectDay(p), arrested = db.ArrestDay(p);
                            string sub = first < 0 ? "never a suspect" : "day " + first + "–" + db.LastSuspectDay(p) + (arrested >= 0 ? "  ·  arrested " + arrested : "");
                            if (ListEntry(p.image, N(p), sub, p == selectedPerson)) Do(() => selectedPerson = p);
                        }
                    }
                }

                using (var sv = new EditorGUILayout.ScrollViewScope(scroll))
                {
                    scroll = sv.scrollPosition;
                    if (selectedPerson == null) EditorGUILayout.HelpBox("Pick a person on the left.", MessageType.Info);
                    else DrawPersonDetail(selectedPerson);
                }
            }
        }

        bool ListEntry(Sprite image, string title, string sub, bool selected)
        {
            Rect r = GUILayoutUtility.GetRect(10, 36, GUILayout.ExpandWidth(true), GUILayout.Height(36));
            if (Event.current.type == EventType.Repaint && selected) EditorGUI.DrawRect(r, SelectedColor);
            DrawSprite(new Rect(r.x + 3, r.y + 3, 30, 30), image);
            GUI.Label(new Rect(r.x + 40, r.y + 2, r.width - 42, 18), title, listEntry);
            GUI.Label(new Rect(r.x + 40, r.y + 18, r.width - 42, 16), sub, EditorStyles.miniLabel);
            var e = Event.current;
            if (e.type == EventType.MouseDown && r.Contains(e.mousePosition))
            {
                e.Use();
                return true;
            }
            return false;
        }

        void DrawPersonDetail(Person p)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                Rect img = GUILayoutUtility.GetRect(110, 110, GUILayout.Width(110), GUILayout.Height(110));
                DrawSprite(img, p.image);
                GUILayout.Space(8);
                using (new EditorGUILayout.VerticalScope())
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        GUILayout.Label(N(p), header);
                        GUILayout.FlexibleSpace();
                        AssetButtons(p, null, null);
                    }
                    GUILayout.Label("id " + p.id + "  ·  " + AssetDatabase.GetAssetPath(p), EditorStyles.miniLabel);
                    if (!string.IsNullOrWhiteSpace(p.description)) GUILayout.Label(p.description, wrap);
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        var users = db.UsersOf(p);
                        GUILayout.Label("Social media:", GUILayout.Width(90));
                        foreach (var u in users)
                            if (GUILayout.Button(N(u), EditorStyles.miniButton, GUILayout.ExpandWidth(false))) Do(() => OpenUser(u));
                        if (users.Count == 0 && GUILayout.Button("+ Create user", EditorStyles.miniButton, GUILayout.ExpandWidth(false))) Do(() => NewUser(p));
                        GUILayout.FlexibleSpace();
                    }
                }
            }
            if (expanded.Contains(p)) DrawInlineEditor(p);

            // timeline row
            Header("Timeline");
            var days = db.VisibleDays;
            DrawMatrix(days, new List<Person> { p }, true);
            int arrested = db.ArrestDay(p);
            if (arrested >= 0)
            {
                var old = GUI.contentColor;
                GUI.contentColor = GuiltyColor;
                GUILayout.Label("Arrested / removed on day " + arrested + " – " + db.Day(arrested)?.CaseName, EditorStyles.boldLabel);
                GUI.contentColor = old;
                var again = db.suspectDays[p].Where(x => x > arrested).ToList();
                if (again.Count > 0)
                    EditorGUILayout.HelpBox("Still a suspect after the arrest on day(s) " + string.Join(", ", again), MessageType.Warning);
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("+ Add as suspect to day…", EditorStyles.miniButton, GUILayout.Width(170)))
                {
                    var menu = new GenericMenu();
                    foreach (var d in days.Where(x => x.CaseAsset != null))
                    {
                        var day = d;
                        bool on = d.suspects.Contains(p);
                        if (on) menu.AddDisabledItem(new GUIContent(d.ShortLabel.Replace("/", "∕")), true);
                        else menu.AddItem(new GUIContent(d.ShortLabel.Replace("/", "∕")), false, () => AddSuspect(day, p));
                    }
                    menu.ShowAsContext();
                }
                GUILayout.FlexibleSpace();
            }

            // appearances
            Header("Cases");
            bool any = false;
            foreach (var d in days)
            {
                bool sus = d.suspects.Contains(p), guilty = d.Guilty == p;
                if (!sus && !guilty) continue;
                any = true;
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button(d.index.ToString(), EditorStyles.miniButton, GUILayout.Width(40))) Do(() => OpenDay(d.index));
                    GUILayout.Label(d.CaseName != "" ? d.CaseName : d.folder, GUILayout.Width(200));
                    var old = GUI.contentColor;
                    if (guilty) GUI.contentColor = GuiltyColor;
                    GUILayout.Label(guilty ? "GUILTY" : "suspect", EditorStyles.miniBoldLabel, GUILayout.Width(60));
                    GUI.contentColor = old;
                    var reason = d.CaseAsset != null && d.CaseAsset.personReasoning != null
                        ? d.CaseAsset.personReasoning.FirstOrDefault(r => r != null && r.person == p)
                        : null;
                    GUILayout.Label(reason != null ? reason.reason : "", wrapMini);
                }
            }
            if (!any) GUILayout.Label("Never a suspect.", EditorStyles.miniLabel);

            if (!string.IsNullOrWhiteSpace(p.nextDayBriefing))
            {
                Header("Next day briefing");
                GUILayout.Label(p.nextDayBriefing, wrap);
            }
            DrawStringList("Additional infos", p.additionalInfos);
            DrawStringList("Hidden infos", p.hiddenInfos);

            foreach (var u in db.UsersOf(p))
                DrawUserActivity(u, true);

            DrawMentions(p, db.UsersOf(p));
        }

        void DrawStringList(string title, List<string> items)
        {
            if (items == null || items.Count == 0) return;
            Header(title);
            foreach (var s in items) GUILayout.Label("•  " + s, wrap);
        }

        void DrawUserActivity(SocialMediaUser u, bool withTitle)
        {
            if (withTitle) Header("Posts & DMs as " + N(u));
            if (db.postsByUser.TryGetValue(u, out var posts))
            {
                foreach (var kv in posts)
                {
                    var post = kv.Value;
                    if (!Matches(post.content, post.contentShort, post.name)) continue;
                    using (new EditorGUILayout.HorizontalScope(card))
                    {
                        if (GUILayout.Button(kv.Key.ToString(), EditorStyles.miniButton, GUILayout.Width(40))) Do(() => OpenDay(kv.Key));
                        if (post.image != null)
                        {
                            Rect r = GUILayoutUtility.GetRect(48, 48, GUILayout.Width(48), GUILayout.Height(48));
                            DrawSprite(r, post.image);
                        }
                        using (new EditorGUILayout.VerticalScope())
                        {
                            var clueOn = db.ClueDays(post).Where(x => x != kv.Key).ToList();
                            GUILayout.Label(post.date + " " + post.time + "  ·  " + post.name + (post.hiddenInHomeFeed ? "  ·  hidden in feed" : "") +
                                            (clueOn.Count > 0 ? "  ·  clue again on day " + string.Join(", ", clueOn) : ""), EditorStyles.miniLabel);
                            GUILayout.Label(post.content, wrap);
                        }
                        if (GUILayout.Button("Select", EditorStyles.miniButton, GUILayout.Width(46))) PuzzleAssetUtil.Ping(post);
                    }
                }
            }
            else GUILayout.Label("No posts in any day.", EditorStyles.miniLabel);

            if (db.dmsByUser.TryGetValue(u, out var dms))
            {
                foreach (var kv in dms)
                {
                    var c = kv.Value;
                    var other = c.conversationMember1 == u ? c.conversationMember2 : c.conversationMember1;
                    using (new EditorGUILayout.HorizontalScope(card))
                    {
                        if (GUILayout.Button(kv.Key.ToString(), EditorStyles.miniButton, GUILayout.Width(40))) Do(() => OpenDay(kv.Key));
                        GUILayout.Label("DM with " + N(other) + "  (" + (c.messages != null ? c.messages.Count : 0) + " messages)", EditorStyles.boldLabel);
                        GUILayout.FlexibleSpace();
                        if (other != null && GUILayout.Button(N(other), EditorStyles.miniButton, GUILayout.ExpandWidth(false))) Do(() => OpenUser(other));
                    }
                }
            }
        }

        void DrawMentions(Object a, List<SocialMediaUser> alsoUsers)
        {
            var hits = new List<KeyValuePair<DayData, Connections>>();
            foreach (var d in db.days)
            foreach (var c in d.connections)
            {
                var all = (c.from ?? new ScriptableObject[0]).Concat(c.to ?? new ScriptableObject[0]);
                if (all.Any(o => o != null && (o == a || alsoUsers.Contains(o as SocialMediaUser))))
                    hits.Add(new KeyValuePair<DayData, Connections>(d, c));
            }
            if (hits.Count == 0) return;
            Header("Pinboard connections");
            foreach (var kv in hits)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button(kv.Key.index.ToString(), EditorStyles.miniButton, GUILayout.Width(40))) Do(() => OpenDay(kv.Key.index));
                    var c = kv.Value;
                    string from = c.from == null ? "—" : string.Join(", ", c.from.Select(o => N(o)));
                    string to = c.to == null ? "—" : string.Join(", ", c.to.Select(o => N(o)));
                    GUILayout.Label(from + " → " + to + ":  " + c.text + (c.isContradiction ? "  (contradiction)" : ""), wrapMini);
                }
            }
        }

        // ================================================================== USERS

        void DrawUsers()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUILayout.VerticalScope(GUILayout.Width(250)))
                {
                    using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
                    {
                        bool show = GUILayout.Toggle(showUnusedUsers, new GUIContent("Show unused", "Include users without posts or DMs"), EditorStyles.toolbarButton);
                        if (show != showUnusedUsers) Do(() => showUnusedUsers = show);
                        GUILayout.FlexibleSpace();
                        if (GUILayout.Button("+ New", EditorStyles.toolbarButton)) Do(() => NewUser(null));
                    }
                    using (var sv = new EditorGUILayout.ScrollViewScope(listScroll))
                    {
                        listScroll = sv.scrollPosition;
                        var list = db.users.Where(u => u != null && (showUnusedUsers || db.postsByUser.ContainsKey(u) || db.dmsByUser.ContainsKey(u)) &&
                                                       Matches(N(u), u.name, u.bioText, N(db.PersonOf(u)))).ToList();
                        list = list.OrderBy(u => FirstActivity(u) < 0 ? int.MaxValue : FirstActivity(u)).ThenBy(u => N(u)).ToList();
                        foreach (var u in list)
                        {
                            int posts = db.postsByUser.TryGetValue(u, out var pl) ? pl.Count : 0;
                            int dms = db.dmsByUser.TryGetValue(u, out var dl) ? dl.Count : 0;
                            var person = db.PersonOf(u);
                            string sub = posts + " posts · " + dms + " DMs" + (person != null ? " · " + N(person) : "");
                            if (ListEntry(u.image, N(u), sub, u == selectedUser)) Do(() => selectedUser = u);
                        }
                    }
                }

                using (var sv = new EditorGUILayout.ScrollViewScope(scroll))
                {
                    scroll = sv.scrollPosition;
                    if (selectedUser == null) EditorGUILayout.HelpBox("Pick a user on the left.", MessageType.Info);
                    else DrawUserDetail(selectedUser);
                }
            }
        }

        int FirstActivity(SocialMediaUser u)
        {
            int a = db.postsByUser.TryGetValue(u, out var p) && p.Count > 0 ? p.Min(x => x.Key) : int.MaxValue;
            int b = db.dmsByUser.TryGetValue(u, out var d) && d.Count > 0 ? d.Min(x => x.Key) : int.MaxValue;
            int m = Mathf.Min(a, b);
            return m == int.MaxValue ? -1 : m;
        }

        void DrawUserDetail(SocialMediaUser u)
        {
            if (u.profileBanner != null)
            {
                Rect banner = GUILayoutUtility.GetRect(10, 70, GUILayout.ExpandWidth(true), GUILayout.Height(70));
                DrawSprite(banner, u.profileBanner, true);
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                Rect img = GUILayoutUtility.GetRect(80, 80, GUILayout.Width(80), GUILayout.Height(80));
                DrawSprite(img, u.image);
                GUILayout.Space(8);
                using (new EditorGUILayout.VerticalScope())
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        GUILayout.Label(N(u), header);
                        GUILayout.FlexibleSpace();
                        AssetButtons(u, null, null);
                    }
                    GUILayout.Label("id " + u.id + "  ·  popularity " + u.popularityLevel + "  ·  " + AssetDatabase.GetAssetPath(u), EditorStyles.miniLabel);
                    if (!string.IsNullOrWhiteSpace(u.bioText)) GUILayout.Label(u.bioText, wrap);
                    var person = db.PersonOf(u);
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        GUILayout.Label("Real person:", GUILayout.Width(90));
                        if (person != null)
                        {
                            if (GUILayout.Button(N(person), EditorStyles.miniButton, GUILayout.ExpandWidth(false))) Do(() => OpenPerson(person));
                            int arrested = db.ArrestDay(person);
                            if (arrested >= 0) GUILayout.Label("arrested day " + arrested, EditorStyles.miniLabel);
                        }
                        else GUILayout.Label("—", EditorStyles.miniLabel);
                        GUILayout.FlexibleSpace();
                    }
                }
            }
            if (expanded.Contains(u)) DrawInlineEditor(u);

            // activity strip over the days
            Header("Activity per day");
            DrawUserStrip(u);

            DrawStringList("Additional infos", u.additionalInfos);
            DrawStringList("Hidden infos", u.hiddenInfos);
            DrawUserActivity(u, true);
            DrawMentions(u, new List<SocialMediaUser>());
        }

        void DrawUserStrip(SocialMediaUser u)
        {
            var days = db.VisibleDays;
            float w = NameW + days.Count * CellW + TailW;
            Rect area = GUILayoutUtility.GetRect(w, HeadH + RowH, GUILayout.Width(w), GUILayout.Height(HeadH + RowH));
            var e = Event.current;
            var posts = db.postsByUser.TryGetValue(u, out var pl) ? pl : new List<KeyValuePair<int, SocialMediaPost>>();
            var dms = db.dmsByUser.TryGetValue(u, out var dl) ? dl : new List<KeyValuePair<int, DMConversation>>();
            var person = db.PersonOf(u);
            int arrested = db.ArrestDay(person);
            GUI.Label(new Rect(area.x + 2, area.y + HeadH, NameW, RowH), "posts / DMs", EditorStyles.miniLabel);
            for (int i = 0; i < days.Count; i++)
            {
                var d = days[i];
                var head = new Rect(area.x + NameW + i * CellW, area.y, CellW, HeadH);
                GUI.Label(head, new GUIContent(d.index.ToString(), d.Label), centeredMini);
                var cell = new Rect(head.x, area.y + HeadH, CellW, RowH);
                int pc = posts.Count(x => x.Key == d.index), dc = dms.Count(x => x.Key == d.index);
                if (e.type == EventType.Repaint)
                {
                    if (db.IsAfterEnd(d)) EditorGUI.DrawRect(cell, AfterEndColor);
                    if (pc + dc > 0)
                        EditorGUI.DrawRect(new Rect(cell.x + 2, cell.y + 2, cell.width - 4, cell.height - 4),
                            arrested >= 0 && d.index > arrested ? AgainColor : new Color(0.45f, 0.75f, 0.55f, 0.85f));
                    else if (arrested >= 0 && d.index > arrested)
                        EditorGUI.DrawRect(new Rect(cell.x, cell.y + RowH / 2 - 1, cell.width, 2), RemovedColor);
                }
                if (pc + dc > 0)
                {
                    GUI.Label(cell, new GUIContent(pc > 0 ? pc.ToString() : "✉", d.ShortLabel + "\n" + pc + " posts, " + dc + " DMs"), centeredMini);
                    if (e.type == EventType.MouseDown && cell.Contains(e.mousePosition)) Do(() => OpenDay(d.index));
                }
            }
        }

        // ================================================================== CHECKS

        void DrawChecks()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                int e = db.issues.Count(i => i.severity == IssueSeverity.Error);
                int w = db.issues.Count(i => i.severity == IssueSeverity.Warning);
                int n = db.issues.Count(i => i.severity == IssueSeverity.Info);
                showErrors = GUILayout.Toggle(showErrors, new GUIContent(" " + e, EditorGUIUtility.IconContent("console.erroricon.sml").image, "Errors"), EditorStyles.toolbarButton, GUILayout.Width(50));
                showWarnings = GUILayout.Toggle(showWarnings, new GUIContent(" " + w, EditorGUIUtility.IconContent("console.warnicon.sml").image, "Warnings"), EditorStyles.toolbarButton, GUILayout.Width(50));
                showInfos = GUILayout.Toggle(showInfos, new GUIContent(" " + n, EditorGUIUtility.IconContent("console.infoicon.sml").image, "Info"), EditorStyles.toolbarButton, GUILayout.Width(50));
                GUILayout.FlexibleSpace();
            }
            using (var sv = new EditorGUILayout.ScrollViewScope(scroll))
            {
                scroll = sv.scrollPosition;
                var list = db.issues.Where(i =>
                    (i.severity == IssueSeverity.Error && showErrors) ||
                    (i.severity == IssueSeverity.Warning && showWarnings) ||
                    (i.severity == IssueSeverity.Info && showInfos)).Where(i => Matches(i.message)).ToList();
                if (list.Count == 0) EditorGUILayout.HelpBox("Nothing to show – all good.", MessageType.Info);
                foreach (var i in list) DrawIssueRow(i, true);
            }
        }

        void DrawIssueRow(PuzzleIssue i, bool showDay)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                string icon = i.severity == IssueSeverity.Error ? "console.erroricon.sml" : i.severity == IssueSeverity.Warning ? "console.warnicon.sml" : "console.infoicon.sml";
                GUILayout.Label(EditorGUIUtility.IconContent(icon), GUILayout.Width(20), GUILayout.Height(18));
                if (showDay)
                {
                    if (i.day >= 0)
                    {
                        if (GUILayout.Button("Day " + i.day, EditorStyles.miniButton, GUILayout.Width(56))) Do(() => OpenDay(i.day));
                    }
                    else GUILayout.Space(60);
                }
                GUILayout.Label(i.message, wrap);
                if (i.target != null && GUILayout.Button("Select", EditorStyles.miniButton, GUILayout.Width(50))) PuzzleAssetUtil.Ping(i.target);
            }
        }

        // ================================================================== drawing helpers

        static void DrawSprite(Rect r, Sprite s, bool alignLeft = false)
        {
            if (Event.current.type != EventType.Repaint) return;
            if (s == null || s.texture == null)
            {
                EditorGUI.DrawRect(r, new Color(0.5f, 0.5f, 0.5f, 0.2f));
                return;
            }
            var t = s.texture;
            var sr = s.rect;
            if (sr.width <= 0 || sr.height <= 0) return;
            float aspect = sr.width / sr.height;
            Rect fr = r;
            if (r.width / r.height > aspect)
            {
                fr.width = r.height * aspect;
                if (!alignLeft) fr.x += (r.width - fr.width) / 2f;
            }
            else
            {
                fr.height = r.width / aspect;
                fr.y += (r.height - fr.height) / 2f;
            }
            var uv = new Rect(sr.x / t.width, sr.y / t.height, sr.width / t.width, sr.height / t.height);
            GUI.DrawTextureWithTexCoords(fr, t, uv);
        }
    }
}
