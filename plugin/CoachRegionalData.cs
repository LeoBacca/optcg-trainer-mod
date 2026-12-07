using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace OPTCGTrainer
{
    sealed class RegionalRecord
    {
        public string kind, id;
        public long rev;
        public JObject value;
        internal string Key => kind + "/" + id;

        internal static RegionalRecord Read(JToken token)
        {
            if (!(token is JObject row) || !(row["value"] is JObject value)
                || row["rev"]?.Type != JTokenType.Integer) return null;
            string kind = (string)row["kind"], id = (string)row["id"];
            long rev = (long)row["rev"];
            bool okKind = kind == "plan" || kind == "game" || kind == "sleep"
                || (kind == "curve" && !string.IsNullOrEmpty(id)
                    && !id.StartsWith("archive-", StringComparison.Ordinal)
                    && !id.StartsWith("build-", StringComparison.Ordinal));
            if (!okKind || string.IsNullOrEmpty(id) || rev <= 0) return null;
            return new RegionalRecord { kind = kind, id = id, rev = rev, value = value };
        }
    }

    sealed class RegionalWrite
    {
        static readonly string[] OptionalGameFields = { "replayId", "mood", "oppSkill", "note" };
        public string kind, id;
        public JObject seed;
        public JObject changes = new JObject();

        internal JObject Value(RegionalRecord current)
        {
            if (kind == "plan") return (JObject)(changes?.HasValues == true ? changes : seed)?.DeepClone();
            if (kind == "curve")
            {
                var baseObj = (JObject)(current?.value ?? seed)?.DeepClone();
                if (baseObj == null) return null;
                if (!(baseObj["sides"] is JObject sides)) baseObj["sides"] = sides = new JObject();
                if (changes?["sides"] is JObject patchSides)
                {
                    foreach (var prop in patchSides.Properties())
                    {
                        if (!(prop.Value is JObject sidePatch)) continue;
                        var existing = sides[prop.Name] as JObject;
                        var merged = existing != null
                            ? (JObject)existing.DeepClone()
                            : new JObject { ["curves"] = new JArray(), ["reference"] = "", ["source"] = "", ["goal"] = "" };
                        foreach (var f in sidePatch.Properties()) merged[f.Name] = f.Value.DeepClone();
                        sides[prop.Name] = merged;
                    }
                }
                return baseObj;
            }
            if (current == null && seed == null) return null;
            var value = (JObject)(current?.value ?? seed).DeepClone();
            if (current != null && kind == "game" && seed != null)
            {
                // A site import or another device may have already created this match.
                foreach (string field in OptionalGameFields)
                    if (string.IsNullOrEmpty((string)value[field]) && !string.IsNullOrEmpty((string)seed[field]))
                        value[field] = seed[field];
                if ((bool?)seed["excluded"] == true) value["excluded"] = true;
            }
            foreach (var field in changes.Properties()) value[field.Name] = field.Value.DeepClone();
            return value;
        }
    }

    sealed class RegionalAccount
    {
        public long trackingSince;
        public Dictionary<string, RegionalRecord> records = new Dictionary<string, RegionalRecord>();
        public Dictionary<string, RegionalWrite> pending = new Dictionary<string, RegionalWrite>();
        public Dictionary<string, JObject> localGames = new Dictionary<string, JObject>();
        public Dictionary<string, string> matchIds = new Dictionary<string, string>();

        internal JObject Plan => Visible("plan/active");
        internal RegionalRecord Get(string key) => records.TryGetValue(key, out var row) ? row : null;

        internal IEnumerable<JObject> Games()
        {
            return records.Keys.Concat(pending.Keys).Distinct().Where(key => key.StartsWith("game/", StringComparison.Ordinal))
                .OrderBy(key => matchIds.TryGetValue(key.Substring(5), out var id) && key != "game/" + id)
                .GroupBy(key => matchIds.TryGetValue(key.Substring(5), out var id) ? id : key.Substring(5))
                .Select(group => group.Select(Visible).Where(value => value != null).ToList())
                .Where(group => group.Count > 0)
                .Select(group => group.Any(value => (bool?)value["excluded"] == true) && (bool?)group[0]["excluded"] != true
                    ? new JObject(group[0]) { ["excluded"] = true } : group[0])
                .Where(value => value != null);
        }

        internal JObject Visible(string key)
        {
            var current = Get(key);
            return pending.TryGetValue(key, out var write) ? write.Value(current) : current?.value;
        }

        internal bool StageGame(string id, JObject game)
        {
            var key = "game/" + id;
            if (!localGames.TryGetValue(id, out var previous))
            {
                localGames[id] = game;
                pending[key] = new RegionalWrite { kind = "game", id = id, seed = game };
                return true;
            }
            game["buildId"] = previous["buildId"];
            if (JToken.DeepEquals(game, previous)) return false;
            localGames[id] = game;
            if (!pending.TryGetValue(key, out var write))
            {
                if (Get(key) == null) return true; // a game deleted on the site stays deleted
                write = new RegionalWrite { kind = "game", id = id };
            }
            foreach (var field in game.Properties())
                if (field.Name != "buildId" && !JToken.DeepEquals(previous[field.Name], field.Value))
                    write.changes[field.Name] = field.Value;
            if (write.changes.HasValues) pending[key] = write;
            return true;
        }

        internal bool Merge(Dictionary<string, RegionalRecord> incoming, long observedAt)
        {
            var newPlan = incoming.TryGetValue("plan/active", out var plan) ? plan.value : null;
            var prevPlan = Get("plan/active")?.value;
            if (newPlan == null && !pending.ContainsKey("plan/active")) trackingSince = 0;
            else if (newPlan != null && (trackingSince == 0 || !RegionalRules.SameEvent(prevPlan, newPlan))) trackingSince = observedAt;
            bool changed = records.Count != incoming.Count || incoming.Any(pair =>
            {
                var previous = Get(pair.Key);
                return previous?.rev != pair.Value.rev || !JToken.DeepEquals(previous.value, pair.Value.value);
            });
            foreach (var key in pending.Keys.Where(key => records.ContainsKey(key) && !incoming.ContainsKey(key)).ToList())
            {
                // Explicit sleep check-ins can recreate a date. A removed site game stays removed.
                if (pending[key].kind == "game") pending.Remove(key);
            }
            records = incoming;
            return changed;
        }
    }

    sealed class RegionalFile
    {
        public Dictionary<string, string> links = new Dictionary<string, string>();
        public Dictionary<string, RegionalAccount> accounts = new Dictionary<string, RegionalAccount>();
    }

    static class RegionalRules
    {
        static readonly Regex CardId = new Regex("^[A-Z0-9]{1,6}-[0-9]{3}$");
        static readonly Regex Time24 = new Regex("^(?:[01]\\d|2[0-3]):[0-5]\\d$");

        internal static bool ValidTime(string value) => value != null && Time24.IsMatch(value);

        internal static string NormalizeRate(string value)
        {
            string s = (value ?? "").Trim();
            if (s.EndsWith("%", StringComparison.Ordinal)) s = s.Substring(0, s.Length - 1).Trim();
            if (s.Length == 0) return "";
            if (!int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) || n < 0 || n > 100) return null;
            return n.ToString(CultureInfo.InvariantCulture);
        }

        internal static string NewBuildId() => Guid.NewGuid().ToString("D");

        internal static string Leader(string leader)
        {
            string id = leader?.Trim().ToUpperInvariant();
            return id != null && CardId.IsMatch(id) ? id : "";
        }

        internal static IEnumerable<JObject> Builds(JObject plan) =>
            (plan?["builds"] as JArray)?.OfType<JObject>() ?? Enumerable.Empty<JObject>();

        internal static JObject ActiveBuild(JObject plan) =>
            Builds(plan).FirstOrDefault(build => (string)build["id"] == (string)plan["activeBuild"]);

        internal static string BuildFor(JObject plan, string leader)
        {
            if (string.IsNullOrEmpty(leader)) return "";
            var active = ActiveBuild(plan);
            if (SameLeader((string)active?["leader"], leader)) return (string)active["id"] ?? "";
            var matches = Builds(plan).Where(build => SameLeader((string)build["leader"], leader)).Take(2).ToList();
            return matches.Count == 1 ? (string)matches[0]["id"] ?? "" : "";
        }

        internal static bool SameEvent(JObject previous, JObject current) => previous != null
            && (((string)previous["eventDate"] == (string)current["eventDate"] && (string)previous["name"] == (string)current["name"])
                || Builds(previous).Select(build => (string)build["id"]).Where(id => !string.IsNullOrEmpty(id))
                    .Intersect(Builds(current).Select(build => (string)build["id"])).Any());

        internal static bool SameLeader(string a, string b) =>
            !string.IsNullOrEmpty(a) && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        internal static bool Terminal(GameSummary game) => game != null && (game.ended
            || game.reason == "concede" || game.reason == "opponent_concede" || game.reason == "opponent_quit");

        internal static string Mood(string mood) => mood == "angry" || mood == "frustrated" || mood == "tense"
            || mood == "calm" || mood == "ease" ? mood : "";

        internal static string OppSkill(string skill) => skill == "weak" || skill == "decent" || skill == "good"
            || skill == "strong" || skill == "excellent" ? skill : "";

        internal static DateTime? EventDay(JObject plan) =>
            Coach.Day((string)plan?["eventDate"]) is DateTime date && date > DateTime.MinValue.AddDays(6) ? date : (DateTime?)null;

        internal static bool IsNight(DateTime date, DateTime eventDay) => date < eventDay && date >= eventDay.AddDays(-7);

        internal static bool TryBedtime(string value, out int minutes)
        {
            minutes = 0;
            if (!DateTime.TryParseExact(value, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)) return false;
            int raw = time.Hour * 60 + time.Minute;
            minutes = time.Hour < Coach.DayStartsAt ? raw + 24 * 60 : raw;
            return true;
        }
    }
}
