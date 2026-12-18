// Il riquadro dell'Event Coach nella schermata Private (proposta A, scelta da Leo il 2026-12-18). Sta nella colonna vuota a destra
// dei formati: in alto comincia con loro, in basso finisce con «Join Game with Code», e non copre niente di Batsu.
// Dall'alto: l'obiettivo di oggi (con un evento), i target dei matchup e il sonno (con un piano Regional), gli umori di oggi, una
// frase e la riga in fondo. Quello che non c'è non si disegna e il riquadro si accorcia; senza evento e senza piano non compare.
// Le misure sono quelle del disegno: largo 520, alto 630 con tutto dentro. A 16:9 (e nelle finestre più strette) la colonna è un po'
// meno larga, e il riquadro con lei. Un clic apre il coach: in alto Today, in mezzo il Regional.
using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using TMPro;
using UnityEngine;

namespace OPTCGTrainer
{
    static partial class CoachUi
    {
        const float Pad = 24; // dal bordo del riquadro alle scritte
        static GameObject privateBox;
        static Vector2 privateCanvas; // quanto era grande il canvas di Batsu: cambia con la forma della finestra
        static int privateDrawn = -1, privateRegionalDrawn = -1, quoteIndex = -1;
        static bool privateWasOpen;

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

        static void UpdatePrivateBox(CoachState st, bool inPrivate)
        {
            var plan = CoachRegional.Plan;
            if (inPrivate && !privateWasOpen)
            {
                quoteIndex = (quoteIndex + 1) % MentalQuotes.Length;
                privateDrawn = -1;
                if (Account.Linked) CoachSync.PullSoon();
            }
            privateWasOpen = inPrivate;
            bool show = inPrivate && (st != null || plan != null);
            if (privateBox != null) privateBox.SetActive(show);
            if (!show) return;
            var canvas = (RectTransform)host.go_OPBounty.GetComponentInParent<Canvas>().rootCanvas.transform;
            if (privateDrawn == version && privateRegionalDrawn == CoachRegional.Version && privateCanvas == canvas.rect.size) return;
            privateDrawn = version;
            privateRegionalDrawn = CoachRegional.Version;
            privateCanvas = canvas.rect.size;
            if (privateBox != null) UnityEngine.Object.Destroy(privateBox);
            try { DrawPrivate(canvas, st, plan); }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("coach: riquadro in Private non fatto: " + e.Message);
                if (privateBox != null) UnityEngine.Object.Destroy(privateBox); // a metà no
            }
        }

        static void DrawPrivate(RectTransform canvas, CoachState st, JObject plan)
        {
            Rect formats = In(canvas, host.go_EasternToggle), join = In(canvas, host.go_JoinGame);
            float k = (formats.yMax - join.yMin) / 630;          // quanto vale un pixel del disegno nel canvas di Batsu
            float room = (canvas.rect.xMax - formats.xMax) / k;  // la colonna: 622 nel disegno, 551 a 16:9
            float w = Mathf.Min(520, room - 44), inner = w - 2 * Pad;

            privateBox = new GameObject("OPTCGTrainerCoachToday", typeof(RectTransform));
            var box = (RectTransform)privateBox.transform;
            box.SetParent(canvas, false);
            box.pivot = new Vector2(0, 1);
            box.localScale = new Vector3(k, k, 1);
            box.localPosition = new Vector2(formats.xMax + Mathf.Min(48, (room - w) / 2) * k, formats.yMax);

            float y = 0, today = 0;
            if (st != null) today = y = PrivateToday(box, st, w);
            if (plan != null) y = PrivateTargets(box, plan, st == null, w, y);

            CoachLook.Box(box, Pad, y, inner, 1, CoachLook.CardLine);
            y += 16;
            if (plan != null && RegionalRules.EventDay(plan) is DateTime eventDay)
            {
                PrivateSleep(box, eventDay, w, y);
                y += 35;
            }
            // nel Regional ci sono anche le partite di persona e degli altri sim
            var moods = CoachRegional.TodayMoods.ToList();
            CoachFeelings.DrawMoodsRight(box, Pad, y, inner, moods.Count > 0 ? moods : CoachFeelings.TodayMoods(st));
            y += 41;
            CoachLook.Box(box, Pad, y, inner, 1, CoachLook.CardLine);

            var quote = CoachLook.Write(box, Pad, y + 11, inner, 24, MentalQuotes[quoteIndex], 15, CoachLook.Beige, false, TextAlignmentOptions.Top);
            quote.fontStyle = FontStyles.Italic;
            Fit(quote);
            var (line, color) = PrivateLine(st);
            Fit(CoachLook.Write(box, Pad, y + 43, inner, 22, line, 14, color, false, TextAlignmentOptions.Top));
            float bottom = y;
            y += 79;

            CoachLook.Box(box, 2, 2, w - 4, y - 4, CoachLook.Panel, 5).transform.SetAsFirstSibling(); // sopra al bordo, con gli stessi angoli tondi
            CoachLook.Box(box, 0, 0, w, y, CoachLook.PanelLine, 6, true).transform.SetAsFirstSibling();
            string middle = plan != null ? "regional" : "today", last = st != null ? "today" : "regional";
            if (st != null) CoachLook.Hot(box, 0, 0, w, today, () => Open("today"));
            CoachLook.Hot(box, 0, today, w, bottom - today, () => Open(middle));
            CoachLook.Hot(box, 0, bottom, w, y - bottom, () => Open(last));
        }

        /// Dove sta un oggetto di Batsu, nelle misure del suo canvas.
        static Rect In(RectTransform canvas, GameObject go)
        {
            var c = new Vector3[4];
            ((RectTransform)go.transform).GetWorldCorners(c);
            Vector2 min = canvas.InverseTransformPoint(c[0]), max = canvas.InverseTransformPoint(c[2]);
            return new Rect(min, max - min);
        }

        /// Una scritta che, se è troppo lunga, si rimpicciolisce.
        static void Fit(TextMeshProUGUI text)
        {
            text.fontSizeMax = text.fontSize;
            text.fontSizeMin = 10;
            text.enableAutoSizing = true;
        }

        // «TODAY · MILAN REGIONAL» e, a destra, «4 days left»
        static void PrivateTitle(RectTransform box, float w, string before, string name, int days)
        {
            CoachLook.Caps(box, Pad, 17, w - 150, before + Safe(Coach.Short(name ?? "", 24).ToUpperInvariant()), 14, TextAlignmentOptions.TopLeft, false);
            if (days >= 0) CoachLook.Write(box, w - 144, 16, 120, 20, Days(days) + (days > 0 ? " left" : ""), 15, CoachLook.Label, false, TextAlignmentOptions.TopRight);
        }

        /// L'obiettivo di oggi: quante partite, cosa manca, una casella per partita, gli ultimi 7 giorni e la serie. Torna dove finisce.
        static float PrivateToday(RectTransform box, CoachState st, float w)
        {
            PrivateTitle(box, w, "TODAY · ", st.ev.name, st.daysToEvent);
            CoachLook.Write(box, 22, 46, 260, 70,
                st.todayTarget > 0 ? $"<size=64>{st.todayCount}</size><size=38><color=#9aa6c2> / {st.todayTarget}</color></size><size=22><color=#c9d1e3>  games</color></size>"
                    : $"<size=64>{st.todayCount}</size><size=22><color=#c9d1e3>  {(st.todayCount == 1 ? "game" : "games")}</color></size>",
                22, Color.white, true, TextAlignmentOptions.BottomLeft, true);
            var (top, under) = TodayMessage(st, true);
            CoachLook.Write(box, w - 254, 46, 230, 28, top, 21, CoachLook.Gold, true, TextAlignmentOptions.TopRight, true);
            CoachLook.Write(box, w - 254, 74, 230, 20, under, 15, CoachLook.Label, false, TextAlignmentOptions.TopRight);
            float y = 115;
            int n = Mathf.Min(st.todayTarget, 6); // nei riposi e il giorno dell'evento non c'è un numero, e niente caselle
            if (n > 0)
            {
                float step = (w - 2 * Pad + 8) / 6, size = step - 8;
                for (int i = 0; i < n; i++)
                {
                    float x = Pad + i * step;
                    bool on = i < st.todayCount;
                    CoachLook.Box(box, x, y, size, 54, on ? CoachLook.Gold : CoachLook.Spare, 6);
                    if (on) CoachLook.Picture(box, CoachLook.Check, x + size / 2 - 16, y + 11, 32, 32);
                    else CoachLook.Box(box, x + 1, y + 1, size - 2, 52, CoachLook.Plan, 5);
                }
                // più di 6: le altre come "+7", sotto l'ultima casella
                if (st.todayTarget > 6) CoachLook.Write(box, w - Pad - 60, y + 56, 60, 18, "+" + (st.todayTarget - 6), 13, CoachLook.Label, true, TextAlignmentOptions.TopRight);
                y += 73;
            }
            CoachLook.Picture(box, CoachLook.Flame, 22, y - 4, 24, 28);
            var past = st.days.Where(d => !d.future).ToList();
            var week = past.Skip(past.Count - 7).ToList();
            for (int i = 0; i < week.Count; i++) SmallDay(box, 59 + i * 28, y, 22, week[i]);
            CoachLook.Write(box, 67 + week.Count * 28, y - 3, 200, 26, st.streak + "-day streak", 19, Color.white, true, TextAlignmentOptions.TopLeft, true);
            return y + 41;
        }

        // un giorno in piccolo: oro = numero fatto, a righe = riposo, oggi con il bordo e mezzo pieno
        static void SmallDay(Transform parent, float x, float y, float s, CoachDay d)
        {
            if (d.rest)
            {
                CoachLook.Box(parent, x, y, s, s, CoachLook.RestA, 3);
                CoachLook.Stripes(parent, x, y, s, s, CoachLook.RestB);
            }
            else if (d.Met) CoachLook.Box(parent, x, y, s, s, CoachLook.Gold, 3);
            else
            {
                CoachLook.Box(parent, x, y, s, s, CoachLook.Plan, 3);
                if (d.isToday && d.target > 0 && d.record.games > 0)
                {
                    float f = Mathf.Clamp01(d.record.games / (float)d.target);
                    CoachLook.Box(parent, x, y + s * (1 - f), s, s * f, CoachLook.PartGold, 3);
                }
            }
            if (d.isToday) CoachLook.Frame(parent, x - 2, y - 2, s + 4, s + 4, Color.white, 2);
        }

        /// I target del mazzo attivo: nome, vinte e perse, quante fatte. Senza un evento sopra comincia con il nome del piano. Torna dove finisce.
        static float PrivateTargets(RectTransform box, JObject plan, bool alone, float w, float y)
        {
            if (alone)
            {
                PrivateTitle(box, w, "", (string)plan["name"], RegionalRules.EventDay(plan) is DateTime day ? (day - CoachRegional.Today).Days : -1);
                y = 45;
            }
            var build = RegionalRules.ActiveBuild(plan);
            var targets = CoachRegional.Targets(build).ToList();
            if (targets.Count == 0) return y;
            float right = w - Pad, barW = (w - 2 * Pad) * 0.31f, barX = right - 74 - barW;
            CoachLook.Box(box, Pad, y, w - 2 * Pad, 1, CoachLook.CardLine);
            CoachLook.Caps(box, Pad, y + 17, 170, "Matchup targets", 14);
            CoachLook.Write(box, 200, y + 14, right - 200, 24, Safe((string)build["name"] ?? LeaderName((string)build["leader"])), 17, Color.white, true, TextAlignmentOptions.TopRight)
                .overflowMode = TextOverflowModes.Ellipsis;
            int rows = targets.Count > 5 ? 4 : targets.Count; // se non ci stanno tutti, l'ultima riga dice quanti altri
            for (int i = 0; i < rows; i++)
            {
                var target = targets[i];
                float top = y + 49 + i * 34;
                var (count, wins, losses) = CoachRegional.TargetStats(build, target);
                int quota = (int?)target["quota"] ?? 0;
                bool done = quota > 0 && count >= quota;
                CoachLook.Write(box, Pad, top, barX - 82 - Pad, 24, TargetName(target), 17, CoachLook.Soft).overflowMode = TextOverflowModes.Ellipsis;
                if (wins + losses > 0) CoachLook.Write(box, barX - 82, top + 2, 66, 20, $"{wins}W–{losses}L", 14, CoachLook.Label, false, TextAlignmentOptions.TopRight);
                CoachLook.Box(box, barX, top + 9, barW, 7, CoachLook.Plan, 3);
                if (count > 0 && quota > 0) CoachLook.Box(box, barX, top + 9, barW * Mathf.Clamp01((float)count / quota), 7, done ? CoachLook.Gold : CoachLook.Soft, 3);
                Fit(CoachLook.Write(box, right - 66, top, 66, 24, $"{count} / {quota}", 17, done ? CoachLook.Gold : Color.white, true, TextAlignmentOptions.TopRight));
            }
            if (rows < targets.Count) CoachLook.Write(box, Pad, y + 49 + rows * 34, 300, 24, $"{targets.Count - rows} more in Regional Coach ›", 14, CoachLook.Label);
            return y + 60 + Math.Min(5, targets.Count) * 34;
        }

        static void PrivateSleep(RectTransform box, DateTime eventDay, float w, float y)
        {
            CoachLook.Caps(box, Pad, y + 3, 200, "Sleep · 7 nights", 13);
            for (int i = 0; i < 7; i++)
            {
                var sleep = CoachRegional.Sleep(eventDay.AddDays(i - 7));
                float x = w - Pad - 25 - (6 - i) * 31;
                CoachLook.Box(box, x, y, 25, 22, SleepColor(sleep), 4);
                if ((bool?)sleep?["onTime"] == true) CoachLook.Picture(box, CoachLook.Check, x + 5, y + 3, 15, 16, Color.white);
                else CoachLook.Write(box, x, y, 25, 22, sleep == null ? "–" : "×", 14, Color.white, true, TextAlignmentOptions.Center);
            }
        }

        // la riga in fondo: cosa c'è da sistemare, se no il livello del pass
        static (string, Color) PrivateLine(CoachState st)
        {
            if (st == null) return ("Open Regional Coach ›", CoachLook.Label);
            var gone = GoneFormat(st.ev);
            if (gone != null) return ($"Format {Safe(gone)} is no longer in OPTCGSim · change it in Setup ›", CoachLook.Warn);
            // solo quelle di oggi: una vecchia di cui non ricordi l'esito non deve restare lì per sempre (in Today ci sono tutte)
            int noResult = st.todayGames.Count(g => g.why == null && g.result == "o");
            if (noResult > 0) return ($"{Coach.N(noResult, "game")} without a result · set it in Event Coach ›", CoachLook.Gold);
            return ($"Pass level {st.level} / {Coach.Levels} · Open Event Coach ›", CoachLook.Label);
        }
    }
}
