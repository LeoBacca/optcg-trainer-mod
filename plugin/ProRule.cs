// La regola del blocco (scelta di Leo, 2026-12-18): la mod funziona solo collegata a un account OPTCG Trainer Pro.
// Qui c'è solo la regola: niente Unity e l'ora la passa chi chiama, così si prova da sola (tools\pro-test).
// Chi domanda al sito, chi accende e chi spegne la mod sta in ProGate.cs.
using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json.Linq;

namespace OPTCGTrainer
{
    /// L'ultima risposta buona del sito alla domanda «questo account è Pro?» (pro.json, accanto ad account.json). Le ore sono UTC.
    class ProAnswer
    {
        public bool isPro;
        public DateTime? until;     // quando finisce l'accesso (proAccessUntil del sito); null = una fine non c'è o non si sa
        public DateTime checkedAt;  // l'ora di questo PC quando il sito ha risposto
        public string sign;         // la firma: un file cambiato a mano, o di un altro account, non vale
    }

    enum ProState
    {
        NotLinked,  // nessun account collegato
        NotPro,     // il sito ha detto che l'account non è Pro
        Unknown,    // serve una risposta nuova: mai avuta, troppo vecchia, o l'accesso che diceva è finito
        Unlocked,
    }

    static class ProRule
    {
        internal static readonly TimeSpan MaxAge = TimeSpan.FromDays(7);    // quanto vale una risposta senza rete
        internal static readonly TimeSpan Every = TimeSpan.FromHours(6);    // ogni quanto si richiede, a sim aperto
        internal static readonly TimeSpan Retry = TimeSpan.FromMinutes(5);  // ogni quanto si riprova se il sito non risponde
        internal static readonly TimeSpan RetryPaused = TimeSpan.FromSeconds(30); // lo stesso, ma con la mod ferma ad aspettarlo
        // l'orologio del PC può essere stato rimesso a posto di poco: più avanti di così una risposta «dal futuro» non vale
        internal static readonly TimeSpan Slack = TimeSpan.FromHours(1);

        /// Sbloccata solo se è collegata, all'ultima risposta era Pro, l'accesso non è finito e la risposta ha meno di 7 giorni.
        internal static ProState State(bool linked, ProAnswer last, DateTime now)
        {
            if (!linked) return ProState.NotLinked;
            if (last == null || now - last.checkedAt >= MaxAge || last.checkedAt - now > Slack) return ProState.Unknown;
            if (!last.isPro) return ProState.NotPro;
            return last.until <= now ? ProState.Unknown : ProState.Unlocked;
        }

        /// È ora di richiedere al sito? Ogni 6 ore dall'ultima risposta, e subito quando scatta la fine dell'accesso. Se il sito
        /// non risponde si riprova ogni 5 minuti, o ogni 30 secondi da bloccata. triedAt = l'ultima domanda, riuscita o no.
        internal static bool Due(ProAnswer last, DateTime triedAt, DateTime now)
        {
            bool ended = last != null && last.isPro && last.until <= now;
            if (ended && triedAt < last.until) return true;
            var retry = State(true, last, now) == ProState.Unlocked ? Retry : RetryPaused;
            if (now >= triedAt && now - triedAt < retry) return false;
            return last == null || ended || now - last.checkedAt >= Every || now < last.checkedAt;
        }

        /// La risposta di GET /api/me, già firmata; null se non dice se l'account è Pro (errore, manutenzione, la pagina di un altro).
        internal static ProAnswer Read(int status, JObject body, string key, DateTime now)
        {
            if (status != 200 || !(body?["user"] is JObject user) || user["isPro"]?.Type != JTokenType.Boolean) return null;
            var answer = new ProAnswer { isPro = (bool)user["isPro"], until = Utc(user["proAccessUntil"]), checkedAt = now };
            // il sito ha appena detto «è Pro»: se per questo PC l'accesso è già finito, è il suo orologio ad andare avanti (chi paga
            // non deve restare fuori per questo). Vale fino alla prossima domanda
            if (answer.isPro && answer.until <= now) answer.until = now + Every;
            answer.sign = Sign(answer, key);
            return answer;
        }

        /// L'id dell'account, nella stessa risposta; null se non c'è. Dice di chi sono le partite (MatchFile.owner).
        internal static string UserId(JObject body)
        {
            var id = (body?["user"] as JObject)?["id"];
            return (id?.Type == JTokenType.String || id?.Type == JTokenType.Integer) && id.ToString() != "" ? id.ToString() : null;
        }

        /// Il file salvato, se nessuno l'ha toccato ed è di questo collegamento; se no null, come se il sito non avesse mai risposto.
        internal static ProAnswer Trusted(ProAnswer saved, string key) => saved != null && saved.sign == Sign(saved, key) ? saved : null;

        // Newtonsoft legge da solo le date ISO; una data che non si capisce vale come «nessuna fine» (decide isPro)
        static DateTime? Utc(JToken t)
        {
            if (t?.Type == JTokenType.Date) return ((DateTime)t).ToUniversalTime();
            return t?.Type == JTokenType.String && DateTime.TryParse((string)t, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var d) ? d : (DateTime?)null;
        }

        // non è una cassaforte (chi apre il dll la chiave la trova): basta che cambiare il file a mano non serva a niente
        static string Sign(ProAnswer a, string key)
        {
            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes("OPTCG Trainer pro.json|" + key));
            return Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes($"{a.isPro}|{a.until?.Ticks}|{a.checkedAt.Ticks}")));
        }
    }
}
