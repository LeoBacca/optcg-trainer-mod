// Una partita della mod, com'è scritta in matches\<id>.json, e la regola «questa partita si carica con questo account?».
// Niente Unity e niente disco: la regola si prova da sola (tools\pro-test). I file li legge e li scrive Store.cs, con il sito
// parla Account.cs.
//
// Una partita, con le sue note, è dell'account con cui è stata giocata (owner). Se si collega un altro account resta sul PC, e
// riparte da sola quando torna il suo: non si carica mai sull'altro e non si cancella mai.
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;

namespace OPTCGTrainer
{
    class NoteItem
    {
        public int line;       // quante righe aveva scritto il sim quando hai aperto la nota (righe da 1, come sul sito)
        public int turn;
        public string text;
        public string createdAt;
        public bool uploaded;
    }

    class MatchFile
    {
        public string id;
        public string logName;
        public string backup;       // percorso della copia in logs\
        public string finishedAt;
        public string owner;        // di che account è: l'id che dà GET /api/me (il nickname si può cambiare; null = non si sa ancora)
        public string replayId;     // sul sito, quando caricata
        public string site;         // il sito dove sta replayId (se la mod passa a un altro sito, lì va ricaricata)
        public string uploadError;  // il sito l'ha rifiutata (es. partita troppo corta): non si riprova
        public int maxTurn;         // il turno più alto visto giocando (una partita abbandonata al mulligan non si carica)
        public string matchKind;    // ladder (OPBounty) · queue (coda pubblica) · private (lobby con codice) · solo
        public string matchFormat;  // il nome della coda come lo vedi nel menu (Standard, OP18…), se c'è
        public int ladderMatch;     // il numero della partita OPBounty, per le partite di ladder
        public List<NoteItem> notes = new List<NoteItem>();
        public GameSummary game;    // il riassunto per l'Event Coach (esito, leader, turni…), letto dalla copia del log
        public string coachMood, coachOppSkill, coachNote; // private journal, kept apart from shareable replay notes

        [JsonIgnore] public bool Finished => !string.IsNullOrEmpty(backup);
        [JsonIgnore] public int PendingNotes => notes.Count(n => !n.uploaded);

        // manca qualcosa su questo sito: il log o delle note. Se è caricata su un altro sito (es. quello di prova) resta di quel
        // sito, non si ricarica qui da sola
        bool Waits(string toSite) => uploadError == null && (replayId == null || (site == toSite && PendingNotes > 0));

        /// Si carica adesso, su questo sito e con questo account? user: il suo id, null finché il sito non l'ha detto (e intanto
        /// non si carica niente).
        internal bool GoesTo(string toSite, string user) => Finished && owner != null && owner == user && Waits(toSite);

        /// È di un altro account: aspetta che torni il suo.
        internal bool OfAnother(string user) => owner != null && user != null && owner != user;

        /// Le partite senza un proprietario (registrate prima della 0.8.0) diventano di questo account. Restituisce quelle da
        /// salvare: solo quelle a cui manca qualcosa, le altre non partono più (e riscriverne centinaia fermerebbe il sim).
        internal static List<MatchFile> Adopt(IEnumerable<MatchFile> all, string toSite, string user)
        {
            // senza logName è un file che non si è riusciti a leggere: non si tocca (salvarlo lo svuoterebbe)
            var mine = all.Where(m => m.owner == null && m.logName != null && m.Waits(toSite)).ToList();
            foreach (var m in mine) m.owner = user;
            return mine;
        }
    }
}
