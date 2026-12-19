// Disegno veloce sul tavolo col tasto destro (come le frecce di chess.com, ma a mano libera):
//   - tieni premuto il tasto destro in partita e trascina per disegnare sul tavolo (puoi fare più tratti di fila);
//   - un clic col tasto sinistro da qualsiasi parte cancella tutto, senza mai bloccare il clic sul gioco;
//   - un clic veloce col tasto destro su un DON (senza trascinare) continua a mettere/togliere gli spazi tra i DON;
//   - in Settings (a sinistra, sotto Resolution) c'è la casella «Right-click draw» per accenderlo o spegnerlo.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OPTCGTrainer
{
    internal sealed class BoardStrokeGraphic : MaskableGraphic
    {
        static readonly Color32 OutlineColor = new Color32(18, 22, 32, 255);
        static readonly Color32 FillColor = new Color32(255, 212, 42, 255);
        internal readonly List<InkPoint> points = new List<InkPoint>();

        internal Vector2 Local(InkPoint p) =>
            rectTransform.rect.min + Vector2.Scale(new Vector2(p.x, p.y), rectTransform.rect.size);

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            if (points.Count == 0) return;
            float h = rectTransform.rect.height;
            float fill = Mathf.Max(2f, h * 0.0032f);
            float border = Mathf.Max(1f, h * 0.0014f);
            DrawPass(vh, fill + border, OutlineColor);
            DrawPass(vh, fill, FillColor);
        }

        void DrawPass(VertexHelper vh, float r, Color32 tint)
        {
            Vector2 prev = Local(points[0]);
            AddCap(vh, prev, r, tint);
            for (int i = 1; i < points.Count; i++)
            {
                Vector2 next = Local(points[i]);
                Vector2 delta = next - prev;
                if (delta.sqrMagnitude > 0.0001f)
                {
                    Vector2 n = Vector2.Perpendicular(delta.normalized) * r;
                    int j = vh.currentVertCount;
                    vh.AddVert(prev + n, tint, Vector2.zero);
                    vh.AddVert(next + n, tint, Vector2.zero);
                    vh.AddVert(next - n, tint, Vector2.zero);
                    vh.AddVert(prev - n, tint, Vector2.zero);
                    vh.AddTriangle(j, j + 1, j + 2);
                    vh.AddTriangle(j, j + 2, j + 3);
                }
                AddCap(vh, next, r, tint);
                prev = next;
            }
        }

        static void AddCap(VertexHelper vh, Vector2 center, float r, Color32 tint)
        {
            int j = vh.currentVertCount;
            vh.AddVert(center, tint, Vector2.zero);
            for (int k = 0; k < 8; k++)
            {
                float a = k * Mathf.PI / 4f;
                vh.AddVert(center + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r, tint, Vector2.zero);
            }
            for (int k = 0; k < 8; k++) vh.AddTriangle(j, j + 1 + k, j + 1 + (k + 1) % 8);
        }
    }

    static class BoardDraw
    {
        const float DragThresholdSq = 36f; // 6 px: sotto è un clic (es. spazio sui DON), sopra si disegna
        const float SampleMinDistSq = 6.25f; // 2.5 px tra due punti consecutivi
        const int MaxPointsPerStroke = 1500;
        const int MaxStrokes = 64;

        static GameObject overlay;
        static RectTransform area;
        static Camera overlayCam;
        static readonly List<BoardStrokeGraphic> strokes = new List<BoardStrokeGraphic>();
        static BoardStrokeGraphic active;
        static bool pressing, dragging;
        static Vector2 downPos;
        static GameObject downDon;
        static int generation = -1;
        static MethodInfo refreshDon;

        // impostazione in Settings
        static HostJoinScript host;
        static float nextHostLook;
        static GameObject settingsToggleObj;
        static Toggle settingsToggle;
        static TextMeshProUGUI settingsHint;
        static bool settingsShown;

        /// True quando siamo in partita con il disegno acceso: intercettiamo il tasto destro di Batsu e
        /// lasciamo passare lo spazio sui DON solo se si rilascia senza trascinare.
        internal static bool InterceptRightClick =>
            GameUi.InGame && Plugin.RightClickDraw != null && Plugin.RightClickDraw.Value;

        internal static int StrokeCount => strokes.Count;

        internal static void Tick()
        {
            TickSettings();
            TickGame();
        }

        /// La mod si blocca (ProGate): via il disegno e la casella in Settings. Da sbloccata Tick li rifà.
        internal static void Off()
        {
            Clear();
            CancelPress();
            foreach (var go in new[] { overlay, settingsToggleObj, settingsHint != null ? settingsHint.gameObject : null }) if (go != null) UnityEngine.Object.Destroy(go);
            overlay = null;
            host = null;
        }

        // ---- disegno in partita ----

        static void TickGame()
        {
            var game = GameUi.Game;
            bool enabled = Plugin.RightClickDraw != null && Plugin.RightClickDraw.Value;
            if (!GameUi.InGame || game == null || !enabled)
            {
                CancelPress();
                if (strokes.Count > 0) Clear();
                if (overlay != null && overlay.activeSelf) overlay.SetActive(false);
                return;
            }

            if (generation != Match.Generation)
            {
                generation = Match.Generation;
                CancelPress();
                Clear();
            }

            if (overlay == null) EnsureOverlay(game);
            if (overlay == null) return;

            bool show = !ShareShot.Hiding;
            if (overlay.activeSelf != show) overlay.SetActive(show);
            if (!show) return;

            // Tasto sinistro: cancella subito lo scarabocchio (il clic passa normalmente al gioco).
            if (Input.GetMouseButtonDown(0))
            {
                if (strokes.Count > 0 || pressing)
                {
                    Clear();
                    CancelPress();
                }
            }

            if (Input.GetMouseButtonDown(1))
            {
                if (!GameUi.PointerOverMod() && !GameUi.Typing && !CoachUi.IsOpen)
                {
                    pressing = true;
                    dragging = false;
                    downPos = Input.mousePosition;
                    downDon = FocusedDon(game);
                }
            }

            if (pressing && Input.GetMouseButton(1))
            {
                Vector2 pos = Input.mousePosition;
                if (!dragging)
                {
                    if ((pos - downPos).sqrMagnitude >= DragThresholdSq)
                    {
                        dragging = true;
                        StartStroke();
                        AddScreenPoint(downPos);
                        AddScreenPoint(pos);
                    }
                }
                else
                {
                    AddScreenPoint(pos);
                }
            }

            if (pressing && (Input.GetMouseButtonUp(1) || !Input.GetMouseButton(1)))
            {
                if (!dragging && downDon != null) ToggleDonSpacer(game, downDon);
                CancelPress();
            }
        }

        static void EnsureOverlay(GameplayLogicScript game)
        {
            if (game.go_ChoiceButton1 == null) return;
            var rootCanvas = game.go_ChoiceButton1.GetComponentInParent<Canvas>(true)?.rootCanvas;
            if (rootCanvas == null) return;

            overlay = new GameObject("OPTCGTrainerBoardDraw", typeof(RectTransform));
            area = (RectTransform)overlay.transform;
            area.SetParent(rootCanvas.transform, false);
            Look.Place(area, 0, 0, 1, 1);

            // Sopra al tavolo e alle carte, ma sotto ai pannelli della mod (Add note e fine partita stanno a 30000).
            // Niente GraphicRaycaster: nessun clic o hover viene mai intercettato da questo strato.
            var canvas = overlay.AddComponent<Canvas>();
            canvas.overrideSorting = true;
            var layers = SortingLayer.layers;
            if (layers.Length > 0) canvas.sortingLayerID = layers[layers.Length - 1].id;
            canvas.sortingOrder = 29990;
            overlayCam = rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay ? rootCanvas.worldCamera : null;
        }

        static void StartStroke()
        {
            if (overlay == null) return;
            while (strokes.Count >= MaxStrokes)
            {
                var oldest = strokes[0];
                strokes.RemoveAt(0);
                if (oldest != null) UnityEngine.Object.Destroy(oldest.gameObject);
            }
            var go = new GameObject("BoardStroke", typeof(RectTransform));
            go.transform.SetParent(overlay.transform, false);
            Look.Place((RectTransform)go.transform, 0, 0, 1, 1);
            var g = go.AddComponent<BoardStrokeGraphic>();
            g.raycastTarget = false;
            strokes.Add(g);
            active = g;
        }

        static void AddScreenPoint(Vector2 screenPos)
        {
            if (active == null || area == null) return;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(area, screenPos, overlayCam, out var local)) return;
            var rect = area.rect;
            if (rect.width <= 0 || rect.height <= 0 || !rect.Contains(local)) return;
            if (active.points.Count >= MaxPointsPerStroke) StartStroke();
            var list = active.points;
            if (list.Count > 0 && (active.Local(list[list.Count - 1]) - local).sqrMagnitude < SampleMinDistSq) return;
            list.Add(new InkPoint
            {
                x = (local.x - rect.xMin) / rect.width,
                y = (local.y - rect.yMin) / rect.height,
            });
            active.SetVerticesDirty();
        }

        internal static void Clear()
        {
            active = null;
            for (int i = 0; i < strokes.Count; i++)
                if (strokes[i] != null) UnityEngine.Object.Destroy(strokes[i].gameObject);
            strokes.Clear();
        }

        static void CancelPress()
        {
            pressing = false;
            dragging = false;
            active = null;
            downDon = null;
        }

        // ---- spazi sui DON (stessa logica di GameplayLogicScript.HandleRightMouseClick) ----

        static GameObject FocusedDon(GameplayLogicScript g)
        {
            var focused = g.go_FocusedObject;
            if (focused == null || focused.GetComponent<CardLogicScript>() == null) return null;
            if (g.Lps_Players == null || g.Lps_Players.Count == 0) return null;
            var dons = g.Lps_Players[0].Lgo_MyDonCostArea;
            return dons != null && dons.Contains(focused) ? focused : null;
        }

        static void ToggleDonSpacer(GameplayLogicScript g, GameObject don)
        {
            if (g == null || don == null || g.Lps_Players == null || g.Lps_Players.Count == 0) return;
            var dons = g.Lps_Players[0].Lgo_MyDonCostArea;
            if (dons == null) return;
            int idx = dons.IndexOf(don);
            if (idx <= 0 || g.lDonSpacers == null) return;
            if (g.lDonSpacers.Contains(idx)) g.lDonSpacers.Remove(idx);
            else g.lDonSpacers.Add(idx);
            refreshDon ??= AccessTools.Method(typeof(GameplayLogicScript), "RefreshDonPositions");
            refreshDon?.Invoke(g, null);
        }

        // ---- casella ON/OFF in Settings (colonna sinistra, sotto Resolution) ----

        static void TickSettings()
        {
            if (host == null)
            {
                if (Time.realtimeSinceStartup < nextHostLook) return;
                nextHostLook = Time.realtimeSinceStartup + 1f;
                host = UnityEngine.Object.FindAnyObjectByType<HostJoinScript>(FindObjectsInactive.Include);
                settingsToggleObj = null;
                settingsToggle = null;
                settingsHint = null;
                settingsShown = false;
                if (host == null) return;
            }

            var canvas = host.go_SettingsCanvas;
            bool open = canvas != null && canvas.activeInHierarchy;
            if (open && settingsToggleObj == null) BuildSettingsToggle(canvas);
            if (settingsToggleObj != null && open != settingsShown)
            {
                settingsShown = open;
                if (open)
                {
                    if (settingsToggle != null && Plugin.RightClickDraw != null)
                        settingsToggle.SetIsOnWithoutNotify(Plugin.RightClickDraw.Value);
                    PlaceSettingsToggle(canvas);
                }
            }
        }

        static void BuildSettingsToggle(GameObject canvas)
        {
            try
            {
                // Mai prendere il Toggle interno al menu a tendina Resolution (TMP_Dropdown): cerchiamo una vera casella di Settings.
                GameObject template = host.go_AutoDraw;
                if (template == null)
                {
                    foreach (var t in canvas.GetComponentsInChildren<Toggle>(true))
                    {
                        if (t.GetComponentInParent<TMP_Dropdown>(true) != null || t.GetComponentInParent<Dropdown>(true) != null) continue;
                        template = t.gameObject;
                        break;
                    }
                }
                if (template == null) return;

                settingsToggleObj = Look.SafeCopy(template, canvas.transform);
                settingsToggleObj.name = "OPTCGTrainerRightClickDraw";

                settingsToggle = settingsToggleObj.GetComponent<Toggle>();
                if (settingsToggle == null) { UnityEngine.Object.Destroy(settingsToggleObj); settingsToggleObj = null; return; }
                settingsToggle.onValueChanged = new Toggle.ToggleEvent();
                settingsToggle.SetIsOnWithoutNotify(Plugin.RightClickDraw.Value);
                settingsToggle.onValueChanged.AddListener(on =>
                {
                    Plugin.RightClickDraw.Value = on;
                    if (!on) { Clear(); CancelPress(); }
                    Plugin.Log.LogInfo("Right-click draw " + (on ? "acceso" : "spento"));
                });

                var uiText = settingsToggleObj.GetComponentInChildren<Text>(true);
                if (uiText != null)
                {
                    uiText.text = "Right-click draw";
                    uiText.horizontalOverflow = HorizontalWrapMode.Overflow;
                    uiText.verticalOverflow = VerticalWrapMode.Overflow;
                }
                var tmp = settingsToggleObj.GetComponentInChildren<TMP_Text>(true);
                if (tmp != null)
                {
                    tmp.text = "Right-click draw";
                    tmp.textWrappingMode = TextWrappingModes.NoWrap;
                }

                // piccola spiegazione sotto la casella (figlia del canvas, così non eredita l'eventuale scala della casella)
                var font = host.go_Settings != null ? host.go_Settings.GetComponentInChildren<TMP_Text>(true) : null;
                settingsHint = Look.NewText(canvas.transform, font, "OPTCGTrainerRightClickDrawHint", 15, TextAlignmentOptions.TopLeft);
                settingsHint.text = "Hold right-click in a match to draw.\nLeft-click clears.";
                settingsHint.color = new Color(1f, 0.96f, 0.88f, 0.95f);
                settingsHint.outlineWidth = 0.2f;
                settingsHint.outlineColor = new Color32(55, 25, 0, 200);
                settingsHint.textWrappingMode = TextWrappingModes.Normal;
                settingsHint.enableAutoSizing = false;

                PlaceSettingsToggle(canvas);
                Plugin.Log.LogInfo("casella Right-click draw aggiunta in Settings");
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("casella Right-click draw non aggiunta: " + e.Message);
                if (settingsToggleObj != null) UnityEngine.Object.Destroy(settingsToggleObj);
                if (settingsHint != null) UnityEngine.Object.Destroy(settingsHint.gameObject);
                settingsToggleObj = null;
                settingsToggle = null;
                settingsHint = null;
            }
        }

        static void PlaceSettingsToggle(GameObject canvas)
        {
            if (settingsToggleObj == null || host == null || host.go_SettingsBackButton == null) return;
            var resolution = canvas.GetComponentInChildren<TMP_Dropdown>(true);
            if (resolution == null) return;
            Canvas.ForceUpdateCanvases();
            var res = (RectTransform)resolution.transform;
            var resLocal = (Vector2)canvas.transform.InverseTransformPoint(res.TransformPoint(res.rect.center));
            float k = ((RectTransform)host.go_SettingsBackButton.transform).rect.height / 110f;

            var rt = (RectTransform)settingsToggleObj.transform;
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0f, 0.5f);
            float leftX = resLocal.x - 110f * k;
            // sotto Resolution; dalla 1.46b lì c'è «Quick Target Exclusions», e allora sotto all'ultima cosa di Batsu in quella colonna
            float last = canvas.transform.Cast<Transform>().Where(t => t.gameObject.activeSelf && !t.name.StartsWith("OPTCGTrainer"))
                .Select(t => Look.In((RectTransform)canvas.transform, t.gameObject))
                .Where(r => r.xMin < leftX + 220f * k && r.xMax > leftX && r.yMax < resLocal.y).Select(r => r.yMin).DefaultIfEmpty(resLocal.y).Min();
            float toggleY = Mathf.Min(resLocal.y - 108f * k, last - 34f * k);
            rt.anchoredPosition = new Vector2(leftX, toggleY);

            if (settingsHint != null)
            {
                var hrt = settingsHint.rectTransform;
                hrt.anchorMin = hrt.anchorMax = new Vector2(0.5f, 0.5f);
                hrt.pivot = new Vector2(0f, 1f);
                hrt.anchoredPosition = new Vector2(leftX, toggleY - 26f * k);
                hrt.sizeDelta = new Vector2(270f * k, 56f * k);
                settingsHint.fontSize = 15f * k;
            }
        }

#if DEVTOOLS
        // Solo per le prove automatiche (DevCommands): simula uno scarabocchio a coordinate schermo (origine in alto) o un clic sinistro.
        internal static string DevDraw(Vector2[] screenTopOrigin)
        {
            var game = GameUi.Game;
            if (!GameUi.InGame || game == null) return "not in game";
            if (!Plugin.RightClickDraw.Value) return "disabled";
            if (overlay == null) EnsureOverlay(game);
            if (overlay == null) return "no overlay";
            overlay.SetActive(true);
            StartStroke();
            foreach (var p in screenTopOrigin) AddScreenPoint(new Vector2(p.x, Screen.height - p.y));
            active = null;
            return $"strokes={strokes.Count}, points={strokes[strokes.Count - 1].points.Count}";
        }

        internal static string DevClear()
        {
            Clear();
            CancelPress();
            return $"strokes={strokes.Count}";
        }
#endif
    }
}
