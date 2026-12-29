using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using WindingTale.UI.Audio;

/// <summary>
/// The "x" in the title screen's top-right corner that closes the game. Only there while the
/// game is full screen -- a window has its own -- and the resolution switch, which can turn
/// full screen on and off, stands to the left of it for as long as it shows.
/// </summary>
public class TitleCloseButton : MonoBehaviour
{
    // In the title switch's 800 x 600 canvas units; as tall as the switch.
    private const float Size = 30f;
    private const float Margin = 12f;
    private const float Gap = 10f;
    private const float EdgeWidth = 2f;
    private const float StrokeLength = 20f;
    private const float StrokeWidth = 3f;

    private static readonly Color Red = new Color(0.8f, 0.16f, 0.16f, 1f);
    private static readonly Color EdgeColor = new Color(1f, 1f, 1f, 0.85f);

    private GameObject button = null;
    private RectTransform resolutionToggle = null;
    private Vector2 toggleHome = Vector2.zero;
    private Func<bool> canPress = null;

    /// <summary>Adds the button to the canvas the title's resolution switch stands on.</summary>
    /// <param name="canPress">Asked on a click; false ignores it (a dialog is up).</param>
    public static TitleCloseButton Create(ResolutionToggle resolutionToggle, Func<bool> canPress)
    {
        TitleCloseButton close = resolutionToggle.transform.parent.gameObject.AddComponent<TitleCloseButton>();
        close.resolutionToggle = (RectTransform)resolutionToggle.transform;
        close.toggleHome = close.resolutionToggle.anchoredPosition;
        close.canPress = canPress;
        close.Build();
        close.Refresh();
        return close;
    }

    void Update()
    {
        Refresh();
    }

    /// <summary>Full screen can change at any time: the switch beside it, or Alt + Enter.</summary>
    private void Refresh()
    {
        bool visible = Screen.fullScreen;
        if (button.activeSelf != visible)
        {
            button.SetActive(visible);
        }
        resolutionToggle.anchoredPosition = toggleHome + (visible ? Vector2.left * (Size + Gap) : Vector2.zero);
    }

    private void Build()
    {
        RectTransform edge = NewImage(transform, "CloseButton", EdgeColor, true);
        edge.anchorMin = edge.anchorMax = edge.pivot = Vector2.one;
        edge.anchoredPosition = new Vector2(-Margin, -Margin);
        edge.sizeDelta = new Vector2(Size, Size);

        RectTransform face = NewImage(edge, "Face", Red, false);
        face.sizeDelta = new Vector2(Size - EdgeWidth * 2f, Size - EdgeWidth * 2f);

        // The x is two crossed strokes, so it needs no glyph from the Chinese font.
        foreach (float angle in new[] { 45f, -45f })
        {
            RectTransform stroke = NewImage(edge, "Stroke", Color.white, false);
            stroke.sizeDelta = new Vector2(StrokeLength, StrokeWidth);
            stroke.localRotation = Quaternion.Euler(0f, 0f, angle);
        }

        Button closeButton = edge.gameObject.AddComponent<Button>();
        closeButton.targetGraphic = face.GetComponent<Image>();
        ColorBlock colors = closeButton.colors;
        colors.highlightedColor = new Color(1f, 0.8f, 0.8f, 1f);
        colors.pressedColor = new Color(0.7f, 0.7f, 0.7f, 1f);
        closeButton.colors = colors;

        // Mouse only: the title steers its own buttons with the keys.
        Navigation navigation = closeButton.navigation;
        navigation.mode = Navigation.Mode.None;
        closeButton.navigation = navigation;

        closeButton.onClick.AddListener(OnClicked);
        button = edge.gameObject;
    }

    private static RectTransform NewImage(Transform parent, string name, Color color, bool raycastTarget)
    {
        GameObject child = new GameObject(name, typeof(RectTransform), typeof(Image));
        child.transform.SetParent(parent, false);
        Image image = child.GetComponent<Image>();
        image.color = color;
        image.raycastTarget = raycastTarget;
        return (RectTransform)child.transform;
    }

    private void OnClicked()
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
        GameSettingsMenu.QuitApplication();
    }
}
