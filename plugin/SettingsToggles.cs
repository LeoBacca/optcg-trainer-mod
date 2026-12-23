// Le caselle della mod in Settings (a sinistra, sotto l'ultima cosa di Batsu in quella colonna), ognuna con la sua spiegazione piccola:
//   Right-click draw    il disegno col tasto destro (BoardDraw.cs)
//   Tournament Mode     in partita la mod non si vede e non fa niente sul tavolo (GameUi.Quiet)
using System;
using System.Linq;
using BepInEx.Configuration;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OPTCGTrainer
{
    static class SettingsToggles
    {
        sealed class Row
        {
            internal string name, label, hint;
            internal float hintWidth;
            internal Func<ConfigEntry<bool>> value;
            internal GameObject box;
            internal Toggle toggle;
            internal TextMeshProUGUI note;
        }

        static readonly Row[] rows =
        {
            new Row { name = "OPTCGTrainerRightClickDraw", label = "Right-click draw", hint = "Hold right-click in a match to draw.\nLeft-click clears.", hintWidth = 270, value = () => Plugin.RightClickDraw },
            new Row { name = "OPTCGTrainerTournamentMode", label = "Tournament Mode", hint = "Hides OPTCG Trainer during games, like\nthe plain simulator. Games are still saved.", hintWidth = 330, value = () => Plugin.TournamentMode },
        };

        static HostJoinScript host;
        static float nextLook;
        static bool built, shown;
        static Vector2 canvasSize;

        internal static void Tick()
        {
            if (host == null)
            {
                if (Time.realtimeSinceStartup < nextLook) return;
                nextLook = Time.realtimeSinceStartup + 1f;
                host = UnityEngine.Object.FindAnyObjectByType<HostJoinScript>(FindObjectsInactive.Include);
                built = shown = false;
                if (host == null) return;
            }

            var canvas = host.go_SettingsCanvas;
            bool open = canvas != null && canvas.activeInHierarchy;
            if (open && !built) Build(canvas);
            if (!built) return;
            var size = open ? ((RectTransform)canvas.transform).rect.size : canvasSize;
            if (open == shown && size == canvasSize) return; // appena aperta, o la finestra ha cambiato forma
            shown = open;
            canvasSize = size;
            if (!open) return;
            foreach (var row in rows) row.toggle.SetIsOnWithoutNotify(row.value().Value);
            Place(canvas);
        }

        /// La mod si blocca (ProGate): via le caselle. Da sbloccata Tick le rifà.
        internal static void Off()
        {
            Remove();
            host = null;
        }

        static void Remove()
        {
            foreach (var row in rows)
            {
                if (row.box != null) UnityEngine.Object.Destroy(row.box);
                if (row.note != null) UnityEngine.Object.Destroy(row.note.gameObject);
                row.box = null; row.toggle = null; row.note = null;
            }
            built = false;
        }

        static void Build(GameObject canvas)
        {
            try
            {
                // Mai prendere il Toggle interno al menu a tendina Resolution (TMP_Dropdown): cerchiamo una vera casella di Settings.
                GameObject template = host.go_AutoDraw;
                if (template == null)
                    template = canvas.GetComponentsInChildren<Toggle>(true)
                        .FirstOrDefault(t => t.GetComponentInParent<TMP_Dropdown>(true) == null && t.GetComponentInParent<Dropdown>(true) == null)?.gameObject;
                if (template == null || template.GetComponent<Toggle>() == null) return;

                var font = host.go_Settings != null ? host.go_Settings.GetComponentInChildren<TMP_Text>(true) : null;
                foreach (var row in rows)
                {
                    row.box = Look.SafeCopy(template, canvas.transform);
                    row.box.name = row.name;
                    row.toggle = row.box.GetComponent<Toggle>();
                    row.toggle.onValueChanged = new Toggle.ToggleEvent();
                    row.toggle.SetIsOnWithoutNotify(row.value().Value);
                    row.toggle.onValueChanged.AddListener(on =>
                    {
                        row.value().Value = on;
                        Plugin.Log.LogInfo(row.label + (on ? " acceso" : " spento"));
                    });

                    var uiText = row.box.GetComponentInChildren<Text>(true);
                    if (uiText != null)
                    {
                        uiText.text = row.label;
                        uiText.horizontalOverflow = HorizontalWrapMode.Overflow;
                        uiText.verticalOverflow = VerticalWrapMode.Overflow;
                    }
                    var tmp = row.box.GetComponentInChildren<TMP_Text>(true);
                    if (tmp != null)
                    {
                        tmp.text = row.label;
                        tmp.textWrappingMode = TextWrappingModes.NoWrap;
                    }

                    // piccola spiegazione sotto la casella (figlia del canvas, così non eredita l'eventuale scala della casella)
                    row.note = Look.NewText(canvas.transform, font, row.name + "Hint", 15, TextAlignmentOptions.TopLeft);
                    row.note.text = row.hint;
                    row.note.color = new Color(1f, 0.96f, 0.88f, 0.95f);
                    row.note.outlineWidth = 0.2f;
                    row.note.outlineColor = new Color32(55, 25, 0, 200);
                    row.note.textWrappingMode = TextWrappingModes.Normal;
                    row.note.enableAutoSizing = false;
                }
                built = true;
                shown = false; // Tick le mette al loro posto
                Plugin.Log.LogInfo("caselle aggiunte in Settings");
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("caselle in Settings non aggiunte: " + e.Message);
                Remove();
                host = null; // si riprova tra un secondo
            }
        }

        static void Place(GameObject canvas)
        {
            if (host.go_SettingsBackButton == null) return;
            var resolution = canvas.GetComponentInChildren<TMP_Dropdown>(true);
            if (resolution == null) return;
            Canvas.ForceUpdateCanvases();
            var res = (RectTransform)resolution.transform;
            var resLocal = (Vector2)canvas.transform.InverseTransformPoint(res.TransformPoint(res.rect.center));
            float k = ((RectTransform)host.go_SettingsBackButton.transform).rect.height / 110f;
            float leftX = resLocal.x - 110f * k;
            // sotto Resolution; dalla 1.46b lì c'è «Quick Target Exclusions», e allora sotto all'ultima cosa di Batsu in quella colonna
            float last = canvas.transform.Cast<Transform>().Where(t => t.gameObject.activeSelf && !t.name.StartsWith("OPTCGTrainer"))
                .Select(t => Look.In((RectTransform)canvas.transform, t.gameObject))
                .Where(r => r.xMin < leftX + 220f * k && r.xMax > leftX && r.yMax < resLocal.y).Select(r => r.yMin).DefaultIfEmpty(resLocal.y).Min();
            float y = Mathf.Min(resLocal.y - 108f * k, last - 34f * k);
            foreach (var row in rows)
            {
                var rt = (RectTransform)row.box.transform;
                rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
                rt.pivot = new Vector2(0f, 0.5f);
                rt.anchoredPosition = new Vector2(leftX, y);

                var hint = row.note.rectTransform;
                hint.anchorMin = hint.anchorMax = new Vector2(0.5f, 0.5f);
                hint.pivot = new Vector2(0f, 1f);
                hint.anchoredPosition = new Vector2(leftX, y - 26f * k);
                hint.sizeDelta = new Vector2(row.hintWidth * k, 48f * k);
                row.note.fontSize = 15f * k;
                y -= 104f * k;
            }
        }
    }
}
