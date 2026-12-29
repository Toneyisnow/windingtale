using UnityEngine;

namespace WindingTale.UI.Utils
{
    /// <summary>
    /// How large the talk dialog and the battlefield's creature info dialog and chapter info
    /// box are drawn, against
    /// their share of the screen at 720p. At 1080p there are pixels to spare, so they take up a
    /// smaller part of the screen (still more pixels than at 720p, so the text stays sharp);
    /// everything else -- battles, the village, the shops -- keeps its 720p proportions.
    /// </summary>
    public static class BattleDialogScale
    {
        private const float SmallHeight = 720f;
        private const float LargeHeight = 1080f;

        /// <summary>The share kept at 1080p: 1.5x the pixels times this, so 1.2x the 720p size.</summary>
        private const float ScaleAtLargeHeight = 0.8f;

        /// <summary>1 up to 720 lines, sliding to ScaleAtLargeHeight at 1080 and above.</summary>
        public static float Current
        {
            get
            {
                return Mathf.Lerp(1f, ScaleAtLargeHeight, Mathf.InverseLerp(SmallHeight, LargeHeight, Screen.height));
            }
        }
    }
}
