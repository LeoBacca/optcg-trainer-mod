// L'elenco della Replay Room, la parte che legge i log (ReplayLibrary.cs è lo schermo). Gira in un altro thread: niente Unity e niente
// strutture della mod, solo file. Un log già letto e non cambiato non si rilegge più, nemmeno dopo un riavvio del sim: quello che serve
// all'elenco resta in replay-index.json, nella cartella della mod (Store.Root). È solo una memoria: si può cancellare, si rifà da sola.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace OPTCGTrainer
{
    /// Quello che l'elenco sa di un log solo leggendolo. Vale finché il file ha la stessa dimensione e la stessa data di modifica.
    sealed class LogFacts
    {
        public long size, ticks;
        public string hash;             // SHA-256 del file, in maiuscolo
        public string myLeader, myLeaderName, oppLeader, oppLeaderName, myName, oppName;
        public string result;           // w · l · o
        public int turns, first;
        public string kind, format;     // kind: null = multiplayer, non si sa se queue o private
        public bool solo;
        public bool moves;              // c'è almeno una mossa (ReplayLog.HasMoves)
    }

    sealed class LogIndexFile
    {
        public int v;
        public Dictionary<string, LogFacts> logs = new Dictionary<string, LogFacts>(StringComparer.OrdinalIgnoreCase); // per percorso intero
    }

    /// Una riga dell'elenco, senza quello che si sa solo nel thread di Unity (nomi dei leader, partita della mod, link pubblici).
    sealed class LogRow
    {
        public FileInfo file;           // la copia che si apre
        public List<FileInfo> copies;   // tutte le copie di questa partita, nelle varie cartelle
        public string id;               // l'id nel nome del file, null se il nome non è quello del sim
        public DateTime date;
        public bool fromShared, hasNotes;
        public LogFacts facts;
    }

    /// Una lettura delle cartelle dei log. Le righe escono già in ordine, dalla più nuova. Ce n'è una alla volta (ReplayLibrary.StartScan):
    /// la memoria la tocca solo lei.
    sealed class LogScan
    {
        // sale se cambia LogFacts o come si legge; dentro c'è anche la versione del riassunto (GameLog.Summarize)
        const int Version = 2000 + GameSummary.Current;
        static LogIndexFile memory;
        static bool unsaved; // c'è qualcosa che sul disco non c'è ancora: se il salvataggio non riesce ci riprova anche la lettura dopo

        readonly List<(string path, bool isShared)> dirs;
        readonly string notesDir, indexPath;
        readonly ConcurrentQueue<LogRow> rows = new ConcurrentQueue<LogRow>();
        readonly ConcurrentQueue<string> problems = new ConcurrentQueue<string>();
        readonly Stopwatch sinceSave = Stopwatch.StartNew();
        volatile bool stop;
        volatile int done, total;
        bool saveFailed;
        Task task;

        internal LogScan(List<(string path, bool isShared)> dirs, string notesDir, string indexPath)
        {
            this.dirs = dirs;
            this.notesDir = notesDir;
            this.indexPath = indexPath;
        }

#if DEVTOOLS
        internal static int Slow; // per le prove: quanto aspettare dopo ogni log (telecomando, "perf slowscan <ms>")
#endif

        internal int Done => done;
        internal int Total => total;        // 0 finché non si sa quanti sono
        internal bool Stopped => stop;
        internal bool Finished => task.IsCompleted && rows.IsEmpty;
        internal void Start() => task = Task.Run(Run);
        /// Si ferma al prossimo log; quello che ha già letto resta in memoria, la lettura dopo riparte da lì.
        internal void Stop() => stop = true;
        internal bool TryTake(out LogRow row) => rows.TryDequeue(out row);
        internal bool TryTakeProblem(out string text) => problems.TryDequeue(out text);

        void Run()
        {
            try { Scan(); }
            catch (Exception e) { problems.Enqueue("lettura dell'elenco: " + e); }
            if (unsaved) Save(); // le ultime lette, anche se ci si è fermati a metà
        }

        void Scan()
        {
            if (memory == null)
            {
                var old = Store.Load<LogIndexFile>(indexPath); // rovinato: null, si rifà
                memory = new LogIndexFile { v = Version };
                if (old?.logs != null && old.v == Version)
                    foreach (var kv in old.logs) if (kv.Value?.hash != null) memory.logs[kv.Key] = kv.Value;
            }

            var games = new Dictionary<string, LogRow>(StringComparer.OrdinalIgnoreCase);
            var seenDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seenFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (path, isShared) in dirs)
            {
                if (string.IsNullOrEmpty(path) || !seenDirs.Add(path)) continue;
                try
                {
                    var dir = new DirectoryInfo(path);
                    if (!dir.Exists) continue;
                    foreach (var f in dir.GetFiles("*.log"))
                    {
                        if (stop) return;
                        seenFiles.Add(f.FullName);
                        // Imported logs can share a filename without being the same game.
                        string key = GameLog.ParseName(f.Name, out var id, out _) ? id : f.Name + "|" + (HashOf(f) ?? f.FullName);
                        if (!games.TryGetValue(key, out var row))
                        {
                            games[key] = new LogRow { file = f, id = id, copies = new List<FileInfo> { f }, fromShared = isShared };
                            continue;
                        }
                        row.copies.Add(f);
                        row.fromShared |= isShared;
                        bool partial = Partial(f), had = Partial(row.file);
                        if ((had && !partial) || (had == partial && f.LastWriteTimeUtc > row.file.LastWriteTimeUtc)) { row.file = f; row.id = id; }
                    }
                }
                catch (Exception e) { problems.Enqueue("cartella non letta, " + path + ": " + e.Message); }
            }
            foreach (var gone in memory.logs.Keys.Where(p => !seenFiles.Contains(p)).ToList()) { memory.logs.Remove(gone); unsaved = true; }

            foreach (var row in games.Values) row.date = GameDate(row.file);
            total = games.Count;
            foreach (var row in games.Values.OrderByDescending(r => r.date).ThenBy(r => r.file.Name, StringComparer.OrdinalIgnoreCase))
            {
                if (stop) return;
                try
                {
                    row.facts = Facts(row.file);
                    // il sim lascia in AutoSaved anche log di due righe («Quits!» nel menu): non c'è niente da rivedere, niente riga
                    if (row.facts.moves)
                    {
                        row.hasNotes = HasNotes(row.facts.hash);
                        rows.Enqueue(row);
                    }
                }
                catch (Exception e) { problems.Enqueue("log saltato, " + row.file.Name + ": " + e.Message); }
                done++;
#if DEVTOOLS
                if (Slow > 0) System.Threading.Thread.Sleep(Slow);
#endif
                if (unsaved && sinceSave.Elapsed.TotalSeconds > 5) Save(); // se il sim si chiude a metà non si ricomincia da capo
            }
        }

        // Disco pieno, un antivirus, un altro sim che scrive lo stesso file: l'elenco va avanti lo stesso, è solo una memoria
        void Save()
        {
            sinceSave.Restart();
            try { Store.Save(indexPath, memory); unsaved = false; }
            catch (Exception e)
            {
                if (!saveFailed) problems.Enqueue("replay-index.json non salvato: " + e.Message);
                saveFailed = true;
            }
        }

        static bool Partial(FileInfo f) => f.Name.EndsWith(".partial.log", StringComparison.OrdinalIgnoreCase);

        string HashOf(FileInfo file)
        {
            try { return Facts(file).hash; }
            catch (Exception) { return null; } // la riga di questo file dirà cosa non va
        }

        LogFacts Facts(FileInfo file)
        {
            long size = file.Length, ticks = file.LastWriteTimeUtc.Ticks;
            if (memory.logs.TryGetValue(file.FullName, out var known) && known.size == size && known.ticks == ticks) return known;
            var facts = Read(file);
            facts.size = size;
            facts.ticks = ticks;
            memory.logs[file.FullName] = facts;
            unsaved = true;
            return facts;
        }

        static LogFacts Read(FileInfo file)
        {
            byte[] bytes;
            // in condivisione: intanto il sim deve poter scrivere, rinominare e cancellare i suoi log
            using (var from = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var to = new MemoryStream((int)from.Length))
            {
                from.CopyTo(to);
                bytes = to.ToArray();
            }
            string hash;
            using (var sha = SHA256.Create()) hash = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "");
            string text = Encoding.UTF8.GetString(bytes);
            var lines = text.Replace("\r\n", "\n").Split('\n');
            var s = GameLog.Summarize(file.Name, lines);
            var head = ReplayLog.Header(lines);

            int turns = s.turns;
            if (turns <= 0)
            {
                var beats = ReplayLog.Parse(text).Beats;
                if (beats.Count > 0) turns = beats[beats.Count - 1].turn;
            }
            bool solo = s.noNames || (string.IsNullOrEmpty(head.Names[1]) && string.IsNullOrEmpty(head.Names[2]));
            return new LogFacts
            {
                hash = hash,
                myLeader = !string.IsNullOrEmpty(s.myLeader) ? s.myLeader : head.Leaders[1],
                oppLeader = !string.IsNullOrEmpty(s.oppLeader) ? s.oppLeader : head.Leaders[2],
                myLeaderName = s.myLeaderName,
                oppLeaderName = s.oppLeaderName,
                myName = head.Names[1],
                oppName = head.Names[2],
                result = s.result == "w" || s.result == "l" ? s.result : head.Winner == 1 ? "w" : head.Winner == 2 ? "l" : "o",
                turns = turns,
                first = s.first,
                kind = !string.IsNullOrEmpty(s.kind) ? s.kind : s.ladderMatch > 0 ? "ladder" : solo ? "solo" : null,
                format = s.format,
                solo = solo,
                moves = head.HasMoves,
            };
        }

        // le note scritte nella Replay Room: si guardano ogni volta, cambiano senza che cambi il log
        bool HasNotes(string hash)
        {
            var file = Path.Combine(notesDir, hash + ".json");
            if (!File.Exists(file)) return false;
            try
            {
                string text = File.ReadAllText(file).Trim();
                return text.Length > 2 && text != "{}";
            }
            catch (IOException) { return false; }
        }

        static DateTime GameDate(FileInfo file)
        {
            if (GameLog.ParseName(file.Name, out _, out var started)) return started.ToLocalTime();
            string name = Path.GetFileNameWithoutExtension(file.Name);
            if (name.Length >= 10 && DateTime.TryParseExact(name.Substring(name.Length - 10), "yyyy-MM-dd",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) return date;
            return file.LastWriteTime;
        }
    }
}
