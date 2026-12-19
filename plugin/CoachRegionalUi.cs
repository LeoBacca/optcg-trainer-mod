using System;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OPTCGTrainer
{
    static partial class CoachUi
    {
        static int regionalPage, regionalDrawn = -1;
        static DateTime? sleepNight;
        static string bedtimeDraft, sleepError;
        static TMP_InputField bedtimeField;

        static string DefaultCoachTab => CoachRegional.LivePlan != null || (Account.Linked && State == null)
            ? "regional" : State != null ? "today" : "setup";

        static void ResetRegional()
        {
            regionalPage = 0;
            sleepNight = null;
            bedtimeDraft = sleepError = null;
        }

        static void BuildRegional(RectTransform p)
        {
            var plan = CoachRegional.Plan;
            string title = plan == null ? "Regional Coach" : Safe((string)plan["name"]);
            string date = RegionalRules.EventDay(plan) is DateTime eventDay ? DayYear(eventDay) : "";
            BuildRegionalHeader(p, title, date);

            if (plan == null)
            {
                string message = !Account.Linked ? "Link your Replay viewer account in OPTCG Trainer."
                    : CoachRegional.Status ?? "No regional plan yet. Set it up here or in Replay viewer.";
                CoachLook.Write(p, 208, 228, 1496, 48, message, 26, CoachLook.Soft, false, TextAlignmentOptions.Center);
                if (Account.Linked)
                    CoachLook.Button(p, host.go_Settings, 760, 312, 400, 58, "SET UP REGIONAL", true,
                        () => { tab = "regional-setup"; ResetRegionalSetup(); redraw = true; }, 22);
                return;
            }

            Card(p, 184, 180, 820, 504);
            Card(p, 1024, 180, 712, 296);
            Card(p, 1024, 492, 712, 192);
            var build = RegionalRules.ActiveBuild(plan);
            BuildRegionalTargets(p, plan, build);
            BuildRegionalStats(p, build);
            BuildRegionalSleep(p, plan);
            string status = CoachRegional.Pending > 0
                ? (CoachRegional.Status ?? Coach.N(CoachRegional.Pending, "change") + " waiting to sync.")
                : CoachRegional.Status;
            if (status != null) CoachLook.Write(p, 1170, 708, 542, 24, status, 16, CoachLook.Label, false, TextAlignmentOptions.Right);
        }

        static void BuildRegionalTargets(RectTransform p, JObject plan, JObject build)
        {
            CoachLook.Caps(p, 208, 204, 460, "Active build");
            var allBuilds = RegionalRules.Builds(plan).ToList();
            int activeIdx = build != null ? allBuilds.FindIndex(b => (string)b["id"] == (string)build["id"]) : -1;
            string name = (string)build?["name"], leader = (string)build?["leader"];
            string title = build == null ? "Choose or create a build in Setup." : Safe(name ?? leader);
            float titleW = allBuilds.Count > 1 ? 610 : 772;
            CoachLook.Write(p, 208, 230, titleW, 36, title, 27, Color.white, true).overflowMode = TextOverflowModes.Ellipsis;
            if (allBuilds.Count > 1 && activeIdx >= 0)
            {
                Pill(p, 836, 232, 34, 28, "‹", CoachLook.Plan, Color.white, () =>
                {
                    var prev = allBuilds[(activeIdx - 1 + allBuilds.Count) % allBuilds.Count];
                    CoachRegional.SetActiveBuild((string)prev["id"]);
                    regionalPage = 0;
                }, 17);
                CoachLook.Write(p, 874, 234, 68, 26, $"{activeIdx + 1} / {allBuilds.Count}", 14, CoachLook.Soft, false, TextAlignmentOptions.Center);
                Pill(p, 946, 232, 34, 28, "›", CoachLook.Plan, Color.white, () =>
                {
                    var next = allBuilds[(activeIdx + 1) % allBuilds.Count];
                    CoachRegional.SetActiveBuild((string)next["id"]);
                    regionalPage = 0;
                }, 17);
            }
            if (build == null) return;
            string buildId = (string)build["id"] ?? "";
            var targets = CoachRegional.Targets(build).Select(target =>
            {
                var (count, wins, losses) = CoachRegional.TargetStats(build, target);
                var bm = CoachRegional.Benchmarks(buildId, (string)target["leader"]);
                return new
                {
                    Name = TargetName(target),
                    Quota = Math.Max(0, (int?)target["quota"] ?? 0),
                    Count = count,
                    Wins = wins,
                    Losses = losses,
                    Goal = TargetGoalAvg(bm.goal1, bm.goal2),
                };
            }).ToList();
            if (targets.Count == 0)
            {
                CoachLook.Write(p, 208, 304, 772, 30, "No matchup targets yet. Add them in Setup ›", 20, CoachLook.Soft);
                return;
            }
            if (targets.Any(row => row.Quota > 0) && targets.All(row => row.Count >= row.Quota))
                CoachLook.Caps(p, 700, 204, 280, "Event ready!", 16, TextAlignmentOptions.Right);
            CoachLook.Caps(p, 208, 278, 540, "Matchup targets");
            CoachLook.Write(p, 725, 278, 255, 24, "Sim + in-person games", 16, CoachLook.Label, false, TextAlignmentOptions.Right);
            const int perPage = 7;
            regionalPage = Mathf.Clamp(regionalPage, 0, (targets.Count - 1) / perPage);
            int first = regionalPage * perPage;
            for (int i = first; i < Math.Min(first + perPage, targets.Count); i++)
            {
                var target = targets[i];
                float y = 314 + (i - first) * 44;
                var color = target.Quota > 0 && target.Count >= target.Quota ? CoachLook.Gold : CoachLook.Soft;
                CoachLook.Write(p, 208, y, 252, 28, target.Name, 20, Color.white).overflowMode = TextOverflowModes.Ellipsis;
                int decided = target.Wins + target.Losses;
                string wr;
                if (decided > 0)
                {
                    int pct = Mathf.RoundToInt(100f * target.Wins / decided);
                    string pctHex = target.Goal is int g ? (pct >= g ? "#52d198" : "#f5a066") : "#c9d1e3";
                    string goalTag = target.Goal is int g2 ? $" <color=#8e99b5>(G {g2}%)</color>" : "";
                    wr = $"{target.Wins}W-{target.Losses}L · <color={pctHex}><b>{pct}%</b></color>{goalTag}";
                }
                else wr = target.Goal is int g ? $"Goal {g}%" : "—";
                CoachLook.Write(p, 464, y + 2, 208, 24, wr, 15, CoachLook.Label, false, TextAlignmentOptions.Right, true);
                CoachLook.Box(p, 682, y + 9, 158, 8, CoachLook.Plan, 3);
                if (target.Count > 0 && target.Quota > 0)
                    CoachLook.Box(p, 682, y + 9, 158 * Mathf.Clamp01((float)target.Count / target.Quota), 8, color, 3);
                CoachLook.Write(p, 854, y, 126, 28, $"{target.Count} / {target.Quota}", 19, color, true, TextAlignmentOptions.Right);
            }
            if (regionalPage > 0)
                Pill(p, 208, 638, 124, 28, "‹ Previous", CoachLook.Plan, Color.white, () => regionalPage--);
            if (first + perPage < targets.Count)
                Pill(p, 856, 638, 124, 28, "Next ›", CoachLook.Plan, Color.white, () => regionalPage++);
        }

        static int? TargetGoalAvg(string g1, string g2)
        {
            bool has1 = int.TryParse(g1, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v1);
            bool has2 = int.TryParse(g2, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v2);
            if (has1 && has2) return Mathf.RoundToInt((v1 + v2) / 2f);
            if (has1) return v1;
            if (has2) return v2;
            return null;
        }

        static readonly string[] MoodOrder = { "angry", "frustrated", "tense", "calm", "ease" };
        static readonly string[] MoodNames = { "Angry", "Frustrated", "Tense", "Calm", "At ease" };
        static readonly string[] SkillOrder = { "weak", "decent", "good", "strong", "excellent" };
        static readonly string[] SkillNames = { "Weak", "Decent", "Good", "Strong", "Excellent" };
        static readonly Color[] SkillBarColors =
        {
            new Color(0.55f, 0.60f, 0.72f),
            new Color(0.36f, 0.64f, 0.96f),
            new Color(0.24f, 0.79f, 0.56f),
            new Color(0.96f, 0.76f, 0.26f),
            new Color(0.73f, 0.52f, 0.98f),
        };

        static void BuildRegionalStats(RectTransform p, JObject build)
        {
            CoachLook.Caps(p, 1048, 200, 664, "Stats · Mental & Opponents");
            var games = CoachRegional.BuildGames(build);
            int wins = 0, losses = 0, f1w = 0, f1l = 0, f2w = 0, f2l = 0;
            int moodSum = 0, moodN = 0, skillSum = 0, skillN = 0;
            int[] skillBins = new int[5];
            foreach (var g in games)
            {
                string res = (string)g["result"];
                int ord = (int?)g["first"] ?? 0;
                if (res == "w") { wins++; if (ord == 1) f1w++; else if (ord == 2) f2w++; }
                else if (res == "l") { losses++; if (ord == 1) f1l++; else if (ord == 2) f2l++; }
                int mi = Array.IndexOf(MoodOrder, (string)g["mood"]);
                if (mi >= 0) { moodSum += mi + 1; moodN++; }
                int si = Array.IndexOf(SkillOrder, (string)g["oppSkill"]);
                if (si >= 0) { skillSum += si + 1; skillN++; skillBins[si]++; }
            }
            int decided = wins + losses;
            string wrText = decided > 0 ? $"{Mathf.RoundToInt(100f * wins / decided)}% WR" : "No W/L yet";
            CoachLook.Write(p, 1048, 226, 360, 34, $"{games.Count} games  ·  {wins}W–{losses}L", 23, Color.white, true);
            CoachLook.Write(p, 1430, 228, 282, 32, wrText, 22, decided > 0 && wins >= losses ? CoachLook.Gold : CoachLook.Soft, true, TextAlignmentOptions.Right);

            string sideLine = $"1st: {f1w}W–{f1l}L" + (f1w + f1l > 0 ? $" ({Mathf.RoundToInt(100f * f1w / (f1w + f1l))}%)" : "")
                + $"    ·    2nd: {f2w}W–{f2l}L" + (f2w + f2l > 0 ? $" ({Mathf.RoundToInt(100f * f2w / (f2w + f2l))}%)" : "");
            CoachLook.Write(p, 1048, 264, 664, 24, sideLine, 16, CoachLook.Soft);
            CoachLook.Box(p, 1048, 294, 664, 1, CoachLook.CardLine);

            // Average feeling + Average opponent level side-by-side
            CoachLook.Box(p, 1048, 306, 322, 84, CoachLook.Plan, 6);
            CoachLook.Caps(p, 1064, 316, 290, "Avg feeling", 13);
            if (moodN > 0)
            {
                float avgM = (float)moodSum / moodN;
                int idx = Mathf.Clamp(Mathf.RoundToInt(avgM) - 1, 0, 4);
                CoachLook.Write(p, 1064, 340, 200, 30, MoodNames[idx], 22, Color.white, true);
                CoachLook.Write(p, 1264, 344, 90, 26, string.Format(CultureInfo.InvariantCulture, "{0:0.0} / 5", avgM), 17, CoachLook.Gold, true, TextAlignmentOptions.Right);
            }
            else CoachLook.Write(p, 1064, 342, 290, 28, "No check-ins yet", 17, CoachLook.Label);

            CoachLook.Box(p, 1390, 306, 322, 84, CoachLook.Plan, 6);
            CoachLook.Caps(p, 1406, 316, 290, "Avg opponent level", 13);
            if (skillN > 0)
            {
                float avgS = (float)skillSum / skillN;
                int idx = Mathf.Clamp(Mathf.RoundToInt(avgS) - 1, 0, 4);
                CoachLook.Write(p, 1406, 340, 200, 30, SkillNames[idx], 22, SkillBarColors[idx], true);
                CoachLook.Write(p, 1606, 344, 90, 26, string.Format(CultureInfo.InvariantCulture, "{0:0.0} / 5", avgS), 17, CoachLook.Gold, true, TextAlignmentOptions.Right);
                // Compact color distribution bar along bottom of card
                float bx = 1406, totalW = 290;
                for (int i = 0; i < 5; i++)
                {
                    if (skillBins[i] == 0) continue;
                    float seg = totalW * skillBins[i] / skillN;
                    CoachLook.Box(p, bx, 376, Math.Max(4, seg - 2), 6, SkillBarColors[i], 2);
                    bx += seg;
                }
            }
            else CoachLook.Write(p, 1406, 342, 290, 28, "Rate opps post-game", 17, CoachLook.Label);

            // Today's mood sequence inside Stats card
            CoachFeelings.DrawMoods(p, 1048, 412, 664, CoachRegional.TodayMoods);
        }

        static string TargetName(JObject row) =>
            Safe((string)row["name"] ?? LeaderName((string)row["leader"]));

        static void BuildRegionalSleep(RectTransform p, JObject plan)
        {
            string goal = (string)plan["bedtime"];
            CoachLook.Caps(p, 1048, 506, 390, string.IsNullOrEmpty(goal) ? "Sleep · 7 nights" : "Sleep · Target " + Safe(goal), 14);
            if (!(RegionalRules.EventDay(plan) is DateTime eventDay)) return;
            var today = CoachRegional.Today;
            DateTime latest = today < eventDay ? today : eventDay.AddDays(-1);
            if (sleepNight == null || !RegionalRules.IsNight(sleepNight.Value, eventDay))
            {
                sleepNight = latest;
                bedtimeDraft = sleepError = null;
            }
            var selected = sleepNight.Value;
            int onTime = 0;
            for (int i = 0; i < 7; i++)
            {
                DateTime date = eventDay.AddDays(i - 7);
                float x = 1048 + i * 95;
                var sleep = CoachRegional.Sleep(date);
                if ((bool?)sleep?["onTime"] == true) onTime++;
                bool enabled = date <= today;
                CoachLook.Box(p, x, 534, 88, 62, SleepColor(sleep), 5);
                if (date == selected && enabled) CoachLook.Frame(p, x, 534, 88, 62, CoachLook.ReadyLine, 2);
                CoachLook.Write(p, x, 540, 88, 20, date.ToString("ddd d", CultureInfo.InvariantCulture), 14,
                    enabled ? Color.white : CoachLook.Dim, true, TextAlignmentOptions.Center);
                CoachLook.Write(p, x, 566, 88, 20, SleepLabel(sleep), 13, Color.white, false, TextAlignmentOptions.Center);
                if (enabled)
                    CoachLook.Hot(p, x, 534, 88, 62, () => { sleepNight = date; bedtimeDraft = sleepError = null; redraw = true; });
            }
            CoachLook.Write(p, 1448, 504, 264, 22, $"{onTime} / 7 nights on time", 15, CoachLook.Soft, false, TextAlignmentOptions.Right);
            if (!RegionalRules.IsNight(selected, eventDay) || selected > today)
            {
                CoachLook.Write(p, 1048, 616, 664, 24, $"Check-ins open {Day(eventDay.AddDays(-7))}.", 16, CoachLook.Label);
                return;
            }

            CoachLook.Write(p, 1048, 618, 130, 34, Day(selected), 16, CoachLook.Soft, true, TextAlignmentOptions.MidlineLeft);
            Pill(p, 1180, 616, 104, 34, "On time", SleepOnTime, Color.white, () => SaveNight(selected, true, ""), 15);
            Pill(p, 1290, 616, 84, 34, "Late", SleepLate, Color.white, () => SaveNight(selected, false, ""), 15);
            string recorded = (string)CoachRegional.Sleep(selected)?["bedtime"] ?? "";
            if (host.go_PlayerName != null && host.go_PlayerName.GetComponent<TMP_InputField>() != null)
            {
                BuildBedtimeField(p, bedtimeDraft ?? recorded);
                Pill(p, 1602, 616, 110, 34, "Save time", CoachLook.Plan, Color.white, () =>
                {
                    if (!RegionalRules.TryBedtime(bedtimeField.text, out var actual)) { sleepError = "Use HH:mm (24-hour time)."; return; }
                    var when = bedtimeField.text;
                    if (!RegionalRules.TryBedtime(goal, out var target)) { sleepError = "Set a target bedtime on the site first."; return; }
                    SaveNight(selected, actual <= target, when);
                }, 15);
            }
            if (sleepError != null) CoachLook.Write(p, 1048, 656, 664, 20, sleepError, 14, CoachLook.Warn);
        }

        static string SleepLabel(JObject sleep)
        {
            if (sleep == null) return "—";
            var time = (string)sleep["bedtime"];
            return !string.IsNullOrEmpty(time) ? Safe(time) : (bool?)sleep["onTime"] == true ? "On time" : "Late";
        }

        static readonly Color SleepOnTime = new Color(0.18f, 0.65f, 0.45f), SleepLate = new Color(0.76f, 0.28f, 0.31f);

        static Color SleepColor(JObject sleep) => sleep == null ? CoachLook.CardLine
            : (bool?)sleep["onTime"] == true ? SleepOnTime : SleepLate;

        static void SaveNight(DateTime date, bool onTime, string time)
        {
            sleepError = CoachRegional.CheckSleep(date, onTime, time) ? null : "This night is unavailable.";
            bedtimeDraft = null;
        }

        static void BuildBedtimeField(RectTransform p, string value)
        {
            Field(p, 1488, 616, 108, 34, "", false, null);
            var copy = Look.SafeCopy(host.go_PlayerName, p);
            copy.name = "RegionalBedtime";
            CoachLook.Put((RectTransform)copy.transform, 1490, 616, 104, 34);
            var input = copy.GetComponent<TMP_InputField>();
            input.onSubmit = new TMP_InputField.SubmitEvent();
            input.onEndEdit = new TMP_InputField.SubmitEvent();
            input.onValueChanged = new TMP_InputField.OnChangeEvent();
            input.onSelect = new TMP_InputField.SelectionEvent();
            input.onDeselect = new TMP_InputField.SelectionEvent();
            input.lineType = TMP_InputField.LineType.SingleLine;
            input.characterLimit = 5;
            input.SetTextWithoutNotify(value);
            input.onValueChanged.AddListener(text => bedtimeDraft = text);
            if (copy.GetComponent<Image>() is Image bg) bg.color = Color.clear;
            input.pointSize = 18;
            if (input.textComponent != null) { input.textComponent.color = Ink; input.textComponent.alignment = TextAlignmentOptions.Center; }
            if (input.placeholder is TMP_Text placeholder) placeholder.text = "HH:mm";
            copy.SetActive(true);
            bedtimeField = input;
        }
    }
}
