using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using WindingTale.Core.Definitions;

/// <summary>
/// The short flourish shown right after a purchase is made -- the item drops into the
/// creature's pack. A placeholder for now: it puts the bought item's icon and name up on a
/// dimmed backdrop with a "购买成功！" line (or "卖出成功！" for a sale), holds for a couple of
/// seconds, then reports done so the shop can carry on. Any key or mouse button dismisses it
/// early.
///
/// Unlike the other shop dialogs it carries no authored prefab -- the shop adds this component
/// to a bare GameObject and it builds its own overlay canvas in code, so nothing has to be
/// wired in the inspector for a placeholder. Swap it for a real animation later behind the
/// same Init / onDone contract.
/// </summary>
public class BoughtItemAnimationDialog : MonoBehaviour
{

    private float duration = 2f;
    private float elapsed = 0f;
    private Action onDone = null;
    private bool running = false;

    // The frame Init ran on: the key that confirmed the buy / sell is still down then and
    // must not dismiss the flourish the moment it appears.
    private int openedFrame = -1;

    // Set by a key / click: onDone is raised on the following frame, so the dialog revealed
    // beneath does not read that same key-down as its own input.
    private bool dismissRequested = false;

    /// <summary>
    /// Shows the bought item's icon and name for <paramref name="duration"/> seconds, then
    /// raises <paramref name="onDone"/> once. A null item still shows the banner, just without
    /// an icon or name. <paramref name="banner"/> is the line under the name -- "卖出成功！"
    /// when the shop reuses this flourish for a sale.
    /// </summary>
    public void Init(ItemDefinition item, float duration, Action onDone, string banner = "购买成功！")
    {
        this.duration = Mathf.Max(0f, duration);
        this.onDone = onDone;
        this.elapsed = 0f;
        this.openedFrame = Time.frameCount;
        this.dismissRequested = false;

        BuildOverlay(item, banner);

        running = true;
    }

    void Update()
    {
        if (!running)
        {
            return;
        }

        if (dismissRequested)
        {
            Finish();
            return;
        }

        if (Time.frameCount != openedFrame && (Input.anyKeyDown
            || Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1) || Input.GetMouseButtonDown(2)))
        {
            dismissRequested = true;
            return;
        }

        elapsed += Time.deltaTime;
        if (elapsed >= duration)
        {
            Finish();
        }
    }

    private void Finish()
    {
        running = false; // fire once, even if the callback does not tear us down at once
        onDone?.Invoke();
    }

    /// <summary>
    /// Builds the whole placeholder in code: an overlay canvas, a dimmed full-screen backdrop,
    /// and a centred column of the item's icon, its name and a "购买成功！" line.
    /// </summary>
    private void BuildOverlay(ItemDefinition item, string banner)
    {
        Canvas canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 1000; // over the picker and the shop picture beneath it
        // Same scaler as the shop's prefab dialogs (1.5x at 720p, growing with the screen
        // height), so the icon and the text grow with them.
        CanvasScaler scaler = gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1280f, 720f) / 1.5f;
        scaler.matchWidthOrHeight = 1f;
        gameObject.AddComponent<GraphicRaycaster>();

        CreateBackdrop(transform);

        Sprite iconSprite = item != null ? ItemIconHelper.LoadIcon(item) : null;
        if (iconSprite != null)
        {
            CreateIcon(transform, iconSprite);
        }

        string itemName = item != null && item.Name != null ? item.Name : string.Empty;
        if (!string.IsNullOrEmpty(itemName))
        {
            CreateLabel(transform, "ItemName", itemName, 40f, new Vector2(0f, -40f));
        }

        CreateLabel(transform, "BoughtBanner", banner, 28f, new Vector2(0f, -100f));
    }

    private static void CreateBackdrop(Transform parent)
    {
        GameObject backdropObject = new GameObject("Backdrop", typeof(RectTransform), typeof(Image));
        RectTransform rect = backdropObject.GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;

        Image image = backdropObject.GetComponent<Image>();
        image.color = new Color(0f, 0f, 0f, 0.5f);
        image.raycastTarget = false;
    }

    private void CreateIcon(Transform parent, Sprite sprite)
    {
        GameObject iconObject = new GameObject("Icon", typeof(RectTransform), typeof(Image));
        RectTransform rect = iconObject.GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = new Vector2(96f, 96f);
        rect.anchoredPosition = new Vector2(0f, 60f);

        Image image = iconObject.GetComponent<Image>();
        image.sprite = sprite;
        image.preserveAspect = true;
        image.raycastTarget = false;
    }

    private void CreateLabel(Transform parent, string name, string text, float fontSize, Vector2 anchoredPosition)
    {
        GameObject textObject = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
        RectTransform rect = textObject.GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = new Vector2(600f, fontSize + 16f);
        rect.anchoredPosition = anchoredPosition;

        TextMeshProUGUI label = textObject.GetComponent<TextMeshProUGUI>();
        label.alignment = TextAlignmentOptions.Center;
        label.enableAutoSizing = false;
        label.fontSize = fontSize;
        label.color = Color.white;
        label.raycastTarget = false;
        label.text = text;

        // The bare TMP default (LiberationSans) carries no Chinese glyphs, and the baked
        // FZB_Message atlas lacks some too (购 of 购买成功, rarer item names), so use the shop's
        // dynamic FangZhengBlack asset, which rasterizes any glyph (falls back to FZB_Message).
        TMP_FontAsset messageFont = ShoppingRecordDialog.GetRecordFont();
        if (messageFont != null)
        {
            label.font = messageFont;
        }

        label.ForceMeshUpdate();
    }
}
