using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using WindingTale.Core.Common;
using WindingTale.Core.Definitions;
using WindingTale.Core.Map;
using WindingTale.Core.Objects;
using WindingTale.UI.Audio;

namespace WindingTale.Scenes.GameFieldScene
{
    /// <summary>
    /// The battlefield's mini map: Tab puts it up in the middle of the screen (PlayerInterface),
    /// any key or a click puts it away.
    ///
    /// The picture is the chapter's original 2D map at 4 x 4 pixels a tile, as in the DOS game
    /// (Resources/Minimaps, made by Tools/MapPipeline/make_minimaps.py). On top of it, in the
    /// same pixels:
    ///
    ///   chests    -- 3 x 2: a dark lid over two bright corners, gold or silver by the kind of
    ///                chest; an opened one is dull brown. Hidden treasures are not drawn.
    ///   creatures -- 3 x 3 squares, slowly pulsing between a dark and a bright shade:
    ///                enemies red, friends blue, NPCs green.
    ///
    /// Every map pixel is a whole number of screen pixels, so the picture stays crisp: 12
    /// screen pixels a tile at 720p, 16 at 1080p, and less for a map that would not fit
    /// (chapter 29, 64 tiles tall, at 720p).
    ///
    /// Built entirely in code on its own overlay canvas. While it is up the map takes no input
    /// (MapInput), and it keeps hold until the key that closed it is released, so that an
    /// arrow or camera key does not go on to move the field.
    /// </summary>
    public class MiniMapPanel : MonoBehaviour
    {
        private const string InputBlockReason = "MiniMapPanel";
        private const string ResourceFormat = "Minimaps/Minimap_{0:D2}";

        // Above the field UI and its dialogs, below the settings menu (300).
        private const int SortingOrder = 200;

        /// <summary>Map pixels a tile, each way.</summary>
        private const int TilePixels = 4;

        /// <summary>Screen pixels a map pixel at 720 lines, when the map fits.</summary>
        private const int PixelScaleAt720 = 3;

        // Kept free on every side of the map, frame included, in screen pixels at 720 lines.
        private const float ScreenMargin = 16f;

        /// <summary>Seconds from dark to bright and back to dark.</summary>
        private const float PulsePeriod = 1.6f;

        private static readonly Color DimColor = new Color(0f, 0f, 0f, 0.45f);
        private static readonly Color FrameColor = new Color(0.86f, 0.90f, 0.98f, 1f);

        private static readonly Color32 EnemyDark = new Color32(0x75, 0x00, 0x00, 0xff);
        private static readonly Color32 EnemyBright = new Color32(0xff, 0x38, 0x30, 0xff);
        private static readonly Color32 FriendDark = new Color32(0x10, 0x24, 0x65, 0xff);
        private static readonly Color32 FriendBright = new Color32(0x48, 0x90, 0xff, 0xff);
        private static readonly Color32 NpcDark = new Color32(0x00, 0x50, 0x10, 0xff);
        private static readonly Color32 NpcBright = new Color32(0x50, 0xff, 0x60, 0xff);

        // Chest colours as the DOS mini map shows them. Which kind is gold follows the chest's type,
        // like the 3D chest on the field, and not the artwork, where the two are mixed.
        private static readonly Color32 ChestBlack = new Color32(0x00, 0x00, 0x00, 0xff);
        private static readonly Color32 GoldLid = new Color32(0x18, 0x38, 0x55, 0xff);
        private static readonly Color32 GoldBright = new Color32(0xff, 0xbe, 0x30, 0xff);
        private static readonly Color32 SilverLid = new Color32(0x1c, 0x34, 0x75, 0xff);
        private static readonly Color32 SilverBright = new Color32(0xc3, 0xd3, 0xd3, 0xff);
        private static readonly Color32 OpenedLid = new Color32(0x41, 0x2c, 0x18, 0xff);
        private static readonly Color32 OpenedCorner = new Color32(0x69, 0x69, 0x59, 0xff);

        /// <summary>
        /// Icons that are empty on purpose: creatures lurking unseen in the water. The field
        /// does not show them, so neither does the mini map.
        /// </summary>
        private const int FirstUnseenIcon = 758;
        private const int LastUnseenIcon = 761;

        private struct Marker
        {
            public RectTransform Rect;
            public Vector2Int Pixel;
            public Image Image;
            public CreatureFaction Faction;
        }

        private readonly List<Marker> markers = new List<Marker>();
        private Texture2D picture = null;
        private RectTransform frame = null;
        private RectTransform mapRect = null;
        private int pixelScale = 0;
        private Vector2Int laidOutScreen = Vector2Int.zero;
        private float openedTime = 0f;
        private int openedFrame = -1;
        private bool closing = false;

        /// <summary>
        /// Puts the mini map up for the map as it stands now. Null, and nothing on screen, when
        /// the chapter has no picture.
        /// </summary>
        public static MiniMapPanel Show(FDMap map)
        {
            if (map == null || map.Field == null)
            {
                return null;
            }

            Texture2D picture = LoadPicture(map.ChapterId);
            if (picture == null)
            {
                return null;
            }

            GameObject canvasObject = new GameObject("MiniMapPanel");
            Canvas canvas = canvasObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = SortingOrder;

            // Default CanvasScaler behaviour: one canvas unit is one screen pixel.
            canvasObject.AddComponent<CanvasScaler>();
            canvasObject.AddComponent<GraphicRaycaster>();

            MiniMapPanel panel = canvasObject.AddComponent<MiniMapPanel>();
            panel.picture = picture;
            panel.openedFrame = Time.frameCount;
            panel.openedTime = Time.unscaledTime;
            panel.Build(map);

            MapInput.SetBlocked(InputBlockReason, true);
            SoundEffects.Play(SoundEffect.MapMenuOpen);
            return panel;
        }

        private static Texture2D LoadPicture(int chapterId)
        {
            string path = string.Format(ResourceFormat, chapterId);
            TextAsset data = Resources.Load<TextAsset>(path);
            if (data == null)
            {
                Debug.LogWarning("MiniMapPanel: picture not found: Resources/" + path);
                return null;
            }

            Texture2D texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            texture.filterMode = FilterMode.Point;
            texture.wrapMode = TextureWrapMode.Clamp;
            if (!texture.LoadImage(data.bytes))
            {
                Debug.LogWarning("MiniMapPanel: not a picture: Resources/" + path);
                Destroy(texture);
                return null;
            }

            return texture;
        }

        private void Build(FDMap map)
        {
            // Darkens the field, and takes the clicks that would otherwise land on it.
            RectTransform dim = NewChild(transform, "Dim", typeof(Image));
            dim.anchorMin = Vector2.zero;
            dim.anchorMax = Vector2.one;
            dim.offsetMin = dim.offsetMax = Vector2.zero;
            dim.GetComponent<Image>().color = DimColor;

            frame = NewChild(transform, "Frame", typeof(Image));
            AnchorTopLeft(frame);
            Image frameImage = frame.GetComponent<Image>();
            frameImage.color = FrameColor;
            frameImage.raycastTarget = false;

            DrawChests(map);
            mapRect = NewChild(frame, "Map", typeof(RawImage));
            AnchorTopLeft(mapRect);
            RawImage mapImage = mapRect.GetComponent<RawImage>();
            mapImage.texture = picture;
            mapImage.raycastTarget = false;

            foreach (FDCreature creature in map.Creatures)
            {
                AddMarker(creature);
            }

            LayOut();
            Pulse();
        }

        /// <summary>The top-left map pixel of a tile; false for a position off the map.</summary>
        private bool TryGetPixel(FDPosition position, out Vector2Int pixel)
        {
            pixel = Vector2Int.zero;
            if (position == null)
            {
                return false;
            }

            // Tiles are numbered from 1.
            pixel = new Vector2Int((position.X - 1) * TilePixels, (position.Y - 1) * TilePixels);
            return pixel.x >= 0 && pixel.y >= 0
                && pixel.x + TilePixels <= picture.width && pixel.y + TilePixels <= picture.height;
        }

        private void DrawChests(FDMap map)
        {
            foreach (FDTreasure treasure in map.Treasures)
            {
                if (treasure.Type == TreasureType.Hidden || !TryGetPixel(treasure.Position, out Vector2Int pixel))
                {
                    continue;
                }

                bool silver = treasure.Type == TreasureType.BlueBox;
                Color32 lid = treasure.HasOpened ? OpenedLid : silver ? SilverLid : GoldLid;
                Color32 corner = treasure.HasOpened ? OpenedCorner : silver ? SilverBright : GoldBright;

                // The second and third rows of the tile, its last three columns.
                for (int x = 1; x <= 3; x++)
                {
                    SetPixel(pixel.x + x, pixel.y + 1, lid);
                    SetPixel(pixel.x + x, pixel.y + 2, x == 2 ? ChestBlack : corner);
                }
            }

            picture.Apply(false);
        }

        /// <summary>Texture rows count from the bottom; the map's count from the top.</summary>
        private void SetPixel(int x, int y, Color32 color)
        {
            picture.SetPixel(x, picture.height - 1 - y, color);
        }

        private void AddMarker(FDCreature creature)
        {
            if (creature.IsDead() || !TryGetPixel(creature.Position, out Vector2Int pixel))
            {
                return;
            }

            if (creature.Definition != null && creature.Definition.AnimationId >= FirstUnseenIcon
                && creature.Definition.AnimationId <= LastUnseenIcon)
            {
                return;
            }

            RectTransform rect = NewChild(mapRect, "Creature " + creature.Id, typeof(Image));
            AnchorTopLeft(rect);
            Image image = rect.GetComponent<Image>();
            image.raycastTarget = false;
            markers.Add(new Marker() { Rect = rect, Pixel = pixel, Image = image, Faction = creature.Faction });
        }

        /// <summary>
        /// Picks how many screen pixels a map pixel takes and centres the map, on whole pixels.
        /// Done again when the window changes size.
        /// </summary>
        private void LayOut()
        {
            Vector2Int screen = new Vector2Int(Screen.width, Screen.height);
            if (screen == laidOutScreen)
            {
                return;
            }
            laidOutScreen = screen;

            float lineScale = screen.y / 720f;
            float margin = ScreenMargin * lineScale;
            int wanted = Mathf.FloorToInt(PixelScaleAt720 * lineScale);
            int fitting = Mathf.FloorToInt(Mathf.Min(
                (screen.x - margin * 2f) / picture.width, (screen.y - margin * 2f) / picture.height));
            pixelScale = Mathf.Max(1, Mathf.Min(wanted, fitting));

            int border = Mathf.Max(1, Mathf.RoundToInt(2f * lineScale));
            int width = picture.width * pixelScale;
            int height = picture.height * pixelScale;

            frame.sizeDelta = new Vector2(width + border * 2, height + border * 2);
            frame.anchoredPosition = new Vector2(
                (screen.x - width) / 2 - border, -((screen.y - height) / 2 - border));

            mapRect.sizeDelta = new Vector2(width, height);
            mapRect.anchoredPosition = new Vector2(border, -border);

            foreach (Marker marker in markers)
            {
                marker.Rect.sizeDelta = Vector2.one * (TilePixels - 1) * pixelScale;
                marker.Rect.anchoredPosition = new Vector2(marker.Pixel.x, -marker.Pixel.y) * pixelScale;
            }
        }

        /// <summary>Slowly swings the creatures' squares between their dark and bright shades.</summary>
        private void Pulse()
        {
            float phase = (Time.unscaledTime - openedTime) / PulsePeriod;
            float glow = 0.5f + 0.5f * Mathf.Cos(phase * 2f * Mathf.PI);

            Color enemy = Color.Lerp(EnemyDark, EnemyBright, glow);
            Color friend = Color.Lerp(FriendDark, FriendBright, glow);
            Color npc = Color.Lerp(NpcDark, NpcBright, glow);

            foreach (Marker marker in markers)
            {
                marker.Image.color = marker.Faction == CreatureFaction.Enemy ? enemy
                    : marker.Faction == CreatureFaction.Friend ? friend : npc;
            }
        }

        void Update()
        {
            if (closing)
            {
                // Hold the field until the closing key is up. The dim layer (now clear) stays
                // until then too, so a closing click does not reach the tile under it.
                if (!Input.anyKey)
                {
                    MapInput.SetBlocked(InputBlockReason, false);
                    Destroy(gameObject);
                }
                return;
            }

            LayOut();
            Pulse();

            if (Input.anyKeyDown && Time.frameCount != openedFrame && !GameSettingsMenu.IsCapturingInput)
            {
                SoundEffects.Play(SoundEffect.MapMenuClose);
                closing = true;
                frame.gameObject.SetActive(false);
                transform.Find("Dim").GetComponent<Image>().color = Color.clear;
            }
        }

        void OnDestroy()
        {
            MapInput.SetBlocked(InputBlockReason, false);
            if (picture != null)
            {
                Destroy(picture);
            }
        }

        private static RectTransform NewChild(Transform parent, string name, System.Type graphic)
        {
            GameObject child = new GameObject(name, typeof(RectTransform), graphic);
            child.transform.SetParent(parent, false);
            return child.GetComponent<RectTransform>();
        }

        private static void AnchorTopLeft(RectTransform rect)
        {
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
        }
    }
}
