using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using WindingTale.Core.Files;
using WindingTale.UI.Audio;

/// <summary>
/// The 720p | 1080p switch: two segments side by side, the one in use white with blue text,
/// the other blue with white text. Shown in the title screen's top-right corner
/// (<see cref="CreateOnTitle"/>) and as a row of GameSettingsMenu (<see cref="Create"/>).
/// A choice is applied and saved at once by UserSettingsManager.
/// </summary>
public class ResolutionToggle : MonoBehaviour
{
    private const float SegmentGap = 2f;

    // The title's switch, in 800 x 600 canvas units.
    private const float TitleWidth = 152f;
    private const float TitleHeight = 30f;
    private const float TitleMargin = 12f;
    private const float TitleFontSize = 16f;

    /// <summary>Above the title's own canvas, below the dialogs it opens (100).</summary>
    private const int TitleSortingOrder = 50;

    private static readonly Color Blue = new Color(0.16f, 0.36f, 0.85f, 1f);
    private static readonly Color EdgeColor = new Color(1f, 1f, 1f, 0.85f);

    private class Segment
    {
        public Image Face;
        public TextMeshProUGUI Label;
    }

    private Segment small = null;
    private Segment large = null;
    private Func<bool> canPress = null;

    /// <summary>
    /// Puts the switch in the title screen's top-right corner, on its own canvas.
    /// </summary>
    /// <param name="canPress">Asked on a click; false leaves the resolution alone (a dialog is up).</param>
    public static ResolutionToggle CreateOnTitle(Func<bool> canPress)
    {
        GameObject canvasObject = new GameObject("ResolutionToggleCanvas");

        Canvas canvas = canvasObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = TitleSortingOrder;

        CanvasScaler scaler = canvasObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(800f, 600f);
        scaler.matchWidthOrHeight = 0.5f;

        canvasObject.AddComponent<GraphicRaycaster>();

        ResolutionToggle toggle = Create(canvasObject.transform, new Vector2(TitleWidth, TitleHeight), TitleFontSize);
        toggle.canPress = canPress;

        RectTransform rect = (RectTransform)toggle.transform;
        rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.one;
        rect.anchoredPosition = new Vector2(-TitleMargin, -TitleMargin);
        return toggle;
    }

    /// <summary>Builds the switch under <paramref name="parent"/>, centred; the caller places it.</summary>
    public static ResolutionToggle Create(Transform parent, Vector2 size, float fontSize)
    {
        // The root's own image shows as the edge round the segments and the line between them.
        GameObject root = new GameObject("ResolutionToggle", typeof(RectTransform), typeof(Image));
        root.transform.SetParent(parent, false);
        ((RectTransform)root.transform).sizeDelta = size;
        root.GetComponent<Image>().color = EdgeColor;

        ResolutionToggle toggle = root.AddComponent<ResolutionToggle>();
        toggle.small = toggle.AddSegment("720p", 0f, fontSize, false);
        toggle.large = toggle.AddSegment("1080p", 0.5f, fontSize, true);
        toggle.Refresh();
        return toggle;
    }

    /// <summary>Flips to the other resolution (the settings menu's Enter / Space).</summary>
    public void Flip()
    {
        Choose(!UserSettingsManager.IsLargeResolution);
    }

    /// <summary>Switches to 1080p or 720p; nothing happens when it is already in use.</summary>
    public void Choose(bool isLarge)
    {
        if (isLarge != UserSettingsManager.IsLargeResolution)
        {
            UserSettingsManager.SetLargeResolution(isLarge);
        }
        Refresh();
    }

    private void Refresh()
    {
        bool isLarge = UserSettingsManager.IsLargeResolution;
        Paint(small, !isLarge);
        Paint(large, isLarge);
    }

    private static void Paint(Segment segment, bool inUse)
    {
        segment.Face.color = inUse ? Color.white : Blue;
        segment.Label.color = inUse ? Blue : Color.white;
    }

    private Segment AddSegment(string text, float left, float fontSize, bool isLarge)
    {
        GameObject faceObject = new GameObject(text, typeof(RectTransform), typeof(Image), typeof(Button));
        RectTransform faceRect = (RectTransform)faceObject.transform;
        faceRect.SetParent(transform, false);
        faceRect.anchorMin = new Vector2(left, 0f);
        faceRect.anchorMax = new Vector2(left + 0.5f, 1f);
        // Half a gap on the inner side of each, so the line between them is one gap wide.
        faceRect.offsetMin = new Vector2(isLarge ? SegmentGap * 0.5f : SegmentGap, SegmentGap);
        faceRect.offsetMax = new Vector2(isLarge ? -SegmentGap : -SegmentGap * 0.5f, -SegmentGap);

        GameObject labelObject = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
        RectTransform labelRect = (RectTransform)labelObject.transform;
        labelRect.SetParent(faceRect, false);
        labelRect.anchorMin = Vector2.zero;
        labelRect.anchorMax = Vector2.one;
        labelRect.offsetMin = labelRect.offsetMax = Vector2.zero;

        TextMeshProUGUI label = labelObject.GetComponent<TextMeshProUGUI>();
        TMP_FontAsset font = ShoppingRecordDialog.GetRecordFont();
        if (font != null)
        {
            label.font = font;
        }
        label.text = text;
        label.fontSize = fontSize;
        label.fontStyle = FontStyles.Bold;
        label.alignment = TextAlignmentOptions.Center;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.overflowMode = TextOverflowModes.Overflow;
        label.raycastTarget = false;

        Button button = faceObject.GetComponent<Button>();
        button.targetGraphic = faceObject.GetComponent<Image>();
        ColorBlock colors = button.colors;
        colors.highlightedColor = new Color(0.85f, 0.9f, 1f, 1f);
        colors.pressedColor = new Color(0.7f, 0.7f, 0.7f, 1f);
        button.colors = colors;

        // Mouse only: the scenes steer with their own keys, and the EventSystem must not walk
        // onto the switch or press it on Space / Enter.
        Navigation navigation = button.navigation;
        navigation.mode = Navigation.Mode.None;
        button.navigation = navigation;

        button.onClick.AddListener(() => OnSegmentClicked(isLarge));

        return new Segment() { Face = button.targetGraphic as Image, Label = label };
    }

    private void OnSegmentClicked(bool isLarge)
    {
        if (EventSystem.current != null)
        {
            EventSystem.current.SetSelectedGameObject(null);
        }

        if (canPress != null && !canPress())
        {
            return;
        }

        SoundEffects.Play(SoundEffect.DialogConfirm);
        Choose(isLarge);
    }
}
