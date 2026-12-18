// Prova della regola del blocco (plugin/ProRule.cs), senza il sim e con l'ora finta. Esce con 1 se una prova non va.
using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using OPTCGTrainer;

static class Program
{
    static int failed, passed;

    static void Eq<T>(string what, T got, T want)
    {
        bool ok = EqualityComparer<T>.Default.Equals(got, want);
        if (ok) passed++; else failed++;
        Console.WriteLine((ok ? "  ok   " : "  NO   ") + what + (ok ? "" : $"  →  {got} invece di {want}"));
    }

    const string Key = "https://optcgtrainer.com|token-di-prova";
    static readonly DateTime T0 = new DateTime(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc);

    // quello che risponde GET /api/me (gli altri campi dell'utente non servono)
    static JObject Me(string user) => JObject.Parse("{\"user\":" + user + "}");
    static JObject Pro(string until) => Me("{\"id\":\"abc\",\"nickname\":\"Leo\",\"isPro\":true,\"plan\":\"free\",\"promoUntil\":null,\"proAccessUntil\":" + until + "}");
    static ProAnswer Read(JObject body, int status = 200) => ProRule.Read(status, body, Key, T0);
    static ProState After(ProAnswer a, TimeSpan later) => ProRule.State(true, a, T0 + later);

    // il giro vero: Store.Save scrive, (qualcuno cambia il testo), Store.Load rilegge, ProRule.Trusted controlla
    static ProAnswer Disk(ProAnswer a, Func<string, string> touch = null, string key = Key)
    {
        var text = JsonConvert.SerializeObject(a, Formatting.Indented);
        var changed = touch == null ? text : touch(text);
        if (touch != null && changed == text) throw new Exception("la prova non ha cambiato il file:\n" + text);
        return ProRule.Trusted(JsonConvert.DeserializeObject<ProAnswer>(changed), key);
    }

    static int Main()
    {
        TimeSpan now = TimeSpan.Zero, day = TimeSpan.FromDays(1), second = TimeSpan.FromSeconds(1);

        Console.WriteLine("la regola");
        var endless = Read(Pro("null"));
        Eq("Pro senza una fine (admin, Lifetime): sbloccata", After(endless, now), ProState.Unlocked);
        Eq("senza account collegato: bloccata, anche con una risposta buona", ProRule.State(false, endless, T0), ProState.NotLinked);
        Eq("mai avuta una risposta: bloccata", ProRule.State(true, null, T0), ProState.Unknown);
        var promo = Read(Pro("\"2026-12-20T22:59:00.000Z\""));
        Eq("Pro fino al 20: il 18 è sbloccata", After(promo, now), ProState.Unlocked);
        Eq("un secondo prima della fine: sbloccata", ProRule.State(true, promo, new DateTime(2026, 12, 20, 22, 58, 59, DateTimeKind.Utc)), ProState.Unlocked);
        Eq("alla fine: bloccata", ProRule.State(true, promo, new DateTime(2026, 12, 20, 22, 59, 0, DateTimeKind.Utc)), ProState.Unknown);
        Eq("dopo la fine, senza rete: bloccata", After(promo, 5 * day), ProState.Unknown);
        Eq("accesso già finito quando risponde: bloccata", After(Read(Pro("\"2026-12-18T11:59:59.000Z\"")), now), ProState.Unknown);
        var free = Read(Me("{\"id\":\"abc\",\"isPro\":false,\"proAccessUntil\":null}"));
        Eq("non Pro: bloccata", After(free, now), ProState.NotPro);
        Eq("non Pro con una data nel futuro: decide isPro", After(Read(Me("{\"isPro\":false,\"proAccessUntil\":\"2027-12-20T22:59:00.000Z\"}")), now), ProState.NotPro);

        Console.WriteLine("senza rete");
        Eq("dopo 6 giorni, 23 ore e 59 minuti: sbloccata", After(endless, 7 * day - TimeSpan.FromMinutes(1)), ProState.Unlocked);
        Eq("dopo 7 giorni: bloccata", After(endless, 7 * day), ProState.Unknown);
        Eq("dopo 30 giorni: bloccata", After(endless, 30 * day), ProState.Unknown);
        Eq("la fine dell'accesso vale prima dei 7 giorni", After(promo, 3 * day), ProState.Unknown);
        Eq("orologio del PC rimesso indietro di mezz'ora: sbloccata", After(endless, TimeSpan.FromMinutes(-30)), ProState.Unlocked);
        Eq("una risposta data «fra un mese» (orologio spostato in avanti e poi rimesso): bloccata", After(endless, -30 * day), ProState.Unknown);

        Console.WriteLine("la risposta del sito");
        Eq("il sito di oggi, senza proAccessUntil: sbloccata", After(Read(Me("{\"id\":\"abc\",\"nickname\":\"Leo\",\"isPro\":true,\"plan\":\"pro\",\"proUntil\":null}")), now), ProState.Unlocked);
        Eq("proAccessUntil si legge in UTC", Read(Pro("\"2026-12-20T22:59:00.000Z\"")).until, new DateTime(2026, 12, 20, 22, 59, 0, DateTimeKind.Utc));
        Eq("anche con un fuso scritto", Read(Pro("\"2026-12-20T23:59:00+01:00\"")).until, new DateTime(2026, 12, 20, 22, 59, 0, DateTimeKind.Utc));
        Eq("anche solo il giorno", Read(Pro("\"2026-12-20\"")).until, new DateTime(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc));
        foreach (var strange in new[] { "\"presto\"", "\"\"", "12", "{}", "[]", "false" })
            Eq("proAccessUntil " + strange + " vale come nessuna fine", Read(Pro(strange)).until, null);
        Eq("user null: non è una risposta", Read(Me("null")), null);
        Eq("senza isPro: non è una risposta", Read(Me("{\"id\":\"abc\"}")), null);
        Eq("isPro che non è vero o falso: non è una risposta", Read(Me("{\"isPro\":\"true\"}")), null);
        Eq("una pagina che non è del sito: non è una risposta", Read(new JObject()), null);
        Eq("senza corpo: non è una risposta", Read(null), null);
        foreach (var status in new[] { 0, -1, 401, 403, 404, 429, 500, 502 })
            Eq("stato " + status + ": non è una risposta", Read(Pro("null"), status), null);

        Console.WriteLine("il file salvato");
        Eq("riletto com'era: sbloccata", After(Disk(endless), now), ProState.Unlocked);
        Eq("riletto con la fine dell'accesso: la stessa ora", Disk(promo).until, promo.until);
        Eq("riletto con l'ora del controllo al decimo di microsecondo",
            Disk(ProRule.Read(200, Pro("null"), Key, T0.AddTicks(1234567))).checkedAt, T0.AddTicks(1234567));
        Eq("non Pro cambiato in Pro a mano: non vale", Disk(free, t => t.Replace("\"isPro\": false", "\"isPro\": true")), null);
        Eq("fine dell'accesso spostata: non vale", Disk(promo, t => t.Replace("2026-12-20", "2036-12-20")), null);
        Eq("fine dell'accesso tolta: non vale", Disk(promo, t => t.Replace("\"2026-12-20T22:59:00Z\"", "null")), null);
        Eq("ora del controllo spostata avanti: non vale", Disk(endless, t => t.Replace("2026-12-18T12", "2026-12-24T12")), null);
        Eq("firma tolta: non vale", Disk(endless, t => t.Replace(endless.sign, "")), null);
        Eq("firma mancante: non vale", ProRule.Trusted(new ProAnswer { isPro = true, checkedAt = T0 }, Key), null);
        Eq("il file di un altro collegamento: non vale", Disk(endless, key: "https://optcgtrainer.com|un-altro-token"), null);
        Eq("lo stesso token su un altro sito: non vale", Disk(endless, key: "http://127.0.0.1:8842|token-di-prova"), null);
        Eq("nessun file: nessuna risposta", ProRule.Trusted(null, Key), null);
        Eq("e senza una risposta che vale è bloccata", After(Disk(free, t => t.Replace("\"isPro\": false", "\"isPro\": true")), now), ProState.Unknown);

        Console.WriteLine("quando si richiede");
        bool Due(ProAnswer a, TimeSpan tried, TimeSpan at) => ProRule.Due(a, T0 + tried, T0 + at);
        var min = TimeSpan.FromMinutes(1);
        var hour = TimeSpan.FromHours(1);
        Eq("appena avuta la risposta: no", Due(endless, now, second), false);
        Eq("dopo 5 ore e 59 minuti: no", Due(endless, now, 6 * hour - min), false);
        Eq("dopo 6 ore: sì", Due(endless, now, 6 * hour), true);
        Eq("anche per chi non è Pro, ogni 6 ore", Due(free, now, 6 * hour), true);
        Eq("il sito non ha risposto un minuto fa: no", Due(endless, 6 * hour, 6 * hour + min), false);
        Eq("il sito non ha risposto 5 minuti fa: sì", Due(endless, 6 * hour, 6 * hour + 5 * min), true);
        Eq("mai avuta una risposta, chiesto un minuto fa: no", Due(null, now, min), false);
        Eq("mai avuta una risposta, chiesto 5 minuti fa: sì", Due(null, now, 5 * min), true);
        Eq("mai chiesto: sì", ProRule.Due(null, DateTime.MinValue, T0), true);
        var soon = Read(Pro("\"2026-12-18T12:02:00.000Z\""));
        Eq("un secondo prima che finisca l'accesso: no", Due(soon, now, 2 * min - second), false);
        Eq("quando finisce l'accesso: subito, anche se si era chiesto 2 minuti prima", Due(soon, now, 2 * min), true);
        Eq("e se il sito non risponde, non a ogni fotogramma", Due(soon, 2 * min, 2 * min + second), false);
        Eq("ma ogni 5 minuti", Due(soon, 2 * min, 7 * min), true);
        Eq("orologio tornato indietro rispetto all'ultima domanda: sì", Due(endless, now, -2 * hour), true);

        Console.WriteLine($"{passed} ok, {failed} NO");
        return failed == 0 ? 0 : 1;
    }
}
