// Disegno veloce sul tavolo col tasto destro (come le frecce di chess.com, ma a mano libera):
//   - tieni premuto il tasto destro in partita e trascina per disegnare sul tavolo (puoi fare più tratti di fila);
//   - un clic col tasto sinistro da qualsiasi parte cancella tutto, senza mai bloccare il clic sul gioco;
//   - un clic veloce col tasto destro su un DON (senza trascinare) continua a mettere/togliere gli spazi tra i DON;
//   - in Settings c'è la casella «Right-click draw» per accenderlo o spegnerlo (SettingsToggles.cs); con Tournament Mode non c'è.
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

        /// True quando siamo in partita con il disegno acceso: intercettiamo il tasto destro di Batsu e
        /// lasciamo passare lo spazio sui DON solo se si rilascia senza trascinare.
        internal static bool InterceptRightClick =>
            GameUi.InGame && !GameUi.Quiet && Plugin.RightClickDraw != null && Plugin.RightClickDraw.Value;

        internal static int StrokeCount => strokes.Count;

        /// La mod si blocca (ProGate): via il disegno. Da sbloccata Tick lo rifà.
        internal static void Off()
        {
            Clear();
            CancelPress();
            if (overlay != null) UnityEngine.Object.Destroy(overlay);
            overlay = null;
        }

        // ---- disegno in partita ----

        internal static void Tick()
        {
            var game = GameUi.Game;
            if (game == null || !InterceptRightClick)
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

#if DEVTOOLS
        // Solo per le prove automatiche (DevCommands): simula uno scarabocchio a coordinate schermo (origine in alto) o un clic sinistro.
        internal static string DevDraw(Vector2[] screenTopOrigin)
        {
            var game = GameUi.Game;
            if (!GameUi.InGame || game == null) return "not in game";
            if (!InterceptRightClick) return "disabled"; // la stessa domanda che si fa per il tasto destro vero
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
