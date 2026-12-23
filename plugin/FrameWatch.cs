// Quando il sim resta fermo, una riga in LogOutput.log dice per quanto e, se è colpa della mod, quale pezzo: chi segnala un blocco ci
// manda quel file. Due casi:
//   un pezzo della mod (Plugin.Ticks), o un suo aggancio che scrive file (fine partita), dura più di un quarto di secondo
//   tra due fotogrammi passano più di 2 secondi con la finestra in primo piano, anche se la mod non c'entra
// Non contano i fermi normali: senza il primo piano Unity si mette in pausa, il caricamento di una scena, la finestra spostata col mouse.
using System;
using System.Diagnostics;
using System.Globalization;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OPTCGTrainer
{
    static class FrameWatch
    {
        const double SlowPiece = 250, Frozen = 2000, Asleep = 600000;
        const int MaxLines = 20; // per sessione
        static readonly Stopwatch clock = Stopwatch.StartNew();
        static double last = -1, ofMod; // l'inizio del fotogramma di prima, e quanto ci ha messo la mod
        static int lines, sceneFrame;
        static bool inPiece; // sta girando un pezzo di Plugin.Ticks
        static bool away; // il primo piano è andato o tornato dopo l'ultimo fotogramma
        static Vector2Int window;

        internal static double Now => clock.Elapsed.TotalMilliseconds;

        internal static void Init()
        {
            window = Screen.mainWindowPosition;
            SceneManager.sceneLoaded += (scene, mode) => sceneFrame = Time.frameCount;
        }

        /// All'inizio di ogni fotogramma (Plugin.Update).
        internal static void Frame()
        {
            double now = Now;
            if (last >= 0) Gap(now - last);
            last = now;
            ofMod = 0;
            away = false;
        }

        /// Il primo piano se ne va o torna (OnApplicationFocus). Chi trova il sim bloccato clicca altrove: il blocco si conta fin qui,
        /// perché da qui in poi Unity può restare in pausa.
        internal static void Focus(bool on)
        {
            if (!on && last >= 0) Gap(Now - last, leaving: true);
            away = true;
        }

        /// L'inizio di un pezzo della mod; alla fine Piece.
        internal static double Start() { inPiece = true; return Now; }

        /// Quanto è durato un pezzo della mod in questo fotogramma.
        internal static void Piece(int i, string name, double ms)
        {
            inPiece = false;
            ofMod += ms;
            if (ms > SlowPiece) Line($"lento: «{name}» ha tenuto fermo il sim per {Ms(ms)}");
#if DEVTOOLS
            PerfPiece(i, name, ms);
#endif
        }

        /// Un lavoro della mod dentro una funzione del sim (gli agganci in fondo a Match.cs) o in una coroutine, cominciato a from (Now).
        internal static void Hook(string name, double from)
        {
            double ms = Now - from;
            if (!inPiece) ofMod += ms; // se no è già nel tempo del pezzo
#if DEVTOOLS
            if (!hookMax.TryGetValue(name, out var max) || ms > max) hookMax[name] = ms;
#endif
            if (ms > SlowPiece) Line($"lento: «{name}» ha tenuto fermo il sim per {Ms(ms)}");
        }

        static void Gap(double ms, bool leaving = false)
        {
#if DEVTOOLS
            if (!leaving) PerfGap(ms);
#endif
            if (ms <= Frozen) { if (Time.frameCount % 60 == 0) window = Screen.mainWindowPosition; return; }
            var before = window;
            window = Screen.mainWindowPosition;
            if (away || !(leaving || Focused) || Time.frameCount - sceneFrame <= 3 || window != before) return;
            Line($"il sim è rimasto fermo per {Ms(ms)}, di cui {Ms(ofMod)} dei pezzi misurati della mod (scena {SceneManager.GetActiveScene().name}{(GameUi.InGame ? ", in partita" : "")}{(ms > Asleep ? "; forse il PC era in sospensione" : "")})");
        }

        static void Line(string text)
        {
            if (lines >= MaxLines) return;
            Plugin.Log.LogWarning(text + (++lines == MaxLines ? " (le prossime non si scrivono più)" : ""));
        }

        static string Ms(double ms) => ms.ToString("0", CultureInfo.InvariantCulture) + " ms";

#if DEVTOOLS
        // ---- il cronometro delle prove (telecomando, comando "perf") ----

        static bool fakeFocus; // il sim di prova sta dietro le altre finestre
        static bool Focused => fakeFocus || Application.isFocused;
        static readonly double[] pieceMax = new double[32], pieceSum = new double[32];
        static readonly string[] pieceName = new string[32];
        static readonly System.Collections.Generic.Dictionary<string, double> hookMax = new System.Collections.Generic.Dictionary<string, double>();
        static double gapMax, modSum;
        static int frames, hitchCount;
        static readonly System.Text.StringBuilder hitches = new System.Text.StringBuilder();

        static void PerfGap(double ms)
        {
            frames++;
            if (ms > gapMax) gapMax = ms;
            if (ms <= 120) return;
            hitchCount++;
            if (hitches.Length < 6000) hitches.AppendLine($"  {DateTime.Now:HH:mm:ss.fff} fotogramma di {ms:0} ms");
        }

        static void PerfPiece(int i, string name, double ms)
        {
            pieceName[i] = name;
            pieceSum[i] += ms; modSum += ms;
            if (ms > pieceMax[i]) pieceMax[i] = ms;
            if (ms > 25 && hitches.Length < 6000) hitches.AppendLine($"  {DateTime.Now:HH:mm:ss.fff} pezzo «{name}»: {ms:0} ms");
        }

        internal static string Perf(string arg)
        {
            var sw = Stopwatch.StartNew();
            string Took() => sw.Elapsed.TotalMilliseconds.ToString("0.0", CultureInfo.InvariantCulture) + " ms";
            var word = arg.Split(' ');
            switch (word[0])
            {
                case "state":
                    var st = CoachStore.State();
                    return "CoachStore.State: " + Took() + ", partite " + (st != null ? st.games.Count.ToString() : "nessun evento");
                case "matches":
                    int n = Store.AllMatches().Count;
                    return "Store.AllMatches: " + Took() + ", " + n + " partite";
                case "library":
                    ReplayLibrary.Show();
                    return "ReplayLibrary.Show: " + Took();
                case "libclose":
                    ReplayLibrary.Close();
                    return "chiusa";
                case "libstate": return ReplayLibrary.PerfState();
                case "rows": return ReplayLibrary.PerfRows(arg.Substring(4).Trim());
                case "mem":
                    return "memoria gestita: " + (GC.GetTotalMemory(false) / 1048576) + " MB, oggetti Unity: " + Resources.FindObjectsOfTypeAll<UnityEngine.Object>().Length;
                case "slowscan": LogScan.Slow = int.Parse(word[1], CultureInfo.InvariantCulture); return "ogni log aspetta " + LogScan.Slow + " ms";
                case "focus": fakeFocus = word.Length > 1 && word[1] == "on"; return "primo piano finto: " + fakeFocus;
                case "stall": System.Threading.Thread.Sleep(int.Parse(word[1], CultureInfo.InvariantCulture)); return "fermo per " + Took();
            }
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"fotogrammi {frames}, mod in media {(frames > 0 ? modSum / frames : 0):0.000} ms a fotogramma, fotogramma più lungo {gapMax:0} ms, scatti {hitchCount}");
            for (int i = 0; i < pieceName.Length && pieceName[i] != null; i++)
                sb.AppendLine($"  {pieceName[i]}: max {pieceMax[i]:0.0} ms, media {(frames > 0 ? pieceSum[i] / frames : 0):0.000} ms");
            foreach (var h in hookMax) sb.AppendLine($"  (aggancio) {h.Key}: max {h.Value:0.0} ms");
            hookMax.Clear();
            sb.Append(hitches);
            Array.Clear(pieceMax, 0, pieceMax.Length); Array.Clear(pieceSum, 0, pieceSum.Length);
            gapMax = 0; modSum = 0; frames = 0; hitchCount = 0; hitches.Length = 0;
            return sb.ToString();
        }
#else
        static bool Focused => Application.isFocused;
#endif
    }
}
