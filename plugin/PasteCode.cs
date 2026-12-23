// L'incolla del codice di OPBounty (richiesta di Leo). Con il programma OPBounty (Play Ranked / Launch OPBounty) chi entra
// nella stanza riceve il codice negli appunti ("PLEASE PASTE LOBBY CODE"): la mod lo mette da sola nel campo della
// schermata Private (quella che si apre con Multiplayer). Join lo preme il giocatore: un codice vecchio porterebbe nella
// stanza sbagliata. La mod legge solo gli appunti, come fa OPBounty: non tocca la rete né OPBounty.
// Il testo si legge solo quando gli appunti cambiano, e in un altro thread: può far aspettare 30 secondi (WinClipboard.cs).
// Impostazione Multiplayer.PasteOPBountyCode. Nel log niente codice e nessuna frase che OPBounty legge (tools/pacchetto.ps1).
using System;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using BepInEx;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace OPTCGTrainer
{
    static class PasteCode
    {
        // 7 caratteri, la prima lettera è il formato della stanza (X = OP18, ...)
        static readonly Regex RoomCode = new Regex("^[WEUXKABP][A-Z0-9]{6}$");
        static readonly FieldInfo MyRoomId = AccessTools.Field(typeof(HostJoinScript), "roomID");
        const float Lifetime = 300f;   // dopo 5 minuti la stanza di OPBounty non c'è più: il codice non si mette

        static string seen, pending;
        static float pendingSince, next;
        static HostJoinScript host;

        // il numero degli appunti (WinClipboard.Sequence): all'inizio, l'ultimo visto e quando è cambiato, quello del testo già letto
        static bool started, noSequence;
        static uint firstNumber, number, readNumber, readingNumber;
        static float changedAt;
        static Task<string> reading, dropped;

        internal static void Tick()
        {
            if (!Plugin.PasteOPBountyCode.Value || Time.realtimeSinceStartup < next) return;
            next = Time.realtimeSinceStartup + 0.5f;

            if (!noSequence)
            {
                try { Watch(); }
                catch (Exception e) // non è Windows, o non del tutto (Wine): come prima della 0.8.2, ma solo quando serve
                {
                    noSequence = true;
                    Plugin.Log.LogInfo("appunti: si leggono solo con la schermata Private aperta (" + e.Message + ")");
                }
            }
            if (noSequence && (seen == null || PrivateOpen())) Found(UnityClipboard(), Time.realtimeSinceStartup, seen == null);

            if (pending == null) return;
            if (Time.realtimeSinceStartup - pendingSince > Lifetime) { pending = null; return; }

            if (!FindHost()) return;
            // il codice della stanza creata da me (Copy Room ID, da mandare a un amico) non va nel campo per entrare
            if (pending == host.joinCode || pending == MyRoomId?.GetValue(host) as string) { pending = null; return; }
            // si aspetta che il giocatore apra la schermata Private (il codice resta pronto per 5 minuti)
            if (!PrivateOpen()) return;

            host.tmp_IPAddress.text = pending;
            pending = null;
            Plugin.Log.LogInfo("codice di OPBounty messo nel campo della schermata Private");
        }

        // Gli appunti sono cambiati? Il numero dice quando; il testo arriva da un altro thread, una lettura alla volta.
        static void Watch()
        {
            uint now = Sequence();
            if (now == 0) throw new InvalidOperationException("Windows non dice quando cambiano");
            if (!started) { started = true; firstNumber = now; readNumber = 0; }
            if (now != number) { number = now; changedAt = Time.realtimeSinceStartup; }

            if (reading != null)
            {
                if (!reading.IsCompleted) return;
                var done = reading;
                reading = null;
                if (done.IsFaulted) throw done.Exception.GetBaseException();
                if (done != dropped && done.Result != null)
                {
                    readNumber = readingNumber;
                    Found(done.Result, changedAt, readNumber == firstNumber); // quello che c'era già negli appunti all'avvio è vecchio
                }
                dropped = null;
            }
            if (number == readNumber) return;
            readingNumber = number;
            reading = Task.Run(Read);
        }

        static void Found(string text, float since, bool old)
        {
            var clip = (text ?? "").Trim();
            if (clip == seen) return; // lo stesso testo copiato un'altra volta
            seen = clip;
            var code = clip.ToUpperInvariant();
            if (!old && RoomCode.IsMatch(code)) { pending = code; pendingSince = since; }
        }

        static bool FindHost()
        {
            if (host == null) host = Object.FindAnyObjectByType<HostJoinScript>();
            return host != null && host.go_IPAddress != null && host.tmp_IPAddress != null;
        }

        static bool PrivateOpen() => FindHost() && host.go_IPAddress.activeInHierarchy;

        /// La mod si blocca (ProGate): da sbloccata, quello che c'è negli appunti vale come vecchio (come all'avvio).
        internal static void Off()
        {
            seen = pending = null;
            started = false;
            dropped = reading;
        }

#if DEVTOOLS
        // nelle prove gli appunti sono un file: le prove non toccano mai gli appunti veri di chi usa il PC
        static readonly string Fake = Path.Combine(Paths.ConfigPath, "optcgtrainer-clipboard.txt");
        static int slow;

        static uint Sequence() => !DevCommands.Enabled ? WinClipboard.Sequence()
            : File.Exists(Fake) ? (uint)File.GetLastWriteTimeUtc(Fake).Ticks | 1 : 1;

        static string Read()
        {
            if (!DevCommands.Enabled) return WinClipboard.Read();
            if (slow > 0) Sleep(slow); // fermo dentro Windows, come aspettando un programma che non risponde
            return UnityClipboard();
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern void Sleep(int ms);

        static string UnityClipboard() => !DevCommands.Enabled ? GUIUtility.systemCopyBuffer : File.Exists(Fake) ? File.ReadAllText(Fake) : "";

        /// Telecomando: "clip" com'è messa; "clip slow <ms>" ogni lettura dura così; "clip old on|off" senza il numero di Windows;
        /// "clip age <secondi>" il codice in attesa è stato copiato tanto tempo prima; "clip room <codice>" la stanza creata da me.
        internal static string Command(string arg)
        {
            var word = arg.Split(' ');
            if (word[0] == "slow") slow = int.Parse(word[1]);
            else if (word[0] == "old") { noSequence = word[1] == "on"; Off(); }
            else if (word[0] == "age") pendingSince -= int.Parse(word[1]);
            else if (word[0] == "room" && FindHost()) host.joinCode = word[1];
            return $"visto «{seen}», in attesa «{pending}», lettura in corso {reading != null}, lenta {slow} ms, senza numero {noSequence}, campo «{(FindHost() ? host.tmp_IPAddress.text : null)}», mia stanza «{(FindHost() ? host.joinCode : null)}»";
        }
#else
        static uint Sequence() => WinClipboard.Sequence();
        static string Read() => WinClipboard.Read();
        static string UnityClipboard() => GUIUtility.systemCopyBuffer;
#endif
    }
}
