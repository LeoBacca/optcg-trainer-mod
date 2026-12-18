// Il blocco quando l'account non è Pro (scelta di Leo, 2026-12-18). Il sito rifiuta già il token di chi non è Pro; qui si
// spegne anche quello che la mod fa da sola nel sim, che prima continuava per sempre.
//   la regola    in ProRule.cs: collegata, Pro, accesso non finito, ultima risposta di meno di 7 giorni
//   la domanda   GET /api/me: all'avvio, appena collegata, ogni 6 ore, quando finisce l'accesso, con «Check again», e subito se il
//                sito rifiuta (403) una richiesta qualsiasi. La risposta sta in pro.json e vale anche senza rete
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
        static bool checking, wanted;

        /// La mod è accesa.
        internal static bool On { get; private set; }

#if DEVTOOLS
        internal static DateTime? FakeNow;  // solo per le prove (telecomando): un'ora UTC finta
        static DateTime Now => FakeNow ?? DateTime.UtcNow;
        internal static string Describe() => $"accesa={On} collegata={link != null} "
            + $"risposta={(last == null ? "nessuna" : $"isPro={last.isPro} fino={last.until?.ToString("u") ?? "-"} del={last.checkedAt:u}")} "
            + $"stato={ProRule.State(link != null, last, Now)} domanda in corso={checking} problema={problem ?? "-"} ora={Now:u}{(FakeNow != null ? " (finta)" : "")}";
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
            if (link != null && !checking && (wanted || ProRule.Due(last, triedAt, now))) Plugin.Instance.StartCoroutine(Check());
            var state = ProRule.State(link != null, last, now);
            if (state == ProState.Unlocked)
            {
                if (!On) TurnOn();
            }
            else if (On && InMenu && !checking) // la risposta che sta arrivando può essere buona: si aspetta
            {
                On = false;
                Plugin.Log.LogInfo("mod in pausa: " + state);
            }
            Notice(state);
        }

        static void TurnOn()
        {
            On = true;
            Plugin.Log.LogInfo("account Pro: mod accesa" + (last.until != null ? " fino al " + last.until.Value.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture) : ""));
            try { Match.RecoverLeftovers(); } catch (Exception e) { Plugin.Log.LogWarning("recupero delle partite: " + e.Message); }
            Account.Resume();
        }

        static IEnumerator Check()
        {
            var asked = link;
            checking = true;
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
            }
            finally
            {
                checking = false;
                // qui e non prima: un 403 proprio a questa domanda non deve farla ripartire subito, all'infinito
                if (ReferenceEquals(asked, link)) wanted = false;
            }
        }

        // ---- l'avviso nel menu principale, sopra il pulsante OPTCG TRAINER (solo da bloccata) ----

        const float W = 540, H = 150; // in pixel dei disegni, come le schermate del coach (CoachLook)
        static GameObject box;
        static string drawn;

        static void Notice(ProState state)
        {
            var menu = MenuButton.Instance;
            bool show = !On && menu != null && menu.activeInHierarchy;
            if (box != null && box.activeSelf != show) box.SetActive(show);
            if (!show) return;

            string title, line = "Your notes, replays and coach data are safe.", small = problem;
            bool notPro = false, again = false; // quali pulsanti
            if (Account.Linking)
            {
                title = Account.LinkCode != null ? "Confirm on the website: code " + Account.LinkCode : "Opening OPTCG Trainer…";
                line = "Check that the code is the same, then press Link.";
            }
            else if (state == ProState.NotLinked)
            {
                title = "Link your account to use OPTCG Trainer.";
                line = "Notes, replays and Event Coach turn on once this sim is linked.";
                small = Account.LastError;
            }
            else if (state == ProState.NotPro)
            {
                title = "OPTCG Trainer is paused: this account isn't Pro.";
                small ??= "Checked at " + last.checkedAt.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture);
                notPro = again = true;
            }
            else
            {
                again = !checking || problem != null; // la prima domanda: ancora niente da riprovare
                title = again ? "OPTCG Trainer is paused: account check failed." : "Checking your account…";
                // se il sito ha appena risposto «Pro», è l'orologio di questo PC a dire che l'accesso è già finito
                if (again) small ??= "Check your PC's date and time.";
                else line = "OPTCG Trainer turns on as soon as the website answers.";
            }

            var sign = string.Join("|", title, line, small, checking, Screen.width, Screen.height);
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
            rt.sizeDelta = new Vector2(W, H);
            float k = button.rect.width / 292f; // nei disegni il pulsante è largo 292
            rt.localScale = new Vector3(k, k, 1);
            rt.position = button.TransformPoint(button.rect.center.x, button.rect.yMax + button.rect.height * 0.58f, 0); // sopra la riga dello stato

            void Press(float x, float w, string label, bool blue, UnityAction click) =>
                CoachLook.Button(rt, MenuButton.Source, x, 90, w, 44, label, blue, click, 18);

            CoachLook.Box(rt, 0, 0, W, H, CoachLook.Panel, 6, true);
            CoachLook.Frame(rt, 0, 0, W, H, CoachLook.PanelLine, 2);
            CoachLook.Write(rt, 24, 18, W - 48, 28, title, 20, Color.white, true);
            CoachLook.Write(rt, 24, 50, W - 48, 22, line, 16, CoachLook.Soft);
            if (Account.Linking) Press(24, 210, "Open the page again", true, Account.StartLink);
            else if (state == ProState.NotLinked) Press(24, 150, "Link account", true, Account.StartLink);
            if (notPro) Press(24, 120, "Get Pro", true, () => Account.Open(Account.Site + "/?pro=1"));
            if (again) Press(notPro ? 156 : 24, 150, checking ? "Checking…" : "Check again", !notPro, CheckNow);
            if (small == null) return;
            bool warn = state != ProState.NotPro || problem != null;
            var text = CoachLook.Write(rt, 318, 92, W - 342, 40, small, 14, warn ? CoachLook.Warn : CoachLook.Label, false, TextAlignmentOptions.Right);
            text.textWrappingMode = TextWrappingModes.Normal;
        }
    }
}
