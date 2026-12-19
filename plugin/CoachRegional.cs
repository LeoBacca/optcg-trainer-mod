using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OPTCGTrainer
{
    static class CoachRegional
    {
        const string Route = "/api/coach/regional";
        const float PullEvery = 60, RetryAfter = 30;
        static RegionalFile file;
        static RegionalAccount account;
        static string scope, accountKey, preparedContinuation;
        static long linkSince;
        static int seen = -1;
        static bool busy, needsSave, pulled;
        static float nextRead, nextCapture, nextSave, nextWrite, lastRead = -100;
        static readonly Dictionary<string, float> retryAt = new Dictionary<string, float>();
        static DateTime day;

        internal static int Version { get; private set; }
        internal static bool Playing => GameUi.InGame && Match.Current?.Finished != true;
        static string CurrentScope => Account.Linked ? Account.Site + "\n" + Account.LinkId : null;
        static RegionalAccount Current => scope == CurrentScope ? account : null;
        internal static JObject Plan => Current?.Plan;
        /// Il piano, finché il suo torneo non è passato. Uno passato resta nel Regional Coach, dove si cambia data e si riusa: nel menu, in
        /// Settings e in Private è come se non ci fosse (se no le notti non segnate sembrano notti fallite, per sempre).
        internal static JObject LivePlan => Plan is JObject plan && !Coach.Past((string)plan["eventDate"], Today) ? plan : null;
        internal static DateTime Today => Coach.DayOf(CoachStore.Now);
        internal static int Pending => Current?.pending.Count ?? 0;
        internal static string Status { get; private set; }
        static string FilePath => Path.Combine(Store.Root, "coach-regional.json");
        static long Milliseconds(DateTime utc) => new DateTimeOffset(utc).ToUnixTimeMilliseconds();

        internal static void PullSoon()
        {
            if (Time.realtimeSinceStartup - lastRead >= 10) nextRead = 0;
        }

        internal static void Tick()
        {
            if (Playing) return;
            string current = CurrentScope;
            if (scope != current)
            {
                scope = current;
                account = null;
                accountKey = null;
                preparedContinuation = null;
                seen = -1;
                nextRead = nextCapture = nextWrite = 0;
                retryAt.Clear();
                pulled = false;
                SetStatus(null);
                Version++;
                if (scope != null)
                {
                    file ??= Store.Load<RegionalFile>(FilePath) ?? new RegionalFile();
                    linkSince = Milliseconds(Coach.Utc(Account.LinkId) ?? DateTime.UtcNow);
                    if (file.links.TryGetValue(scope, out var key)) Attach(key);
                }
            }
            if (scope == null) return;
            float now = Time.realtimeSinceStartup;
            if (day != Today) { day = Today; Version++; }
            if (account?.Plan != null && (seen != CoachStore.Version || now >= nextCapture)) Capture(now);
            if (!Save(now) || busy) return;
            if (now >= nextRead)
            {
                Plugin.Instance.StartCoroutine(Refresh(scope));
                return;
            }
            if (!pulled || account == null || now < nextWrite) return;
            foreach (var queued in account.pending)
            {
                if (retryAt.TryGetValue(queued.Key, out float retry) && now < retry) continue;
                Plugin.Instance.StartCoroutine(Write(scope, account, queued.Key, queued.Value));
                break;
            }
        }

        static void Attach(string key)
        {
            accountKey = key;
            if (!file.accounts.TryGetValue(key, out account)) file.accounts[key] = account = new RegionalAccount();
        }

        static void SetStatus(string status)
        {
            if (Status == status) return;
            Status = status;
            Version++;
        }

        static void Changed()
        {
            needsSave = true;
            Version++;
        }

        static bool Save(float now)
        {
            if (!needsSave) return true;
            if (now < nextSave) return false;
            try
            {
                Store.Save(FilePath, file);
                needsSave = false;
                return true;
            }
            catch (Exception e)
            {
                nextSave = now + RetryAfter;
                SetStatus("Regional changes are waiting to be saved locally.");
                Plugin.Log.LogWarning("regional coach: local save failed: " + e.Message);
                return false;
            }
        }

        static IEnumerator Refresh(string link)
        {
            busy = true;
            lastRead = Time.realtimeSinceStartup;
            nextRead = lastRead + PullEvery;
            long observedAt = Milliseconds(DateTime.UtcNow);
            try
            {
                int status = 0;
                JObject body = null;
                if (accountKey == null)
                {
                    yield return Account.Call("GET", "/api/me", null, (s, b) => { status = s; body = b; });
                    if (link != CurrentScope) yield break;
                    var id = body?["user"]?["id"];
                    if (status != 200 || (id?.Type != JTokenType.Integer && id?.Type != JTokenType.String) || string.IsNullOrEmpty(id.ToString()))
                    {
                        ReadFailed(status);
                        yield break;
                    }
                    Attach(Account.Site + "\n" + id);
                    file.links[link] = accountKey;
                    Changed();
                }
                if (Playing) { nextRead = 0; yield break; }
                yield return Account.Call("GET", Route, null, (s, b) => { status = s; body = b; });
                if (link != CurrentScope) yield break;
                if (status != 200 || !(body?["records"] is JArray rows))
                {
                    ReadFailed(status);
                    yield break;
                }
                var records = new Dictionary<string, RegionalRecord>();
                foreach (var item in rows)
                {
                    var row = RegionalRecord.Read(item);
                    if (row != null && (!records.TryGetValue(row.Key, out var old) || row.rev > old.rev)) records[row.Key] = row;
                }
                bool changed = account.Merge(records, observedAt);
                pulled = true;
                SetStatus(null);
                if (changed) { seen = -1; Changed(); }
                Save(Time.realtimeSinceStartup);
            }
            finally { busy = false; }
        }

        static void ReadFailed(int status)
        {
            pulled = false;
            nextRead = Time.realtimeSinceStartup + RetryAfter;
            SetStatus(status == 403 || status == 404 ? "Regional is unavailable on the linked site." : "Regional sync will retry.");
        }

        static IEnumerator Write(string link, RegionalAccount owner, string key, RegionalWrite edit)
        {
            busy = true;
            try
            {
                var current = owner.Get(key);
                var value = edit.Value(current);
                if (value == null || JToken.DeepEquals(current?.value, value))
                {
                    owner.pending.Remove(key);
                    Changed();
                    yield break;
                }
                int status = 0;
                JObject body = null;
                string path = Route + "/" + edit.kind + "/" + Uri.EscapeDataString(edit.id);
                yield return Account.Call("PUT", path, new { value, rev = current?.rev ?? 0 }, (s, b) => { status = s; body = b; });
                if (link != CurrentScope) yield break;
                var saved = RegionalRecord.Read(body?["record"]);
                if (status >= 200 && status < 300 && saved?.Key == key)
                {
                    owner.records[key] = saved;
                    // The user may have changed a check-in or journal as the request was in flight.
                    if (owner.pending.TryGetValue(key, out var latest) && JToken.DeepEquals(latest.Value(saved), saved.value))
                        owner.pending.Remove(key);
                    retryAt.Remove(key);
                    SetStatus(null);
                    if (edit.kind == "plan") seen = -1;
                    Changed();
                    Save(Time.realtimeSinceStartup);
                    yield break;
                }
                float now = Time.realtimeSinceStartup;
                if (status == 409)
                {
                    nextRead = 0;
                    retryAt[key] = now + 2;
                }
                else if (status == 0 || status == 429 || status >= 500)
                {
                    nextWrite = now + RetryAfter;
                    nextRead = Math.Min(nextRead, nextWrite);
                }
                else retryAt[key] = now + RetryAfter;
                SetStatus("Regional sync will retry.");
            }
            finally { busy = false; }
        }

        static bool WithinEvent(JObject plan, long startedAt, DateTime localDay, long since)
        {
            return startedAt >= since && RegionalRules.EventDay(plan) is DateTime eventDay && localDay <= eventDay;
        }

        static void Capture(float now)
        {
            if (Match.Current?.Finished == true && Match.Current.game?.continuation == true && Match.Current.id != preparedContinuation)
            {
                if (CoachStore.Ready)
                {
                    CoachStore.Kick(true);
                    preparedContinuation = Match.Current.id;
                }
            }
            else CoachStore.Kick();
            if (!CoachStore.Ready) return;
            seen = CoachStore.Version;
            nextCapture = now + 20; // replay upload can finish without changing CoachStore.Version

            var matches = Store.AllMatches().Where(match => match.Finished && match.game != null).ToDictionary(match => match.id);
            var groups = Coach.Games(CoachStore.Summaries(), TimeZoneInfo.Local, CoachStore.Data.results);
            foreach (var game in groups)
            {
                if (game.added || game.imported || game.Kind == "solo" || game.turns < Coach.MinTurns) continue;
                if (!matches.TryGetValue(game.ids.Last(), out var match) || !RegionalRules.Terminal(match.game)) continue;
                long started = Milliseconds(game.startUtc);
                if (started < linkSince) continue;
                string id = MatchId(account, game);
                if (!account.localGames.ContainsKey(id) && !WithinEvent(account.Plan, started, game.day, account.trackingSince)) continue;
                foreach (var piece in game.ids)
                {
                    string alias = "sim-" + piece;
                    if (account.matchIds.TryGetValue(alias, out var known) && known == id) continue;
                    account.matchIds[alias] = id;
                    Changed();
                }
                var value = new JObject
                {
                    ["buildId"] = RegionalRules.BuildFor(account.Plan, game.myLeader),
                    ["source"] = "sim",
                    ["myLeader"] = RegionalRules.Leader(game.myLeader),
                    ["oppLeader"] = RegionalRules.Leader(game.oppLeader),
                    ["playedAt"] = started,
                    ["first"] = game.first,
                    ["result"] = game.result == "w" || game.result == "l" ? game.result : "o",
                    ["mood"] = RegionalRules.Mood(match.coachMood),
                    ["oppSkill"] = RegionalRules.OppSkill(match.coachOppSkill),
                    ["note"] = match.coachNote ?? "",
                    ["plays"] = "",
                    ["excluded"] = game.excluded,
                };
                var replay = game.ids.AsEnumerable().Reverse().Select(piece => matches.TryGetValue(piece, out var file) ? file : null)
                    .FirstOrDefault(candidate => candidate?.site == Account.Site && !string.IsNullOrEmpty(candidate.replayId));
                if (replay != null) value["replayId"] = replay.replayId;
                if (account.StageGame(id, value)) Changed();
            }
        }

        static string MatchId(RegionalAccount owner, CoachGame game)
        {
            var pieces = game.ids.Select(id => "sim-" + id);
            foreach (var piece in pieces)
                if (owner.matchIds.TryGetValue(piece, out var key)) return key;
            return pieces.FirstOrDefault(id => owner.Get("game/" + id) != null) ?? pieces.First();
        }

        internal static bool Accepts(MatchFile match)
        {
            var owner = Current;
            if (owner?.Plan == null || match?.Finished != true || !RegionalRules.Terminal(match.game)
                || Coach.KindFor(match.matchKind, match.game) == "solo") return false;
            if (owner.matchIds.ContainsKey("sim-" + match.id)) return true;
            if (match.game.turns < Coach.MinTurns && !match.game.continuation) return false;
            var started = Coach.Utc(match.game.startedAt);
            return started is DateTime utc && WithinEvent(owner.Plan, Milliseconds(utc),
                Coach.Day(match.game.day) ?? Coach.DayOf(utc.ToLocalTime()), Math.Max(owner.trackingSince, linkSince));
        }

        internal static string EndLabel(MatchFile match)
        {
            var owner = Current;
            var build = RegionalRules.ActiveBuild(owner?.Plan);
            if (build == null || !owner.matchIds.TryGetValue("sim-" + match.id, out var id)) return "Event Coach";
            var game = owner.Visible("game/" + id);
            if (game == null || (string)game["buildId"] != (string)build["id"] || (bool?)game["excluded"] == true) return "Event Coach";
            var target = Targets(build).FirstOrDefault(row => RegionalRules.SameLeader((string)row["leader"], (string)game["oppLeader"]));
            if (target == null) return "Event Coach";
            string opponent = CoachUi.LeaderName((string)target["leader"], (string)target["name"]);
            return $"{opponent} · {Count(build, target)}/{(int?)target["quota"] ?? 0}";
        }

        internal static IEnumerable<JObject> Targets(JObject build) =>
            (build?["targets"] as JArray)?.OfType<JObject>() ?? Enumerable.Empty<JObject>();

        internal static int Count(JObject build, JObject target) => Current?.Games().Count(game =>
            (string)game["buildId"] == (string)build["id"] && (bool?)game["excluded"] != true
            && RegionalRules.SameLeader((string)game["myLeader"], (string)build["leader"])
            && RegionalRules.SameLeader((string)game["oppLeader"], (string)target["leader"])) ?? 0;

        internal static List<JObject> BuildGames(JObject build) => build == null ? new List<JObject>()
            : Current?.Games().Where(game =>
                (string)game["buildId"] == (string)build["id"] && (bool?)game["excluded"] != true
                && RegionalRules.SameLeader((string)game["myLeader"], (string)build["leader"])).ToList()
            ?? new List<JObject>();

        internal static (int count, int wins, int losses) TargetStats(JObject build, JObject target)
        {
            int count = 0, wins = 0, losses = 0;
            foreach (var game in BuildGames(build))
            {
                if (!RegionalRules.SameLeader((string)game["oppLeader"], (string)target["leader"])) continue;
                count++;
                string res = (string)game["result"];
                if (res == "w") wins++;
                else if (res == "l") losses++;
            }
            return (count, wins, losses);
        }

        internal static IEnumerable<string> TodayMoods => Current?.Games()
            .Where(game => Coach.FromMs((long?)game["playedAt"] ?? 0) is DateTime at && Coach.DayOf(at.ToLocalTime()) == Today)
            .OrderBy(game => (long?)game["playedAt"] ?? 0).Select(game => (string)game["mood"]) ?? Enumerable.Empty<string>();

        internal static JObject Sleep(DateTime night) => Current?.Visible("sleep/" + Coach.Key(night));

        internal static bool ReadyForEdit => !Playing && Current != null;

        internal static string MatchupId(string buildId, string leader) =>
            string.IsNullOrEmpty(buildId) ? "" : buildId + "-" + RegionalRules.Leader(leader);

        internal static JObject Curve(string buildId, string leader)
        {
            string id = MatchupId(buildId, leader);
            return string.IsNullOrEmpty(id) ? null : Current?.Visible("curve/" + id);
        }

        internal static (string ref1, string goal1, string ref2, string goal2) Benchmarks(string buildId, string leader)
        {
            var sides = Curve(buildId, leader)?["sides"] as JObject;
            string Read(string side, string field) => ((string)sides?[side]?[field] ?? "").Trim();
            return (Read("1", "reference"), Read("1", "goal"), Read("2", "reference"), Read("2", "goal"));
        }

        internal static bool SavePlan(JObject plan)
        {
            var owner = Current;
            if (Playing || owner == null || plan == null) return false;
            var prev = owner.Plan;
            var clone = (JObject)plan.DeepClone();
            if (owner.trackingSince == 0 || !RegionalRules.SameEvent(prev, clone))
                owner.trackingSince = Milliseconds(DateTime.UtcNow);
            owner.pending["plan/active"] = new RegionalWrite { kind = "plan", id = "active", seed = clone, changes = clone };
            retryAt.Remove("plan/active");
            nextWrite = 0;
            seen = -1;
            Changed();
            Save(Time.realtimeSinceStartup);
            return true;
        }

        internal static bool SetActiveBuild(string buildId)
        {
            var plan = Plan;
            if (plan == null || string.IsNullOrEmpty(buildId)) return false;
            if (!RegionalRules.Builds(plan).Any(b => (string)b["id"] == buildId)) return false;
            if ((string)plan["activeBuild"] == buildId) return true;
            var copy = (JObject)plan.DeepClone();
            copy["activeBuild"] = buildId;
            return SavePlan(copy);
        }

        internal static bool SaveBenchmarks(string buildId, string leader, string ref1, string goal1, string ref2, string goal2)
        {
            var owner = Current;
            string normLeader = RegionalRules.Leader(leader);
            if (Playing || owner == null || string.IsNullOrEmpty(buildId) || string.IsNullOrEmpty(normLeader)) return false;
            var cur = Benchmarks(buildId, normLeader);
            string id = buildId + "-" + normLeader;
            string key = "curve/" + id;
            bool empty = string.IsNullOrEmpty(ref1) && string.IsNullOrEmpty(goal1) && string.IsNullOrEmpty(ref2) && string.IsNullOrEmpty(goal2);
            if (cur.ref1 == ref1 && cur.goal1 == goal1 && cur.ref2 == ref2 && cur.goal2 == goal2)
                return true;
            if (empty && owner.Get(key) == null && !owner.pending.ContainsKey(key))
                return true;
            var seed = new JObject
            {
                ["buildId"] = buildId,
                ["leader"] = normLeader,
                ["sides"] = new JObject(),
                ["extras"] = new JArray(),
                ["doubts"] = new JArray(),
                ["minutes"] = 25,
            };
            var changes = new JObject
            {
                ["sides"] = new JObject
                {
                    ["1"] = new JObject { ["reference"] = ref1 ?? "", ["goal"] = goal1 ?? "" },
                    ["2"] = new JObject { ["reference"] = ref2 ?? "", ["goal"] = goal2 ?? "" },
                },
            };
            owner.pending[key] = new RegionalWrite { kind = "curve", id = id, seed = seed, changes = changes };
            retryAt.Remove(key);
            nextWrite = 0;
            Changed();
            Save(Time.realtimeSinceStartup);
            return true;
        }

        internal static bool CheckSleep(DateTime night, bool onTime, string bedtime)
        {
            var owner = Current;
            if (Playing || owner == null || night > Today || !(RegionalRules.EventDay(owner.Plan) is DateTime eventDay)
                || !RegionalRules.IsNight(night, eventDay)) return false;
            string id = Coach.Key(night);
            var value = new JObject { ["onTime"] = onTime, ["bedtime"] = bedtime };
            owner.pending["sleep/" + id] = new RegionalWrite { kind = "sleep", id = id, seed = value, changes = value };
            Changed();
            Save(Time.realtimeSinceStartup);
            return true;
        }
    }
}
