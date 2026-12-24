using System;
using System.Collections.Generic;
using System.Text;

namespace YandereMod.Logic
{
    // Pure C# (no Unity) so it can be unit-tested from a console project.
    public enum SpeechKind { Neutral, Compliment, Insult, Jealous }

    public struct Verdict
    {
        public SpeechKind Kind;
        public string Why;
        public override string ToString() => Kind + (string.IsNullOrEmpty(Why) ? "" : " (" + Why + ")");
    }

    /// <summary>
    /// Keyword classifier for chat and speech-to-text. Punctuation only splits clauses, so odd STT punctuation
    /// is harmless. Negation is looked for inside the same clause; rivals (other girls) beat everything.
    /// </summary>
    public static class Classifier
    {
        private static readonly string[] Compliments =
        {
            "cute", "cutie", "pretty", "beautiful", "adorable", "lovely", "gorgeous", "stunning", "wonderful", "fantastic",
            "incredible", "brilliant", "charming", "precious", "elegant", "helpful", "smart", "clever", "sweetheart", "sweetie",
            "angel", "darling", "brave", "good girl", "good job", "good work", "well done", "nice work", "proud of you",
            "looking good", "you look good", "love you", "love u", "like you", "miss you", "missed you", "thank you", "thanks",
            "marry me", "be my girlfriend", "my favorite", "my favourite", "love yumi", "like yumi"
        };

        // only count as compliments when plausibly about her ("thats cool" is not)
        private static readonly string[] WeakCompliments =
            { "nice", "cool", "great", "good", "perfect", "amazing", "awesome", "best", "sweet", "kind" };

        private static readonly string[] Insults =
        {
            "ugly", "stupid", "idiot", "dumb", "moron", "hideous", "useless", "annoying", "trash", "garbage", "worthless",
            "pathetic", "disgusting", "freak", "loser", "bitch", "psycho", "lame", "stinky", "smelly", "hate you", "hate u",
            "hate yumi", "shut up", "shut it", "go away", "leave me alone", "get lost", "piss off", "fuck off", "fuck you",
            "screw you", "buzz off", "get away from me", "back off", "you suck", "you stink", "you smell", "kill yourself",
            "nobody likes you", "no one likes you", "dont need you", "dont care about you", "yuck"
        };

        // only count when aimed at her ("thats crazy" is not)
        private static readonly string[] WeakInsults =
            { "gross", "creepy", "weird", "weirdo", "crazy", "insane", "boring", "horrible", "awful", "terrible", "fat", "worst", "ew" };

        private static readonly string[] Commands = { "shut up", "go away", "get lost", "leave me alone", "fuck off", "piss off" };

        private static readonly string[] Rivals =
        {
            "other girl", "other girls", "another girl", "another woman", "other woman", "other women", "my girlfriend",
            "a girlfriend", "my wife", "my ex", "that girl", "some girl", "my waifu", "her better"
        };

        private static readonly HashSet<string> Negators = new HashSet<string>
        { "not", "no", "never", "isnt", "arent", "aint", "dont", "doesnt", "didnt", "wasnt", "werent", "cant", "cannot", "wouldnt", "hardly", "nothing", "neither", "without" };

        private static readonly HashSet<string> Fillers = new HashSet<string>
        {
            "very", "really", "so", "that", "even", "a", "an", "the", "bit", "little", "at", "all", "kind", "of", "as", "quite",
            "pretty", "exactly", "particularly", "remotely", "ever", "in", "slightest", "your", "youre", "you", "are", "is", "im",
            "i", "to", "be", "being", "looking", "look", "looks", "think", "find", "say", "call", "consider", "one", "bit", "yumi",
            "she", "shes", "have", "got", "any", "there", "like", "much", "too", "actually"
        };

        private static readonly HashSet<string> YouWords = new HashSet<string> { "you", "youre", "your", "youve", "yourself", "yumi", "darling" };
        private static readonly HashSet<string> ThirdStart = new HashSet<string> { "that", "thats", "this", "it", "its", "those", "these", "he", "hes", "they", "theyre", "what", "we" };
        private static readonly HashSet<string> Objects = new HashSet<string>
        {
            "enemy", "enemies", "monster", "monsters", "game", "level", "loot", "item", "items", "thing", "place", "cart", "door",
            "music", "map", "truck", "money", "vase", "stuff", "lag", "jump", "day", "run", "shop", "shot", "room", "guy", "robot", "duck", "gun"
        };

        public static Verdict Classify(string text, IEnumerable<string> extraRivals = null)
        {
            var neutral = new Verdict { Kind = SpeechKind.Neutral, Why = "" };
            if (string.IsNullOrWhiteSpace(text)) return neutral;

            var clauses = Clauses(text);
            bool mentionsHerName = false;
            foreach (var c in clauses) if (c.Contains("yumi")) mentionsHerName = true;

            var rivals = new List<string>(Rivals);
            if (extraRivals != null)
                foreach (string r in extraRivals)
                {
                    var t = Clauses(r ?? "");
                    if (t.Count == 1 && t[0].Count > 0) rivals.Add(string.Join(" ", t[0]));
                }

            string jealous = null, insult = null, compliment = null;

            foreach (List<string> w in clauses)
            {
                bool aimed = false, hasObject = false;
                foreach (string s in w) { if (YouWords.Contains(s)) aimed = true; if (Objects.Contains(s)) hasObject = true; }
                bool third = w.Count > 0 && ThirdStart.Contains(w[0]) && !aimed;
                bool aboutThing = hasObject && !aimed;
                var used = new bool[w.Count];

                // rivals first
                foreach (var m in Matches(w, rivals, used))
                {
                    if (Negated(w, m.at) || w.IndexOf("than") >= 0 && w.IndexOf("than") < m.at) continue;
                    if (m.term.EndsWith("girlfriend") || m.term.EndsWith("wife"))
                    {
                        // "you are my girlfriend" / "be my girlfriend" is about her
                        if (ProposedToHer(w, m.at)) { compliment = compliment ?? m.term; continue; }
                    }
                    jealous = jealous ?? m.term;
                }

                // "she's cute", "i like her"
                if (!mentionsHerName && !aimed)
                {
                    int she = IndexOfAny(w, "she", "shes", "her", "shell");
                    if (she >= 0)
                    {
                        bool praise = HasAny(w, Compliments) || HasAny(w, WeakCompliments);
                        int like = IndexOfAny(w, "like", "love", "likes", "loves", "miss", "kiss", "date");
                        if (like >= 0 && !Negated(w, like)) praise = true;
                        if (praise && !(like < 0 && AnyNegator(w))) jealous = jealous ?? "praising her";
                    }
                }

                // fixed insults, before compliments so "you look pretty stupid" counts
                foreach (var m in Matches(w, Insults, used))
                {
                    if (Negated(w, m.at)) continue;
                    bool single = m.len == 1;
                    if (single && (aboutThing || third)) continue;
                    insult = insult ?? m.term;
                }
                foreach (var m in Matches(w, WeakInsults, used))
                {
                    if (Negated(w, m.at)) continue;
                    if (!aimed && (aboutThing || third || w.Count > 2)) continue;
                    insult = insult ?? m.term;
                }

                foreach (var m in Matches(w, Compliments, used))
                {
                    if (m.term == "pretty" && Intensifier(w, m.at)) continue;
                    if (aboutThing || (third && m.len == 1 && m.term != "thanks")) continue;
                    if (Negated(w, m.at)) insult = insult ?? "not " + m.term;
                    else compliment = compliment ?? m.term;
                }
                foreach (var m in Matches(w, WeakCompliments, used))
                {
                    if (aboutThing || third || (!aimed && w.Count > 2)) continue;
                    if (Negated(w, m.at)) { if (aimed) insult = insult ?? "not " + m.term; }
                    else compliment = compliment ?? m.term;
                }
            }

            // speech-to-text likes to chop commands up ("Shut. Up."), so these also match across clause breaks
            if (insult == null)
            {
                var flat = new List<string>();
                foreach (List<string> w in clauses) flat.AddRange(w);
                foreach (var m in Matches(flat, Commands, new bool[flat.Count]))
                    if (!Negated(flat, m.at)) insult = m.term;
            }

            if (jealous != null) return new Verdict { Kind = SpeechKind.Jealous, Why = jealous };
            if (insult != null) return new Verdict { Kind = SpeechKind.Insult, Why = insult };
            if (compliment != null) return new Verdict { Kind = SpeechKind.Compliment, Why = compliment };
            return neutral;
        }

        /// <summary>Lower-cased words per clause; apostrophes dropped, stretched letters squeezed.</summary>
        public static List<List<string>> Clauses(string text)
        {
            var result = new List<List<string>>();
            var cur = new List<string>();
            var word = new StringBuilder();

            void EndWord()
            {
                if (word.Length == 0) return;
                string s = Squeeze(word.ToString());
                word.Length = 0;
                if (s == "but") { EndClause(); return; }
                if (s == "u" || s == "ya") s = "you";
                else if (s == "ur") s = "youre";
                cur.Add(s);
            }
            void EndClause()
            {
                if (cur.Count > 0) { result.Add(cur); cur = new List<string>(); }
            }

            foreach (char raw in text.ToLowerInvariant())
            {
                char c = raw;
                if (c == '\'' || c == '\u2019' || c == '\u2018' || c == '`') continue;
                if (char.IsLetterOrDigit(c)) word.Append(c);
                else
                {
                    EndWord();
                    if (c == '.' || c == ',' || c == '!' || c == '?' || c == ';' || c == ':' || c == '\n' || c == '\u2026') EndClause();
                }
            }
            EndWord();
            EndClause();
            return result;
        }

        private static string Squeeze(string s)
        {
            var two = new StringBuilder();
            bool stretched = false;
            foreach (char c in s)
            {
                int n = two.Length;
                if (n >= 2 && two[n - 1] == c && two[n - 2] == c) { stretched = true; continue; }
                two.Append(c);
            }
            if (!stretched) return s;
            string a = two.ToString();
            if (InVocabulary(a)) return a;
            var one = new StringBuilder();
            foreach (char c in a) if (one.Length == 0 || one[one.Length - 1] != c) one.Append(c);
            string b = one.ToString();
            return InVocabulary(b) ? b : a;
        }

        private static HashSet<string> _vocab;
        private static bool InVocabulary(string w)
        {
            if (_vocab == null)
            {
                _vocab = new HashSet<string>();
                foreach (var list in new[] { Compliments, WeakCompliments, Insults, WeakInsults })
                    foreach (string p in list) foreach (string x in p.Split(' ')) _vocab.Add(x);
                foreach (string x in Negators) _vocab.Add(x);
                foreach (string x in Fillers) _vocab.Add(x);
            }
            return _vocab.Contains(w);
        }

        private struct M { public int at, len; public string term; }

        private static List<M> Matches(List<string> w, IEnumerable<string> phrases, bool[] used)
        {
            var found = new List<M>();
            var sorted = new List<string[]>();
            foreach (string p in phrases) sorted.Add(p.Split(' '));
            sorted.Sort((a, b) => b.Length.CompareTo(a.Length));
            foreach (string[] p in sorted)
                for (int i = 0; i + p.Length <= w.Count; i++)
                {
                    bool ok = true;
                    for (int k = 0; k < p.Length && ok; k++) ok = !used[i + k] && w[i + k] == p[k];
                    if (!ok) continue;
                    for (int k = 0; k < p.Length; k++) used[i + k] = true;
                    found.Add(new M { at = i, len = p.Length, term = string.Join(" ", p) });
                }
            return found;
        }

        private static bool Negated(List<string> w, int at)
        {
            int steps = 0;
            for (int i = at - 1; i >= 0 && steps < 6; i--, steps++)
            {
                string s = w[i];
                if (Negators.Contains(s))
                {
                    // "no you're cute": a leading "no" before a pronoun is an interjection
                    if (s == "no" && i == 0 && w.Count > 1 && (YouWords.Contains(w[1]) || w[1] == "i" || w[1] == "im" || w[1] == "shes")) return false;
                    return true;
                }
                if (!Fillers.Contains(s)) return false;
            }
            return false;
        }

        private static bool AnyNegator(List<string> w)
        {
            foreach (string s in w) if (Negators.Contains(s)) return true;
            return false;
        }

        private static bool ProposedToHer(List<string> w, int at)
        {
            for (int i = at - 1; i >= 0 && i >= at - 3; i--)
                if (w[i] == "youre" || w[i] == "be" || (w[i] == "are" && i > 0 && w[i - 1] == "you")) return true;
            return false;
        }

        private static bool Intensifier(List<string> w, int at)
        {
            if (at + 1 >= w.Count) return false;
            string n = w[at + 1];
            return n == "much" || n == "sure" || n == "bad" || n == "soon" || n == "far" || Array.IndexOf(Insults, n) >= 0 || Array.IndexOf(WeakInsults, n) >= 0;
        }

        private static int IndexOfAny(List<string> w, params string[] any)
        {
            for (int i = 0; i < w.Count; i++) if (Array.IndexOf(any, w[i]) >= 0) return i;
            return -1;
        }

        private static bool HasAny(List<string> w, string[] phrases)
        {
            var used = new bool[w.Count];
            return Matches(w, phrases, used).Count > 0;
        }
    }
}
