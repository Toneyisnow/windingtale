using System;
using System.Collections;
using System.Collections.Generic;
using Unity.VisualScripting;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.SceneManagement;
using WindingTale.Core.Objects;
using WindingTale.UI.Dialogs;
using WindingTale.UI.Utils;

namespace WindingTale.Scenes.GameFieldScene
{
    public class GameCanvas : MonoBehaviour
    {
        public enum DialogPosition
        {
            Top = 0,
            Bottom = 1,
        }

        public GameObject dialog = null;

        // Start is called before the first frame update
        void Start()
        {
            // The terrain readout in the bottom-left corner builds itself in code, so
            // the scene needs no extra object for it.
            if (GetComponent<ShapeInfoPanel>() == null)
            {
                gameObject.AddComponent<ShapeInfoPanel>();
            }

            // The settings gear in the top-right corner. 返回首页 leaves the battle the way
            // the record menu's 退出战场 does (GameMain.OnQuit).
            settingsMenu = GameSettingsMenu.Create(
                onReturnToTitle: () =>
                {
                    GameMain main = FindFirstObjectByType<GameMain>();
                    if (main != null)
                    {
                        main.OnQuit();
                    }
                },
                canOpen: () =>
                {
                    GameMain main = FindFirstObjectByType<GameMain>();
                    return main != null && !main.IsQuitting && SceneManager.sceneCount == 1;
                },
                onAudioChanged: () =>
                {
                    // The battlefield's own settings menu may be open behind: redraw its on/off art.
                    GameMain main = FindFirstObjectByType<GameMain>();
                    if (main != null && main.gameMap != null)
                    {
                        main.gameMap.RefreshMenuOffMarks();
                    }
                });
        }

        private GameSettingsMenu settingsMenu = null;

        /// <summary>How much larger the field draws the creature info dialog than its prefab size.</summary>
        private const float CreatureDialogScale = 1.3f;

        // The creature info dialog, once it has been shown; a smaller share of the screen at 1080p.
        private GameObject creatureDialog = null;

        // Update is called once per frame
        void Update()
        {
            // No gear over the fight animation scene, which is loaded on top of the field.
            if (settingsMenu != null && !settingsMenu.IsOpen)
            {
                settingsMenu.SetGearVisible(SceneManager.sceneCount == 1);
            }

            // The resolution can be switched while the creature dialog is up.
            if (creatureDialog != null && creatureDialog.activeSelf)
            {
                creatureDialog.transform.localScale = Vector3.one * CreatureDialogScale * BattleDialogScale.Current;
            }
        }

        /// <summary>
        /// Shows the creature's status box (name, level, HP / MP bars) in the top-right
        /// corner. It goes away by itself when the map cursor moves off the tile it was
        /// up on, or on <see cref="HideCreatureBar"/>.
        /// </summary>
        public void ShowCreatureBar(FDCreature creature)
        {
            CreatureBarPanel panel = GetComponent<CreatureBarPanel>();
            if (panel == null)
            {
                panel = gameObject.AddComponent<CreatureBarPanel>();
            }

            panel.Show(creature);
        }

        public void HideCreatureBar()
        {
            CreatureBarPanel panel = GetComponent<CreatureBarPanel>();
            if (panel != null)
            {
                panel.Hide();
            }
        }

        public void ShowCreatureDialog(FDCreature creature, CreatureInfoType infoType, Action<int> onSelected)
        {
            dialog = this.transform.Find("CreatureInfoDialog").gameObject;
            creatureDialog = dialog;
            creatureDialog.transform.localScale = Vector3.one * CreatureDialogScale * BattleDialogScale.Current;
            dialog.SetActive(true);
            CreatureInfoDialog sDialog = dialog.GetComponent<CreatureInfoDialog>();

            GameMain gameMain = GameObject.FindFirstObjectByType<GameMain>();
            sDialog.Init(creature, infoType, onSelected, gameMain);

        }


        /// <summary>
        /// resolvedText overrides rawText when the line was assembled in code from several
        /// table entries rather than looked up as one (see TalkActivity's multi-message
        /// constructor). Only meaningful for messages, not conversations.
        /// </summary>
        public void ShowTalkDialog(int creatureAnimationid, LocalizedString rawText, bool needConfirm, DialogPosition dialogPosition, Action<int> onSelected, int chapterId = -1, string resolvedText = null)
        {
            dialog = this.transform.Find("TalkDialog").gameObject;
            dialog.SetActive(true);
            TalkDialog sDialog = dialog.GetComponent<TalkDialog>();

            if (chapterId >= 0)
            {
                sDialog.InitConversation(chapterId, creatureAnimationid, rawText, dialogPosition, onSelected);
            }
            else
            {
                sDialog.InitMessage(creatureAnimationid, rawText, needConfirm, dialogPosition, onSelected, resolvedText);
            }
        }

        // Frame on which the last dialog was dismissed. A dialog that closes itself on a
        // key press does so from its own Update, and PlayerInterface's Update may run
        // later in the same frame -- by which time the dialog is gone and the very same
        // key press would be handled a second time as a field input. See
        // WasDialogClosedThisFrame.
        private int lastDialogClosedFrame = -1;

        public void CloseDialog()
        {
            dialog.SetActive(false);
            lastDialogClosedFrame = Time.frameCount;
        }

        public bool IsDialogOpened()
        {
            return dialog.activeSelf;
        }

        /// <summary>
        /// True during the frame a dialog was dismissed. Callers that read raw key state
        /// should stay quiet on that frame so the key that closed the dialog is not also
        /// consumed by whatever is behind it.
        /// </summary>
        public bool WasDialogClosedThisFrame()
        {
            return lastDialogClosedFrame == Time.frameCount;
        }


    }
}