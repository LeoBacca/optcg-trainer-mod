// Quello che la mod aggiunge alla schermata di gioco:
//  - due pulsanti blu nella colonna di destra, sotto "Restart this turn": Add note e Focus mode (dietro la carta grande);
//  - il pannello per scrivere una nota, sopra il log (la nota si ancora al momento in cui l'hai aperto);
//  - Focus mode: nasconde tutto tranne il tavolo, le scelte, Back to Main, Concede e i popup dell'avversario;
//  - a fine partita, sotto YOU WIN / YOU LOSE, il pulsante grande per aprire la partita su OPTCG Trainer, e sotto
//    (con l'Event Coach acceso) la riga "Event Coach: 3/6 today" o perché la partita non conta; sotto la chat, l'umore.
// I pulsanti sono copie di quelli di Batsu (Look.CloneButton). Le cose si nascondono con una CanvasGroup
// (trasparenti e non cliccabili), mai spegnendole: il codice del sim le trova e le usa come sempre.
using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OPTCGTrainer
{
    static class GameUi
    {
        // Focus mode: i GameObject di GameplayLogicScript da nascondere (il resto resta: tavolo, scelte, Back to Main,
        // Concede, popup "l'avversario chiede di annullare / ricominciare il turno", nomi e tempi dei giocatori)
        static readonly string[] FocusHides =
        {
            "go_LogView", "go_ChatBox", "go_ChatButton", "go_ChatMute", "go_TwitchButton",
            "go_ReportButton", "go_ReportYes", "go_ReportNo", "go_ReportFeedback",
            "go_DownloadLog", "go_ReportBug", "go_SaveGameState", "go_RequestCancelBtn",
            "go_GameStateRestartTurn", "go_GameStateBackTurn", "go_GameStateForwardTurn",
        };

        static GameplayLogicScript game;
        static float nextFind;
        static GameObject noteButton, focusButton, endBox, endButton, panel, coachStrip;
        static RectTransform coachPane, feelingBox, feelingPane;
        static string coachDrawn;         // quello che la striscia mostra adesso (si rifà solo se cambia)
        static bool opponentFieldBroken;  // bOpponentConnectionLost non c'è più (versione nuova del sim): non si guarda

        /// Si sta giocando (il tavolo è aperto): CoachSync non calcola lo stato in partita.
        internal static bool InGame { get; private set; }
        /// Tournament Mode, in partita: la mod non mostra niente e non fa niente sul tavolo, come se non ci fosse. La partita si registra
        /// lo stesso. Vale dal tavolo che si apre al ritorno al menu, YOU WIN / YOU LOSE compreso.
        internal static bool Quiet => InGame && Plugin.TournamentMode.Value;
        internal static GameplayLogicScript Game => game;
        static TextMeshProUGUI endStatus, panelTitle, panelFooter;
        static TMP_InputField input;
        static int noteLine, noteTurn, generation = -1;
        static MatchFile journalNote;
        static string dismissedJournal;
        static bool openWhenReady, focusApplied, wasInGame;
        static float savedFlashUntil;
        static readonly Dictionary<GameObject, (float alpha, bool blocks, bool interactable, bool added)> hidden =
            new Dictionary<GameObject, (float, bool, bool, bool)>();

        /// Si sta scrivendo una nota: il sim non deve leggere i tasti (H ordina la mano, T il trash).
        internal static bool Typing => !Quiet && panel != null && panel.activeInHierarchy && input != null && input.isFocused;

        /// La mod si blocca (ProGate, nel menu principale): via tutto quello che sta nella schermata di gioco. Da sbloccata Tick lo rifà.
        internal static void Off()
        {
            if (game != null) ApplyFocus(false);
            foreach (var go in new[] { noteButton, focusButton, endBox, panel, ShareShot.Button }) if (go != null) UnityEngine.Object.Destroy(go);
            noteButton = null; // senza, il mouse e i tasti sono solo del sim (Over, in fondo)
            InGame = wasInGame = false; // da sbloccata, la prossima partita è un ingresso in partita come gli altri
            game = null;
        }

        internal static void Tick()
        {
            if (game == null)
            {
                if (Time.realtimeSinceStartup < nextFind) return;
                nextFind = Time.realtimeSinceStartup + 1f;
                game = UnityEngine.Object.FindAnyObjectByType<GameplayLogicScript>();
                noteButton = focusButton = endBox = endButton = panel = null;
                hidden.Clear();
                focusApplied = false;
                if (game == null) return;
            }

            // nella Replay Room il tavolo è aperto ma non è una partita: niente note, Focus mode, foto, fine partita
            bool inGame = game.go_ReturnToMainMenu != null && game.go_ReturnToMainMenu.activeInHierarchy && !ReplayRoom.Active;
            InGame = inGame;
            if (ReplayRoom.Active)
            {
                foreach (var go in new[] { noteButton, focusButton, endBox, panel, ShareShot.Button }) if (go != null) go.SetActive(false);
                return;
            }
            Match.Track(game);
            if (!inGame) wasInGame = false;
            if (Quiet) { TickQuiet(); return; }
            if (inGame) Knowledge.Track(game);
            if (inGame && noteButton == null) Build();
            if (noteButton == null) return;

            if (generation != Match.Generation)
            {
                // partita nuova: via il pannello di fine partita e la nota a metà
                generation = Match.Generation;
                openWhenReady = false;
                ClosePanel();
            }

            // durante lo scatto della foto da condividere i pulsanti della mod non si vedono (un fotogramma)
            bool show = inGame && !ShareShot.Hiding;
            noteButton.SetActive(show);
            focusButton.SetActive(show);
            if (ShareShot.Button != null) ShareShot.Button.SetActive(show);
            ShareShot.Tick();
            ApplyFocus(inGame && Plugin.FocusMode.Value);
            // si entra in partita con Focus mode acceso: schermo intero (se non lo è già)
            if (inGame != wasInGame)
            {
                wasInGame = inGame;
                if (inGame) CoachUi.Close(); // la pagina del coach aperta mentre ci si collega non deve restare sopra la partita
                if (inGame && Plugin.FocusMode.Value) Fullscreen(true);
            }

            var match = Match.ForGame(game);
            // l'avversario è uscito (o la connessione è saltata): il sim non chiude il log, lo butta via quando torni al menu, e il
            // riquadro di fine partita non si vedeva mai. Si registra adesso, così il riquadro (e i tasti del coach) compaiono
            if (inGame && match != null && !match.Finished && OpponentLost(game)) Match.OpponentGone(game);
            bool finished = match != null && match.Finished;
            bool showEnd = show && finished;
            if (showEnd && !endBox.activeSelf) PlaceEnd(); // ogni volta che compare: la finestra può aver cambiato misura
            endBox.SetActive(showEnd);
            if (inGame && finished) UpdateEnd(match);

            int count = match != null ? match.notes.Count : 0;
            Look.SetLabel(noteButton, Time.realtimeSinceStartup < savedFlashUntil ? "Note saved" : count > 0 ? $"Add note ({count})" : "Add note");
            var b = noteButton.GetComponentInChildren<Button>(true);
            if (b != null) b.interactable = match != null;
            Look.SetLabel(focusButton, Plugin.FocusMode.Value ? "Exit focus mode" : "Focus mode");
            Look.SetTint(focusButton, Plugin.FocusMode.Value ? Look.GoldTint : Look.Blue);

            if (panel != null && panel.activeSelf)
            {
                if (!inGame || Input.GetKeyDown(KeyCode.Escape)) ClosePanel(); // con il riquadro della nota aperto, Esc chiude solo lui
                else if (ShareShot.Hiding) panel.SetActive(false); // lo scatto lo chiude: non deve finire nella foto
            }
            else if (inGame && Plugin.FocusMode.Value && Input.GetKeyDown(KeyCode.Escape)) ToggleFocus(); // Esc esce da Focus mode
        }

        // Tournament Mode: via tutto (c'è già qualcosa solo se la partita prima era normale); resta quello che non si vede
        static void TickQuiet()
        {
            if (!wasInGame)
            {
                wasInGame = true;
                CoachUi.Close();
                Plugin.Log.LogInfo("Tournament Mode: in questa partita la mod non si vede");
            }
            generation = Match.Generation;
            openWhenReady = false;
            ClosePanel();
            foreach (var go in new[] { noteButton, focusButton, endBox, ShareShot.Button }) if (go != null && go.activeSelf) go.SetActive(false);
            ApplyFocus(false);
            var match = Match.ForGame(game);
            if (match != null && !match.Finished && OpponentLost(game)) Match.OpponentGone(game);
        }

        // ---- costruzione ----

        static void Build()
        {
            try
            {
                var download = game.go_DownloadLog;
                var step = game.go_ReportBug.transform.position - download.transform.position; // un pulsante più giù
                var cancel = game.go_RequestCancelBtn.transform.position;

                noteButton = Look.CloneButton(download, "OPTCGTrainerNote", "Add note", Look.Blue, OpenPanel);
                noteButton.transform.position = cancel + step * 2.3f;
                focusButton = Look.CloneButton(download, "OPTCGTrainerFocus", "Focus mode", Look.Blue, ToggleFocus);
                focusButton.transform.position = cancel + step * 3.3f;
                foreach (var go in new[] { noteButton, focusButton }) { NoLayout(go); BehindPreview(go); }

                BuildEnd(download);
                BuildPanel(download);
                ShareShot.Build(game, download);
                Plugin.Log.LogInfo("pulsanti della partita aggiunti");
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("pulsanti della partita non aggiunti: " + e);
                foreach (var go in new[] { noteButton, focusButton, endBox, panel, ShareShot.Button }) if (go != null) UnityEngine.Object.Destroy(go);
                noteButton = null;
                game = null; // si riprova tra un secondo, senza bloccare il sim
            }
        }

        // se il genitore dispone i figli da solo (LayoutGroup), le nostre copie restano fuori dal suo conto
        static void NoLayout(GameObject go)
        {
            var le = go.GetComponent<LayoutElement>() ?? go.AddComponent<LayoutElement>();
            le.ignoreLayout = true;
        }

        // La carta grande che compare col mouse sopra una carta copre i pulsanti di Batsu della colonna di destra:
        // copre anche i nostri, così l'effetto si legge tutto. Sotto non c'è posto: lì compaiono le scelte 3 e 4
        // (Attack, gli effetti da attivare, Attach All, Back to Main...). Basta metterli prima della carta tra i figli dello stesso canvas.
        static void BehindPreview(GameObject go)
        {
            var preview = game.img_CardPreview != null ? game.img_CardPreview.transform : null;
            if (preview == null || preview.parent != go.transform.parent) return;
            go.transform.SetSiblingIndex(preview.GetSiblingIndex());
        }

        static void BuildEnd(GameObject frameTemplate)
        {
            var choice = game.go_ChoiceButton1;
            var choiceRect = (RectTransform)choice.transform;
            float bw = choiceRect.rect.width, bh = choiceRect.rect.height;

            // il riquadro sotto YOU WIN / YOU LOSE: la cornice di Batsu in blu notte, sopra a tutto (anche alle carte)
            endBox = new GameObject("OPTCGTrainerEnd", typeof(RectTransform), typeof(Image));
            var box = (RectTransform)endBox.transform;
            box.SetParent(choice.transform.parent, false);
            box.anchorMin = box.anchorMax = box.pivot = new Vector2(0.5f, 0.5f);
            box.sizeDelta = new Vector2(bw * 1.3f, bh * 3.0f);
            PlaceEnd();
            NoLayout(endBox);
            Frame(endBox, frameTemplate);
            OnTop(endBox);

            // il pulsante grande: copia di una scelta (Keep / Mulligan), con il logo che esce dal bordo
            endButton = Look.CloneButton(choice, "OPTCGTrainerOpen", "", Look.Blue, EndClick);
            endButton.transform.SetParent(box, false);
            Look.Place((RectTransform)endButton.transform, 0.15f, 0.05f, 0.79f, 0.34f);
            Look.AddLogoOut(endButton, 1.5f);

            var label = endButton.GetComponentInChildren<TMP_Text>(true);
            endStatus = Look.NewText(box, label, "Status", bh * 0.22f, TextAlignmentOptions.Center);
            Look.Place(endStatus.rectTransform, 0.06f, 0.40f, 0.88f, 0.23f);
            endStatus.enableAutoSizing = true;
            endStatus.fontSizeMin = 8;
            endStatus.fontSizeMax = bh * 0.24f;
            var watch = Look.CloneButton(choice, "WatchFinishedReplay", "Watch replay", Look.Blue, WatchFinishedReplay);
            watch.transform.SetParent(box, false);
            Look.Place((RectTransform)watch.transform, 0.15f, 0.66f, 0.79f, 0.28f);
            // la riga dell'Event Coach: una striscia blu notte attaccata sotto il riquadro (sopra il tavolo non si leggerebbe).
            // Dentro, un pannello in pixel "del disegno" (StripW × StripH, rimpicciolito alla misura della striscia): la riga e,
            // sotto, i tre tasti WON · LOST · DON'T COUNT per correggere a mano l'esito (richiesta di Leo, 0.5.0)
            coachStrip = new GameObject("OPTCGTrainerCoachLine", typeof(RectTransform), typeof(Image));
            var strip = (RectTransform)coachStrip.transform;
            strip.SetParent(box, false);
            Look.Place(strip, 0.07f, 0.98f, 0.86f, 0.2f);
            Frame(coachStrip, frameTemplate);
            coachStrip.GetComponent<Image>().raycastTarget = false;
            coachPane = (RectTransform)new GameObject("Pane", typeof(RectTransform)).transform;
            coachPane.SetParent(strip, false);
            coachPane.anchorMin = coachPane.anchorMax = new Vector2(0.5f, 1);
            coachPane.pivot = new Vector2(0.5f, 1);
            coachPane.anchoredPosition = Vector2.zero;
            coachPane.sizeDelta = new Vector2(StripW, StripH);
            float k = bw * 1.3f * 0.86f / StripW; // la larghezza della striscia, nelle misure del riquadro
            coachPane.localScale = new Vector3(k, k, 1);
            feelingBox = (RectTransform)new GameObject("OPTCGTrainerJournal", typeof(RectTransform), typeof(Image)).transform;
            feelingBox.SetParent(box, false);
            Frame(feelingBox.gameObject, frameTemplate);
            feelingPane = CoachLook.At(feelingBox, "Journal choices", 0, 0, StripW, CoachFeelings.PickerH); // la misura e il posto: PlaceJournal
            feelingBox.gameObject.SetActive(false);
            coachStrip.SetActive(false);
            endBox.SetActive(false);
        }

        // sotto YOU WIN / YOU LOSE, al centro
        static void PlaceEnd()
        {
            var win = (RectTransform)game.go_YouWin.transform;
            var box = (RectTransform)endBox.transform;
            box.position = Center(win) - Vector3.up * (WorldHeight(win) * 0.5f + WorldHeight(box) * 0.5f);
        }

        // lo sfondo dei nostri riquadri: la cornice dei pulsanti di Batsu, tinta di blu notte
        internal static void Frame(GameObject go, GameObject template)
        {
            var bg = go.GetComponent<Image>();
            var frame = template.GetComponentInChildren<Image>(true);
            if (frame != null) { bg.sprite = frame.sprite; bg.type = Image.Type.Sliced; }
            bg.color = Look.PanelTint;
        }

        // un canvas tutto suo, nell'ultimo strato e con l'ordine più alto: niente (carte comprese) ci passa sopra
        internal static void OnTop(GameObject go)
        {
            var canvas = go.AddComponent<Canvas>();
            canvas.overrideSorting = true;
            var layers = SortingLayer.layers;
            if (layers.Length > 0) canvas.sortingLayerID = layers[layers.Length - 1].id;
            canvas.sortingOrder = 30000;
            go.AddComponent<GraphicRaycaster>();
        }

        static void BuildPanel(GameObject buttonTemplate)
        {
            var log = (RectTransform)game.go_LogView.transform;
            panel = new GameObject("OPTCGTrainerNotePanel", typeof(RectTransform), typeof(Image));
            var prt = (RectTransform)panel.transform;
            prt.SetParent(log.parent, false);
            prt.anchorMin = log.anchorMin; prt.anchorMax = log.anchorMax; prt.pivot = log.pivot;
            prt.anchoredPosition = log.anchoredPosition; prt.sizeDelta = log.sizeDelta; prt.localScale = log.localScale;
            prt.SetAsLastSibling();
            NoLayout(panel);
            Frame(panel, buttonTemplate);
            OnTop(panel);

            var font = buttonTemplate.GetComponentInChildren<TMP_Text>(true);
            float unit = prt.rect.height;
            panelTitle = Look.NewText(prt, font, "Title", unit * 0.075f, TextAlignmentOptions.Left);
            Look.Place(panelTitle.rectTransform, 0.07f, 0.04f, 0.86f, 0.11f);
            panelTitle.fontStyle = FontStyles.Bold;

            // il campo di testo: copia di quello della chat del sim, senza i suoi collegamenti
            var field = Look.SafeCopy(game.go_ChatBox, prt);
            field.name = "Text";
            input = field.GetComponent<TMP_InputField>();
            if (input == null) throw new InvalidOperationException("la chat del sim non è un TMP_InputField");
            input.onSubmit = new TMP_InputField.SubmitEvent();
            input.onEndEdit = new TMP_InputField.SubmitEvent();
            input.onValueChanged = new TMP_InputField.OnChangeEvent();
            input.onSelect = new TMP_InputField.SelectionEvent();
            input.onDeselect = new TMP_InputField.SelectionEvent();
            input.lineType = TMP_InputField.LineType.MultiLineSubmit; // va a capo da solo, Invio salva
            input.characterLimit = 1000;
            input.onSubmit.AddListener(_ => SaveNote());
            Look.Place((RectTransform)field.transform, 0.07f, 0.17f, 0.86f, 0.5f);
            if (input.textComponent != null)
            {
                input.textComponent.fontSize = unit * 0.06f;
                input.textComponent.textWrappingMode = TextWrappingModes.Normal;
                input.textComponent.alignment = TextAlignmentOptions.TopLeft;
            }
            if (input.placeholder is TMP_Text placeholder)
            {
                placeholder.text = "What happened here? e.g. maybe I shouldn't have played this card";
                placeholder.fontSize = unit * 0.055f;
                placeholder.textWrappingMode = TextWrappingModes.Normal;
                placeholder.alignment = TextAlignmentOptions.TopLeft;
            }

            var save = Look.CloneButton(buttonTemplate, "Save", "Save", Look.Blue, SaveNote);
            save.transform.SetParent(prt, false);
            Look.Place((RectTransform)save.transform, 0.07f, 0.71f, 0.41f, 0.14f);
            var cancel = Look.CloneButton(buttonTemplate, "Cancel", "Cancel", Color.white, ClosePanel);
            cancel.transform.SetParent(prt, false);
            Look.Place((RectTransform)cancel.transform, 0.52f, 0.71f, 0.41f, 0.14f);
            var cancelText = cancel.GetComponentInChildren<TMP_Text>(true);
            if (cancelText != null) { cancelText.fontMaterial.SetColor(ShaderUtilities.ID_FaceColor, Color.white); cancelText.color = new Color(0.1f, 0.1f, 0.12f); }

            panelFooter = Look.NewText(prt, font, "Footer", unit * 0.045f, TextAlignmentOptions.Left);
            Look.Place(panelFooter.rectTransform, 0.07f, 0.87f, 0.86f, 0.1f);
            panelFooter.color = new Color(1, 1, 1, 0.8f);
            panel.SetActive(false);
        }

        static float WorldHeight(RectTransform rt)
        {
            var c = new Vector3[4];
            rt.GetWorldCorners(c);
            return c[1].y - c[0].y;
        }

        static Vector3 Center(RectTransform rt)
        {
            var c = new Vector3[4];
            rt.GetWorldCorners(c);
            return (c[0] + c[2]) / 2;
        }

        // ---- note ----

        static void OpenPanel()
        {
            if (Match.ForGame(game) == null) return;
            journalNote = null;
            input.characterLimit = 1000;
            (noteLine, noteTurn) = Match.Now(game); // il momento della nota è adesso, anche se intanto la partita va avanti
            panelTitle.text = noteTurn > 0 ? $"Note · Turn {noteTurn}" : "Note";
            int count = Match.ForGame(game).notes.Count;
            panelFooter.text = count == 0 ? "It goes into the replay, at this moment." : $"{count} so far. They go into the replay.";
            input.text = "";
            panel.SetActive(true);
            panel.transform.SetAsLastSibling();
            input.Select();
            input.ActivateInputField();
        }

        static void SaveNote()
        {
            if (panel == null || !panel.activeSelf) return;
            var text = input.text;
            if (journalNote != null)
            {
                journalNote.coachNote = text.Trim();
                CoachFeelings.Save(journalNote);
                ClosePanel();
                return;
            }
            if (!string.IsNullOrWhiteSpace(text))
            {
                Match.AddNote(game, noteLine, noteTurn, text);
                savedFlashUntil = Time.realtimeSinceStartup + 1.6f;
            }
            ClosePanel();
        }

        static void ClosePanel()
        {
            journalNote = null;
            if (panel == null) return;
            if (input != null) input.DeactivateInputField();
            panel.SetActive(false);
        }

        static void OpenJournalNote(MatchFile match)
        {
            if (!match.Finished || !endBox.activeInHierarchy) return;
            journalNote = match;
            panelTitle.text = "Game journal";
            panelFooter.text = "Personal Event Coach note";
            input.characterLimit = 1000;
            input.SetTextWithoutNotify(match.coachNote ?? "");
            panel.SetActive(true);
            panel.transform.SetAsLastSibling();
            input.Select();
            input.ActivateInputField();
        }

        // ---- Focus mode ----

        static void ToggleFocus()
        {
            Plugin.FocusMode.Value = !Plugin.FocusMode.Value; // BepInEx lo salva nel suo file di impostazioni
            Plugin.Log.LogInfo("Focus mode " + (Plugin.FocusMode.Value ? "acceso" : "spento"));
            Fullscreen(Plugin.FocusMode.Value);
        }

        // Focus mode a schermo intero, come F11 nel browser: una finestra senza bordi grande quanto lo schermo dove sta il sim.
        // Niente permessi di Windows: è la stessa cosa che fa l'opzione a schermo intero del sim. Spegnendo, torna la finestra
        // di prima (ricordata nelle impostazioni, così vale anche se intanto il sim è stato chiuso e riaperto).
        internal static void Fullscreen(bool on)
        {
            if (on)
            {
                if (!Plugin.FocusFullscreen.Value) return;
                if (Screen.fullScreenMode == FullScreenMode.FullScreenWindow || Screen.fullScreenMode == FullScreenMode.ExclusiveFullScreen) return; // lo è già
                Plugin.WindowBeforeFocus.Value = $"{(int)Screen.fullScreenMode},{Screen.width},{Screen.height}";
                var display = Screen.mainWindowDisplayInfo;
                Screen.SetResolution(display.width, display.height, FullScreenMode.FullScreenWindow);
                Plugin.Log.LogInfo($"schermo intero {display.width}x{display.height} (prima: {Plugin.WindowBeforeFocus.Value})");
            }
            else
            {
                var was = Plugin.WindowBeforeFocus.Value.Split(',');
                if (was.Length != 3 || !int.TryParse(was[0], out var mode) || !int.TryParse(was[1], out var w) || !int.TryParse(was[2], out var h)) return;
                Plugin.WindowBeforeFocus.Value = "";
                Screen.SetResolution(w, h, (FullScreenMode)mode);
                Plugin.Log.LogInfo($"di nuovo in finestra {w}x{h}");
            }
        }

        static void ApplyFocus(bool on)
        {
            if (on == focusApplied && (!on || Time.frameCount % 30 != 0)) return; // ogni mezzo secondo circa si ricontrolla
            focusApplied = on;
            // la chat nascosta non deve restare attiva: un Invio manderebbe un messaggio all'avversario senza vederlo
            var chat = on && game.go_ChatBox != null ? game.go_ChatBox.GetComponent<TMP_InputField>() : null;
            if (chat != null && chat.isFocused) chat.DeactivateInputField();
            foreach (var name in FocusHides)
            {
                var go = AccessTools.Field(typeof(GameplayLogicScript), name)?.GetValue(game) as GameObject;
                if (go != null) SetHidden(go, on);
            }
            foreach (var b in Look.SmallButtons(game)) SetHidden(b, on); // audio, musica e «▶»
            // il pulsante "Open OPBounty" in alto a destra (non è del GameplayLogicScript)
            foreach (var b in UnityEngine.Object.FindObjectsByType<Button>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (b.gameObject.name != "MinmizeButton") continue;
                // solo "Open OPBounty": col pannello aperto la scritta diventa "Hide OPBounty" e il pulsante serve per chiuderlo
                var t = b.GetComponentInChildren<TMP_Text>(true);
                if (t != null && t.text.TrimStart().StartsWith("Open") && t.text.Contains("OPBounty")) SetHidden(b.gameObject, on);
                else if (hidden.ContainsKey(b.gameObject)) SetHidden(b.gameObject, false);
            }
        }

        static void SetHidden(GameObject go, bool hide)
        {
            var group = go.GetComponent<CanvasGroup>();
            if (hide)
            {
                if (!hidden.ContainsKey(go))
                {
                    bool added = group == null;
                    if (added) group = go.AddComponent<CanvasGroup>();
                    hidden[go] = (group.alpha, group.blocksRaycasts, group.interactable, added);
                }
                group.alpha = 0;
                group.blocksRaycasts = false;
                group.interactable = false;
            }
            else if (hidden.TryGetValue(go, out var was))
            {
                hidden.Remove(go);
                if (group == null) return;
                if (was.added) UnityEngine.Object.Destroy(group);
                else { group.alpha = was.alpha; group.blocksRaycasts = was.blocks; group.interactable = was.interactable; }
            }
        }

        // ---- fine partita ----

        static void UpdateEnd(MatchFile m)
        {
            string top, status;
            if (!Account.Linked)
            {
                if (Account.Linking)
                {
                    top = "CONFIRM ON THE WEBSITE";
                    status = $"Your browser opened OPTCG Trainer. Check the code is <b>{Account.LinkCode}</b> and press Link.";
                }
                else
                {
                    top = "LINK YOUR ACCOUNT";
                    status = Account.LastError ?? "Link once: from then on every game goes to your account by itself.";
                }
            }
            else if (m.uploadError != null)
            {
                top = "OPEN";
                status = "This game wasn't uploaded: " + m.uploadError + ".";
            }
            else if (m.OfAnother(Account.UserId))
            {
                // scollegato mentre si giocava, e poi collegato a un altro account
                top = "OPEN";
                status = "You played this game with another account: it uploads there when you link it again.";
                openWhenReady = false;
            }
            else if (m.replayId == null)
            {
                top = "UPLOADING TO";
                status = Account.LastError ?? (Account.Later(m) ? "Not saved yet: the game is safe on your PC, it will retry later."
                    : $"Saving this game to {Safe(Account.Nickname)}'s account…");
            }
            else
            {
                top = "OPEN THIS GAME IN";
                int n = m.notes.Count;
                status = $"Saved on {Safe(Account.Nickname)}'s account" + (n > 0 ? $" · {n} note{(n == 1 ? "" : "s")}" : "") + (m.PendingNotes > 0 ? " (uploading notes…)" : "");
            }
            Look.SetLabel(endButton, $"<size=62%>{top}</size>\nOPTCG <color={Look.GoldHex}>TRAINER</color>");
            if (endStatus.text != status) endStatus.text = status;
            DrawCoach(m);

            if (openWhenReady && m.replayId != null && m.PendingNotes == 0)
            {
                openWhenReady = false;
                Account.OpenReplay(m.replayId);
            }
        }

        // ---- la striscia dell'Event Coach, sotto il riquadro ----

        const float StripW = 560, StripH = 96, StripLine = 40;

        // la riga ("Event Coach: 3/11 today · 8 to go") e, se la partita può contare, i tre tasti: quello che dice il log è già
        // acceso (con l'esito incerto nessuno), un clic lo cambia subito e si può ricliccare. Si rifà solo se cambia qualcosa
        static void DrawCoach(MatchFile m)
        {
            var (line, g) = CoachUi.EndLine(m);
            if (CoachRegional.Accepts(m)) line = CoachRegional.EndLabel(m);
            bool buttons = g != null && !g.added && (g.why == null || g.excluded);
            string lit = g == null ? "" : g.excluded ? "x" : g.result;
            // con la partita nel segno: una partita nuova con la stessa striscia rifà i tasti (se no i clic andrebbero a quella di prima)
            bool journal = line != null && dismissedJournal != m.id;
            if (line != null) PlaceJournal(journal);
            string sign = line == null ? null : m.id + "|" + line + "|" + buttons + "|" + lit + "|" + journal + "|" + m.coachMood + "|" + m.coachOppSkill + "|" + !string.IsNullOrEmpty(m.coachNote) + "|" + Screen.width + "x" + Screen.height;
            if (sign == coachDrawn) return;
            coachDrawn = sign;
            coachStrip.SetActive(line != null);
            feelingBox.gameObject.SetActive(line != null && !journalBroken);
            if (line == null) return;
            var strip = (RectTransform)coachStrip.transform;
            var box = (RectTransform)endBox.transform;
            float scaleY = coachPane.localScale.y / box.sizeDelta.y;
            Look.Place(strip, 0.07f, 0.98f, 0.86f, (buttons ? StripH : StripLine) * scaleY);
            foreach (Transform child in coachPane) UnityEngine.Object.Destroy(child.gameObject);
            foreach (Transform child in feelingPane) UnityEngine.Object.Destroy(child.gameObject);
            var text = CoachLook.Write(coachPane, 12, 6, StripW - 24, 30, line, 19, Color.white, false, TextAlignmentOptions.Center);
            text.enableAutoSizing = true; // un perché lungo si rimpicciolisce invece di uscire dalla striscia
            text.fontSizeMin = 12;
            text.fontSizeMax = 19;
            if (journal)
                CoachFeelings.Picker(feelingPane, m, () => OpenJournalNote(m), () => dismissedJournal = m.id);
            else
            {
                CoachLook.Write(feelingPane, 12, 6, StripW - 24, 26, "Game journal", 17, CoachLook.Soft, true, TextAlignmentOptions.Center);
                CoachLook.Hot(feelingPane, 0, 0, StripW, JournalClosedH, () => dismissedJournal = null);
            }
            if (!buttons) return;
            void Pill(float x, float w, string label, string result, Color on)
            {
                bool isOn = lit == result;
                CoachLook.Box(coachPane, x, 46, w, 36, isOn ? on : CoachLook.Plan, 5);
                CoachLook.Write(coachPane, x, 46, w, 36, label, 16, isOn && result == "x" ? CoachLook.Dark : isOn ? Color.white : CoachLook.Soft, true, TextAlignmentOptions.Center);
                CoachLook.Hot(coachPane, x, 46, w, 36, () => { if (!isOn) CoachStore.SetResult(g, result); });
            }
            Pill(80, 112, "WON", "w", CoachLook.Win);
            Pill(200, 112, "LOST", "l", CoachLook.Loss);
            Pill(320, 160, "DON'T COUNT", "x", CoachLook.Gold);
        }

        const float JournalClosedH = 36;
        static bool journalBroken; // le cose di Batsu da cui si misura il posto non ci sono più (versione nuova del sim): niente umore

        // Il riquadro dell'umore va sotto la riga della chat, largo come lei, sopra la mano: a fine partita si scrive «gg», e la chat e il
        // log non si coprono mai. Si misura da dove stanno davvero a ogni fotogramma (la finestra cambia, Batsu sposta le cose).
        static void PlaceJournal(bool open)
        {
            if (journalBroken) return;
            try { UnderChat(open ? CoachFeelings.PickerH : JournalClosedH); }
            catch (Exception e)
            {
                journalBroken = true;
                feelingBox.gameObject.SetActive(false);
                Plugin.Log.LogWarning("riquadro dell'umore: posto non trovato (" + e.Message + ")");
            }
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static void UnderChat(float height)
        {
            const float gap = 5, readable = 9; // unità del canvas; pixel sullo schermo delle scritte più piccole (14 nel disegno)
            var box = (RectTransform)endBox.transform;
            Rect chat = Look.In(box, game.go_ChatBox), mute = Look.In(box, game.go_ChatMute), send = Look.In(box, game.go_ChatButton);
            float left = Mathf.Min(chat.xMin, mute.xMin, send.xMin), width = Mathf.Max(chat.xMax, mute.xMax, send.xMax) - left;
            float top = Mathf.Min(chat.yMin, mute.yMin, send.yMin, Look.In(box, game.go_LogView).yMin) - gap;

            // se fino alla mano non ci sta si rimpicciolisce, ma deve restare leggibile: piuttosto copre un po' la mano
            float scale = width / StripW;
            float smallest = readable / (14 * box.GetComponentInParent<Canvas>().rootCanvas.scaleFactor);
            float room = top - gap - HandTop(box);
            if (height * scale > room) scale = Mathf.Min(scale, Mathf.Max(room / height, smallest));

            var size = new Vector2(StripW, height) * scale;
            var at = new Vector2(left + (width - size.x) / 2, top) - box.rect.center;
            if (feelingBox.sizeDelta == size && (feelingBox.anchoredPosition - at).sqrMagnitude < 0.01f) return;
            feelingBox.anchorMin = feelingBox.anchorMax = new Vector2(0.5f, 0.5f);
            feelingBox.pivot = new Vector2(0, 1);
            feelingBox.anchoredPosition = at;
            feelingBox.sizeDelta = size;
            feelingPane.localScale = new Vector3(scale, scale, 1);
        }

        // il bordo alto della mia mano, nelle misure del riquadro: dove la mette il sim (le carte intanto possono muoversi)
        static float HandTop(RectTransform box)
        {
            var hand = game.Lps_Players != null && game.Lps_Players.Count > 0 ? game.Lps_Players[0].Lgo_MyHand : null;
            var card = hand != null && hand.Count > 0 && hand[0] != null ? hand[0].transform as RectTransform : null;
            if (card == null) return float.MinValue;
            float y = game.sc_Locations.playerLocations[game.bFlipField ? 2 : 0].hand.y + card.rect.height * card.localScale.y / 2;
            return box.InverseTransformPoint(card.parent.TransformPoint(new Vector3(0, y))).y;
        }

        // l'avversario è uscito o la connessione è saltata. Il campo di Batsu si legge in un metodo a parte: se una versione
        // nuova del sim lo toglie, l'errore arriva qui (una volta) e non ferma tutto GameUi.Tick
        static bool OpponentLost(GameplayLogicScript g)
        {
            if (opponentFieldBroken) return false;
            try { return ReadOpponentLost(g); }
            catch (Exception e)
            {
                opponentFieldBroken = true;
                Plugin.Log.LogWarning("fine partita senza avversario: campo del sim non trovato (" + e.GetType().Name + ")");
                return false;
            }
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static bool ReadOpponentLost(GameplayLogicScript g) => g.bOpponentConnectionLost;

        // un testo che arriva dal sito (il nickname) si mostra così com'è, senza che diventi formattazione
        static string Safe(string text) => "<noparse>" + (text ?? "").Replace("</noparse>", "") + "</noparse>";

        static void WatchFinishedReplay()
        {
            var match = Match.ForGame(game);
            if (ReplayRoom.Active || match == null || !match.Finished) return;
            string path = match.backup;
            if (!System.IO.File.Exists(path)) return;
            openWhenReady = false;
            game.ReturnToMain();
            Plugin.Instance.StartCoroutine(OpenAfterLeaving(path));
        }

        static System.Collections.IEnumerator OpenAfterLeaving(string path)
        {
            // Let Unity finish the board cleanup and network shutdown before building a replay board.
            yield return null;
            yield return new WaitForEndOfFrame();
            if (!ProGate.On) yield break; // tornando al menu la mod si è bloccata
            string result = ReplayRoom.Open(path);
            if (!ReplayRoom.Active)
            {
                Plugin.Log.LogWarning("Watch replay: " + result);
                ReplayLibrary.Show();
                ReplayLibrary.SetStatus(result, true);
            }
        }

        static void EndClick()
        {
            var m = Match.ForGame(game);
            if (m == null) return;
            if (!Account.Linked) { openWhenReady = true; Account.StartLink(); return; }
            if (m.uploadError != null || m.OfAnother(Account.UserId) || (m.replayId != null && m.site != Account.Site)) { Account.Open(Account.Site); return; }
            if (m.replayId != null && m.PendingNotes == 0) { Account.OpenReplay(m.replayId); return; }
            openWhenReady = true; // si apre appena il caricamento finisce
            Account.Kick();
        }

        // ---- i clic e i tasti non devono passare al tavolo ----

        internal static bool PointerOverMod() => Over(Input.mousePosition) || ReplayRoom.Over(Input.mousePosition);

        /// true se il punto dello schermo (in pixel, dal basso a sinistra come Input.mousePosition) è sopra la mod.
        internal static bool Over(Vector2 p)
        {
            if (noteButton == null || Quiet) return false;
            // gira a ogni fotogramma: solo i riquadri, che contengono già tutto il resto (il logo sta dentro endBox)
            return Look.Contains(noteButton.transform as RectTransform, p) || Look.Contains(focusButton.transform as RectTransform, p)
                || (endBox != null && Look.Contains(endBox.transform as RectTransform, p)) || (panel != null && Look.Contains(panel.transform as RectTransform, p))
                || (coachStrip != null && coachStrip.activeInHierarchy && Look.Contains(coachStrip.transform as RectTransform, p))
                || (feelingBox != null && Look.Contains(feelingBox, p))
                || (ShareShot.Button != null && Look.Contains(ShareShot.Button.transform as RectTransform, p));
        }

        internal static bool AnyMouseDown => Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1) || Input.GetMouseButtonDown(2);
    }

    // Il sim legge H (ordina la mano) e T (ordina il trash) se la sua chat non è attiva: anche mentre scrivi una nota no,
    // né mentre scrivi il nome dell'evento nel Setup del coach.
    [HarmonyPatch(typeof(GameplayLogicScript), "HandleKeyboardAction")]
    static class NoKeysWhileTyping
    {
        static bool Prefix()
        {
            try { return !(GameUi.Typing || CoachUi.Typing); }
            catch (Exception) { return true; } // un errore della mod non deve mai fermare il sim
        }
    }

    // Il sim guarda da solo cosa c'è sotto il mouse (le carte), anche sotto i pannelli: sopra i nostri non deve.
    [HarmonyPatch(typeof(GameplayLogicScript), "HandleMouseHover")]
    static class NoHoverOverMod
    {
        static bool Prefix(GameplayLogicScript __instance)
        {
            try
            {
                if (!GameUi.PointerOverMod()) return true;
                __instance.go_FocusedObject = null; // così un clic che finisce qui non colpisce l'ultima carta passata col mouse
                return false;
            }
            catch (Exception) { return true; }
        }
    }

    [HarmonyPatch(typeof(GameplayLogicScript), "HandleMouseClick")]
    static class NoClickOverMod
    {
        // solo i clic che cominciano sopra la mod: un trascinamento di una carta finisce sempre normalmente
        static bool Prefix()
        {
            try { return !(GameUi.AnyMouseDown && GameUi.PointerOverMod()); }
            catch (Exception) { return true; }
        }
    }

    [HarmonyPatch(typeof(GameplayLogicScript), "HandleRightMouseClick")]
    static class NoRightClickOverMod
    {
        static bool Prefix()
        {
            try { return !BoardDraw.InterceptRightClick && !(GameUi.AnyMouseDown && GameUi.PointerOverMod()); }
            catch (Exception) { return true; }
        }
    }
}
