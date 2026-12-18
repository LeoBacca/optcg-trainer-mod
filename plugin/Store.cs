// I file della mod, tutti in %LOCALAPPDATA%\OPTCGTrainer (fuori dalla cartella del sim: il suo aggiornamento cancella
// tutto quello che trova lì dentro, CombatLogs compresi).
//   account.json             il collegamento al sito: indirizzo, token del dispositivo, nickname, id dell'account
//   pro.json                 l'ultima risposta del sito alla domanda «questo account è Pro?», firmata (ProRule.cs)
//   matches\<id>.json        una partita: il suo log, le note scritte giocando, di che account è, dove è caricata (MatchFile.cs)
//   logs\<nome del log>      la copia di ogni log finito
//   coach.json               l'Event Coach: l'evento, l'archivio, i log di CombatLogs\AutoSaved letti dalla mod (CoachStore.cs)
// <id> è l'Id del ReplayEvidenceJournal del sim: resta uguale quando il file passa da .partial.log a .log.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;

namespace OPTCGTrainer
{
    class AccountFile
    {
        public string site;
        public string token;
        public string nickname;
        public string userId;   // l'id dell'account sul sito; null finché GET /api/me non l'ha detto (Account.Identify)
        public string linkedAt;
    }

    static class Store
    {
        // con il telecomando delle prove acceso la mod usa una cartella tutta sua: le prove non toccano mai il collegamento
        // e le partite dell'installazione vera (si decide alla prima richiesta, dopo DevCommands.Init)
        static string root;
        internal static string Root => root ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            DevCommands.Enabled ? "OPTCGTrainer-prova" : "OPTCGTrainer");
        internal static string Logs => Dir("logs");
        static string Matches => Dir("matches");
        static string AccountPath => Path.Combine(Root, "account.json");
        static string ProPath => Path.Combine(Root, "pro.json");

        static string Dir(string name)
        {
            var dir = Path.Combine(Root, name);
            Directory.CreateDirectory(dir);
            return dir;
        }

        internal static T Load<T>(string path) where T : class
        {
            try
            {
                if (File.Exists(path)) return JsonConvert.DeserializeObject<T>(File.ReadAllText(path));
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("file illeggibile, lo ignoro: " + path + " (" + e.Message + ")");
            }
            return null;
        }

        // si scrive in un file accanto e poi lo si mette al posto giusto: se il sim si chiude a metà, il file vecchio resta intero
        internal static void Save(string path, object value)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)); // il primo file della mod (il collegamento) può arrivare prima della cartella
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonConvert.SerializeObject(value, Formatting.Indented));
            if (!File.Exists(path)) { File.Move(tmp, path); return; }
            try { File.Replace(tmp, path, null); }
            catch (Exception) { File.Copy(tmp, path, true); File.Delete(tmp); } // dischi o cartelle dove Replace non va
        }

        internal static AccountFile LoadAccount() => Load<AccountFile>(AccountPath);
        internal static void SaveAccount(AccountFile a) => Save(AccountPath, a);
        internal static void ForgetAccount() { foreach (var path in new[] { AccountPath, ProPath }) if (File.Exists(path)) File.Delete(path); }
        internal static ProAnswer LoadPro() => Load<ProAnswer>(ProPath);
        internal static void SavePro(ProAnswer a) => Save(ProPath, a);

        // una partita è un oggetto solo per tutta la mod: lo schermo e il caricamento in sottofondo vedono le stesse modifiche
        static readonly Dictionary<string, MatchFile> cache = new Dictionary<string, MatchFile>();

        internal static MatchFile LoadMatch(string id)
        {
            if (!cache.TryGetValue(id, out var m))
            {
                m = Load<MatchFile>(MatchPath(id)) ?? new MatchFile { id = id };
                m.id = id;
                cache[id] = m;
            }
            return m;
        }

        internal static void SaveMatch(MatchFile m) => Save(MatchPath(m.id), m);

        /// Via il file di una partita che non vale la pena tenere (se c'è).
        internal static void ForgetMatch(MatchFile m)
        {
            cache.Remove(m.id);
            try { File.Delete(MatchPath(m.id)); }
            catch (Exception e) { Plugin.Log.LogWarning("file della partita non cancellato: " + e.Message); }
        }
        static string MatchPath(string id) => Path.Combine(Matches, Safe(id) + ".json");

        /// Le partite finite che hanno ancora qualcosa da caricare (il log o delle note) con questo account, dalla più vecchia.
        internal static List<MatchFile> ToUpload(string site, string user) =>
            AllMatches().Where(m => m.GoesTo(site, user)).OrderBy(m => m.finishedAt).ToList();

        /// Tutte le partite che la mod conosce (finite o no).
        internal static List<MatchFile> AllMatches() =>
            Directory.GetFiles(Matches, "*.json").Select(f => LoadMatch(Path.GetFileNameWithoutExtension(f))).ToList();

        /// Le partite rimaste a metà (il sim si è chiuso o è crashato prima che la mod le registrasse).
        internal static List<MatchFile> Unfinished()
        {
            var list = new List<MatchFile>();
            foreach (var file in Directory.GetFiles(Matches, "*.json"))
            {
                var m = LoadMatch(Path.GetFileNameWithoutExtension(file));
                if (!m.Finished && m.logName != null) list.Add(m);
            }
            return list;
        }

        static string Safe(string id) => new string(id.Where(c => char.IsLetterOrDigit(c) || c == '-').ToArray());
    }
}
