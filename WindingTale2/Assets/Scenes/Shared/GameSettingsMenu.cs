using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using WindingTale.Core.Files;
using WindingTale.UI.Audio;

/// <summary>
/// The settings button in the top-right corner of the field map and the village, and the
/// small menu it opens in the middle of the screen. The buttons, top to bottom:
///
///   返回游戏          -- closes the menu (white with a blue edge)
///   关闭音乐 / 开启音乐 -- flips UserSettings.IsMusicOn; the label says what a click will do
///   关闭音效 / 开启音效 -- flips UserSettings.IsSoundOn, the same way
///   关闭自动存盘 / 开启自动存盘 -- flips UserSettings.IsAutoSaveOn (a save at every turn start)
///   分辨率 720p | 1080p -- the ResolutionToggle; Left / Right pick a side, Enter / Space flips it
///   返回首页          -- hands over to the scene's own way back to the title
///   退出游戏          -- quits the application (red label)
///
/// Every button but the first is the game's button blue (FreeFieldSkipBar.Blue) with a white
/// label, all labels centred. Mouse clicks work on all of it; the keyboard has Up / Down to
/// pick, Enter / Space to press, and Esc / Backspace for 返回游戏.
///
/// 返回首页 and 退出游戏 ask first: a 确认 / 取消 question takes the menu's place, Left / Right
/// (or Up / Down) pick the answer, and Esc / Backspace is 取消, back to the menu.
///
/// While the menu is up the game is paused (Time.timeScale 0) and <see cref="IsCapturingInput"/>
/// is true -- also on the frame it closes, so the key that closed it reaches nothing behind it.
/// Scenes read that flag (and may block their own input through onOpenChanged).
///
/// Built entirely in code on its own overlay canvas (800 x 600 reference, Scale With Screen
/// Size), above the field's dialogs and below the scene fade curtain.
/// </summary>
public class GameSettingsMenu : MonoBehaviour
{
    /// <summary>The gear icon, made by Tools/TinyTools/make_gear_icon.py.</summary>
    private const string GearResource = "Others/SettingsGear";

    /// <summary>Above ChapterInfoDialog (200) and the field canvas, below ScreenFader.</summary>
    private const int SortingOrder = 300;

    /// <summary>The gear button's side, and its distance from the screen's top and right edges.</summary>
    public const float GearSize = 40f;
    public const float GearMargin = 8f;

    /// <summary>
    /// How much of the top-right corner the gear takes, edge to the far side of its own gap --
    /// other top-right UI (the field's creature box) stands this much further in.
    /// </summary>
    public const float CornerWidth = GearMargin + GearSize;

    private const float ButtonWidth = 220f;
    private const float ButtonHeight = 44f;
    private const float ButtonSpacing = 12f;
    private const float PanelPadding = 22f;
    private const float BorderWidth = 3f;
    private const float FontSize = 22f;

    // The question asked before leaving: its line, over two buttons side by side.
    private const float QuestionHeight = 50f;
    private const float AnswerButtonWidth = 130f;

    // The resolution row: its caption on the left, the switch on the right.
    private const float ResolutionCaptionWidth = 62f;
    private const float ResolutionCaptionFontSize = 18f;
    private const float ResolutionToggleWidth = 140f;
    private const float ResolutionToggleHeight = 30f;
    private const float ResolutionToggleFontSize = 15f;

    private static readonly Color Blue = new Color(0.16f, 0.36f, 0.85f, 1f);
    private static readonly Color PanelColor = new Color(0.04f, 0.07f, 0.18f, 0.92f);
    private static readonly Color DimColor = new Color(0f, 0f, 0f, 0.45f);
    private static readonly Color ExitTextColor = new Color(1f, 0.25f, 0.25f, 1f);
    private static readonly Color HighlightColor = new Color(1f, 0.85f, 0.2f, 1f);

    private const string ReturnToGameText = "返回游戏";
    private const string MusicOnText = "开启音乐";
    private const string MusicOffText = "关闭音乐";
    private const string SoundOnText = "开启音效";
    private const string SoundOffText = "关闭音效";
    private const string AutoSaveOnText = "开启自动存盘";
    private const string AutoSaveOffText = "关闭自动存盘";
    private const string ResolutionText = "分辨率";
    private const string ReturnToTitleText = "返回首页";
    private const string ExitGameText = "退出游戏";
    private const string ReturnToTitleQuestion = "确认返回首页吗？";
    private const string ExitGameQuestion = "确认退出游戏吗？";
    private const string ConfirmText = "确认";
    private const string CancelText = "取消";

    /// <summary>The menu that is up right now, or null.</summary>
    private static GameSettingsMenu openMenu = null;

    /// <summary>The frame the last menu closed on.</summary>
    private static int closedFrame = -1;

    /// <summary>
    /// True while the menu is up, and on the frame it closed: anything that reads raw keys
    /// should leave them alone then.
    /// </summary>
    public static bool IsCapturingInput
    {
        get { return openMenu != null || closedFrame == Time.frameCount; }
    }

    // Static state survives a play-mode restart when domain reload is off.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        openMenu = null;
        closedFrame = -1;
    }

    private class MenuButton
    {
        public GameObject Root;
        public Image Highlight;
        public TextMeshProUGUI Label;
        public Action OnPress;
        public float Width;
    }

    private Action onReturnToTitle = null;
    private Func<bool> canOpen = null;
    private Action<bool> onOpenChanged = null;
    private Action onAudioChanged = null;

    private GameObject gearButton = null;
    private GameObject menuRoot = null;
    private readonly List<MenuButton> buttons = new List<MenuButton>();
    private MenuButton musicButton = null;
    private MenuButton soundButton = null;
    private MenuButton autoSaveButton = null;
    private MenuButton resolutionButton = null;
    private ResolutionToggle resolutionToggle = null;

    private GameObject menuPanel = null;
    private GameObject confirmPanel = null;
    private TextMeshProUGUI questionLabel = null;

    /// <summary>The question's two buttons: 确认, 取消.</summary>
    private readonly List<MenuButton> answers = new List<MenuButton>();
    private int selectedAnswer = 0;
    private int confirmFrame = -1;

    private int selectedIndex = 0;
    private int openedFrame = -1;
    private bool leaving = false;
    private float savedTimeScale = 1f;

    /// <summary>
    /// Puts the gear button up in the current scene.
    /// </summary>
    /// <param name="onReturnToTitle">The scene's way back to the title (its fade, its music).</param>
    /// <param name="canOpen">Asked on a click of the gear; false leaves the menu shut. Null always opens.</param>
    /// <param name="onOpenChanged">Told true when the menu opens and false when it closes.</param>
    /// <param name="onAudioChanged">Told after the music or sound toggle flips.</param>
    public static GameSettingsMenu Create(Action onReturnToTitle, Func<bool> canOpen = null,
        Action<bool> onOpenChanged = null, Action onAudioChanged = null)
    {
        GameObject canvasObject = new GameObject("GameSettingsMenu");

        Canvas canvas = canvasObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = SortingOrder;

        CanvasScaler scaler = canvasObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(800f, 600f);
        scaler.matchWidthOrHeight = 0.5f;

        canvasObject.AddComponent<GraphicRaycaster>();

        if (EventSystem.current == null && FindFirstObjectByType<EventSystem>() == null)
        {
            new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
        }

        GameSettingsMenu menu = canvasObject.AddComponent<GameSettingsMenu>();
        menu.onReturnToTitle = onReturnToTitle;
        menu.canOpen = canOpen;
        menu.onOpenChanged = onOpenChanged;
        menu.onAudioChanged = onAudioChanged;
        menu.Build();
        return menu;
    }

    /// <summary>Whether this menu is up.</summary>
    public bool IsOpen
    {
        get { return menuRoot != null && menuRoot.activeSelf; }
    }

    /// <summary>Shows or hides the gear button (the menu itself is not touched).</summary>
    public void SetGearVisible(bool visible)
    {
        if (gearButton != null)
        {
            gearButton.SetActive(visible);
        }
    }

    #region Building

    private void Build()
    {
        TMP_FontAsset font = ShoppingRecordDialog.GetRecordFont();

        BuildGear();

        // Full-screen dim under the menu: it also eats clicks meant for the map behind.
        menuRoot = new GameObject("Menu", typeof(RectTransform), typeof(Image));
        menuRoot.transform.SetParent(transform, false);
        Stretch((RectTransform)menuRoot.transform);
        Image dim = menuRoot.GetComponent<Image>();
        dim.color = DimColor;
        dim.raycastTarget = true;

        string[] labels = { ReturnToGameText, MusicOffText, SoundOffText, AutoSaveOffText, ResolutionText, ReturnToTitleText, ExitGameText };
        int count = labels.Length;
        float panelHeight = PanelPadding * 2f + count * ButtonHeight + (count - 1) * ButtonSpacing;

        RectTransform panel = AddPanel("Panel", new Vector2(ButtonWidth + PanelPadding * 2f, panelHeight));
        menuPanel = panel.gameObject;

        for (int i = 0; i < count; i++)
        {
            float y = panelHeight / 2f - PanelPadding - ButtonHeight / 2f - i * (ButtonHeight + ButtonSpacing);
            int index = i;
            MenuButton button = AddButton(panel, labels[i], new Vector2(0f, y), ButtonWidth, font,
                () => Press(index), () => Select(index));
            buttons.Add(button);
        }

        // 返回游戏: white with a blue edge. Its label is blue -- white on white would not read.
        StyleButton(buttons[0], Color.white, Blue, Blue);
        buttons[0].OnPress = Close;

        musicButton = buttons[1];
        StyleButton(musicButton, Blue, Blue, Color.white);
        musicButton.OnPress = ToggleMusic;

        soundButton = buttons[2];
        StyleButton(soundButton, Blue, Blue, Color.white);
        soundButton.OnPress = ToggleSound;

        autoSaveButton = buttons[3];
        StyleButton(autoSaveButton, Blue, Blue, Color.white);
        autoSaveButton.OnPress = ToggleAutoSave;

        resolutionButton = buttons[4];
        StyleButton(resolutionButton, Blue, Blue, Color.white);
        AddResolutionToggle(resolutionButton);
        resolutionButton.OnPress = resolutionToggle.Flip;

        StyleButton(buttons[5], Blue, Blue, Color.white);
        buttons[5].OnPress = () => Ask(ReturnToTitleQuestion, ReturnToTitle);

        StyleButton(buttons[6], Blue, Blue, ExitTextColor);
        buttons[6].OnPress = () => Ask(ExitGameQuestion, ExitGame);

        BuildConfirmPanel(font);

        menuRoot.SetActive(false);
    }

    /// <summary>A dark panel in the middle of the screen with a thin blue frame round it.</summary>
    private RectTransform AddPanel(string name, Vector2 size)
    {
        RectTransform panel = NewChild(menuRoot.transform, name, typeof(Image));
        panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(0.5f, 0.5f);
        panel.sizeDelta = size;
        panel.GetComponent<Image>().color = PanelColor;

        Outline outline = panel.gameObject.AddComponent<Outline>();
        outline.effectColor = Blue;
        outline.effectDistance = new Vector2(2f, 2f);
        return panel;
    }

    /// <summary>The question that stands in for the menu before leaving: a line, 确认 and 取消.</summary>
    private void BuildConfirmPanel(TMP_FontAsset font)
    {
        float width = AnswerButtonWidth * 2f + ButtonSpacing + PanelPadding * 2f;
        float height = PanelPadding * 2f + QuestionHeight + ButtonSpacing + ButtonHeight;
        RectTransform panel = AddPanel("ConfirmPanel", new Vector2(width, height));
        confirmPanel = panel.gameObject;

        RectTransform question = NewChild(panel, "Question", typeof(TextMeshProUGUI));
        question.anchorMin = question.anchorMax = question.pivot = new Vector2(0.5f, 1f);
        question.anchoredPosition = new Vector2(0f, -PanelPadding);
        question.sizeDelta = new Vector2(width - PanelPadding * 2f, QuestionHeight);
        questionLabel = question.GetComponent<TextMeshProUGUI>();
        StyleLabel(questionLabel, string.Empty, font);
        questionLabel.color = Color.white;

        string[] labels = { ConfirmText, CancelText };
        float y = -height / 2f + PanelPadding + ButtonHeight / 2f;
        float offset = (AnswerButtonWidth + ButtonSpacing) / 2f;
        for (int i = 0; i < labels.Length; i++)
        {
            int index = i;
            MenuButton answer = AddButton(panel, labels[i], new Vector2(i == 0 ? -offset : offset, y),
                AnswerButtonWidth, font, () => Answer(index), () => SelectAnswer(index));
            StyleButton(answer, Blue, Blue, Color.white);
            answers.Add(answer);
        }

        confirmPanel.SetActive(false);
    }

    private void BuildGear()
    {
        RectTransform gear = NewChild(transform, "SettingsButton", typeof(Image));
        gear.anchorMin = gear.anchorMax = gear.pivot = new Vector2(1f, 1f);
        gear.anchoredPosition = new Vector2(-GearMargin, -GearMargin);
        gear.sizeDelta = new Vector2(GearSize, GearSize);

        // A blue square with a thin white edge, the gear on top.
        Image background = gear.GetComponent<Image>();
        background.color = Blue;
        Outline outline = gear.gameObject.AddComponent<Outline>();
        outline.effectColor = new Color(1f, 1f, 1f, 0.85f);
        outline.effectDistance = new Vector2(1.5f, 1.5f);

        RectTransform icon = NewChild(gear, "Gear", typeof(RawImage));
        Stretch(icon);
        icon.offsetMin = new Vector2(5f, 5f);
        icon.offsetMax = new Vector2(-5f, -5f);
        RawImage iconImage = icon.GetComponent<RawImage>();
        iconImage.texture = Resources.Load<Texture2D>(GearResource);
        iconImage.raycastTarget = false;
        if (iconImage.texture == null)
        {
            Debug.LogWarning("Settings gear icon not found at Resources/" + GearResource + ".");
        }

        Button button = gear.gameObject.AddComponent<Button>();
        button.targetGraphic = background;
        ColorBlock colors = button.colors;
        colors.highlightedColor = new Color(0.85f, 0.9f, 1f, 1f);
        colors.pressedColor = new Color(0.7f, 0.7f, 0.7f, 1f);
        button.colors = colors;
        DisableNavigation(button);
        button.onClick.AddListener(Open);

        gearButton = gear.gameObject;
    }

    private MenuButton AddButton(RectTransform panel, string text, Vector2 position, float width,
        TMP_FontAsset font, Action onClick, Action onHover)
    {
        // The yellow selection frame, just larger than the button, behind it.
        RectTransform root = NewChild(panel, "Button " + text, typeof(Image));
        root.anchorMin = root.anchorMax = root.pivot = new Vector2(0.5f, 0.5f);
        root.anchoredPosition = position;
        root.sizeDelta = new Vector2(width, ButtonHeight);
        Image highlight = root.GetComponent<Image>();
        highlight.color = HighlightColor;
        highlight.raycastTarget = false;

        // Edge, then face inset by the border width.
        RectTransform edge = NewChild(root, "Edge", typeof(Image));
        Stretch(edge);
        RectTransform face = NewChild(edge, "Face", typeof(Image));
        Stretch(face);
        face.offsetMin = new Vector2(BorderWidth, BorderWidth);
        face.offsetMax = new Vector2(-BorderWidth, -BorderWidth);
        face.GetComponent<Image>().raycastTarget = false;

        RectTransform labelRect = NewChild(edge, "Label", typeof(TextMeshProUGUI));
        Stretch(labelRect);
        TextMeshProUGUI label = labelRect.GetComponent<TextMeshProUGUI>();
        StyleLabel(label, text, font);

        MenuButton menuButton = new MenuButton()
        {
            Root = root.gameObject, Highlight = highlight, Label = label, Width = width
        };

        Button button = edge.gameObject.AddComponent<Button>();
        button.targetGraphic = face.GetComponent<Image>();
        ColorBlock colors = button.colors;
        colors.highlightedColor = new Color(0.9f, 0.9f, 0.9f, 1f);
        colors.pressedColor = new Color(0.7f, 0.7f, 0.7f, 1f);
        button.colors = colors;
        DisableNavigation(button);
        button.onClick.AddListener(() => onClick());

        // The mouse picks the button it is over, so the keyboard carries on from there.
        EventTrigger trigger = edge.gameObject.AddComponent<EventTrigger>();
        EventTrigger.Entry enter = new EventTrigger.Entry() { eventID = EventTriggerType.PointerEnter };
        enter.callback.AddListener(_ => onHover());
        trigger.triggers.Add(enter);

        return menuButton;
    }

    private static void StyleLabel(TextMeshProUGUI label, string text, TMP_FontAsset font)
    {
        if (font != null)
        {
            label.font = font;
        }
        label.text = text;
        label.fontSize = FontSize;
        label.fontStyle = FontStyles.Bold;
        label.alignment = TextAlignmentOptions.Center;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.overflowMode = TextOverflowModes.Overflow;
        label.raycastTarget = false;
    }

    /// <summary>Moves the row's caption over to the left and puts the 720p | 1080p switch on its right.</summary>
    private void AddResolutionToggle(MenuButton button)
    {
        float inset = (ButtonHeight - ResolutionToggleHeight) * 0.5f;

        RectTransform caption = button.Label.rectTransform;
        caption.anchorMin = Vector2.zero;
        caption.anchorMax = new Vector2(0f, 1f);
        caption.pivot = new Vector2(0f, 0.5f);
        caption.anchoredPosition = new Vector2(inset, 0f);
        caption.sizeDelta = new Vector2(ResolutionCaptionWidth, 0f);
        button.Label.fontSize = ResolutionCaptionFontSize;

        resolutionToggle = ResolutionToggle.Create(caption.parent,
            new Vector2(ResolutionToggleWidth, ResolutionToggleHeight), ResolutionToggleFontSize);
        RectTransform toggle = (RectTransform)resolutionToggle.transform;
        toggle.anchorMin = toggle.anchorMax = toggle.pivot = new Vector2(1f, 0.5f);
        toggle.anchoredPosition = new Vector2(-inset, 0f);
    }

    private static void StyleButton(MenuButton button, Color face, Color edge, Color text)
    {
        Transform edgeTransform = button.Root.transform.Find("Edge");
        edgeTransform.GetComponent<Image>().color = edge;
        edgeTransform.Find("Face").GetComponent<Image>().color = face;
        button.Label.color = text;
    }

    /// <summary>
    /// The EventSystem must not walk onto these buttons and submit them on Space / Enter by
    /// itself: the menu steers with its own keys, and the field / village read those keys too.
    /// </summary>
    private static void DisableNavigation(Button button)
    {
        Navigation navigation = button.navigation;
        navigation.mode = Navigation.Mode.None;
        button.navigation = navigation;
    }

    private static RectTransform NewChild(Transform parent, string name, Type component)
    {
        GameObject child = new GameObject(name, typeof(RectTransform), component);
        child.transform.SetParent(parent, false);
        return (RectTransform)child.transform;
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }

    #endregion

    #region Open and close

    /// <summary>The gear was clicked: puts the menu up and pauses the game.</summary>
    public void Open()
    {
        if (IsOpen || leaving || openMenu != null)
        {
            return;
        }

        if (canOpen != null && !canOpen())
        {
            return;
        }

        SoundEffects.Play(SoundEffect.DialogConfirm);

        RefreshToggleLabels();
        Select(0);
        menuPanel.SetActive(true);
        confirmPanel.SetActive(false);
        menuRoot.SetActive(true);
        openMenu = this;
        openedFrame = Time.frameCount;

        savedTimeScale = Time.timeScale;
        Time.timeScale = 0f;

        // The selection left behind by the click would otherwise keep the gear highlighted.
        if (EventSystem.current != null)
        {
            EventSystem.current.SetSelectedGameObject(null);
        }

        onOpenChanged?.Invoke(true);
    }

    /// <summary>返回游戏: the menu comes down and the game runs on.</summary>
    public void Close()
    {
        if (!IsOpen)
        {
            return;
        }

        menuRoot.SetActive(false);
        ReleasePause();
        onOpenChanged?.Invoke(false);
    }

    private void ReleasePause()
    {
        if (openMenu == this)
        {
            openMenu = null;
            closedFrame = Time.frameCount;
            Time.timeScale = savedTimeScale > 0f ? savedTimeScale : 1f;
        }
    }

    void OnDestroy()
    {
        // Torn down with the scene while still open (should not happen, but never leave the
        // game frozen).
        if (openMenu == this)
        {
            openMenu = null;
            Time.timeScale = 1f;
        }
    }

    #endregion

    #region Buttons

    private void Press(int index)
    {
        if (!IsOpen || leaving || IsAsking || index < 0 || index >= buttons.Count)
        {
            return;
        }

        Select(index);

        // 返回游戏 and the toggles answer with the confirm click; turning the sound off
        // stays quiet (ToggleSound plays it when switching back on).
        if (buttons[index] != soundButton)
        {
            SoundEffects.Play(SoundEffect.DialogConfirm);
        }

        buttons[index].OnPress?.Invoke();
    }

    private void ToggleMusic()
    {
        UserSettingsManager.SetMusicOn(!UserSettingsManager.Current.IsMusicOn);
        RefreshToggleLabels();
        onAudioChanged?.Invoke();
    }

    private void ToggleSound()
    {
        bool isOn = !UserSettingsManager.Current.IsSoundOn;
        UserSettingsManager.SetSoundOn(isOn);
        if (isOn)
        {
            SoundEffects.Play(SoundEffect.DialogConfirm);
        }
        RefreshToggleLabels();
        onAudioChanged?.Invoke();
    }

    private void ToggleAutoSave()
    {
        UserSettingsManager.SetAutoSaveOn(!UserSettingsManager.Current.IsAutoSaveOn);
        RefreshToggleLabels();
    }

    /// <summary>Each toggle's label says what a click will do: 关闭 while on, 开启 while off.</summary>
    private void RefreshToggleLabels()
    {
        UserSettings settings = UserSettingsManager.Current;
        musicButton.Label.text = settings.IsMusicOn ? MusicOffText : MusicOnText;
        soundButton.Label.text = settings.IsSoundOn ? SoundOffText : SoundOnText;
        autoSaveButton.Label.text = settings.IsAutoSaveOn ? AutoSaveOffText : AutoSaveOnText;
    }

    /// <summary>Whether the 确认 / 取消 question is up in the menu's place.</summary>
    private bool IsAsking
    {
        get { return confirmPanel.activeSelf; }
    }

    private Action onConfirmed = null;

    /// <summary>Puts a question up in the menu's place; 确认 runs <paramref name="onConfirmed"/>.</summary>
    private void Ask(string question, Action onConfirmed)
    {
        this.onConfirmed = onConfirmed;
        questionLabel.text = question;
        confirmFrame = Time.frameCount;
        SelectAnswer(0);
        menuPanel.SetActive(false);
        confirmPanel.SetActive(true);
    }

    private void Answer(int index)
    {
        if (!IsOpen || leaving || !IsAsking)
        {
            return;
        }

        if (index == 0)
        {
            SoundEffects.Play(SoundEffect.DialogConfirm);
            onConfirmed?.Invoke();
            return;
        }

        SoundEffects.Play(SoundEffect.DialogCancel);
        confirmPanel.SetActive(false);
        menuPanel.SetActive(true);
    }

    /// <summary>
    /// 返回首页: the menu comes down, the game is let run again (the scene's fade runs on
    /// scaled time) and the scene takes itself back to the title.
    /// </summary>
    private void ReturnToTitle()
    {
        leaving = true;
        menuRoot.SetActive(false);
        SetGearVisible(false);
        ReleasePause();

        if (onReturnToTitle != null)
        {
            onReturnToTitle();
        }
        else
        {
            UnityEngine.SceneManagement.SceneManager.LoadScene("TitleScene", UnityEngine.SceneManagement.LoadSceneMode.Single);
        }
    }

    /// <summary>退出游戏: closes the application (stops play mode in the editor).</summary>
    private void ExitGame()
    {
        leaving = true;
        ReleasePause();
        QuitApplication();
    }

    /// <summary>Closes the application, or stops play mode in the editor.</summary>
    public static void QuitApplication()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    #endregion

    #region Keyboard

    private void Select(int index)
    {
        selectedIndex = Mathf.Clamp(index, 0, buttons.Count - 1);
        Highlight(buttons, selectedIndex);
    }

    private void SelectAnswer(int index)
    {
        selectedAnswer = index;
        Highlight(answers, index);
    }

    private static void Highlight(List<MenuButton> group, int selected)
    {
        for (int i = 0; i < group.Count; i++)
        {
            float grow = i == selected ? 8f : 0f;
            group[i].Highlight.enabled = i == selected;
            group[i].Root.GetComponent<RectTransform>().sizeDelta =
                new Vector2(group[i].Width + grow, ButtonHeight + grow);
        }
    }

    /// <summary>The question's keys. The one that asked it must not also answer it.</summary>
    private void HandleQuestionKeys()
    {
        if (Time.frameCount == confirmFrame)
        {
            return;
        }

        if (Input.GetKeyDown(KeyCode.LeftArrow) || Input.GetKeyDown(KeyCode.RightArrow)
            || Input.GetKeyDown(KeyCode.UpArrow) || Input.GetKeyDown(KeyCode.DownArrow))
        {
            SelectAnswer(1 - selectedAnswer);
            SoundEffects.Play(SoundEffect.DialogCursorMove);
        }
        else if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter) || Input.GetKeyDown(KeyCode.Space))
        {
            Answer(selectedAnswer);
        }
        else if (Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.Backspace))
        {
            Answer(1);
        }
    }

    void Update()
    {
        if (!IsOpen || leaving || Time.frameCount == openedFrame)
        {
            return;
        }

        if (IsAsking)
        {
            HandleQuestionKeys();
            return;
        }

        if (Input.GetKeyDown(KeyCode.UpArrow))
        {
            Select((selectedIndex + buttons.Count - 1) % buttons.Count);
            SoundEffects.Play(SoundEffect.DialogCursorMove);
        }
        else if (Input.GetKeyDown(KeyCode.DownArrow))
        {
            Select((selectedIndex + 1) % buttons.Count);
            SoundEffects.Play(SoundEffect.DialogCursorMove);
        }
        else if (buttons[selectedIndex] == resolutionButton
            && (Input.GetKeyDown(KeyCode.LeftArrow) || Input.GetKeyDown(KeyCode.RightArrow)))
        {
            resolutionToggle.Choose(Input.GetKeyDown(KeyCode.RightArrow));
            SoundEffects.Play(SoundEffect.DialogCursorMove);
        }
        else if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter) || Input.GetKeyDown(KeyCode.Space))
        {
            Press(selectedIndex);
        }
        else if (Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.Backspace))
        {
            Press(0);
        }
    }

    #endregion
}
