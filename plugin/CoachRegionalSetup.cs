using System;
using System.Collections.Generic;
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
        sealed class RegionalTargetDraft
        {
            public string leader = "", name = "";
            public int quota = 10;
            public string ref1 = "", goal1 = "", ref2 = "", goal2 = "";
        }

        sealed class RegionalBuildDraft
        {
            public string id = "", name = "", leader = "";
            public List<RegionalTargetDraft> targets = new List<RegionalTargetDraft>();
        }

        sealed class RegionalPlanDraft
        {
            public string name = "", eventDate = "", bedtime = "23:30", activeBuild = "";
            public List<RegionalBuildDraft> builds = new List<RegionalBuildDraft>();
        }

        static RegionalPlanDraft regDraft;
        static int regBuildIdx, regTargetIdx, regTargetPage, regBuildPage, regAddLeaderIdx;
        static string regAddLeaderCode = "", regError;
        static List<string> regMyLeaders, regOppLeaders;
        static readonly List<TMP_InputField> regInputs = new List<TMP_InputField>();

        static bool RegionalSetupTyping() => regInputs.Any(f => f != null && f.isFocused);

        static void DeactivateRegionalSetupInputs()
        {
            foreach (var f in regInputs) if (f != null) f.DeactivateInputField();
        }

        static List<string> RegionalLeaders(bool preferOwned)
        {
            var list = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void Add(string raw)
            {
                string id = RegionalRules.Leader(raw);
                if (!string.IsNullOrEmpty(id) && seen.Add(id)) list.Add(id);
            }
            var games = CoachStore.Games();
            if (preferOwned)
            {
                foreach (var id in Leaders(games)) Add(id);
                foreach (var id in OpponentLeaders()) Add(id);
            }
            else
            {
                foreach (var id in OpponentLeaders()) Add(id);
                foreach (var id in Leaders(games)) Add(id);
            }
            if (regDraft != null)
            {
                foreach (var b in regDraft.builds)
                {
                    Add(b.leader);
                    foreach (var t in b.targets) Add(t.leader);
                }
            }
            return list;
        }

        static void ResetRegionalSetup()
        {
            regError = null;
            regAddLeaderCode = "";
            regAddLeaderIdx = 0;
            regTargetIdx = 0;
            regTargetPage = 0;
            regBuildPage = 0;
            var plan = CoachRegional.Plan;
            if (plan != null)
            {
                regDraft = new RegionalPlanDraft
                {
                    name = (string)plan["name"] ?? "",
                    eventDate = (string)plan["eventDate"] ?? Coach.Key(CoachRegional.Today.AddDays(14)),
                    bedtime = (string)plan["bedtime"] ?? "23:30",
                    activeBuild = (string)plan["activeBuild"] ?? "",
                };
                foreach (var b in RegionalRules.Builds(plan))
                {
                    var bd = new RegionalBuildDraft
                    {
                        id = (string)b["id"] ?? RegionalRules.NewBuildId(),
                        name = (string)b["name"] ?? "",
                        leader = RegionalRules.Leader((string)b["leader"]),
                    };
                    foreach (var t in CoachRegional.Targets(b))
                    {
                        string opp = RegionalRules.Leader((string)t["leader"]);
                        var bm = CoachRegional.Benchmarks(bd.id, opp);
                        bd.targets.Add(new RegionalTargetDraft
                        {
                            leader = opp,
                            name = (string)t["name"] ?? LeaderName(opp),
                            quota = Math.Max(0, (int?)t["quota"] ?? 0),
                            ref1 = bm.ref1,
                            goal1 = bm.goal1,
                            ref2 = bm.ref2,
                            goal2 = bm.goal2,
                        });
                    }
                    regDraft.builds.Add(bd);
                }
                regBuildIdx = Math.Max(0, regDraft.builds.FindIndex(b => b.id == regDraft.activeBuild));
            }
            else
            {
                var owned = RegionalLeaders(true);
                string firstLeader = owned.FirstOrDefault() ?? "OP05-098";
                string bid = RegionalRules.NewBuildId();
                regDraft = new RegionalPlanDraft
                {
                    name = "",
                    eventDate = Coach.Key(CoachRegional.Today.AddDays(14)),
                    bedtime = "23:30",
                    activeBuild = bid,
                    builds = new List<RegionalBuildDraft>
                    {
                        new RegionalBuildDraft
                        {
                            id = bid,
                            name = LeaderName(firstLeader),
                            leader = firstLeader,
                        },
                    },
                };
                regBuildIdx = 0;
            }
            regMyLeaders = RegionalLeaders(true);
            regOppLeaders = RegionalLeaders(false);
        }

        static void BuildRegionalHeader(RectTransform p, string title, string rightInfo)
        {
            CoachLook.Box(p, 140, 76, 1640, 706, CoachLook.Panel, 0, true);
            CoachLook.Frame(p, 140, 76, 1640, 706, CoachLook.PanelLine, 2);
            CoachLook.Write(p, 184, 100, 880, 46, title, 34, Color.white, true, TextAlignmentOptions.TopLeft, true)
                .overflowMode = TextOverflowModes.Ellipsis;
            if (!string.IsNullOrEmpty(rightInfo))
                CoachLook.Write(p, 1070, 112, 276, 28, rightInfo, 18, CoachLook.Soft, false, TextAlignmentOptions.Right);
            CoachLook.Button(p, host.go_Settings, 1366, 98, 175, 52, "OVERVIEW", tab == "regional",
                () => { tab = "regional"; ResetRegional(); redraw = true; }, 18);
            CoachLook.Button(p, host.go_Settings, 1556, 98, 180, 52, "SETUP", tab == "regional-setup",
                () => { tab = "regional-setup"; ResetRegionalSetup(); redraw = true; }, 18);
            CoachLook.Box(p, 184, 162, 1552, 1, CoachLook.CardLine);
        }

        static void BuildRegionalSetup(RectTransform p)
        {
            if (regDraft == null) ResetRegionalSetup();
            BuildRegionalHeader(p, $"REGIONAL COACH <color={Look.GoldHex}>· SETUP</color>", "Syncs with site");

            if (!Account.Linked)
            {
                CoachLook.Write(p, 208, 250, 1496, 48, "Link your Replay viewer account in OPTCG Trainer to set up and sync your Regional.",
                    24, CoachLook.Soft, false, TextAlignmentOptions.Center);
                return;
            }

            if (regDraft.builds.Count > 0)
                regBuildIdx = Mathf.Clamp(regBuildIdx, 0, regDraft.builds.Count - 1);
            var curBuild = regDraft.builds.Count > 0 ? regDraft.builds[regBuildIdx] : null;

            BuildRegEventCard(p);
            BuildRegBuildsCard(p, curBuild);
            BuildRegTargetsCard(p, curBuild);
        }

        static void BuildRegEventCard(RectTransform p)
        {
            Card(p, 184, 178, 660, 188);
            CoachLook.Caps(p, 208, 194, 612, "1 · Event details", 14);

            CoachLook.Write(p, 208, 224, 136, 38, "Event name", 17, CoachLook.FormText, false, TextAlignmentOptions.MidlineLeft);
            RegInput(p, 348, 224, 472, 38, regDraft.name, "e.g. Regionals Milan", 120, TextAlignmentOptions.MidlineLeft,
                v => { regDraft.name = v; regError = null; });

            CoachLook.Write(p, 208, 274, 136, 38, "Event date", 17, CoachLook.FormText, false, TextAlignmentOptions.MidlineLeft);
            Pill(p, 348, 276, 46, 34, "−1d", CoachLook.Plan, Color.white, () => ShiftRegDate(-1), 14);
            RegInput(p, 400, 274, 156, 38, regDraft.eventDate, "YYYY-MM-DD", 10, TextAlignmentOptions.Center,
                v => { regDraft.eventDate = v.Trim(); regError = null; });
            Pill(p, 562, 276, 46, 34, "+1d", CoachLook.Plan, Color.white, () => ShiftRegDate(1), 14);
            Pill(p, 614, 276, 52, 34, "+7d", CoachLook.Plan, Color.white, () => ShiftRegDate(7), 14);
            if (Coach.Day(regDraft.eventDate) is DateTime ed)
                CoachLook.Write(p, 676, 278, 144, 30, Day(ed), 15, CoachLook.Soft, false, TextAlignmentOptions.MidlineRight);

            CoachLook.Write(p, 208, 320, 136, 36, "Bedtime", 17, CoachLook.FormText, false, TextAlignmentOptions.MidlineLeft);
            RegInput(p, 348, 320, 110, 36, regDraft.bedtime, "23:30", 5, TextAlignmentOptions.Center,
                v => { regDraft.bedtime = v.Trim(); regError = null; });
            CoachLook.Write(p, 472, 322, 348, 32, "24-hour target for 7-night sleep", 14, CoachLook.Label, false, TextAlignmentOptions.MidlineLeft);
        }

        static void ShiftRegDate(int days)
        {
            var d = Coach.Day(regDraft.eventDate) ?? CoachRegional.Today.AddDays(14);
            regDraft.eventDate = Coach.Key(d.AddDays(days));
            regError = null;
        }

        static void BuildRegBuildsCard(RectTransform p, RegionalBuildDraft curBuild)
        {
            Card(p, 184, 380, 660, 376);
            CoachLook.Caps(p, 208, 396, 260, $"2 · Builds ({regDraft.builds.Count})", 14);
            const int perPage = 6;
            int pages = Math.Max(1, (regDraft.builds.Count + perPage - 1) / perPage);
            regBuildPage = Mathf.Clamp(regBuildPage, 0, pages - 1);
            if (pages > 1)
            {
                if (regBuildPage > 0) Pill(p, 560, 392, 42, 30, "‹", CoachLook.Plan, Color.white, () => regBuildPage--, 16);
                CoachLook.Write(p, 604, 394, 40, 26, $"{regBuildPage + 1}/{pages}", 13, CoachLook.Soft, false, TextAlignmentOptions.Center);
                if (regBuildPage + 1 < pages) Pill(p, 646, 392, 42, 30, "›", CoachLook.Plan, Color.white, () => regBuildPage++, 16);
            }
            if (regDraft.builds.Count < 25)
                Pill(p, 694, 392, 126, 30, "+ New build", CoachLook.Gold, CoachLook.Dark, AddRegBuild, 14);

            int first = regBuildPage * perPage;
            for (int idx = first; idx < Math.Min(first + perPage, regDraft.builds.Count); idx++)
            {
                int slot = idx - first;
                int col = slot % 2, row = slot / 2;
                float bx = 208 + col * 314, by = 432 + row * 36;
                var b = regDraft.builds[idx];
                bool selected = idx == regBuildIdx;
                bool active = b.id == regDraft.activeBuild;
                CoachLook.Box(p, bx, by, 298, 30, selected ? CoachLook.ReadyLine : CoachLook.Plan, 4);
                if (active && !selected) CoachLook.Frame(p, bx, by, 298, 30, CoachLook.Gold, 1.5f);
                string label = Safe(string.IsNullOrWhiteSpace(b.name) ? (string.IsNullOrEmpty(b.leader) ? "Untitled build" : LeaderName(b.leader)) : b.name);
                if (active) label += "  · active";
                CoachLook.Write(p, bx + 10, by, 278, 30, label, 15, selected ? Color.white : (active ? CoachLook.Gold : CoachLook.Soft),
                    selected || active, TextAlignmentOptions.MidlineLeft).overflowMode = TextOverflowModes.Ellipsis;
                int captured = idx;
                CoachLook.Hot(p, bx, by, 298, 30, () => { regBuildIdx = captured; regTargetIdx = 0; regTargetPage = 0; regError = null; redraw = true; });
            }

            CoachLook.Box(p, 208, 548, 612, 1, CoachLook.CardLine);
            if (curBuild == null)
            {
                CoachLook.Write(p, 208, 600, 612, 36, "Click «+ New build» to add a deck build.", 18, CoachLook.Soft, false, TextAlignmentOptions.Center);
                return;
            }

            CoachLook.Write(p, 208, 562, 136, 38, "Build name", 17, CoachLook.FormText, false, TextAlignmentOptions.MidlineLeft);
            RegInput(p, 348, 562, 472, 38, curBuild.name, "e.g. Enel Aggro", 120, TextAlignmentOptions.MidlineLeft,
                v => { curBuild.name = v; regError = null; });

            CoachLook.Write(p, 208, 612, 136, 38, "Leader", 17, CoachLook.FormText, false, TextAlignmentOptions.MidlineLeft);
            var myList = regMyLeaders ?? new List<string>();
            if (!string.IsNullOrEmpty(curBuild.leader) && !myList.Contains(curBuild.leader))
            {
                myList = new List<string>(myList);
                myList.Insert(0, curBuild.leader);
            }
            var myLabels = myList.Select(id => $"{LeaderName(id)} ({id})").ToList();
            if (myLabels.Count == 0) myLabels.Add("No leaders");
            int pickedLeader = Math.Max(0, myList.IndexOf(curBuild.leader));
            Dropdown(p, 348, 614, 330, myLabels, pickedLeader, i =>
            {
                if (i >= 0 && i < myList.Count)
                {
                    bool autoName = string.IsNullOrWhiteSpace(curBuild.name) || curBuild.name == LeaderName(curBuild.leader);
                    curBuild.leader = myList[i];
                    if (autoName) curBuild.name = LeaderName(curBuild.leader);
                    regError = null;
                }
            }, 15);
            RegInput(p, 688, 612, 132, 38, curBuild.leader, "OP05-098", 12, TextAlignmentOptions.Center,
                v => { curBuild.leader = v.Trim().ToUpperInvariant(); regError = null; },
                () => { if (!string.IsNullOrEmpty(RegionalRules.Leader(curBuild.leader))) redraw = true; });

            bool isActive = curBuild.id == regDraft.activeBuild;
            if (isActive)
            {
                CoachLook.Box(p, 208, 668, 188, 34, new Color(0.24f, 0.28f, 0.40f), 4);
                CoachLook.Frame(p, 208, 668, 188, 34, CoachLook.Gold, 1.5f);
                CoachLook.Picture(p, CoachLook.Check, 232, 677, 16, 16, CoachLook.Gold);
                CoachLook.Write(p, 254, 668, 134, 34, "Active build", 15, CoachLook.Gold, true, TextAlignmentOptions.MidlineLeft);
            }
            else
            {
                Pill(p, 208, 668, 188, 34, "Set as active build", CoachLook.Gold, CoachLook.Dark,
                    () => { regDraft.activeBuild = curBuild.id; }, 15);
            }

            if (regDraft.builds.Count > 1)
                Pill(p, 670, 668, 150, 34, "Delete build", SleepLate, Color.white, () => DeleteRegBuild(regBuildIdx), 15);

            CoachLook.Write(p, 208, 714, 612, 30, "Active build is shown in Private lobby and receives matching sim games.",
                14, CoachLook.Label, false, TextAlignmentOptions.MidlineLeft);
        }

        static void AddRegBuild()
        {
            string leader = regMyLeaders?.FirstOrDefault() ?? "OP05-098";
            var b = new RegionalBuildDraft
            {
                id = RegionalRules.NewBuildId(),
                name = "Build " + (regDraft.builds.Count + 1),
                leader = leader,
            };
            regDraft.builds.Add(b);
            if (string.IsNullOrEmpty(regDraft.activeBuild)) regDraft.activeBuild = b.id;
            regBuildIdx = regDraft.builds.Count - 1;
            regBuildPage = regBuildIdx / 6;
            regTargetIdx = 0;
            regTargetPage = 0;
            regError = null;
        }

        static void DeleteRegBuild(int index)
        {
            if (regDraft.builds.Count <= 1 || index < 0 || index >= regDraft.builds.Count) return;
            string removedId = regDraft.builds[index].id;
            regDraft.builds.RemoveAt(index);
            regBuildIdx = Mathf.Clamp(index, 0, regDraft.builds.Count - 1);
            if (regDraft.activeBuild == removedId) regDraft.activeBuild = regDraft.builds[0].id;
            regTargetIdx = 0;
            regTargetPage = 0;
            regError = null;
        }

        static void BuildRegTargetsCard(RectTransform p, RegionalBuildDraft curBuild)
        {
            Card(p, 864, 178, 872, 578);
            int totalQuota = curBuild?.targets.Sum(t => t.quota) ?? 0;
            CoachLook.Caps(p, 888, 194, 520, "3 · Matchup targets & win-rate goals", 14);
            CoachLook.Write(p, 1412, 192, 300, 24, $"{curBuild?.targets.Count ?? 0} targets · {totalQuota} games",
                15, CoachLook.Soft, false, TextAlignmentOptions.Right);

            if (curBuild != null)
            {
                // Add opponent target bar
                var existing = new HashSet<string>(curBuild.targets.Select(t => t.leader), StringComparer.OrdinalIgnoreCase);
                var avail = (regOppLeaders ?? new List<string>()).Where(id => !existing.Contains(id)).ToList();
                var availLabels = avail.Count > 0 ? avail.Select(id => $"{LeaderName(id)} ({id})").ToList() : new List<string> { "Type Card ID →" };
                regAddLeaderIdx = Mathf.Clamp(regAddLeaderIdx, 0, Math.Max(0, availLabels.Count - 1));
                Dropdown(p, 888, 228, 450, availLabels, regAddLeaderIdx, i => { regAddLeaderIdx = i; regAddLeaderCode = ""; }, 15);
                RegInput(p, 1348, 226, 132, 38, regAddLeaderCode, "Card ID", 12, TextAlignmentOptions.Center,
                    v => { regAddLeaderCode = v.Trim().ToUpperInvariant(); regError = null; });
                Pill(p, 1490, 226, 222, 38, "+ Add target", CoachLook.Gold, CoachLook.Dark, () =>
                {
                    string pick = !string.IsNullOrEmpty(regAddLeaderCode)
                        ? RegionalRules.Leader(regAddLeaderCode)
                        : (regAddLeaderIdx >= 0 && regAddLeaderIdx < avail.Count ? avail[regAddLeaderIdx] : "");
                    if (string.IsNullOrEmpty(pick)) { regError = "Pick a leader or enter a valid Card ID (e.g. OP09-093)."; return; }
                    if (curBuild.targets.Any(t => RegionalRules.SameLeader(t.leader, pick))) { regError = "This opponent is already in the target list."; return; }
                    if (curBuild.targets.Count >= 100) { regError = "Maximum 100 targets per build."; return; }
                    var bm = CoachRegional.Benchmarks(curBuild.id, pick);
                    curBuild.targets.Add(new RegionalTargetDraft
                    {
                        leader = pick,
                        name = LeaderName(pick),
                        quota = 10,
                        ref1 = bm.ref1,
                        goal1 = bm.goal1,
                        ref2 = bm.ref2,
                        goal2 = bm.goal2,
                    });
                    regTargetIdx = curBuild.targets.Count - 1;
                    regTargetPage = regTargetIdx / 5;
                    regAddLeaderCode = "";
                    regError = null;
                }, 16);

                // Table column headers
                CoachLook.Caps(p, 898, 274, 274, "Opponent", 12);
                CoachLook.Caps(p, 1188, 274, 130, "Quota", 12, TextAlignmentOptions.Center);
                CoachLook.Caps(p, 1340, 274, 155, "1st (Exp / Goal)", 12, TextAlignmentOptions.Center);
                CoachLook.Caps(p, 1500, 274, 155, "2nd (Exp / Goal)", 12, TextAlignmentOptions.Center);

                const int perPage = 5;
                int count = curBuild.targets.Count;
                if (count > 0)
                {
                    regTargetIdx = Mathf.Clamp(regTargetIdx, 0, count - 1);
                    int tPages = (count + perPage - 1) / perPage;
                    regTargetPage = Mathf.Clamp(regTargetPage, 0, tPages - 1);
                    int tFirst = regTargetPage * perPage;
                    for (int i = tFirst; i < Math.Min(tFirst + perPage, count); i++)
                    {
                        var t = curBuild.targets[i];
                        float ry = 298 + (i - tFirst) * 40;
                        bool sel = i == regTargetIdx;
                        CoachLook.Box(p, 888, ry, 824, 36, sel ? new Color(0.22f, 0.29f, 0.44f) : CoachLook.Plan, 4);
                        if (sel) CoachLook.Frame(p, 888, ry, 824, 36, CoachLook.ReadyLine, 1.5f);
                        int rowIdx = i;
                        CoachLook.Hot(p, 888, ry, 296, 36, () => { regTargetIdx = rowIdx; regError = null; redraw = true; });
                        CoachLook.Write(p, 898, ry, 282, 36,
                            $"{Safe(string.IsNullOrWhiteSpace(t.name) ? LeaderName(t.leader) : t.name)} <color=#8e99b5>({Safe(t.leader)})</color>",
                            16, Color.white, sel, TextAlignmentOptions.MidlineLeft, true).overflowMode = TextOverflowModes.Ellipsis;

                        Pill(p, 1188, ry + 4, 32, 28, "−", CoachLook.Card, Color.white, () => { t.quota = Math.Max(0, t.quota - 1); regTargetIdx = rowIdx; }, 16);
                        CoachLook.Write(p, 1222, ry, 62, 36, t.quota.ToString(CultureInfo.InvariantCulture), 17, CoachLook.Gold, true, TextAlignmentOptions.Center);
                        Pill(p, 1286, ry + 4, 32, 28, "+", CoachLook.Card, Color.white, () => { t.quota = Math.Min(10000, t.quota + 1); regTargetIdx = rowIdx; }, 16);

                        CoachLook.Write(p, 1340, ry, 155, 36, FormatPair(t.ref1, t.goal1), 15, CoachLook.Soft, false, TextAlignmentOptions.Center);
                        CoachLook.Hot(p, 1340, ry, 155, 36, () => { regTargetIdx = rowIdx; redraw = true; });
                        CoachLook.Write(p, 1500, ry, 155, 36, FormatPair(t.ref2, t.goal2), 15, CoachLook.Soft, false, TextAlignmentOptions.Center);
                        CoachLook.Hot(p, 1500, ry, 155, 36, () => { regTargetIdx = rowIdx; redraw = true; });

                        Pill(p, 1672, ry + 4, 32, 28, "×", SleepLate, Color.white, () =>
                        {
                            curBuild.targets.RemoveAt(rowIdx);
                            if (curBuild.targets.Count > 0) regTargetIdx = Mathf.Clamp(regTargetIdx, 0, curBuild.targets.Count - 1);
                            regError = null;
                        }, 16);
                    }
                    if (tPages > 1)
                    {
                        if (regTargetPage > 0) Pill(p, 888, 500, 90, 26, "‹ Prev", CoachLook.Plan, Color.white, () => regTargetPage--, 13);
                        CoachLook.Write(p, 984, 500, 120, 26, $"Page {regTargetPage + 1} / {tPages}", 13, CoachLook.Soft, false, TextAlignmentOptions.Center);
                        if (regTargetPage + 1 < tPages) Pill(p, 1110, 500, 90, 26, "Next ›", CoachLook.Plan, Color.white, () => regTargetPage++, 13);
                    }
                }
                else
                {
                    CoachLook.Write(p, 888, 366, 824, 34, "No matchup targets yet. Pick a leader above and click «+ Add target».",
                        17, CoachLook.Soft, false, TextAlignmentOptions.Center);
                }

                // Selected target benchmark & quota editor
                CoachLook.Box(p, 888, 534, 824, 144, CoachLook.Plan, 6);
                CoachLook.Frame(p, 888, 534, 824, 144, CoachLook.CardLine, 1);
                var curTarget = count > 0 ? curBuild.targets[regTargetIdx] : null;
                if (curTarget != null)
                {
                    string tTitle = $"WIN-RATE BENCHMARKS · {Safe(string.IsNullOrWhiteSpace(curTarget.name) ? LeaderName(curTarget.leader) : curTarget.name).ToUpperInvariant()} ({Safe(curTarget.leader)})";
                    CoachLook.Write(p, 904, 544, 500, 24, tTitle, 14, CoachLook.Label, true, TextAlignmentOptions.MidlineLeft, true)
                        .overflowMode = TextOverflowModes.Ellipsis;

                    CoachLook.Write(p, 1410, 544, 62, 26, "Quota", 14, CoachLook.Soft, false, TextAlignmentOptions.MidlineRight);
                    Pill(p, 1480, 542, 42, 28, "−5", CoachLook.Card, Color.white, () => curTarget.quota = Math.Max(0, curTarget.quota - 5), 13);
                    Pill(p, 1526, 542, 34, 28, "−1", CoachLook.Card, Color.white, () => curTarget.quota = Math.Max(0, curTarget.quota - 1), 13);
                    CoachLook.Write(p, 1562, 542, 54, 28, curTarget.quota.ToString(CultureInfo.InvariantCulture), 17, CoachLook.Gold, true, TextAlignmentOptions.Center);
                    Pill(p, 1618, 542, 34, 28, "+1", CoachLook.Card, Color.white, () => curTarget.quota = Math.Min(10000, curTarget.quota + 1), 13);
                    Pill(p, 1656, 542, 42, 28, "+5", CoachLook.Card, Color.white, () => curTarget.quota = Math.Min(10000, curTarget.quota + 5), 13);

                    DrawBenchmarkBox(p, 904, 580, "Going 1st", curTarget.ref1, curTarget.goal1,
                        v => { curTarget.ref1 = v; regError = null; }, v => { curTarget.goal1 = v; regError = null; });
                    DrawBenchmarkBox(p, 1306, 580, "Going 2nd", curTarget.ref2, curTarget.goal2,
                        v => { curTarget.ref2 = v; regError = null; }, v => { curTarget.goal2 = v; regError = null; });
                }
                else
                {
                    CoachLook.Write(p, 904, 588, 792, 36, "Select or add a matchup target to set Expected % and Goal % win rates (1st & 2nd).",
                        16, CoachLook.Label, false, TextAlignmentOptions.Center);
                }
            }

            // Bottom Save & Sync bar
            string note = regError ?? (!CoachRegional.ReadyForEdit
                ? "Waiting for account sync..."
                : "Curve theory & doubts edited on Replay viewer are preserved on save.");
            CoachLook.Write(p, 888, 694, 562, 42, note, 15, regError != null ? CoachLook.Warn : CoachLook.Label,
                regError != null, TextAlignmentOptions.MidlineLeft);
            CoachLook.Button(p, host.go_Settings, 1462, 690, 250, 48, "SAVE & SYNC", true, SaveRegionalSetup, 20);
        }

        static void DrawBenchmarkBox(RectTransform p, float x, float y, string title, string expectedVal, string goalVal,
            Action<string> onRef, Action<string> onGoal)
        {
            CoachLook.Box(p, x, y, 390, 86, CoachLook.Card, 5);
            CoachLook.Caps(p, x + 14, y + 8, 362, title, 13);
            CoachLook.Write(p, x + 14, y + 36, 94, 34, "Expected %", 15, CoachLook.Soft, false, TextAlignmentOptions.MidlineLeft);
            RegInput(p, x + 112, y + 34, 76, 36, expectedVal, "—", 3, TextAlignmentOptions.Center, onRef);
            CoachLook.Write(p, x + 206, y + 36, 70, 34, "Goal %", 15, CoachLook.Gold, false, TextAlignmentOptions.MidlineLeft);
            RegInput(p, x + 280, y + 34, 76, 36, goalVal, "—", 3, TextAlignmentOptions.Center, onGoal);
        }

        static string FormatPair(string reference, string goal)
        {
            string r = string.IsNullOrWhiteSpace(reference) ? "—" : reference.Trim() + "%";
            string g = string.IsNullOrWhiteSpace(goal) ? "—" : goal.Trim() + "%";
            return r + " / " + g;
        }

        static void RegInput(RectTransform p, float x, float y, float w, float h, string value, string placeholder, int limit,
            TextAlignmentOptions align, Action<string> onChange, Action onEndEdit = null)
        {
            var template = host.go_PlayerName;
            if (template == null || template.GetComponent<TMP_InputField>() == null)
            {
                Field(p, x, y, w, h, Safe(value), false, null, align, 17);
                return;
            }
            Field(p, x, y, w, h, "", false, null);
            var copy = Look.SafeCopy(template, p);
            copy.name = "RegionalInput";
            CoachLook.Put((RectTransform)copy.transform, x + 2, y, w - 4, h);
            var input = copy.GetComponent<TMP_InputField>();
            input.onSubmit = new TMP_InputField.SubmitEvent();
            input.onEndEdit = new TMP_InputField.SubmitEvent();
            input.onValueChanged = new TMP_InputField.OnChangeEvent();
            input.onSelect = new TMP_InputField.SelectionEvent();
            input.onDeselect = new TMP_InputField.SelectionEvent();
            input.lineType = TMP_InputField.LineType.SingleLine;
            input.characterLimit = limit;
            input.SetTextWithoutNotify(value ?? "");
            input.onValueChanged.AddListener(v => onChange(v));
            if (onEndEdit != null) input.onEndEdit.AddListener(_ => onEndEdit());
            if (copy.GetComponent<Image>() is Image bg) bg.color = Color.clear;
            input.pointSize = 17;
            if (input.textComponent != null)
            {
                input.textComponent.fontSize = 17;
                input.textComponent.color = Ink;
                input.textComponent.alignment = align;
            }
            if (input.placeholder is TMP_Text ph)
            {
                ph.text = placeholder ?? "";
                ph.fontSize = 16;
                ph.alignment = align;
            }
            copy.SetActive(true);
            regInputs.Add(input);
        }

        static void SaveRegionalSetup()
        {
            if (regDraft == null) return;
            if (!CoachRegional.ReadyForEdit) { regError = "Still connecting to your account. Try again in a moment."; redraw = true; return; }
            string evName = (regDraft.name ?? "").Trim();
            if (string.IsNullOrEmpty(evName) || evName.Length > 120 || evName.Any(char.IsControl))
            {
                regError = "Enter an event name (up to 120 characters).";
                redraw = true;
                return;
            }
            string evDate = (regDraft.eventDate ?? "").Trim();
            if (Coach.Day(evDate) == null || evDate.StartsWith("0000-", StringComparison.Ordinal))
            {
                regError = "Event date must be YYYY-MM-DD (e.g. 2026-06-14).";
                redraw = true;
                return;
            }
            string bedtime = (regDraft.bedtime ?? "").Trim();
            if (!RegionalRules.ValidTime(bedtime))
            {
                regError = "Bedtime must be HH:mm in 24-hour time (e.g. 23:30).";
                redraw = true;
                return;
            }
            if (regDraft.builds.Count > 25)
            {
                regError = "Maximum 25 builds.";
                redraw = true;
                return;
            }

            var buildsJson = new JArray();
            var buildIds = new HashSet<string>();
            var pendingBenchmarks = new List<(string buildId, string leader, string r1, string g1, string r2, string g2)>();
            foreach (var b in regDraft.builds)
            {
                string bid = string.IsNullOrWhiteSpace(b.id) ? RegionalRules.NewBuildId() : b.id.Trim();
                if (!buildIds.Add(bid)) bid = RegionalRules.NewBuildId();
                b.id = bid;
                string bName = (b.name ?? "").Trim();
                string bLeader = RegionalRules.Leader(b.leader);
                if (string.IsNullOrEmpty(bName) || bName.Length > 120 || bName.Any(char.IsControl))
                {
                    regError = "Every build needs a valid name.";
                    redraw = true;
                    return;
                }
                if (string.IsNullOrEmpty(bLeader))
                {
                    regError = $"Build «{bName}» needs a valid leader Card ID (e.g. OP05-098).";
                    redraw = true;
                    return;
                }
                var targetsJson = new JArray();
                var oppSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var t in b.targets)
                {
                    string opp = RegionalRules.Leader(t.leader);
                    if (string.IsNullOrEmpty(opp))
                    {
                        regError = $"Invalid opponent Card ID in «{bName}».";
                        redraw = true;
                        return;
                    }
                    if (!oppSeen.Add(opp))
                    {
                        regError = $"Duplicate opponent {opp} in «{bName}».";
                        redraw = true;
                        return;
                    }
                    string tName = (t.name ?? "").Trim();
                    if (string.IsNullOrEmpty(tName)) tName = LeaderName(opp);
                    if (tName.Length > 120) tName = tName.Substring(0, 120);
                    int quota = Mathf.Clamp(t.quota, 0, 10000);
                    string r1 = RegionalRules.NormalizeRate(t.ref1);
                    string g1 = RegionalRules.NormalizeRate(t.goal1);
                    string r2 = RegionalRules.NormalizeRate(t.ref2);
                    string g2 = RegionalRules.NormalizeRate(t.goal2);
                    if (r1 == null || g1 == null || r2 == null || g2 == null)
                    {
                        regError = $"Win rates for {tName} must be 0–100 (or blank).";
                        redraw = true;
                        return;
                    }
                    targetsJson.Add(new JObject
                    {
                        ["leader"] = opp,
                        ["name"] = tName,
                        ["quota"] = quota,
                    });
                    pendingBenchmarks.Add((bid, opp, r1, g1, r2, g2));
                }
                buildsJson.Add(new JObject
                {
                    ["id"] = bid,
                    ["name"] = bName,
                    ["leader"] = bLeader,
                    ["targets"] = targetsJson,
                });
            }

            string active = buildIds.Contains(regDraft.activeBuild) ? regDraft.activeBuild
                : (regDraft.builds.Count > 0 ? regDraft.builds[0].id : "");
            var planJson = new JObject
            {
                ["name"] = evName,
                ["eventDate"] = evDate,
                ["bedtime"] = bedtime,
                ["activeBuild"] = active,
                ["builds"] = buildsJson,
            };

            if (!CoachRegional.SavePlan(planJson))
            {
                regError = "Could not save plan right now.";
                redraw = true;
                return;
            }
            foreach (var bm in pendingBenchmarks)
                CoachRegional.SaveBenchmarks(bm.buildId, bm.leader, bm.r1, bm.g1, bm.r2, bm.g2);

            regError = null;
            tab = "regional";
            ResetRegional();
            redraw = true;
        }
    }
}
