using UnityEngine;
using UnityEngine.UI;
using HeroFangame.Player;

namespace HeroFangame.UI
{
    /// <summary>
    /// Grit bar, directly below the Power bar. Builds its own Canvas the same
    /// way PowerGaugeUI does. While the meter is full and unspent, its outline
    /// flashes gold; while the enhanced form drains it, the fill shows the
    /// time remaining.
    /// </summary>
    public class GritGaugeUI : MonoBehaviour
    {
        public static GritGaugeUI Instance { get; private set; }

        [Header("Size & Position")]
        [SerializeField] private float barWidth = 340f;
        [SerializeField] private float barHeight = 22f;
        [SerializeField] private float leftMargin = 24f;
        [Tooltip("Distance from the top of the screen; clears the Power bar and this bar's label.")]
        [SerializeField] private float topOffset = 96f;
        [SerializeField] private float borderThickness = 4f;
        [SerializeField] private float glowThickness = 4f;

        [Header("Colors")]
        [SerializeField] private Color backgroundColor = new Color(0.05f, 0.05f, 0.05f, 0.9f);
        [SerializeField] private Color borderColor = new Color(1f, 1f, 1f, 0.95f);
        [SerializeField] private Color fillColor = new Color(1f, 0.5f, 0.1f, 1f);
        [SerializeField] private Color fullFlashColor = new Color(1f, 0.82f, 0.1f, 1f);

        [Header("Full Flash")]
        [SerializeField] private float flashSpeed = 10f;

        private GritGauge target;
        private Image fillImage;
        private Image borderImage;
        private Image glowImage;
        private static Sprite solidSprite;

        // Only write to the graphics when something changes, to avoid forcing
        // a canvas rebuild every frame.
        private float lastFraction = -1f;
        private bool wasFlashing;

        /// <summary>Lazily creates the singleton UI once, (re)binds it to the given GritGauge.</summary>
        public static GritGaugeUI GetOrCreate(GritGauge target)
        {
            if (Instance == null)
            {
                var go = new GameObject("GritGaugeUI");
                Instance = go.AddComponent<GritGaugeUI>();
                Instance.BuildUI();
            }

            Instance.target = target;
            return Instance;
        }

        private void BuildUI()
        {
            var canvasGO = new GameObject("GritGaugeCanvas");
            canvasGO.transform.SetParent(transform, false);

            var canvas = canvasGO.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 100;

            var scaler = canvasGO.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            var outerSize = new Vector2(barWidth + borderThickness * 2f, barHeight + borderThickness * 2f);

            // Drawn first so it sits behind the border and only its rim shows.
            glowImage = CreateImage("GritBarGlow", canvasGO.transform, fullFlashColor);
            PlaceTopLeft(glowImage.rectTransform,
                new Vector2(leftMargin - glowThickness, -topOffset + glowThickness),
                outerSize + Vector2.one * (glowThickness * 2f));
            glowImage.enabled = false;

            borderImage = CreateImage("GritBarBorder", canvasGO.transform, borderColor);
            PlaceTopLeft(borderImage.rectTransform, new Vector2(leftMargin, -topOffset), outerSize);

            var background = CreateImage("GritBarBackground", borderImage.transform, backgroundColor);
            background.rectTransform.sizeDelta = new Vector2(barWidth, barHeight);

            if (solidSprite == null)
            {
                var texture = Texture2D.whiteTexture;
                solidSprite = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(0.5f, 0.5f), 100f);
            }

            fillImage = CreateImage("GritBarFill", background.transform, fillColor);
            var fillRect = fillImage.rectTransform;
            fillRect.anchorMin = Vector2.zero;
            fillRect.anchorMax = Vector2.one;
            fillRect.offsetMin = Vector2.zero;
            fillRect.offsetMax = Vector2.zero;
            // A Filled image needs a sprite, or fillAmount is ignored.
            fillImage.sprite = solidSprite;
            fillImage.type = Image.Type.Filled;
            fillImage.fillMethod = Image.FillMethod.Horizontal;
            fillImage.fillOrigin = (int)Image.OriginHorizontal.Left;
            fillImage.fillAmount = 0f;

            var labelGO = new GameObject("GritBarLabel", typeof(RectTransform));
            labelGO.transform.SetParent(borderImage.transform, false);
            var labelRect = (RectTransform)labelGO.transform;
            labelRect.anchorMin = new Vector2(0f, 1f);
            labelRect.anchorMax = new Vector2(0f, 1f);
            labelRect.pivot = new Vector2(0f, 0f);
            labelRect.anchoredPosition = new Vector2(0f, glowThickness + 2f);
            labelRect.sizeDelta = new Vector2(outerSize.x, 20f);

            var label = labelGO.AddComponent<Text>();
            label.text = "GRIT";
            label.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            label.fontSize = 16;
            label.fontStyle = FontStyle.Bold;
            label.alignment = TextAnchor.LowerLeft;
            label.color = Color.white;
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.verticalOverflow = VerticalWrapMode.Overflow;
            var labelShadow = labelGO.AddComponent<Shadow>();
            labelShadow.effectColor = new Color(0f, 0f, 0f, 0.8f);
            labelShadow.effectDistance = new Vector2(1.5f, -1.5f);
        }

        private static Image CreateImage(string name, Transform parent, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var image = go.AddComponent<Image>();
            image.color = color;
            return image;
        }

        private static void PlaceTopLeft(RectTransform rect, Vector2 position, Vector2 size)
        {
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
        }

        private void Update()
        {
            if (target == null || fillImage == null)
            {
                return;
            }

            float fraction = target.Max > 0f ? target.Current / target.Max : 0f;
            if (!Mathf.Approximately(fraction, lastFraction))
            {
                lastFraction = fraction;
                fillImage.fillAmount = fraction;
            }

            bool flashing = target.IsFull && !target.IsDraining;
            if (flashing)
            {
                float pulse = (Mathf.Sin(Time.unscaledTime * flashSpeed) + 1f) * 0.5f;
                borderImage.color = Color.Lerp(borderColor, fullFlashColor, pulse);
                var glow = fullFlashColor;
                glow.a *= pulse;
                glowImage.color = glow;
            }
            else if (wasFlashing)
            {
                borderImage.color = borderColor;
            }

            if (flashing != wasFlashing)
            {
                glowImage.enabled = flashing;
                wasFlashing = flashing;
            }
        }
    }
}
