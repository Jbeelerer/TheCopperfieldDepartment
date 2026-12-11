using System;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

namespace Copperfield.PuzzleManager
{
    /// <summary>Writes a readable Markdown overview of all puzzles (PuzzleOverview.md in the project root).</summary>
    public static class PuzzleExport
    {
        public static string Write(PuzzleDatabase db, PuzzleNotes notes)
        {
            var sb = new StringBuilder();
            string N(UnityEngine.Object o) => PuzzleDatabase.Name(o);
            string Cell(string s) => (s ?? "").Replace("|", "\\|").Replace("\r", "").Replace("\n", " ");
            string Line(string s) => (s ?? "").Replace("\r", "").Replace("\n", " ⏎ ").Trim();

            var days = db.VisibleDays;

            sb.AppendLine("# The Copperfield Department – Puzzle overview");
            sb.AppendLine();
            sb.AppendLine("_Generated " + DateTime.Now.ToString("yyyy-MM-dd HH:mm") + " with Tools ▸ Copperfield ▸ Puzzle Manager. " +
                          "Don't edit by hand – change the assets and export again._");
            sb.AppendLine();
            sb.AppendLine("Day order: " + db.dayOrderSource + (db.endDay > 0 ? " · GameManager.endDay = " + db.endDay : ""));
            sb.AppendLine();

            // ---- overview table
            sb.AppendLine("## Days");
            sb.AppendLine();
            sb.AppendLine("| Day | Folder | Case | Status | Owner | Guilty | Suspects | Posts | DMs | Mails | Connections |");
            sb.AppendLine("|---:|---|---|---|---|---|---:|---:|---:|---:|---:|");
            foreach (var d in days)
            {
                var n = notes != null ? notes.Find(d.folder) : null;
                sb.AppendLine("| " + d.index + (db.IsAfterEnd(d) ? " (after end)" : "") + " | " + Cell(d.folder) + " | " + Cell(d.CaseName) +
                              " | " + (n != null ? n.status.ToString() : "") + " | " + Cell(n != null ? n.owner : "") +
                              " | " + Cell(N(d.Guilty)) + " | " + d.suspects.Count + " | " + d.posts.Count + " | " + d.conversations.Count +
                              " | " + d.mails.Count + " | " + d.connections.Count + " |");
            }
            sb.AppendLine();

            // ---- arrests
            sb.AppendLine("## Arrests (who leaves the game when)");
            sb.AppendLine();
            foreach (var d in days)
            {
                var g = d.Guilty;
                if (g != null && db.ArrestDay(g) == d.index)
                    sb.AppendLine("- **Day " + d.index + "** – " + N(g) + " arrested (" + Cell(d.CaseName) + ")");
            }
            sb.AppendLine();

            // ---- suspect matrix
            var rows = db.suspectDays.Keys.OrderBy(p => db.FirstSuspectDay(p)).ThenBy(p => N(p)).ToList();
            sb.AppendLine("## Suspect timeline");
            sb.AppendLine();
            sb.AppendLine("`S` suspect · `G` guilty · `x` suspect again after arrest · `–` already arrested");
            sb.AppendLine();
            sb.AppendLine("| Person | " + string.Join(" | ", days.Select(d => d.index.ToString())) + " |");
            sb.AppendLine("|---|" + string.Join("|", days.Select(_ => ":-:")) + "|");
            foreach (var p in rows)
            {
                int arrested = db.ArrestDay(p);
                var cells = days.Select(d =>
                {
                    if (d.Guilty == p) return "G";
                    bool sus = d.suspects.Contains(p);
                    bool after = arrested >= 0 && d.index > arrested;
                    if (sus) return after ? "x" : "S";
                    return after ? "–" : "";
                });
                sb.AppendLine("| " + Cell(N(p)) + " | " + string.Join(" | ", cells) + " |");
            }
            sb.AppendLine();

            // ---- per day
            foreach (var d in days)
            {
                sb.AppendLine("## Day " + d.index + " – " + (d.CaseName != "" ? d.CaseName : d.folder));
                sb.AppendLine();
                sb.AppendLine("Folder: `" + d.rootPath + "`" + (db.IsAfterEnd(d) ? " · **after GameManager.endDay**" : ""));
                sb.AppendLine();

                var n = notes != null ? notes.Find(d.folder) : null;
                if (n != null)
                {
                    sb.AppendLine("**Status:** " + n.status + (string.IsNullOrWhiteSpace(n.owner) ? "" : " · **Owner:** " + n.owner));
                    sb.AppendLine();
                    if (!string.IsNullOrWhiteSpace(n.notes))
                    {
                        sb.AppendLine(n.notes.Trim());
                        sb.AppendLine();
                    }
                    foreach (var t in n.todos.Where(t => t != null && !string.IsNullOrWhiteSpace(t.text)))
                        sb.AppendLine("- [" + (t.done ? "x" : " ") + "] " + Line(t.text));
                    if (n.todos.Count > 0) sb.AppendLine();
                }

                var c = d.CaseAsset;
                if (c == null)
                {
                    sb.AppendLine("⚠️ No Case asset.");
                    sb.AppendLine();
                    continue;
                }

                sb.AppendLine("**Suspects:** " + string.Join(", ", d.suspects.Select(p => p == d.Guilty ? "**" + N(p) + "** (guilty)" : N(p))));
                sb.AppendLine();
                if (c.incriminatingPost != null) sb.AppendLine("**Incriminating post:** " + N(c.incriminatingPost) + Environment.NewLine);
                if (c.personReasoning != null && c.personReasoning.Count > 0)
                {
                    sb.AppendLine("**Reasoning**");
                    sb.AppendLine();
                    foreach (var r in c.personReasoning.Where(r => r != null))
                        sb.AppendLine("- " + N(r.person) + ": " + Line(r.reason));
                    sb.AppendLine();
                }

                if (n != null && n.earlierPosts != null && n.earlierPosts.Count > 0)
                {
                    sb.AppendLine("### Clues from earlier days");
                    sb.AppendLine();
                    foreach (var cl in n.earlierPosts.Where(x => x != null))
                    {
                        var p = cl.asset as SocialMediaPost;
                        if (p == null) { sb.AppendLine("- ⚠️ missing post"); continue; }
                        sb.AppendLine("- Day " + db.PostDay(p) + " · **" + N(p.author) + "**: " + Line(p.content) +
                                      (string.IsNullOrWhiteSpace(cl.why) ? "" : "  \n  _Why:_ " + Line(cl.why)));
                    }
                    sb.AppendLine();
                }

                if (n != null && n.archiveDocs != null && n.archiveDocs.Count > 0)
                {
                    sb.AppendLine("### Archive documents needed");
                    sb.AppendLine();
                    foreach (var cl in n.archiveDocs.Where(x => x != null))
                    {
                        var a = cl.asset as ArchiveData;
                        if (a == null) { sb.AppendLine("- ⚠️ missing document"); continue; }
                        sb.AppendLine("- **" + N(a) + "** (" + a.categoryName + ", days " + a.startDay + "–" + a.endDay + ")" +
                                      (string.IsNullOrWhiteSpace(cl.why) ? "" : " – " + Line(cl.why)));
                    }
                    sb.AppendLine();
                }

                if (d.posts.Count > 0)
                {
                    sb.AppendLine("### Posts");
                    sb.AppendLine();
                    foreach (var p in d.posts)
                    {
                        string flags = (p.hiddenInHomeFeed ? " · hidden in feed" : "") + (p.suspicious ? " · suspicious" : "") +
                                       (p.notSuspicious ? " · not suspicious" : "") + (p.image != null ? " · 🖼 " + p.image.name : "");
                        sb.AppendLine("- **" + N(p.author) + "** · " + p.date + " " + p.time + flags + "  ");
                        sb.AppendLine("  " + Line(p.content));
                    }
                    sb.AppendLine();
                }

                if (d.conversations.Count > 0)
                {
                    sb.AppendLine("### Private messages");
                    sb.AppendLine();
                    foreach (var cv in d.conversations)
                    {
                        sb.AppendLine("- **" + N(cv.conversationMember1) + " ↔ " + N(cv.conversationMember2) + "**");
                        if (cv.messages != null)
                            foreach (var m in cv.messages.Where(m => m != null))
                                sb.AppendLine("  - `" + m.timeStamp + "` " + N(m.sender) + ": " + Line(m.message));
                    }
                    sb.AppendLine();
                }

                if (d.mails.Count > 0)
                {
                    sb.AppendLine("### Mails");
                    sb.AppendLine();
                    foreach (var m in d.mails)
                        sb.AppendLine("- **" + Line(m.title) + "** (from " + Line(m.sender) + (m.isMainCase ? ", main case" : "") + "): " + Line(m.message));
                    sb.AppendLine();
                }

                if (d.connections.Count > 0)
                {
                    sb.AppendLine("### Connections");
                    sb.AppendLine();
                    foreach (var cn in d.connections)
                    {
                        string from = cn.from == null ? "" : string.Join(", ", cn.from.Select(o => N(o)));
                        string to = cn.to == null ? "" : string.Join(", ", cn.to.Select(o => N(o)));
                        sb.AppendLine("- " + from + " → " + to + ": " + Line(cn.text) + (cn.isContradiction ? " **(contradiction)**" : ""));
                    }
                    sb.AppendLine();
                }
            }

            // ---- issues
            if (db.issues.Count > 0)
            {
                sb.AppendLine("## Open checks");
                sb.AppendLine();
                foreach (var i in db.issues)
                    sb.AppendLine("- " + i.severity + (i.day >= 0 ? " · Day " + i.day : "") + " – " + Line(i.message));
                sb.AppendLine();
            }

            string path = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "PuzzleOverview.md");
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
            return path;
        }
    }
}
