// Il blocco quando l'account non è Pro (scelta di Leo, 2026-12-18). Il sito rifiuta già il token di chi non è Pro; qui si
// spegne anche quello che la mod fa da sola nel sim, che prima continuava per sempre.
//   la regola    in ProRule.cs: collegata, Pro, accesso non finito, ultima risposta di meno di 7 giorni
//   la domanda   GET /api/me: all'avvio, appena collegata, ogni 6 ore, quando finisce l'accesso, con «Check again», e subito se il
//                sito rifiuta (403) una richiesta qualsiasi. La risposta sta in pro.json e vale anche senza rete. Se il sito non
//                risponde si riprova ogni 5 minuti, da bloccata ogni 30 secondi
//   da bloccata  i pezzi della mod non girano e tolgono quello che avevano messo nel sim (Plugin.Ticks). Restano il pulsante del
//                menu (collegamento, aggiornamento della mod) e l'avviso qui sotto. Note, partite e dati del coach non si
//                toccano: tornano quando l'account torna Pro
// Ci si blocca solo nel menu principale, mai a metà partita; ci si sblocca appena si può.
using System;
using System.Collections;
using System.Globalization;
using Newtonsoft.Json.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.Events;

namespace OPTCGTrainer
{
    static class ProGate
    {
        static AccountFile link;        // il collegamento a cui si riferisce la risposta
        static ProAnswer last;          // l'ultima risposta buona del sito
        static string problem;          // perché l'ultima domanda non ha avuto risposta (in inglese, per l'avviso)
        static DateTime triedAt;
        static float asking = -1;       // quando è partita la domanda in corso (secondi dall'avvio del sim); -1 = nessuna
        static bool wanted, unlocked;

        /// La mod è accesa.
        internal static bool On { get; private set; }

        // una domanda dura al massimo 30 secondi (Account.Request): se dopo un minuto è ancora lì, un errore l'ha fermata per strada
        static bool Checking => asking >= 0 && Time.realtimeSinceStartup - asking < 60;

#if DEVTOOLS
        internal static DateTime? FakeNow;  // solo per le prove (telecomando): un'ora UTC finta
        static DateTime Now => FakeNow ?? DateTime.UtcNow;
        internal static string Describe() => $"accesa={On} collegata={link != null} "
            + $"risposta={(last == null ? "nessuna" : $"isPro={last.isPro} fino={last.until?.ToString("u") ?? "-"} del={last.checkedAt:u}")} "
            + $"stato={ProRule.State(link != null, last, Now)} domanda in corso={Checking} problema={problem ?? "-"} ora={Now:u}{(FakeNow != null ? " (finta)" : "")}";
#else
        static DateTime Now => DateTime.UtcNow;
#endif
        // la firma di pro.json vale solo per questo sito e questo token
        static string Key => link.site + "|" + link.token;
        // il menu principale è davanti (se il nostro pulsante manca, dopo un aggiornamento del sim: fuori da partite e replay)
        static bool InMenu => MenuButton.Instance != null ? MenuButton.Instance.activeInHierarchy : !GameUi.InGame && !ReplayRoom.Active;

        internal static void CheckNow() => wanted = true;

        internal static void Tick()
        {
            if (!ReferenceEquals(link, Account.Current))
            {
                // all'avvio, appena collegata, a un altro account, o scollegata
                link = Account.Current;
                last = link != null ? ProRule.Trusted(Store.LoadPro(), Key) : null;
                problem = null;
                wanted = true;
            }
            var now = Now;
            if (link != null && !Checking && (wanted || ProRule.Due(last, triedAt, now))) Plugin.Instance.StartCoroutine(Check());
            var state = ProRule.State(link != null, last, now);
            bool before = unlocked;
            unlocked = state == ProState.Unlocked;
            if (unlocked && !before) TurnOn();
            else if (!unlocked && On && InMenu && !Checking) // la risposta che sta arrivando può essere buona: si aspetta
            {
                On = false;
                if (link != null) Account.LastError = null; // era di un caricamento: nell'avviso va solo un collegamento non riuscito
                Plugin.Log.LogInfo("mod in pausa: " + state);
            }
            Notice(state);
        }

        // l'account è Pro (all'avvio, appena collegato, o di nuovo)
        static void TurnOn()
        {
            Plugin.Log.LogInfo("account Pro: mod accesa" + (last.until != null ? " fino al " + last.until.Value.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture) : ""));
            if (!On)
            {
                On = true;
                try { Match.RecoverLeftovers(); } catch (Exception e) { Plugin.Log.LogWarning("recupero delle partite: " + e.Message); }
            }
            // anche se non si era spenta (il Pro è finito e tornato durante una partita): riparte quello che il sito aveva rifiutato
            Account.Resume();
            CoachSync.Restart();
        }

        static IEnumerator Check()
        {
            var asked = link;
            asking = Time.realtimeSinceStartup;
            triedAt = Now;
            try
            {
                int status = 0;
                JObject body = null;
                yield return Account.Call("GET", "/api/me", null, (s, b) => { status = s; body = b; });
                if (!ReferenceEquals(asked, Account.Current)) yield break; // scollegata, o collegata a un altro account: riparte Tick
                var answer = ProRule.Read(status, body, Key, Now);
                problem = answer == null ? Account.Unreachable(status) : null;
                if (answer == null) { Plugin.Log.LogInfo($"account Pro? Nessuna risposta dal sito ({status})"); yield break; }
                last = answer;
                try { Store.SavePro(answer); }
                catch (Exception e) { Plugin.Log.LogWarning("pro.json non salvato: " + e.Message); }
                Account.Identify(ProRule.UserId(body));
            }
            finally
            {
                asking = -1;
                // qui e non prima: un 403 proprio a questa domanda non deve farla ripartire subito, all'infinito
                if (ReferenceEquals(asked, link)) wanted = false;
            }
        }

        // ---- l'avviso nel menu principale, sopra il pulsante OPTCG TRAINER (solo da bloccata) ----

        const float W = 540; // in pixel dei disegni, come le schermate del coach (CoachLook)
        static GameObject box;
        static string drawn;

        static void Notice(ProState state)
        {
            var menu = MenuButton.Instance;
            bool show = !On && menu != null && menu.activeInHierarchy;
            if (box != null && box.activeSelf != show) box.SetActive(show);
            if (!show) return;

            bool notPro = state == ProState.NotPro, again = notPro; // again: c'è «Check again»
            string title, line = "Your notes, replays and coach data are safe.", time = null, small = problem;
            string code = Account.LinkCode != null ? "Confirm on the website: code " + Account.LinkCode : "Opening OPTCG Trainer…"; // mentre si collega
            if (notPro)
            {
                title = "OPTCG Trainer is paused: this account isn't Pro.";
                if (Account.Linking) line = code; // «Link another account»: finché non confermi resta l'account di prima
                time = "Checked at " + last.checkedAt.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture);
                small ??= Account.LastError;
            }
            else if (Account.Linking)
            {
                title = code;
                line = "Use your Pro account: check the code, then press Link.";
            }
            else if (state == ProState.NotLinked)
            {
                title = "Link your account to use OPTCG Trainer.";
                line = "Notes, replays and Event Coach need a Pro account.";
                small = Account.LastError;
            }
            else
            {
                again = !Checking || problem != null; // la prima domanda: ancora niente da riprovare
                title = again ? "OPTCG Trainer is paused: account check failed." : "Checking your account…";
                if (!again) line = "OPTCG Trainer turns on as soon as the website answers.";
            }

            var sign = string.Join("|", title, line, time, small, again, Checking, Screen.width, Screen.height);
            if (box != null && sign == drawn) return;
            drawn = sign;
            if (box != null) UnityEngine.Object.Destroy(box);

            // accanto al pulsante, non dentro: un clic sull'avviso non deve arrivare a lui
            var button = (RectTransform)menu.transform;
            CoachLook.UseFont(MenuButton.Source.GetComponentInChildren<TMP_Text>(true));
            box = new GameObject("OPTCGTrainerNotice", typeof(RectTransform));
            var rt = (RectTransform)box.transform;
            rt.SetParent(button.parent, false);
            rt.SetSiblingIndex(button.GetSiblingIndex() + 1);
            rt.pivot = new Vector2(0.5f, 0);
            float h = notPro && small != null ? 174 : 150; // con tre pulsanti un problema non ci sta accanto: va sotto
            rt.sizeDelta = new Vector2(W, h);
            float k = button.rect.width / 292f; // nei disegni il pulsante è largo 292
            rt.localScale = new Vector3(k, k, 1);
            rt.position = button.TransformPoint(button.rect.center.x, button.rect.yMax + button.rect.height * 0.58f, 0); // sopra la riga dello stato

            void Press(float x, float w, string label, bool blue, UnityAction click, float size = 18) =>
                CoachLook.Button(rt, MenuButton.Source, x, 90, w, 44, label, blue, click, size);

            CoachLook.Box(rt, 0, 0, W, h, CoachLook.Panel, 6, true);
            CoachLook.Frame(rt, 0, 0, W, h, CoachLook.PanelLine, 2);
            CoachLook.Write(rt, 24, 18, W - 48, 28, title, 20, Color.white, true);
            CoachLook.Write(rt, 24, 50, W - 48, 22, line, 16, CoachLook.Soft);
            if (notPro)
            {
                Press(24, 120, "Get Pro", true, () => Account.Open(Account.Site + "/?pro=1"));
                Press(318, 198, Account.Linking ? "Open the page again" : "Link another account", false, Account.StartLink, 17);
                CoachLook.Write(rt, 318, 50, W - 342, 22, time, 14, CoachLook.Label, false, TextAlignmentOptions.Right);
            }
            else if (Account.Linking) Press(24, 210, "Open the page again", true, Account.StartLink);
            else if (state == ProState.NotLinked) Press(24, 150, "Link account", true, Account.StartLink);
            if (again) Press(notPro ? 156 : 24, 150, Checking ? "Checking…" : "Check again", !notPro, CheckAgain);
            if (small == null) return;
            if (notPro) { CoachLook.Write(rt, 24, 140, W - 48, 22, small, 14, CoachLook.Warn); return; }
            var text = CoachLook.Write(rt, 318, 92, W - 342, 40, small, 14, CoachLook.Warn, false, TextAlignmentOptions.Right);
            text.textWrappingMode = TextWrappingModes.Normal;
        }

        static void CheckAgain()
        {
            Account.LastError = null; // di un collegamento non riuscito: adesso si guarda l'account di prima
            CheckNow();
        }
    }
}
