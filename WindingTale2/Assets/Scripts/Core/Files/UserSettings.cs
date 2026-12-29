namespace WindingTale.Core.Files
{
    /// <summary>
    /// The player's own preferences, persisted across runs by UserSettingsManager. This is
    /// the single bag every future setting goes into (audio volume, language, ...); add a
    /// property here and it is saved and loaded for free.
    ///
    /// Property initializers double as the defaults for a first run *and* for any field a
    /// previously-saved file predates: Newtonsoft runs this constructor before it overlays
    /// the JSON, so a field the file never had keeps the initializer value instead of a bare
    /// zero/null. Choose each default so it means "not chosen yet".
    /// </summary>
    public class UserSettings
    {
        /// <summary>
        /// Chosen window/backbuffer size. Defaults to 1280x720 so the game comes up windowed
        /// at that size on first run; a 0x0 value (from an older saved file) still means
        /// "never chosen" and keeps the display's native resolution.
        /// </summary>
        public int ScreenWidth { get; set; } = 1280;
        public int ScreenHeight { get; set; } = 720;

        /// <summary>
        /// Fullscreen vs. windowed. Defaults to windowed, matching the fixed 1280x720 window
        /// the desktop build ships with.
        /// </summary>
        public bool IsFullScreen { get; set; } = false;

        /// <summary>
        /// Background music on/off (the battlefield settings menu's 音乐 toggle). Off mutes
        /// the music player rather than stopping it, so switching back on resumes the track.
        /// </summary>
        public bool IsMusicOn { get; set; } = true;

        /// <summary>
        /// Sound effects on/off (the battlefield settings menu's 音效 toggle): every one-shot
        /// effect, footsteps and spell hit sounds.
        /// </summary>
        public bool IsSoundOn { get; set; } = true;

        /// <summary>
        /// Whether the battle saves itself to the battlefield save slot at the start of every
        /// player turn (the settings menu's 自动存盘 toggle).
        /// </summary>
        public bool IsAutoSaveOn { get; set; } = true;
    }
}
