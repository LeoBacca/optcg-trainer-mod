// La partita in corso, vista dalla mod: a che riga è il log del sim, che turno è, le note scritte giocando,
// e cosa fare quando finisce (copia del log, caricamento sul sito). Legge soltanto: il log del sim non si tocca mai
// (le sue righe RZ1 sono legate da una catena di hash, la prova della partita per OPBounty).
//
// Quando il sim chiude un log:
//   chiuso bene (riga RZ1|END)          vittoria, sconfitta, concede        → partita "finita", si carica sempre
//   buttato via a metà                  Back to Main, partita nuova, sim chiuso → "abbandonata", si carica se era
//                                       cominciata davvero (turno ≥ 1) o se ha delle note
//   buttato via da "Restart this turn"  (e dalle frecce dei turni) il sim riparte con un log nuovo dallo stesso punto
//                                       → il pezzo di prima si carica solo se ha delle note, per non riempire il sito
using System;
using System.IO;
using System.Threading.Tasks;
using HarmonyLib;

namespace OPTCGTrainer
{
    static class Match
    {
        static readonly AccessTools.FieldRef<GameplayLogicScript, ReplayEvidenceJournal> JournalRef =
            AccessTools.FieldRefAccess<GameplayLogicScript, ReplayEvidenceJournal>("_replayJournal");
        static readonly AccessTools.FieldRef<GameplayLogicScript, bool> SealedRef =
            AccessTools.FieldRefAccess<GameplayLogicScript, bool>("_replaySealed");

        /// La partita aperta adesso (o l'ultima finita, finché non ne comincia un'altra). null prima della prima riga del log.
        internal static MatchFile Current;
        /// Sale a ogni partita nuova: la UI la confronta per rimettersi a posto.
        internal static int Generation;
        /// Il sim sta rifacendo un turno (GameStateStepTurnDirection): il log che butta via è solo un pezzo di partita.
        internal static bool Restarting;

        // con la mod bloccata (ProGate) è come se il sim non scrivesse nessun log: gli agganci in fondo non registrano niente
        static ReplayEvidenceJournal Journal(GameplayLogicScript game) => game != null && ProGate.On ? JournalRef(game) : null;

        /// La partita della mod per il log che il sim sta scrivendo adesso (la crea alla prima richiesta).
        internal static MatchFile ForGame(GameplayLogicScript game)
        {
            var journal = Journal(game);
            if (journal == null) return Current != null && Current.Finished ? Current : null;
            if (Current == null || Current.id != journal.Id)
            {
                Current = Store.LoadMatch(journal.Id);
                Current.logName = Path.GetFileName(journal.Path);
                Current.owner ??= Account.UserId; // di chi è collegato quando comincia, anche se poi si collega un altro account
            }
            return Current;
        }

        /// Il punto della partita dove ancorare una nota: righe scritte finora (da 1) e turno.
        internal static (int line, int turn) Now(GameplayLogicScript game)
        {
            int line = Math.Max(1, game.currentCombatLog?.Count ?? 1);
            int turn = game.gsv_CurrentGame != null ? game.gsv_CurrentGame.iTurnNumber : 0;
            return (line, turn);
        }

        /// A ogni fotogramma (GameUi.Tick): il turno più alto visto, per sapere se una partita abbandonata era cominciata.
        /// Il sim azzera il turno prima di buttare via il log, quindi va ricordato prima.
        internal static void Track(GameplayLogicScript game)
        {
            if (ReplayRoom.Active) return; // la Replay Room non è una partita (ReplayRoom.cs)
            if (game.gsv_CurrentGame == null || Journal(game) == null) return;
            var m = ForGame(game);
            if (m == null || m.Finished) return;
            if (game.gsv_CurrentGame.iTurnNumber > m.maxTurn)
            {
                bool started = m.maxTurn < 1;
                m.maxTurn = game.gsv_CurrentGame.iTurnNumber;
                Describe(game, m);
                // la partita è cominciata davvero: il suo file si scrive adesso. Se il sim crasha o viene chiuso di forza a metà,
                // al prossimo avvio RecoverLeftovers la ritrova (prima andava persa: niente sito, e per il coach "senza la mod")
                if (started) Store.SaveMatch(m);
                return;
            }
            Describe(game, m);
        }

        /// Il tipo di partita, come lo sa il sim: Solo v Self; ladder se è una partita OPBounty; lobby privata con codice;
        /// altrimenti la coda pubblica del formato scelto. Una partita OPBounty si riconosce in due modi: dal pannello
        /// OPBounty dentro il sim ha il suo numero (che il sim scrive anche nel log, riga RZ1|META); dal programma OPBounty
        /// (quello di "Play Ranked", che usa Leo) è una lobby privata con il timer, giocata con il programma aperto
        /// (scelta di Leo: una partita con il timer contro un amico, con OPBounty aperto, risulta ladder anche lei).
        /// Si ricontrolla finché la partita non finisce: il numero OPBounty e il timer di chi entra arrivano dopo l'inizio.
        static void Describe(GameplayLogicScript game, MatchFile m)
        {
            int ladder = OPBMatchManager.ActiveServerMatchNo;
            bool looking = false;
            bool solo = game.e_GameStyle == GameStyle.SoloVSelf;
            // quando la rete si chiude (l'avversario esce, o si torna al menu) il sim rimette Solo v Self prima di buttare via il
            // log: una partita multiplayer resta multiplayer (fino alla 0.4.1 diventava "Solo v Self" e per il coach non contava)
            if (solo && m.matchKind != null && m.matchKind != "solo") return;
            bool open = ladder <= 0 && !solo && game.isPrivate && game.isTimerLobby && OPBountyOpen(m, out looking);
            if (looking) return; // la risposta arriva tra un attimo: intanto il tipo resta quello di prima
            bool ranked = ladder > 0 || open;
            string kind = solo ? "solo" : ranked ? "ladder" : game.isPrivate ? "private" : "queue";
            if (kind == m.matchKind && (kind != "ladder" || m.ladderMatch == ladder)) return;
            m.matchKind = kind;
            m.ladderMatch = kind == "ladder" ? ladder : 0;
            m.matchFormat = kind == "solo" || game.eMultiStyle == MultiplayerStyle.Private ? null : FormatName(game);
            Plugin.Log.LogInfo($"tipo di partita: {m.matchKind}{(m.matchFormat != null ? " · " + m.matchFormat : "")}{(m.ladderMatch > 0 ? " · OPBounty " + m.ladderMatch : "")}");
        }

        static string openFor;   // la partita durante la quale il programma OPBounty è stato visto aperto (se poi lo chiudi, vale lo stesso)
        static float nextLook;
        static Task<bool> look;

        // il programma OPBounty è aperto? Si guarda al più ogni 5 secondi, e solo per le lobby private con il timer. In un altro
        // thread, perché l'elenco dei programmi aperti costa 20 ms e più (looking: non si sa ancora)
        static bool OPBountyOpen(MatchFile m, out bool looking)
        {
            looking = false;
            if (openFor == m.id) return true;
            if (look == null)
            {
                if (UnityEngine.Time.realtimeSinceStartup < nextLook) return false;
                nextLook = UnityEngine.Time.realtimeSinceStartup + 5f;
                look = Task.Run(OPBountyRunning);
            }
            looking = !look.IsCompleted;
            if (looking) return false;
            if (look.Result) openFor = m.id;
            look = null;
            return openFor == m.id;
        }

        static bool OPBountyRunning()
        {
            try
            {
                var found = System.Diagnostics.Process.GetProcessesByName("OPBounty");
                foreach (var p in found) p.Dispose();
                return found.Length > 0;
            }
            catch (Exception) { return false; } // non si riesce a guardare i programmi aperti: resta una lobby privata
        }

#if DEVTOOLS
        static MatchFile tested;

        /// Telecomando, "ranked [new]": che tipo sarebbe adesso una lobby privata con il timer (il gioco torna subito com'era).
        internal static string TestRanked(GameplayLogicScript game, bool fresh)
        {
            if (fresh || tested == null) { tested = new MatchFile { id = Guid.NewGuid().ToString("N") }; nextLook = 0; }
            var before = (game.e_GameStyle, game.isPrivate, game.isTimerLobby);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                foreach (GameStyle style in Enum.GetValues(typeof(GameStyle))) if (style != GameStyle.SoloVSelf) { game.e_GameStyle = style; break; }
                game.isPrivate = game.isTimerLobby = true;
                Describe(game, tested);
            }
            finally { (game.e_GameStyle, game.isPrivate, game.isTimerLobby) = before; }
            return $"{tested.matchKind ?? "non si sa ancora"}, {clock.Elapsed.TotalMilliseconds:0.0} ms";
        }
#endif

        // il nome della coda come lo vede il giocatore (dalle traduzioni del sim: Button.Nationals = "OP18", Button.Western = "Standard"…)
        internal static string FormatName(GameplayLogicScript game, MultiplayerStyle? style = null)
        {
            var key = "Button." + (style ?? game.eMultiStyle);
            string name = null;
            try { name = game.tls_Translation != null ? game.tls_Translation.Translate(key) : null; } catch (Exception) { }
            if (string.IsNullOrEmpty(name) || name == "UNTRANSLATED") name = (style ?? game.eMultiStyle).ToString();
            name = name.Replace("<br>", " ").Trim();
            return name.Length > 40 ? name.Substring(0, 40) : name;
        }

        internal static void AddNote(GameplayLogicScript game, int line, int turn, string text)
        {
            var m = ForGame(game);
            if (m == null || string.IsNullOrWhiteSpace(text)) return;
            m.notes.Add(new NoteItem { line = line, turn = turn, text = text.Trim(), createdAt = DateTime.UtcNow.ToString("o") });
            Store.SaveMatch(m); // subito: se il sim si chiude, la nota c'è
            Plugin.Log.LogInfo($"nota salvata (riga {line}, turno {turn}) per {m.id}");
            if (m.Finished) Account.Kick(); // nota scritta a partita finita: va caricata anche lei
        }

        // il sim ha appena salvato il log: se la partita è chiusa (riga RZ1|END scritta) è finita
        internal static void AfterSave(GameplayLogicScript game)
        {
            if (ReplayRoom.Active) return;
            var journal = Journal(game);
            // il file diventa .log quando il sim lo chiude; se la rinomina non riesce resta .partial.log, ma la partita è finita lo stesso
            if (journal != null && SealedRef(game)) Register(game, journal, "finita");
        }

        /// Il sim sta per buttare via il log senza la riga di fine: la partita si registra lo stesso, con il suo .partial.log
        /// (il sito lo accetta, come quelli della cartella AutoSaved), ma solo se vale la pena (vedi in cima).
        internal static void Abandon(GameplayLogicScript game)
        {
            if (ReplayRoom.Active) return;
            var journal = Journal(game);
            if (journal == null) return;
            if (SealedRef(game)) { AfterSave(game); return; }
            var m = ForGame(game);
            if (m == null || m.Finished) return;
            bool worth = m.notes.Count > 0 || (!Restarting && m.maxTurn >= 1);
            if (!worth)
            {
                // un log di 2 righe ("Quits!" nel menu), un mulligan lasciato lì, un pezzo di turno rifatto senza note:
                // se il suo file era già stato scritto (Track), via: al prossimo avvio non deve sembrare una partita rimasta a metà
                Store.ForgetMatch(m);
                return;
            }
            try { journal.Checkpoint(); } catch (Exception) { /* già chiuso: il file sul disco è quello che c'è */ }
            Register(game, journal, Restarting ? "spezzata da un turno rifatto" : "abbandonata");
        }

        /// L'avversario è uscito o la connessione è saltata (GameUi.Tick, bOpponentConnectionLost): il sim spegne la rete e la
        /// partita non può più andare avanti, ma il log lo butta via solo quando torni al menu. Si registra subito, così compare
        /// il riquadro di fine partita (con i tasti del coach) mentre sei ancora sul tavolo. Poi Abandon la trova già registrata.
        static string goneTried;

        internal static void OpponentGone(GameplayLogicScript game)
        {
            if (ReplayRoom.Active) return;
            var journal = Journal(game);
            if (journal == null || SealedRef(game)) return;
            var m = ForGame(game);
            if (m == null || m.Finished || (m.maxTurn < 1 && m.notes.Count == 0)) return; // non era cominciata: ci pensa Abandon
            if (goneTried == m.id) return; // un tentativo solo per partita: se la copia del log non riesce, ci pensa Abandon uscendo
            goneTried = m.id;
            double from = FrameWatch.Now;
            try { journal.Checkpoint(); } catch (Exception) { /* già chiuso: il file sul disco è quello che c'è */ }
            Register(game, journal, "senza fine (avversario uscito o connessione saltata)");
            FrameWatch.Hook("avversario uscito", from);
        }

        static void Register(GameplayLogicScript game, ReplayEvidenceJournal journal, string how)
        {
            var m = ForGame(game);
            if (m == null || m.Finished) return;
            var source = Path.GetFullPath(journal.Path); // relativo alla cartella del sim, che è la cartella di lavoro
            var backup = Path.Combine(Store.Logs, Path.GetFileName(source));
            try
            {
                // il sim può tenere ancora il file aperto in scrittura: si legge in condivisione
                using (var from = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var to = new FileStream(backup, FileMode.Create, FileAccess.Write))
                    from.CopyTo(to);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("copia del log non riuscita: " + e.Message);
                return;
            }
            m.logName = Path.GetFileName(source);
            m.backup = backup;
            m.finishedAt = DateTime.UtcNow.ToString("o");
            m.owner ??= Account.UserId;
            CoachStore.OnRegistered(m, source); // il riassunto per l'Event Coach (esito, leader, turni), dalla copia
            Store.SaveMatch(m);
            Plugin.Log.LogInfo($"partita {how}: {m.logName}, {m.matchKind ?? "tipo ?"}{(m.matchFormat != null ? " · " + m.matchFormat : "")}, {(m.game != null ? $"esito {m.game.result}, T{m.game.turns}, " : "")}{m.notes.Count} note, copia in {backup}");
            Account.Kick();
        }

        /// All'avvio: le partite con note rimaste a metà (sim crashato) si cercano nella cartella dei log del sim e si registrano.
        internal static void RecoverLeftovers()
        {
            // un altro sim è aperto: una partita "rimasta a metà" può essere quella che lui sta giocando adesso (dal turno 1 il
            // suo file c'è già). Non si tocca: si recupera al prossimo avvio
            if (System.Diagnostics.Process.GetProcessesByName("OPTCGSim").Length > 1) return;
            var dir = Path.GetFullPath(Path.Combine("CombatLogs", "AutoSaved"));
            foreach (var m in Store.Unfinished())
            {
                var partial = Path.Combine(dir, m.logName);
                var closed = Path.Combine(dir, m.logName.Replace(".partial.log", ".log"));
                var source = File.Exists(closed) ? closed : partial;
                if (!File.Exists(source))
                {
                    // cancellato (es. aggiornamento del sim): le note restano nel file della mod; senza note il file non serve più
                    if (m.notes.Count == 0) Store.ForgetMatch(m);
                    continue;
                }
                var backup = Path.Combine(Store.Logs, Path.GetFileName(source));
                try { File.Copy(source, backup, true); }
                catch (Exception e) { Plugin.Log.LogWarning("recupero di " + m.logName + ": " + e.Message); continue; }
                m.logName = Path.GetFileName(source);
                m.backup = backup;
                m.finishedAt = DateTime.UtcNow.ToString("o");
                Store.SaveMatch(m);
                Plugin.Log.LogInfo($"partita recuperata: {m.logName}, {m.notes.Count} note");
            }
        }

        internal static void OnReset()
        {
            Current = null;
            Generation++;
        }
    }

    [HarmonyPatch(typeof(GameplayLogicScript), "SaveMyLogLines")]
    static class AfterSaveLog
    {
        static void Postfix(GameplayLogicScript __instance)
        {
            double from = FrameWatch.Now;
            try { Match.AfterSave(__instance); }
            catch (Exception e) { Plugin.Log.LogWarning("fine partita: " + e.Message); }
            FrameWatch.Hook("fine partita", from);
        }
    }

    // il sim butta via il log (partita nuova, rivincita, Back to Main, turno rifatto): prima si registra quello che c'era
    [HarmonyPatch(typeof(GameplayLogicScript), "ReplaySync_Reset")]
    static class OnLogReset
    {
        static void Prefix(GameplayLogicScript __instance)
        {
            double from = FrameWatch.Now;
            try
            {
                if (ReplayRoom.Active) return; // la Replay Room smonta il suo tavolo: non c'era nessuna partita
                Match.Abandon(__instance);
                Match.OnReset();
            }
            catch (Exception e) { Plugin.Log.LogWarning("partita nuova: " + e.Message); }
            finally { FrameWatch.Hook("partita lasciata", from); }
        }
    }

    // "Restart this turn" e le frecce dei turni: il sim ricarica il turno e ricomincia un log nuovo
    [HarmonyPatch(typeof(GameplayLogicScript), "GameStateStepTurnDirection")]
    static class OnTurnRestart
    {
        static void Prefix() => Match.Restarting = true;
        static Exception Finalizer(Exception __exception)
        {
            Match.Restarting = false; // anche se il sim va in errore; l'errore resta suo
            return __exception;
        }
    }

    // si chiude il sim (o la scena): una partita a metà si registra prima che il sim butti via il suo log
    [HarmonyPatch(typeof(GameplayLogicScript), "OnDestroy")]
    static class OnGameDestroyed
    {
        static void Prefix(GameplayLogicScript __instance)
        {
            try { Match.Abandon(__instance); }
            catch (Exception e) { Plugin.Log.LogWarning("chiusura della partita: " + e.Message); }
        }
    }

    [HarmonyPatch(typeof(GameplayLogicScript), "OnApplicationQuit")]
    static class OnSimQuit
    {
        static void Prefix(GameplayLogicScript __instance)
        {
            try { Match.Abandon(__instance); } // si carica al prossimo avvio
            catch (Exception e) { Plugin.Log.LogWarning("chiusura del sim: " + e.Message); }
        }
    }
}
