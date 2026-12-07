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
        static int regionalPage, regionalDrawn = -1, privateRegionalDrawn = -1, quoteIndex = -1;
        static readonly string[] MentalQuotes =
        {
            "Just breathe and play One Piece.",
            "Focus on the quality of the decision, not the result.",
            "Variance is temporary; your process is permanent.",
            "Notice tilt early: breathe, reset, play your A-game.",
            "Stay in this turn. The last trigger is already gone.",
            "Play the board in front of you, not the score.",
            "Every tough match is data for your next regional.",
        };

        internal static void AdvanceMentalQuote()
        {
            quoteIndex = (quoteIndex + 1) % MentalQuotes.Length;
            privateDrawn = -1;
            privateRegionalDrawn = -1;
        }

        static string CurrentMentalQuote => MentalQuotes[quoteIndex < 0 ? 0 : quoteIndex];

        static void DrawPrivateQuote(RectTransform p, float y)
        {
            CoachLook.Box(p, 24, y, 380, 1, CoachLook.CardLine);
            var quote = CoachLook.Write(p, 24, y + 7, 380, 26, CurrentMentalQuote, 14, CoachLook.Beige, false, TextAlignmentOptions.Center);
            quote.fontStyle = FontStyles.Italic;
            quote.enableAutoSizing = true;
            quote.fontSizeMin = 11;
            quote.fontSizeMax = 14;
        }
        static DateTime? sleepNight;
        static string bedtimeDraft, sleepError;
        static TMP_InputField bedtimeField;

        static string DefaultCoachTab => CoachRegional.Plan != null || (Account.Linked && State == null)
            ? "regional" : State != null ? "today" : "setup";

        static void ResetRegional()
        {
            regionalPage = 0;
            sleepNight = null;
            bedtimeDraft = sleepError = null;
        }

        static void BuildRegional(RectTransform p)
        {
            CoachLook.Box(p, 140, 76, 1640, 706, CoachLook.Panel, 0, true);
            CoachLook.Frame(p, 140, 76, 1640, 706, CoachLook.PanelLine, 2);
            var plan = CoachRegional.Plan;
            string title = plan == null ? "Regional Coach" : Safe((string)plan["name"]);
            string date = RegionalRules.EventDay(plan) is DateTime eventDay ? DayYear(eventDay) : "";
            CoachLook.Write(p, 184, 100, 1030, 46, title, 34, Color.white, true).overflowMode = TextOverflowModes.Ellipsis;
            CoachLook.Write(p, 1240, 108, 496, 34, date, 21, CoachLook.Soft, false, TextAlignmentOptions.Right);
            CoachLook.Box(p, 184, 162, 1552, 1, CoachLook.CardLine);

            if (plan == null)
            {
                string message = !Account.Linked ? "Link your Replay viewer account in OPTCG Trainer."
                    : CoachRegional.Status ?? "Create your regional plan in Replay viewer to see it here.";
                CoachLook.Write(p, 208, 228, 1496, 48, message, 26, CoachLook.Soft, false, TextAlignmentOptions.Center);
                return;
            }

            Card(p, 184, 180, 820, 504);
            Card(p, 1024, 180, 712, 504);
            var build = RegionalRules.ActiveBuild(plan);
            BuildRegionalTargets(p, build);
            BuildRegionalSleep(p, plan);
            CoachFeelings.DrawMoods(p, 208, 704, 900, CoachRegional.TodayMoods);
            string status = CoachRegional.Pending > 0
                ? (CoachRegional.Status ?? Coach.N(CoachRegional.Pending, "change") + " waiting to sync.")
                : CoachRegional.Status;
            if (status != null) CoachLook.Write(p, 1170, 708, 542, 24, status, 16, CoachLook.Label, false, TextAlignmentOptions.Right);
        }

        static void BuildRegionalTargets(RectTransform p, JObject build)
        {
            CoachLook.Caps(p, 208, 204, 500, "Active build");
            string name = (string)build?["name"], leader = (string)build?["leader"];
            string title = build == null ? "Choose an active build in Replay viewer." : Safe(name ?? leader);
            CoachLook.Write(p, 208, 230, 772, 36, title, 27, Color.white, true).overflowMode = TextOverflowModes.Ellipsis;
            if (build == null) return;
            var targets = CoachRegional.Targets(build).Select(target => new
            {
                Name = TargetName(target), Quota = Math.Max(0, (int?)target["quota"] ?? 0), Count = CoachRegional.Count(build, target)
            }).ToList();
            if (targets.Count == 0)
            {
                CoachLook.Write(p, 208, 304, 772, 30, "Add matchup targets in Replay viewer.", 20, CoachLook.Soft);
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
                CoachLook.Write(p, 208, y, 435, 28, target.Name, 20, Color.white).overflowMode = TextOverflowModes.Ellipsis;
                CoachLook.Box(p, 664, y + 9, 176, 8, CoachLook.Plan, 3);
                if (target.Count > 0 && target.Quota > 0)
                    CoachLook.Box(p, 664, y + 9, 176 * Mathf.Clamp01((float)target.Count / target.Quota), 8, color, 3);
                CoachLook.Write(p, 854, y, 126, 28, $"{target.Count} / {target.Quota}", 19, color, true, TextAlignmentOptions.Right);
            }
            if (regionalPage > 0)
                Pill(p, 208, 638, 124, 28, "‹ Previous", CoachLook.Plan, Color.white, () => regionalPage--);
            if (first + perPage < targets.Count)
                Pill(p, 856, 638, 124, 28, "Next ›", CoachLook.Plan, Color.white, () => regionalPage++);
        }

        static string TargetName(JObject row) =>
            Safe((string)row["name"] ?? LeaderName((string)row["leader"]));

        static void BuildRegionalSleep(RectTransform p, JObject plan)
        {
            CoachLook.Caps(p, 1048, 204, 640, "Sleep before the regional");
            string goal = (string)plan["bedtime"];
            CoachLook.Write(p, 1048, 232, 664, 36, string.IsNullOrEmpty(goal) ? "Set a bedtime in Replay viewer." : "Target bedtime  " + Safe(goal),
                24, Color.white, true);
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
                CoachLook.Box(p, x, 296, 88, 85, SleepColor(sleep), 5);
                if (date == selected && enabled) CoachLook.Frame(p, x, 296, 88, 85, CoachLook.ReadyLine, 2);
                CoachLook.Write(p, x, 305, 88, 22, date.ToString("ddd", CultureInfo.InvariantCulture), 15,
                    enabled ? Color.white : CoachLook.Dim, true, TextAlignmentOptions.Center);
                CoachLook.Write(p, x, 329, 88, 22, date.ToString("d MMM", CultureInfo.InvariantCulture), 14,
                    CoachLook.Soft, false, TextAlignmentOptions.Center);
                CoachLook.Write(p, x, 352, 88, 19, SleepLabel(sleep), 13, CoachLook.Soft, false, TextAlignmentOptions.Center);
                if (enabled)
                    CoachLook.Hot(p, x, 296, 88, 85, () => { sleepNight = date; bedtimeDraft = sleepError = null; redraw = true; });
            }
            CoachLook.Write(p, 1048, 402, 664, 26, $"{onTime} / 7 nights on time", 19, CoachLook.Soft);
            if (!RegionalRules.IsNight(selected, eventDay) || selected > today)
            {
                CoachLook.Write(p, 1048, 462, 664, 30, $"Check-ins open {Day(eventDay.AddDays(-7))}.", 20, CoachLook.Label);
                return;
            }

            CoachLook.Caps(p, 1048, 464, 664, $"Check in · {Day(selected)}");
            Pill(p, 1048, 494, 150, 40, "On time", CoachLook.Plan, Color.white, () => SaveNight(selected, true, ""), 18);
            Pill(p, 1206, 494, 150, 40, "Late", CoachLook.Plan, Color.white, () => SaveNight(selected, false, ""), 18);
            string recorded = (string)CoachRegional.Sleep(selected)?["bedtime"] ?? "";
            if (host.go_PlayerName != null && host.go_PlayerName.GetComponent<TMP_InputField>() != null)
            {
                CoachLook.Write(p, 1048, 565, 168, 40, "Actual bedtime", 18, CoachLook.Soft, false, TextAlignmentOptions.MidlineLeft);
                BuildBedtimeField(p, bedtimeDraft ?? recorded);
                Pill(p, 1358, 565, 166, 40, "Save time", CoachLook.Plan, Color.white, () =>
                {
                    if (!RegionalRules.TryBedtime(bedtimeField.text, out var actual)) { sleepError = "Use HH:mm (24-hour time)."; return; }
                    var when = bedtimeField.text;
                    if (!RegionalRules.TryBedtime(goal, out var target)) { sleepError = "Set a target bedtime in Replay viewer first."; return; }
                    SaveNight(selected, actual <= target, when);
                }, 18);
            }
            if (sleepError != null) CoachLook.Write(p, 1048, 626, 664, 24, sleepError, 16, CoachLook.Warn);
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
            Field(p, 1218, 565, 132, 40, "", false, null);
            var copy = Look.SafeCopy(host.go_PlayerName, p);
            copy.name = "RegionalBedtime";
            CoachLook.Put((RectTransform)copy.transform, 1220, 565, 128, 40);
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
            if (input.textComponent != null) input.textComponent.color = Ink;
            if (input.placeholder is TMP_Text placeholder) placeholder.text = "HH:mm";
            copy.SetActive(true);
            bedtimeField = input;
        }

        static void DrawPrivateRegional(RectTransform p, JObject plan)
        {
            CoachLook.Box(p, 0, 0, 428, 286, CoachLook.Panel, 6, true);
            CoachLook.Frame(p, 0, 0, 428, 286, CoachLook.PanelLine, 2);
            CoachLook.Hot(p, 0, 0, 428, 286, () => Open("regional"));
            var build = RegionalRules.ActiveBuild(plan);
            CoachLook.Caps(p, 24, 14, 380, Safe((string)plan["name"]), 13);
            CoachLook.Write(p, 24, 34, 380, 30, build == null ? "No active build" : Safe((string)build["name"]),
                20, Color.white, true).overflowMode = TextOverflowModes.Ellipsis;
            var targets = CoachRegional.Targets(build).Take(5).ToList();
            if (targets.Count == 0) CoachLook.Write(p, 24, 78, 380, 28, "No matchup targets yet.", 16, CoachLook.Label);
            for (int i = 0; i < Math.Min(4, targets.Count); i++)
            {
                var target = targets[i];
                float y = 66 + i * 24;
                int count = CoachRegional.Count(build, target), quota = (int?)target["quota"] ?? 0;
                var qColor = quota > 0 && count >= quota ? CoachLook.Gold : Color.white;
                CoachLook.Write(p, 24, y, 296, 28, TargetName(target), 16, CoachLook.Soft).overflowMode = TextOverflowModes.Ellipsis;
                CoachLook.Write(p, 316, y, 88, 28, $"{count} / {quota}",
                    16, qColor, true, TextAlignmentOptions.Right);
            }
            if (targets.Count > 4)
                CoachLook.Write(p, 24, 162, 380, 22, "All targets in Regional Coach ›", 13, CoachLook.Label);
            if (RegionalRules.EventDay(plan) is DateTime eventDay)
            {
                CoachLook.Caps(p, 24, 189, 174, "Sleep · 7 nights", 13);
                for (int i = 0; i < 7; i++)
                {
                    var sleep = CoachRegional.Sleep(eventDay.AddDays(i - 7));
                    float x = 192 + i * 31;
                    CoachLook.Box(p, x, 184, 25, 22, SleepColor(sleep), 4);
                    if ((bool?)sleep?["onTime"] == true)
                        CoachLook.Picture(p, CoachLook.Check, x + 5, 187, 15, 16, Color.white);
                    else
                        CoachLook.Write(p, x, 184, 25, 22, sleep == null ? "–" : "×",
                            14, Color.white, true, TextAlignmentOptions.Center);
                }
            }
            CoachFeelings.DrawMoods(p, 24, 215, 380, CoachRegional.TodayMoods);
            DrawPrivateQuote(p, 250);
        }
    }
}
