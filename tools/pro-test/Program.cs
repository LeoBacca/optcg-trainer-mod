// Prova delle regole del blocco (plugin/ProRule.cs), di chi sono le partite (plugin/MatchFile.cs) e dei tornei passati (plugin/Coach.cs),
// senza il sim e con l'ora finta.
// Esce con 1 se una prova non va.
using System;
using System.Collections.Generic;
using System.Linq;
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

    // una partita finita, con delle note ancora da caricare; e quali partono adesso, con un account
    const string Site = "https://optcgtrainer.com";
    static MatchFile Game(string id, string owner, string replayId = null, int notes = 0, string site = Site) => new MatchFile
    {
        id = id, logName = id + ".log", backup = id + ".log", owner = owner, replayId = replayId, site = replayId != null ? site : null,
        notes = Enumerable.Range(1, notes).Select(n => new NoteItem { line = n, text = "nota " + n }).ToList(),
    };
    static string Goes(IEnumerable<MatchFile> all, string user) => string.Join(" ", all.Where(m => m.GoesTo(Site, user)).Select(m => m.id));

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
        // il sito dice «è Pro», ma per questo PC l'accesso è finito da un pezzo: l'orologio del PC va avanti
        var ahead = Read(Pro("\"2026-12-10T22:59:00.000Z\""));
        Eq("orologio del PC avanti di giorni, ma il sito dice Pro: sbloccata", After(ahead, now), ProState.Unlocked);
        Eq("per 6 ore", After(ahead, TimeSpan.FromHours(6) - second), ProState.Unlocked);
        Eq("poi serve un'altra risposta", After(ahead, TimeSpan.FromHours(6)), ProState.Unknown);
        Eq("vale anche riletta dal file", After(Disk(ahead), now), ProState.Unlocked);
        Eq("finisce proprio adesso, ma il sito dice ancora Pro: sbloccata", After(Read(Pro("\"2026-12-18T12:00:00.000Z\"")), now), ProState.Unlocked);
        Eq("non Pro con una data passata: bloccata", After(Read(Me("{\"isPro\":false,\"proAccessUntil\":\"2026-12-10T22:59:00.000Z\"}")), now), ProState.NotPro);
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
        Eq("mai avuta una risposta, chiesto 29 secondi fa: no", Due(null, now, 29 * second), false);
        Eq("mai avuta una risposta, chiesto 30 secondi fa: sì", Due(null, now, 30 * second), true);
        Eq("risposta di più di 7 giorni fa, chiesto 30 secondi fa: sì", Due(endless, 8 * day, 8 * day + 30 * second), true);
        Eq("non Pro, il sito non ha risposto 30 secondi fa: sì", Due(free, 6 * hour, 6 * hour + 30 * second), true);
        Eq("non Pro, il sito ha appena risposto: non ogni 30 secondi", Due(free, now, 30 * second), false);
        Eq("sbloccata, il sito non ha risposto 30 secondi fa: no, con calma", Due(endless, 6 * hour, 6 * hour + 30 * second), false);
        Eq("mai chiesto: sì", ProRule.Due(null, DateTime.MinValue, T0), true);
        var soon = Read(Pro("\"2026-12-18T12:02:00.000Z\""));
        Eq("un secondo prima che finisca l'accesso: no", Due(soon, now, 2 * min - second), false);
        Eq("quando finisce l'accesso: subito, anche se si era chiesto 2 minuti prima", Due(soon, now, 2 * min), true);
        Eq("e se il sito non risponde, non a ogni fotogramma", Due(soon, 2 * min, 2 * min + second), false);
        Eq("ma ogni 30 secondi", Due(soon, 2 * min, 2 * min + 30 * second), true);
        Eq("orologio del PC avanti: si richiede quando finiscono le 6 ore", Due(ahead, now, 6 * hour), true);
        Eq("e non prima", Due(ahead, now, 6 * hour - second), false);
        Eq("orologio tornato indietro rispetto all'ultima domanda: sì", Due(endless, now, -2 * hour), true);

        Console.WriteLine("di chi è la partita: si carica con questo account?");
        var mine = new[] { Game("coda", "A"), Game("note", "A", "r1", 2), Game("fatta", "A", "r2"), Game("sua", "B"), Game("suanota", "B", "r3", 1) };
        Eq("con A: le sue, il log e le note", Goes(mine, "A"), "coda note");
        Eq("collegando B: niente di A", Goes(mine, "B"), "sua suanota");
        Eq("e le note di A restano da caricare", mine[1].PendingNotes, 2);
        Eq("tornando ad A: di nuovo le sue", Goes(mine, "A"), "coda note");
        Eq("finché il sito non ha detto chi è collegato: niente", Goes(mine, null), "");
        Eq("senza un proprietario e senza sapere chi è collegato: niente", Goes(new[] { Game("x", null) }, null), "");
        Eq("senza un proprietario: niente, prima va assegnata", Goes(new[] { Game("x", null), Game("y", null, "r4", 1) }, "A"), "");
        Eq("caricata su un altro sito: resta di quel sito", Goes(new[] { Game("x", "A", "r5", 1, "http://127.0.0.1:8842") }, "A"), "");
        Eq("rifiutata dal sito: non si riprova", new MatchFile { id = "x", backup = "x.log", owner = "A", uploadError = "too short" }.GoesTo(Site, "A"), false);
        Eq("non ancora finita: no", new MatchFile { id = "x", logName = "x.partial.log", owner = "A" }.GoesTo(Site, "A"), false);
        Eq("per la schermata: di A con B collegato, è di un altro", mine[0].OfAnother("B"), true);
        Eq("di A con A collegato: no", mine[0].OfAnother("A"), false);
        Eq("se non si sa ancora chi è collegato: non si dice niente", mine[0].OfAnother(null), false);
        Eq("se non si sa di chi è: non si dice niente", Game("x", null).OfAnother("B"), false);

        Console.WriteLine("le partite di prima della 0.8.0, senza proprietario");
        var old = JsonConvert.DeserializeObject<MatchFile>("{\"id\":\"vecchia\",\"logName\":\"v.log\",\"backup\":\"v.log\",\"replayId\":\"r6\",\"site\":\"" + Site
            + "\",\"notes\":[{\"line\":3,\"turn\":1,\"text\":\"ciao\",\"uploaded\":false}]}");
        var all = new List<MatchFile> { old, Game("coda", null), Game("diB", "B"), new MatchFile { id = "illeggibile" }, Game("fatta", null, "r7"),
            Game("altrove", null, "r8", 1, "http://127.0.0.1:8842"), new MatchFile { id = "meta", logName = "meta.partial.log" } };
        Eq("lette dal disco non hanno un proprietario", old.owner, null);
        Eq("diventano del primo account che si sa chi è", string.Join(" ", MatchFile.Adopt(all, Site, "A").Select(m => m.id)), "vecchia coda meta");
        Eq("e partono con lui, note comprese", Goes(all, "A"), "vecchia coda");
        Eq("quelle di un altro restano sue", all[2].owner, "B");
        Eq("un file che non si legge non si tocca", all[3].owner, null);
        Eq("una già caricata, senza niente da mandare, non si riscrive", all[4].owner, null);
        Eq("una caricata su un altro sito aspetta l'account di quel sito", all[5].owner, null);
        Eq("con B, dopo: niente da assegnare", MatchFile.Adopt(all, Site, "B").Count, 0);
        Eq("e niente di A parte con B", Goes(all, "B"), "diB");
        Eq("il proprietario resta scritto nel file", JsonConvert.DeserializeObject<MatchFile>(JsonConvert.SerializeObject(old)).owner, "A");

        Console.WriteLine("il torneo è passato?");
        DateTime sat = new DateTime(2026, 11, 21), sun = sat.AddDays(1);
        Eq("il giorno prima: no", Coach.Past("2026-11-21", sat.AddDays(-1)), false);
        Eq("il giorno dell'evento: no", Coach.Past("2026-11-21", sat), false);
        Eq("alle 3:30 di notte è ancora il giorno dell'evento", Coach.Past("2026-11-21", Coach.DayOf(sun.AddHours(3.5))), false);
        Eq("dalle 4: sì", Coach.Past("2026-11-21", Coach.DayOf(sun.AddHours(4))), true);
        foreach (var strange in new[] { null, "", "21/11/2026" }) Eq($"data «{strange}»: non si sa, quindi no", Coach.Past(strange, sun), false);

        Console.WriteLine("l'evento che l'account ha già sul sito, da un altro PC");
        Eq("deve ancora venire: resta", Coach.SiteEventStays("suo", "2026-11-21", "mio", sat.AddDays(-9)), true);
        Eq("anche se qui non c'è un evento", Coach.SiteEventStays("suo", "2026-11-21", null, sat.AddDays(-9)), true);
        Eq("è oggi: resta", Coach.SiteEventStays("suo", "2026-11-21", "mio", sat), true);
        Eq("è passato: si manda quello di questo PC", Coach.SiteEventStays("suo", "2026-11-21", "mio", sun), false);
        Eq("è lo stesso: si aggiorna", Coach.SiteEventStays("mio", "2026-11-21", "mio", sat.AddDays(-9)), false);
        Eq("senza una data: resta", Coach.SiteEventStays("suo", null, "mio", sun), true);
        Eq("sul sito non c'è: si manda", Coach.SiteEventStays(null, null, "mio", sun), false);

        Console.WriteLine("chi è l'account, da GET /api/me");
        Eq("l'id", ProRule.UserId(Pro("null")), "abc");
        Eq("anche di chi non è Pro", ProRule.UserId(Me("{\"id\":\"abc\",\"isPro\":false}")), "abc");
        Eq("anche se è un numero", ProRule.UserId(Me("{\"id\":42}")), "42");
        foreach (var strange in new[] { "{\"isPro\":true}", "{\"id\":null}", "{\"id\":\"\"}", "{\"id\":{}}", "null" })
            Eq("user " + strange + ": non si sa", ProRule.UserId(Me(strange)), null);
        Eq("senza corpo: non si sa", ProRule.UserId(null), null);

        Console.WriteLine($"{passed} ok, {failed} NO");
        return failed == 0 ? 0 : 1;
    }
}
