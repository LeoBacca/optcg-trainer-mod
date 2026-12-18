using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OPTCGTrainer
{
    static class CoachFeelings
    {
        static readonly string[] Keys = { "angry", "frustrated", "tense", "calm", "ease" };
        static readonly string[] Labels = { "Angry", "Frustrated", "Tense", "Calm", "At ease" };
        static readonly string[] SkillKeys = { "weak", "decent", "good", "strong", "excellent" };
        static readonly string[] SkillLabels = { "Weak", "Decent", "Good", "Strong", "Excellent" };
        static readonly Color[] SkillColors =
        {
            new Color(0.55f, 0.60f, 0.72f),
            new Color(0.36f, 0.64f, 0.96f),
            new Color(0.24f, 0.79f, 0.56f),
            new Color(0.96f, 0.76f, 0.26f),
            new Color(0.73f, 0.52f, 0.98f),
        };
        static Sprite[] faces;

        static Sprite Face(int index)
        {
            if (faces == null)
            {
                using var stream = typeof(CoachFeelings).Assembly.GetManifestResourceStream("OPTCGTrainer.coach-feelings.png");
                using var data = new MemoryStream();
                stream.CopyTo(data);
                var atlas = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                ImageConversion.LoadImage(atlas, data.ToArray());
                atlas.wrapMode = TextureWrapMode.Clamp;
                faces = new Sprite[Keys.Length];
                int size = atlas.height;
                for (int i = 0; i < faces.Length; i++)
                    faces[i] = Sprite.Create(atlas, new Rect(i * size, 0, size, size), new Vector2(.5f, .5f));
            }
            return faces[index];
        }

        static void Icon(RectTransform parent, int index, float x, float y, float size)
        {
            var image = CoachLook.At(parent, Labels[index], x, y, size, size).gameObject.AddComponent<Image>();
            image.sprite = Face(index);
            image.raycastTarget = false;
        }

        internal static void Picker(RectTransform parent, MatchFile match, float y, Action editNote, Action dismiss)
        {
            CoachLook.Caps(parent, 12, y, 360, "How did this game feel?", 16);
            CoachLook.Write(parent, 458, y, 90, 24, "Done", 17, CoachLook.Soft, true, TextAlignmentOptions.Right);
            CoachLook.Hot(parent, 450, y - 2, 100, 30, dismiss);
            for (int i = 0; i < Keys.Length; i++)
            {
                string key = Keys[i];
                float x = 12 + i * 108;
                CoachLook.Box(parent, x, y + 30, 102, 62, match.coachMood == key ? CoachLook.Outline : CoachLook.Plan, 5);
                Icon(parent, i, x + 34, y + 32, 34);
                CoachLook.Write(parent, x, y + 68, 102, 22, Labels[i], 16, Color.white, false, TextAlignmentOptions.Center);
                CoachLook.Hot(parent, x, y + 30, 102, 62, () =>
                {
                    match.coachMood = match.coachMood == key ? null : key;
                    Save(match);
                });
            }
            CoachLook.Caps(parent, 12, y + 100, 360, "Opponent level", 15);
            for (int i = 0; i < SkillKeys.Length; i++)
            {
                string key = SkillKeys[i];
                float x = 12 + i * 108;
                bool picked = match.coachOppSkill == key;
                CoachLook.Box(parent, x, y + 124, 102, 42, picked ? CoachLook.Outline : CoachLook.Plan, 5);
                CoachLook.Box(parent, x + 8, y + 129, 86, 4, SkillColors[i], 2);
                CoachLook.Write(parent, x, y + 137, 102, 24, SkillLabels[i], 16, picked ? Color.white : CoachLook.Soft, picked, TextAlignmentOptions.Center);
                CoachLook.Hot(parent, x, y + 124, 102, 42, () =>
                {
                    match.coachOppSkill = match.coachOppSkill == key ? null : key;
                    Save(match);
                });
            }
            string label = string.IsNullOrEmpty(match.coachNote) ? "+ Personal note" : "Edit personal note";
            CoachLook.Write(parent, 12, y + 174, 536, 30, label, 17, CoachLook.Soft, false, TextAlignmentOptions.Center);
            CoachLook.Hot(parent, 12, y + 171, 536, 34, editNote);
        }

        internal static void Save(MatchFile match)
        {
            Store.SaveMatch(match);
            CoachStore.Version++;
        }

        /// Gli umori delle partite di oggi nel sim, in ordine (null = una partita senza umore). Quelle che non contano solo se ne hanno uno.
        internal static IEnumerable<string> TodayMoods(CoachState st) =>
            st?.todayGames.Select(game => (counts: game.why == null, mood: game.added || game.imported ? null : game.ids.AsEnumerable().Reverse()
                .Select(id => Store.LoadMatch(id).coachMood).FirstOrDefault(value => !string.IsNullOrEmpty(value))))
                .Where(game => game.counts || game.mood != null).Select(game => game.mood);

        internal static void DrawSequence(RectTransform parent, float x, float y, float width, CoachState st) =>
            DrawMoods(parent, x, y, width, TodayMoods(st));

        internal static void DrawMoods(RectTransform parent, float x, float y, float width, IEnumerable<string> orderedMoods)
        {
            const float size = 28, gap = 5;
            int capacity = Math.Max(1, (int)((width - 100) / (size + gap)));
            var visible = orderedMoods?.TakeLast(capacity).ToList();
            CoachLook.Caps(parent, x, y + 5, 96, "Moods", 14);
            if (visible == null || visible.Count == 0)
            {
                CoachLook.Write(parent, x + 96, y + 2, width - 96, size, "No games yet", 15, CoachLook.Label);
                return;
            }
            float left = x + 96;
            foreach (string mood in visible)
            {
                Mood(parent, mood, left, y, size);
                left += size + gap;
            }
        }

        /// Gli stessi nel riquadro in Private: più piccoli, e finiscono a destra.
        internal static void DrawMoodsRight(RectTransform parent, float x, float y, float width, IEnumerable<string> orderedMoods)
        {
            const float size = 26, step = 33;
            CoachLook.Caps(parent, x, y + 5, 140, "Moods today", 13);
            var visible = orderedMoods?.TakeLast((int)((width - 140) / step)).ToList();
            if (visible == null || visible.Count == 0)
                CoachLook.Write(parent, x + width - 200, y + 3, 200, 22, "No games yet", 15, CoachLook.Label, false, TextAlignmentOptions.TopRight);
            else for (int i = 0; i < visible.Count; i++)
                Mood(parent, visible[i], x + width - size - (visible.Count - 1 - i) * step, y, size);
        }

        static void Mood(RectTransform parent, string mood, float x, float y, float size)
        {
            int index = Array.IndexOf(Keys, mood);
            if (index >= 0) Icon(parent, index, x, y, size);
            else CoachLook.Circle(parent, x + size / 2, y + size / 2, size * .65f, CoachLook.Dim, true);
        }
    }
}
