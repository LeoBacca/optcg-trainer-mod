// OPTCG Trainer — mod per OPTCGSim. Porta OPTCG Trainer dentro il sim:
//   menu principale  il pulsante OPTCG TRAINER (MenuButton.cs)
//   torneo           con Tournament Mode acceso in partita la mod non si vede (GameUi.Quiet, la casella in SettingsToggles.cs)
//   in partita       Add note, Focus mode, a fine partita "apri su OPTCG Trainer" (GameUi.cs, Match.cs)
//   sito             collegamento dell'account e caricamento di log e note (Account.cs, docs/site-api.md)
//   aggiornamenti    quando su GitHub c'è una release nuova la mod si aggiorna da sola; lo dice la riga sopra il pulsante (Updater.cs)
//   multiplayer      il codice della stanza di OPBounty messo da solo nel campo di Private (PasteCode.cs)
//   Event Coach      un piano di partite per un torneo: Setup da Settings, Today e Stats, il riquadro in Private, la riga a fine
//                    partita (CoachUi.cs e le altre Coach*.cs; i calcoli in Coach.cs, i file in CoachStore.cs e CoachFiles.cs)
//   blocchi          se il sim resta fermo, una riga nel log dice per quanto e perché (FrameWatch.cs)
//   sim aggiornato   la mod torna da sola quando il patcher di Batsu riapre il sim nuovo (SimUpdate.cs)
//   blocco           senza un account Pro collegato resta solo il pulsante del menu, con un avviso (ProGate.cs, la regola in ProRule.cs)
// Non cambia le regole né la rete del sim: aggiunge interfaccia, legge il log, scrive solo file suoi (Store.cs).
using System;
using System.Linq;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OPTCGTrainer
{
    [BepInPlugin(Guid, "OPTCG Trainer", Version)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "com.optcgtrainer.mod";
        public const string Version = "0.8.2";
        internal static ManualLogSource Log;
        internal static Plugin Instance;
        internal static Sprite LogoSprite;
        internal static ConfigEntry<bool> FocusMode, FocusFullscreen, CheckUpdates, AutoUpdate, PasteOPBountyCode, RightClickDraw, TournamentMode;
        internal static ConfigEntry<string> WindowBeforeFocus, WrongUpdate;
        static ConfigEntry<string> site;
        internal static string SiteUrlOverride;
        internal static string SiteUrl => SiteUrlOverride ?? site.Value;
        static int missingHooks;
        GUIStyle warning, updateButton;
        // i pezzi della mod che girano a ogni fotogramma, ognuno per conto suo: se uno va in errore (versione nuova del sim) gli altri continuano.
        // off: quelli che girano solo con la mod accesa (ProGate); quando si blocca, off toglie dal sim quello che ci avevano messo
        static readonly (string name, Action tick, Action off)[] Ticks =
        {
            ("menu", MenuButton.FollowSource, null), ("pro", ProGate.Tick, null), ("telecomando", DevCommands.Tick, null),
            ("partita", GameUi.Tick, GameUi.Off), ("disegno", BoardDraw.Tick, BoardDraw.Off), ("caselle", SettingsToggles.Tick, SettingsToggles.Off),
            ("incolla", PasteCode.Tick, PasteCode.Off), ("coach", CoachStore.Tick, () => { }), ("schermate del coach", CoachUi.Tick, CoachUi.Off),
            ("coach sul sito", CoachSync.Tick, () => { }), ("replay room", ReplayRoom.Tick, ReplayLibrary.Off),
        };
        readonly string[] lastError = new string[Ticks.Length];
        readonly bool[] running = new bool[Ticks.Length];

        // Tutto quello che la mod usa del sim, in un posto solo: a ogni versione nuova si guarda qui se qualcosa è sparito.
        static readonly (string type, string member)[] Hooks =
        {
            ("GameplayLogicScript", "SaveMyLogLines"),
            ("GameplayLogicScript", "ReplaySync_Reset"),
            ("GameplayLogicScript", "OnDestroy"),
            ("GameplayLogicScript", "GameStateStepTurnDirection"),
            ("GameplayLogicScript", "OnApplicationQuit"),
            ("GameplayLogicScript", "HandleKeyboardAction"),
            ("GameplayLogicScript", "HandleMouseHover"),
            ("GameplayLogicScript", "HandleMouseClick"),
            ("GameplayLogicScript", "HandleRightMouseClick"),
            ("GameplayLogicScript", "lDonSpacers"),
            ("PlayerState", "Lgo_MyDonCostArea"),
            ("GameplayLogicScript", "_replayJournal"),
            ("GameplayLogicScript", "_replaySealed"),
            ("GameplayLogicScript", "currentCombatLog"),
            ("GameplayLogicScript", "gsv_CurrentGame"),
            ("GameplayLogicScript", "go_FocusedObject"),
            ("GameplayLogicScript", "go_ReturnToMainMenu"),
            ("GameplayLogicScript", "go_DownloadLog"),
            ("GameplayLogicScript", "go_ReportBug"),
            ("GameplayLogicScript", "go_RequestCancelBtn"),
            ("GameplayLogicScript", "go_ChoiceButton1"),
            ("GameplayLogicScript", "go_YouWin"),
            ("GameplayLogicScript", "go_LogView"),
            ("GameplayLogicScript", "go_ChatBox"),
            ("GameplayLogicScript", "Lps_Players"),
            ("GameplayLogicScript", "card_Database"),
            ("GameplayLogicScript", "ShuffleDeck"),
            ("GameplayLogicScript", "ShuffleWithString"),
            ("GameplayLogicScript", "ShuffleHandIntoDeck"),
            ("CardDatabaseScript", "GetCardImage"),
            ("PlayerState", "Lgo_MyDeploy"),
            ("GameplayLogicScript", "go_P0Board"),
            ("GameplayLogicScript", "e_GameStyle"),
            ("GameplayLogicScript", "bOpponentConnectionLost"),
            ("GameplayLogicScript", "eMultiStyle"),
            ("GameplayLogicScript", "isPrivate"),
            ("GameplayLogicScript", "isTimerLobby"),
            ("GameplayLogicScript", "tls_Translation"),
            ("OPBMatchManager", "ActiveServerMatchNo"),
            ("GameplayLogicScript", "go_P1Board"),
            ("HostJoinScript", "go_Patchnotes"),
            ("HostJoinScript", "go_IPAddress"),
            ("HostJoinScript", "tmp_IPAddress"),
            ("HostJoinScript", "joinCode"),
            ("HostJoinScript", "roomID"),
            ("ReplayEvidenceJournal", "Path"),
            ("ReplayEvidenceJournal", "Id"),
            ("GameStateVars", "iTurnNumber"),
            // Event Coach
            ("HostJoinScript", "go_Settings"),
            ("HostJoinScript", "go_SettingsCanvas"),
            ("HostJoinScript", "go_SettingsBackButton"),
            ("HostJoinScript", "go_AutoDraw"),
            ("HostJoinScript", "go_Patreon"),
            ("HostJoinScript", "go_PlayerName"),
            ("HostJoinScript", "go_OPBounty"),
            ("HostJoinScript", "go_EasternToggle"),
            ("HostJoinScript", "go_JoinGame"),
            ("HostJoinScript", "go_Multiplayer"),
            ("CardDatabaseScript", "Instance"),
            ("CardDatabaseScript", "dict_Cards"),
            ("CardDefinition", "characterName"),
            ("CardDefinition", "cardColors"),
            ("CardDefinition", "cardType"),
            // la mod torna da sola dopo un aggiornamento del sim (SimUpdate.cs)
            ("UpdateCheckScript", "Start"),
            // Replay Room (ReplayRoom.cs; la guardia ha il suo elenco, ReplayGuard.Blocked: se ne manca un pezzo non si apre)
            ("GameplayLogicScript", "MakeMyCards"),
            ("GameplayLogicScript", "MakeMyLeader"),
            ("GameplayLogicScript", "MakeMyDon"),
            ("GameplayLogicScript", "MakeMyEmptyDecks"),
            ("GameplayLogicScript", "MakePlayersIfNecessary"),
            ("GameplayLogicScript", "SetupBoardObjects"),
            ("GameplayLogicScript", "CleanupMatch"),
            ("GameplayLogicScript", "ReturnToMain"),
            ("GameplayLogicScript", "AddLocalLogLine"),
            ("GameplayLogicScript", "RefreshDeployPositions"),
            ("GameplayLogicScript", "RefreshDonPositions"),
            ("GameplayLogicScript", "RefreshStagePositions"),
            ("GameplayLogicScript", "RefreshTrashPositions"),
            ("GameplayLogicScript", "RefreshLifePositions"),
            ("GameplayLogicScript", "RefreshLeaderPositions"),
            ("GameplayLogicScript", "RefreshDeckPositions"),
            ("GameplayLogicScript", "RefreshHandPositions"),
            ("GameplayLogicScript", "CleanUpTrashView"),
            ("GameplayLogicScript", "SortTrash"),
            ("GameplayLogicScript", "RemoveChoices"),
            ("GameplayLogicScript", "DrawAttackArrow"),
            ("GameplayLogicScript", "CardPower"),
            ("GameplayLogicScript", "GetCardCost"),
            ("GameplayLogicScript", "FindCardOwner"),
            ("GameplayLogicScript", "UpdateRenderRate"),
            ("GameplayLogicScript", "UpdateGuideText"),
            ("GameplayLogicScript", "go_Attacker"),
            ("GameplayLogicScript", "go_Defender"),
            ("GameplayLogicScript", "go_P0Attack"),
            ("GameplayLogicScript", "go_P1Attack"),
            ("GameplayLogicScript", "go_P0Name"),
            ("GameplayLogicScript", "go_YouLose"),
            ("GameplayLogicScript", "iCounterAmount"),
            ("GameplayLogicScript", "audAttack"),
            ("GameplayLogicScript", "audDraw"),
            ("GameplayLogicScript", "audDeploy"),
            ("GameplayLogicScript", "audDiscard"),
            ("GameplayLogicScript", "text_TurnCount"),
            ("GameplayLogicScript", "go_MenuManager"),
            ("GameplayLogicScript", "go_ChatBox"),
            ("GameplayLogicScript", "go_ChatMute"),
            ("GameplayLogicScript", "go_ChatButton"),
            ("GameplayLogicScript", "go_LogView"),
            ("GameplayLogicScript", "sc_Locations"),
            ("HostJoinScript", "SetMain"),
            ("HostJoinScript", "SetSolo"),
            ("HostJoinScript", "SetMultiRematch"),
            ("CardLogicScript", "lgo_AttachedDon"),
            ("CardLogicScript", "vDestination"),
            ("CardLogicScript", "LoadCardDefinition"),
            ("CardLogicScript", "SetFaceUp"),
            ("LiveCard", "bForcedFaceUp"),
            ("LiveCard", "iHandUIOrder"),
            ("LiveCard", "bSummonSick"),
            ("GameplayState", "Observing"),
            ("GameplayState", "ObservingCombat"),
        };

        void Awake()
        {
            Log = Logger;
            Instance = this;
            QuietInPlayerLog();
            Log.LogInfo($"OPTCG Trainer {Version} su Unity {Application.version} / {Application.unityVersion}");
            SimUpdate.CleanUp();
            site = Config.Bind("Site", "Url", "https://optcgtrainer.com", "The OPTCG Trainer website the mod links to and uploads games to.");
            FocusMode = Config.Bind("Game", "FocusMode", false, "Focus mode: during a game, hide everything except the board, the choices, Back to Main and Concede.");
            RightClickDraw = Config.Bind("Game", "RightClickDraw", true, "Hold right-click during a match to draw on the board. Left-click clears the drawing.");
            FocusFullscreen = Config.Bind("Game", "FocusFullscreen", true, "Focus mode also turns the window into full screen (like F11 in a browser). Turning Focus mode off brings the window back.");
            CheckUpdates = Config.Bind("Updates", "Check", true, "When OPTCGSim starts, ask GitHub if there's a newer OPTCG Trainer. Off: no updates at all.");
            AutoUpdate = Config.Bind("Updates", "AutoUpdate", true, "Install a newer OPTCG Trainer by itself: the mod downloads only its own file, checks it and puts it in place, and the next start of OPTCGSim uses it. Off: the line above the OPTCG TRAINER button offers it, and nothing is downloaded until you click.");
            WrongUpdate = Config.Bind("Updates", "WrongUpdate", "", "Used by the mod: an update that wasn't right, so it isn't downloaded again at every start. Leave it empty.");
            WindowBeforeFocus = Config.Bind("Game", "WindowBeforeFocus", "", "Used by the mod: the window to go back to when Focus mode is turned off. Leave it empty.");
            PasteOPBountyCode = Config.Bind("Multiplayer", "PasteOPBountyCode", true, "When the OPBounty program copies a room code for you (PLEASE PASTE LOBBY CODE), put it in the Join field of the Private screen by itself. You still press Join.");
            DevCommands.Init();
            // prima di tutto il resto: se una versione nuova del sim rompe la mod, l'aggiornamento che la ripara si trova lo stesso.
            // Le cose nuove di Awake vanno sempre sotto questa riga
            try { Updater.Init(); } catch (Exception e) { Log.LogWarning("aggiornamenti: " + e.Message); }
            TournamentMode = Config.Bind("Game", "TournamentMode", false, "Tournament Mode: during a game, from the opening of the board to the return to the menu, the mod shows nothing and does nothing on the board, like OPTCGSim without the mod. Games are still saved and uploaded.");
            Watch(FrameWatch.Init);
            CheckHooks();
            LoadLogo();
            Patch();
            // se il controllo degli aggiornamenti del sim era già partito prima della mod, l'aggancio a Start è arrivato tardi
            // (in un metodo a parte: se un giorno UpdateCheckScript sparisce, qui c'è solo un'eccezione e Awake va avanti)
            try { SimUpdate.BeginIfChecking(); }
            catch (Exception e) { Log.LogWarning("aggiornamento del sim: " + e.Message); }
            Account.Init(); // il resto (partite rimaste indietro, caricamento) parte quando ProGate accende la mod
            SceneManager.sceneLoaded += (scene, mode) =>
            {
                SimUpdate.SceneLoaded(scene);
                if (MenuButton.Instance == null) StartCoroutine(MenuButton.AddWhenReady());
            };
        }

        // BepInEx copia ogni sua riga di log anche nel Player.log del sim, e il programma OPBounty legge proprio quel file per
        // capire la stanza creata, chi è entrato e chi ha vinto (docs/ricerca-opbounty.md). Da qui in poi le righe della mod
        // vanno solo nel file di BepInEx (LogOutput.log nella cartella di BepInEx): per OPBounty il log è quello di un sim senza mod.
        static void QuietInPlayerLog()
        {
            try
            {
                foreach (var listener in BepInEx.Logging.Logger.Listeners.OfType<UnityLogListener>().ToList())
                    BepInEx.Logging.Logger.Listeners.Remove(listener);
            }
            catch (Exception e) { Log.LogWarning("le righe della mod restano anche nel Player.log: " + e.Message); }
        }

        // un aggancio alla volta: se uno non va (versione nuova del sim), gli altri funzionano lo stesso e il sim non si ferma
        static void Patch()
        {
            var harmony = new Harmony(Guid);
            Type[] types;
            // se un tipo della mod non si carica (un tipo di Batsu sparito), restano tutti gli altri
            try { types = typeof(Plugin).Assembly.GetTypes(); }
            catch (ReflectionTypeLoadException e) { missingHooks++; types = e.Types.Where(t => t != null).ToArray(); Log.LogError("tipi della mod non caricati: " + e.Message); }
            // la guardia della Replay Room
            try { ReplayGuard.Install(harmony); } catch (Exception e) { Log.LogError("guardia della Replay Room: " + e.Message); }
            foreach (var type in types.Where(t => t.GetCustomAttributes(typeof(HarmonyPatch), false).Length > 0))
            {
                try { harmony.CreateClassProcessor(type).Patch(); }
                catch (Exception e)
                {
                    missingHooks++;
                    Log.LogError($"aggancio {type.Name} non applicato: {e.Message}");
                }
            }
        }

        // il cronometro dei fermi è solo un aiuto: se in una versione nuova del sim va in errore si spegne, e il resto gira come sempre
        static bool watching = true;
        static void Watch(Action a)
        {
            if (!watching) return;
            try { a(); }
            catch (Exception e) { watching = false; Log.LogWarning("cronometro dei fermi spento: " + e.Message); }
        }

        static readonly Action frame = () => FrameWatch.Frame();
        void OnApplicationFocus(bool on) => Watch(() => FrameWatch.Focus(on));

        void Update()
        {
            Watch(frame);
            for (int i = 0; i < Ticks.Length; i++)
            {
                double from = FrameWatch.Start();
                try
                {
                    var (_, tick, off) = Ticks[i];
                    if (off == null || ProGate.On) { running[i] = true; tick(); }
                    else if (running[i]) { off(); running[i] = false; } // dopo: se off va in errore, si riprova al prossimo fotogramma
                }
                catch (Exception e)
                {
                    // un errore della mod non deve mai fermare il sim: si scrive nel log (la prima volta, poi ogni tanto) e si va avanti
                    var text = e.ToString();
                    if (text != lastError[i] || Time.frameCount % 600 == 0) Log.LogError(Ticks[i].name + ": " + text);
                    lastError[i] = text;
                }
                FrameWatch.Piece(i, Ticks[i].name, FrameWatch.Now - from);
            }
        }

        static void CheckHooks()
        {
            var game = typeof(GameplayLogicScript).Assembly;
            const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            foreach (var (typeName, member) in Hooks)
            {
                var type = game.GetType(typeName);
                bool found = type != null && type.GetMember(member, all).Length > 0;
                if (!found)
                {
                    missingHooks++;
                    Log.LogError($"aggancio {typeName}.{member}: MANCA");
                }
            }
            Log.LogInfo(missingHooks == 0 ? $"tutti i {Hooks.Length} agganci ci sono" : $"{missingHooks} agganci mancanti");
        }

        static void LoadLogo()
        {
            try
            {
                using var stream = typeof(Plugin).Assembly.GetManifestResourceStream("OPTCGTrainer.logo.png");
                var bytes = new byte[stream.Length];
                stream.Read(bytes, 0, bytes.Length);
                var logo = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                ImageConversion.LoadImage(logo, bytes);
                LogoSprite = Sprite.Create(logo, new Rect(0, 0, logo.width, logo.height), new Vector2(0.5f, 0.5f));
            }
            catch (Exception e)
            {
                Log.LogWarning("logo non caricato: " + e.Message);
            }
        }

        // Solo se qualcosa non va: dopo un aggiornamento del sim una riga piccola in alto dice che una parte della mod è spenta.
        // Sotto, se su GitHub c'è una versione nuova, la si offre qui: il pulsante OPTCG TRAINER (con la sua riga) può mancare.
        void OnGUI()
        {
            if (GameUi.Quiet) return; // Tournament Mode: in partita niente scritte
            bool menuMissing = MenuButton.Instance == null && !GameUi.InGame && !ReplayRoom.Active;
            if (missingHooks == 0 && !menuMissing) return;
            float scale = Screen.height / 1080f;
            warning ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.UpperCenter, fontSize = Mathf.RoundToInt(14 * scale), richText = true };
            if (missingHooks > 0)
            {
                var old = GUI.color;
                GUI.color = new Color(1f, 0.55f, 0.45f);
                GUI.Label(new Rect(0, 4, Screen.width, 40), $"OPTCG Trainer {Version}: this OPTCGSim version changed, some mod features are off. Check for a mod update.", warning);
                GUI.color = old;
            }
            var update = Updater.Text;
            if (update == null) return;
            var line = new Rect(Screen.width / 2f - 260 * scale, (missingHooks > 0 ? 28 : 8) * scale, 520 * scale, 30 * scale);
            updateButton ??= new GUIStyle(GUI.skin.button) { fontSize = Mathf.RoundToInt(14 * scale), richText = true };
            if (!Updater.Clickable) GUI.Label(line, update, warning);
            else if (GUI.Button(line, update, updateButton)) Updater.Install();
        }
    }
}
