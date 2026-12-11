using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Copperfield.PuzzleManager
{
    /// <summary>Consistency checks over all puzzle days.</summary>
    public static class PuzzleChecks
    {
        public static List<PuzzleIssue> Run(PuzzleDatabase db)
        {
            var list = new List<PuzzleIssue>();
            void E(string m, Object t = null, int d = -1) => list.Add(new PuzzleIssue(IssueSeverity.Error, m, t, d));
            void W(string m, Object t = null, int d = -1) => list.Add(new PuzzleIssue(IssueSeverity.Warning, m, t, d));
            void I(string m, Object t = null, int d = -1) => list.Add(new PuzzleIssue(IssueSeverity.Info, m, t, d));
            string N(Object o) => PuzzleDatabase.Name(o);

            var folderFirstDay = new Dictionary<string, int>();

            foreach (var d in db.days)
            {
                if (string.IsNullOrEmpty(d.folder))
                {
                    if (d.index > 0) W("Day order entry is empty", null, d.index);
                    continue;
                }

                if (folderFirstDay.TryGetValue(d.folder, out int firstUse))
                    W("Folder '" + d.folder + "' is used on day " + firstUse + " and again on day " + d.index, null, d.index);
                else
                    folderFirstDay[d.folder] = d.index;

                var c = d.CaseAsset;
                if (c == null)
                {
                    if (d.index > 0)
                        E("No Case asset in Resources/" + d.folder + " – GameManager.LoadCase() will throw on this day", null, d.index);
                    continue;
                }

                if (d.cases.Count > 1)
                    W(d.cases.Count + " Case assets in this folder – the game just takes whichever Resources.LoadAll returns first", d.cases[1], d.index);

                // ---- suspects / guilty
                if (c.people == null || c.people.Length == 0)
                {
                    E("Case has no suspects", c, d.index);
                }
                else
                {
                    int empty = c.people.Count(o => o == null);
                    if (empty > 0) W("Case has " + empty + " empty suspect slot(s)", c, d.index);
                    foreach (var o in c.people)
                        if (o != null && !(o is Person))
                            E("Suspect list contains '" + o.name + "', which is not a Person (GameManager casts every entry to Person)", c, d.index);
                    if (c.people.Count(o => o is Person) != d.suspects.Count)
                        W("A person is listed twice as suspect", c, d.index);
                }

                var g = d.Guilty;
                if (c.guiltyPerson == null) E("No guilty person set", c, d.index);
                else if (g == null) E("Guilty person '" + c.guiltyPerson.name + "' is not a Person asset", c, d.index);
                else if (!d.suspects.Contains(g)) E("Guilty person " + N(g) + " is not in the suspect list", c, d.index);

                if (g != null && db.ArrestDay(g) >= 0 && db.ArrestDay(g) < d.index)
                    W(N(g) + " is guilty again – already arrested on day " + db.ArrestDay(g), c, d.index);

                foreach (var p in d.suspects)
                {
                    int arrested = db.ArrestDay(p);
                    if (p != g && arrested >= 0 && arrested < d.index)
                        W(N(p) + " is a suspect again, but was arrested on day " + arrested + " (" + db.Day(arrested)?.CaseName + ")", c, d.index);
                }

                if (c.incriminatingPost != null && !d.posts.Contains(c.incriminatingPost as SocialMediaPost))
                    W("Incriminating post '" + c.incriminatingPost.name + "' is not one of this day's posts", c, d.index);

                if (c.personReasoning != null)
                {
                    foreach (var r in c.personReasoning)
                    {
                        if (r == null || r.person == null) W("Reasoning entry without a person", c, d.index);
                        else if (!d.suspects.Contains(r.person as Person)) W("Reasoning for " + N(r.person) + ", who is not a suspect", c, d.index);
                    }
                }

                if (string.IsNullOrWhiteSpace(c.caseName)) I("Case has no name", c, d.index);

                // ---- posts
                if (d.posts.Count == 0) W("Day has no posts", c, d.index);
                var ids = new Dictionary<int, SocialMediaPost>();
                foreach (var p in d.posts)
                {
                    if (p.author == null)
                    {
                        E("Post '" + p.name + "' has no author", p, d.index);
                    }
                    else
                    {
                        var person = db.PersonOf(p.author);
                        int arrested = db.ArrestDay(person);
                        if (person != null && arrested >= 0 && arrested < d.index)
                            I("Post '" + p.name + "' is by " + N(p.author) + " – " + N(person) + " was arrested on day " + arrested, p, d.index);
                    }

                    if (string.IsNullOrWhiteSpace(p.content) && p.image == null)
                        W("Post '" + p.name + "' has neither text nor image", p, d.index);

                    if (ids.TryGetValue(p.id, out var other)) I("Posts '" + other.name + "' and '" + p.name + "' share id " + p.id, p, d.index);
                    else ids[p.id] = p;
                }

                // ---- DMs
                foreach (var cv in d.conversations)
                {
                    if (cv.conversationMember1 == null || cv.conversationMember2 == null)
                        W("Conversation '" + cv.name + "' is missing a member", cv, d.index);
                    if (cv.messages == null || cv.messages.Count == 0)
                    {
                        I("Conversation '" + cv.name + "' has no messages", cv, d.index);
                        continue;
                    }
                    foreach (var m in cv.messages)
                    {
                        if (m == null) continue;
                        if (m.sender == null || (m.sender != cv.conversationMember1 && m.sender != cv.conversationMember2))
                        {
                            W("Conversation '" + cv.name + "': a message is sent by " + N(m.sender) + ", who isn't a member", cv, d.index);
                            break;
                        }
                    }
                }

                // ---- connections & mails
                foreach (var cn in d.connections)
                {
                    bool fromBad = cn.from == null || cn.from.Length == 0 || cn.from.Any(o => o == null);
                    bool toBad = cn.to == null || cn.to.Length == 0 || cn.to.Any(o => o == null);
                    if (fromBad || toBad) W("Connection '" + cn.name + "' has an empty from/to entry", cn, d.index);
                    if (string.IsNullOrWhiteSpace(cn.text)) I("Connection '" + cn.name + "' has no text", cn, d.index);
                }
                foreach (var m in d.mails)
                    if (string.IsNullOrWhiteSpace(m.title) && string.IsNullOrWhiteSpace(m.message))
                        W("Mail '" + m.name + "' is empty", m, d.index);

                // ---- clues from earlier days / archive (team notes)
                var note = db.Note(d);
                if (note != null)
                {
                    foreach (var clue in note.earlierPosts ?? new List<ClueRef>())
                    {
                        if (clue == null || clue.asset == null) { W("A linked earlier post is missing (deleted?)", db.notes, d.index); continue; }
                        var post = clue.asset as SocialMediaPost;
                        if (post == null) { W("Linked clue '" + clue.asset.name + "' is not a post", clue.asset, d.index); continue; }
                        int pd = db.PostDay(post);
                        if (pd < 0) W("Linked post '" + post.name + "' isn't in any day's Posts folder, so the game never shows it", post, d.index);
                        else if (pd > d.index) E("Linked post '" + post.name + "' only appears on day " + pd + " – the player can't see it yet on day " + d.index, post, d.index);
                        else if (pd == d.index) I("Linked post '" + post.name + "' is already part of this day", post, d.index);
                        else if (db.IsAfterEnd(db.Day(pd))) W("Linked post '" + post.name + "' is on day " + pd + ", which is after GameManager.endDay", post, d.index);
                    }
                    foreach (var clue in note.archiveDocs ?? new List<ClueRef>())
                    {
                        if (clue == null || clue.asset == null) { W("A linked archive document is missing (deleted?)", db.notes, d.index); continue; }
                        var a = clue.asset as ArchiveData;
                        if (a == null) { W("Linked archive clue '" + clue.asset.name + "' is not an ArchiveData", clue.asset, d.index); continue; }
                        if (d.index < a.startDay || d.index > a.endDay)
                            E("Archive document '" + N(a) + "' is needed but not available on day " + d.index + " (available days " + a.startDay + "–" + a.endDay + ")", a, d.index);
                    }
                }
            }

            if (db.endDay > 0 && db.endDay < db.days.Count)
                I("GameManager.endDay is " + db.endDay + ": the game ends there, so days " + db.endDay + "–" + (db.days.Count - 1) + " are never reached");

            // ---- people & users that are actually used
            foreach (var p in db.people)
            {
                if (p == null || !db.suspectDays.ContainsKey(p)) continue;
                if (p.image == null) W(N(p) + " has no portrait", p, db.FirstSuspectDay(p));
                if (p.socialMediaUser == null)
                    I(N(p) + " has no social media user linked", p, db.FirstSuspectDay(p));
                else if (p.socialMediaUser.realPerson != null && p.socialMediaUser.realPerson != p)
                    W(N(p) + " links " + N(p.socialMediaUser) + ", but that user points to " + N(p.socialMediaUser.realPerson), p);
            }

            foreach (var u in db.users)
                if (u != null && db.postsByUser.ContainsKey(u) && u.image == null)
                    W(N(u) + " posts but has no profile picture", u, db.postsByUser[u][0].Key);

            foreach (var kv in db.unlistedFolders)
                I("Resources/" + kv.Key + " contains a Case but is not in the day order (unused puzzle?)", kv.Value);

            return list.OrderBy(i => (int)i.severity).ThenBy(i => i.day).ToList();
        }
    }
}
