using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;
using WindingTale.AI;
using WindingTale.Chapters;
using WindingTale.Core.Algorithms;
using WindingTale.Core.Common;
using WindingTale.Core.Definitions;
using WindingTale.Core.Definitions.Items;
using WindingTale.Core.Events;
using WindingTale.Core.Files;
using WindingTale.Core.Map;
using WindingTale.Core.Objects;
using WindingTale.MapObjects.CreatureIcon;
using WindingTale.MapObjects.GameMap;
using WindingTale.Scenes.GameBattleScene;
using WindingTale.Scenes.GameFieldScene.Activities;
using WindingTale.UI.Dialogs;
using WindingTale.UI.Utils;
using WindingTale.UI.Audio;

namespace WindingTale.Scenes.GameFieldScene
{

    public class GameMain : MonoBehaviour, IGameActions
    {
        #region Properties

        public GameObject mapObject;

        public GameObject canvasObject;

        public GameObject turnInfoPrefab;

        public ActivityQueue activityQueue = null;

        public static GameMain getDefault()
        {
            GameMain game = FindFirstObjectByType<GameMain>(); // GameObject.Find("GameRoot").GetComponent<GameMain>();
            if (game == null)
            {
                throw new MissingComponentException("Cannot find component GameMain");
            }

            return game;
        }

        public GameMap gameMap
        {
            get { return mapObject.GetComponent<GameMap>(); }
        }

        public GameCanvas gameCanvas
        {
            get { return canvasObject.GetComponent<GameCanvas>(); }
        }

        
        public EventHandler eventHandler = null;

        private AIHandler enemyAIHandler = null;

        private AIHandler npcAIHandler = null;

        public int ChapterId
        {
            // The real chapter id lives on the loaded map; fall back to the field
            // before a map is loaded.
            get { return (gameMap != null && gameMap.Map != null) ? gameMap.Map.ChapterId : chapterId; }
        }

        /// <summary>
        /// The party that walked in from the village, as the last won battle and the shops
        /// left it. The chapter's own script decides who takes the field; whoever it spawns
        /// is restored from this rather than built from the definition, so levels, items,
        /// magic and experience carry across chapters. See LoadGame.
        ///
        /// Null for a battle nobody walked into -- a New Game, or the scene opened on its
        /// own -- and for a resumed save, whose creatures come from the save itself.
        /// </summary>
        public GameRecord PartyRecord { get; private set; }

        #endregion

        private int chapterId = 0;

        private TurnInfo turnInfo = null;

        /// <summary>The single save slot the Continue button reads and writes.</summary>
        public const string SaveRecordName = "current_game";

        /// <summary>Time the whole screen takes to fade to black when leaving the battle, in seconds.</summary>
        public const float QuitFadeDuration = 3.0f;

        /// <summary>
        /// Set the moment the battle is being left, whether lost or given up. It freezes
        /// the activity queue so nothing keeps playing on behind the fade, and it makes
        /// the second call to QuitToScene a no-op.
        /// </summary>
        private bool isQuitting = false;

        /// <summary>True once the battle is on its way out to another scene (QuitToScene).</summary>
        public bool IsQuitting
        {
            get { return isQuitting; }
        }

        /// <summary>
        /// Set for the one phase advance that follows loading a record. The save was taken
        /// at the start of a turn, after the round before it had already ended, so that
        /// advance must not end the round a second time.
        /// </summary>
        private bool isResumingFromRecord = false;

        // Set at kick-off: the first turn start snaps the cursor and camera onto hero 001.
        private bool openOnHero = false;

        void Start()
        {
            DontDestroyOnLoad(gameObject);

            if (GameFiledSceneParams.isContinue)
            {
                GameFiledSceneParams.isContinue = false;
                ContinueFromRecord();
            }
            else
            {
                // The village hands its party over on GlobalVariables, the same key the
                // won battle handed it to the village on. A New Game has none.
                LoadGame(GlobalVariables.Take<GameRecord>(VillageScene.RecordVariableName));
            }
        }

        /// <summary>
        /// The "读取战场战况" path, shared by the Title scene's Continue button and the
        /// in-battle record menu. Two steps, in this order and with no overlap:
        ///
        ///   1. LoadChapter  -- everything the chapter defines and a battle never changes:
        ///                      the field shapes, the obstacles, where the chests sit, and
        ///                      the chapter's event scripts (which is where the creature
        ///                      spawns, the conversations and the win/lose conditions live).
        ///   2. ApplyRecord  -- everything the battle did change: the turn counter, the
        ///                      purse, every creature's position and state, the dead, the
        ///                      emptied chests, and which events have already fired.
        ///
        /// The chapter's own creature spawns are inside its turn events, so step 2's
        /// "already fired" flags are what stop them replaying on top of the saved
        /// creatures -- that is the one seam between the two steps.
        /// </summary>
        private void ContinueFromRecord()
        {
            GameMapRecord record = GameMapRecordManager.ReadRecord(SaveRecordName);
            if (record == null)
            {
                // Nothing to continue from. Both entry points check for a record before
                // sending us here, so this means the file went missing in between. Fall
                // back to a fresh chapter 1.
                Debug.LogWarning("No save file to continue from; starting chapter 1 instead.");
                LoadGame(null);
                return;
            }

            // The party that walked into the saved battle: the win reads the members this
            // chapter never put on the field back out of it.
            this.PartyRecord = record.CarriedParty;

            LoadChapter(record.ChapterId);

            GameMapRecordManager manager = new GameMapRecordManager();
            manager.ApplyRecord(record, this);

            // Chapter turn scripts are skipped when continuing, so start the music here
            PlayBackgroundMusic();

            // ApplyRecord rewound the turn by one phase so the kick-off lands on the saved
            // one. A Friend-phase save is rewound into the Enemy phase before it, and that
            // round had already ended when the save was taken -- see onStartNextTurn.
            isResumingFromRecord = true;
            onKickOff();
        }

        void Update()
        {
            //// The game is on its way out: let the fade play over a still battlefield.
            if (isQuitting)
            {
                return;
            }

            if (SceneManager.loadedSceneCount > 1)
            {
                return;
            }

            // The settings menu pauses the battle: nothing queued moves on while it is up.
            if (GameSettingsMenu.IsCapturingInput)
            {
                return;
            }

            HandleMarchCancelKey();

            activityQueue.Update();

            if (autoSavePending && activityQueue.IsIdle)
            {
                autoSavePending = false;
                AutoSave();
            }
        }

        /// <summary>
        /// Set as the player's turn opens. The save waits until the queue has run dry, so that
        /// whatever the turn's events still had to play (walk-ins, talk) is in the record.
        /// </summary>
        private bool autoSavePending = false;

        /// <summary>
        /// 自动存盘: writes the battlefield save slot at the start of the player's turn, under
        /// the same rule as the record menu's Save (FDMap.CanSaveGame) -- so not on the turn a
        /// load has just landed on. A failed write must not take the battle down with it.
        /// </summary>
        private void AutoSave()
        {
            if (!UserSettingsManager.Current.IsAutoSaveOn || isQuitting || victoryReached
                || !gameMap.Map.CanSaveGame())
            {
                return;
            }

            try
            {
                SaveGame();
            }
            catch (Exception e)
            {
                Debug.LogWarning("Auto save failed: " + e.Message);
            }
        }

        #region Game Cycles

        public void ContinueGame()
        {
            GameFiledSceneParams.isContinue = true;

            Destroy(gameObject);
            SceneManager.LoadScene("GameFieldScene", LoadSceneMode.Single);
        }

        public void SaveGame()
        {
            GameMapRecordManager manager = new GameMapRecordManager();
            manager.SaveToFile(SaveRecordName, this);
        }

        /// <summary>
        /// 退出战场: the player gave up the battle from the record menu. Same quitting
        /// animation as a loss, but it hands straight back to the title screen -- there
        /// is no game-over screen to show for a battle nobody lost.
        /// </summary>
        public void OnQuit()
        {
            QuitToScene("TitleScene");
        }

        /// <summary>
        /// The battle is lost. Plays the quitting animation over the frozen field, then
        /// puts the game-over screen up in the field's place.
        /// </summary>
        public void OnGameOver()
        {
            QuitToScene("GameOverScene");
        }

        /// <summary>
        /// The quitting animation: fades the whole screen to black over
        /// QuitFadeDuration seconds, then tears the field scene down and loads
        /// <paramref name="sceneName"/> in its place.
        ///
        /// Everything freezes the moment it starts, and a second call is ignored --
        /// which covers both a second hero dying in the same round and an impatient
        /// second confirm on the quit menu.
        ///
        /// GameMain survives scene loads (DontDestroyOnLoad in Start), so like
        /// ContinueGame it has to take itself down before loading anything else --
        /// otherwise a second GameMain would come up with the next battle.
        /// </summary>
        private void QuitToScene(string sceneName)
        {
            if (isQuitting)
            {
                return;
            }
            isQuitting = true;

            StopBackgroundMusic();

            ScreenFader fader = ScreenFader.Create(0.0f);
            fader.FadeTo(1.0f, QuitFadeDuration, () =>
            {
                Destroy(gameObject);
                SceneManager.LoadScene(sceneName, LoadSceneMode.Single);
            });
        }

        /// <summary>
        /// The battle is won. The chapter's closing conversation is still sitting in the
        /// activity queue when the win fires, so the handover is queued behind it rather
        /// than run here: the player reads the last line, and only then does the field
        /// fade out into the village.
        /// </summary>
        public void OnGameWin()
        {
            FadeOutMusicForVictory();
            this.PushActivity(game => game.EnterVillage());
        }

        /// <summary>
        /// The chapter is won: the battle music fades out right away, under the closing
        /// conversation, instead of playing on until the field fades to the next scene.
        /// Common to every chapter -- they all end through OnGameWin / OnGameEnding / OnBadEnding --
        /// and so is the cleanup it queues the first time (QueueVictoryCleanup). The flag
        /// keeps the turn cycle, which may still have steps queued, from starting a track again.
        /// A chapter that only calls OnGameWin once a later scene has played (17, 20) calls
        /// this itself as soon as the battle is won, so the music still goes before the talk.
        /// </summary>
        public void FadeOutMusicForVictory()
        {
            if (!victoryReached)
            {
                victoryReached = true;
                QueueVictoryCleanup();
            }
            StopBackgroundMusic();
        }

        private bool victoryReached = false;

        /// <summary>
        /// The battle is won: the turn cycle stops here, and no chapter event fires any more
        /// -- the enemies the win blows up must not set off a "team eliminated" a second time.
        /// </summary>
        public bool IsVictoryReached
        {
            get { return victoryReached; }
        }

        /// <summary>
        /// While a chapter event is executing: how many activities were waiting before it
        /// started, and the enemies on the field at that moment. -1 / null between events.
        /// </summary>
        private int eventQueueMark = -1;
        private List<FDCreature> eventEnemies = null;

        /// <summary>
        /// Runs one chapter event, remembering where the queue stood when it started -- the
        /// victory cleanup goes in there, ahead of everything the event's script queues.
        /// </summary>
        internal void ExecuteEvent(FDEvent eve)
        {
            eventQueueMark = activityQueue.Count;
            eventEnemies = new List<FDCreature>(gameMap.Map.Enemies);
            try
            {
                eve.Execute();
            }
            finally
            {
                eventQueueMark = -1;
                eventEnemies = null;
            }
        }

        /// <summary>
        /// What every chapter does first once it is won, before its closing walk and talk:
        /// the enemies still standing all blow up together, and every friend loses the grey
        /// of having acted. The chapter's script runs inside an event and has already queued
        /// its closing lines by the time it declares the win, so the cleanup is slotted in
        /// where the queue stood when that event began.
        ///
        /// The enemies are the ones that were on the field when the event began: one the
        /// closing scene brings on (chapter 29's boss walking in) is not blown up with them.
        /// One that is dying already plays its own death, and one the script has taken off
        /// the map or turned friend by the time the cleanup runs is left alone. The blown-up
        /// enemies are not counted among the dead, so no death event goes off for them.
        /// </summary>
        private void QueueVictoryCleanup()
        {
            List<FDCreature> enemies = eventEnemies ?? new List<FDCreature>(gameMap.Map.Enemies);
            int index = Math.Max(0, Math.Min(eventQueueMark, activityQueue.Count));

            activityQueue.InsertAt(index, new SimpleActivity(game =>
            {
                List<ActivityBase> explosions = new List<ActivityBase>();
                foreach (FDCreature enemy in enemies)
                {
                    if (game.gameMap.Map.GetCreatureById(enemy.Id) == enemy
                        && enemy.Faction == CreatureFaction.Enemy && !enemy.IsDead())
                    {
                        explosions.Add(ActivityFactory.CreatureDyingActivity(enemy, false));
                    }
                }

                // Inserted at the front, so in reverse: the explosions, then the reset.
                game.InsertActivity(g =>
                {
                    foreach (FDCreature friend in g.gameMap.Map.Friends)
                    {
                        Creature icon = g.gameMap.GetCreature(friend);
                        if (icon != null)
                        {
                            icon.SetActioned(false);
                        }
                        else
                        {
                            friend.HasActioned = false;
                        }
                    }
                });
                game.InsertActivity(new ParallelActivity(explosions));
            }));
        }

        /// <summary>
        /// The battle is over and the story goes straight on to one of the ending
        /// chapters -- the original's gameEnding: chapter 30 into the good ending (31). The party is
        /// carried over exactly as for a win, but the village is skipped: the field scene
        /// reloads on the ending chapter, whose script is a cutscene and nothing else.
        /// Queued behind the closing conversation like OnGameWin.
        /// </summary>
        public void OnGameEnding(int endingChapterId)
        {
            FadeOutMusicForVictory();
            this.PushActivity(game => game.EnterEnding(endingChapterId));
        }

        private void EnterEnding(int endingChapterId)
        {
            ChapterLoader.AdjustFriendsAfterWon(this, ChapterId);
            GameMapRecord mapRecord = new GameMapRecordManager().BuildRecord(this);
            GameRecord record = GameRecordManager.CreateFromMapRecord(mapRecord, PartyRecord);
            record.ChapterId = endingChapterId;

            GameFiledSceneParams.isContinue = false;
            GlobalVariables.Set(VillageScene.RecordVariableName, record);

            QuitToScene("GameFieldScene");
        }

        /// <summary>
        /// The bad ending: chapter 27 is won without the Sky Key, and once Youni's farewell
        /// has been read the field fades out into the ending scene. Only the party goes on,
        /// for the epilogue's who-became-what (EndingThemeScene). Queued behind the closing
        /// conversation like OnGameWin.
        /// </summary>
        public void OnBadEnding()
        {
            FadeOutMusicForVictory();
            this.PushActivity(game =>
            {
                EndingThemeScene.SetEnding(game.BuildFinalParty(), false);
                game.QuitToScene(GameEndingScene.SceneName);
            });
        }

        /// <summary>
        /// The good ending: chapter 31's talk on the soil of Mara has been read, and the field
        /// fades out into the ending scene, which plays the rest of it -- the Golden City and
        /// Youni's farewell -- and the epilogue. Queued behind the conversation like OnGameWin.
        /// </summary>
        public void OnGoodEnding()
        {
            this.PushActivity(game =>
            {
                EndingThemeScene.SetEnding(game.BuildFinalParty(), true);
                game.QuitToScene(GameEndingScene.SceneName);
            });
        }

        /// <summary>
        /// The end of the game: an ending chapter has played its last line, and the field
        /// fades out into the ending theme and each companion's epilogue (EndingThemeScene).
        /// Queued behind the closing conversation like OnGameWin.
        /// </summary>
        public void OnGameFinished(bool goodEnding = true)
        {
            this.PushActivity(game =>
            {
                EndingThemeScene.SetEnding(game.BuildFinalParty(), goodEnding);
                game.QuitToScene(EndingThemeScene.SceneName);
            });
        }

        /// <summary>
        /// The party as the story leaves it: everyone on the field and everyone carried in
        /// (fallen ones included), each with the trade they hold now.
        /// </summary>
        private GameRecord BuildFinalParty()
        {
            GameMapRecord mapRecord = new GameMapRecordManager().BuildRecord(this);
            return GameRecordManager.CreateFromMapRecord(mapRecord, PartyRecord);
        }

        /// <summary>
        /// Leaves the won battlefield for the village. What survives the battle is the
        /// party -- everyone healed up, the fallen back on their feet at 0 HP -- and the
        /// purse; GameRecordManager.CreateFromMapRecord is where that is decided. The
        /// village picks the record up out of GlobalVariables on the way in.
        ///
        /// Same quitting animation as a loss: the field freezes and fades to black, and
        /// the village fades up out of that same black.
        /// </summary>
        private void EnterVillage()
        {
            ChapterLoader.AdjustFriendsAfterWon(this, ChapterId);
            GameMapRecord mapRecord = new GameMapRecordManager().BuildRecord(this);
            GameRecord record = GameRecordManager.CreateFromMapRecord(mapRecord, PartyRecord);

            GlobalVariables.Set(VillageScene.RecordVariableName, record);

            // A village with nothing to sell is skipped for the quick one: only the save.
            QuitToScene(QuickVillageScene.VillageSceneNameFor(record.ChapterId));
        }

        /// <summary>
        /// Starts the battlefield's music: the chapter's Field track, the one the player's
        /// turn runs on. This is the entry point the chapter scripts and the continue path
        /// call to get the music going; the turn cycle then swaps it for the enemy track and
        /// back (see onNpcTurn / onEnemyTurn / onPlayerTurn).
        /// </summary>
        public void PlayBackgroundMusic()
        {
            PlayFieldMusic();
        }

        /// <summary>The Field track, played through the player's turn.</summary>
        private void PlayFieldMusic()
        {
            if (victoryReached)
            {
                return;
            }

            BackgroundMusicDefinition music = GetBackgroundMusic();
            BackgroundMusic.GetOrCreate().PlayClipByName(ResolveAudioPath(music?.Field));
        }

        /// <summary>The Enemy track, played through the enemy's turn.</summary>
        private void PlayEnemyMusic()
        {
            if (victoryReached)
            {
                return;
            }

            BackgroundMusicDefinition music = GetBackgroundMusic();
            BackgroundMusic.GetOrCreate().PlayClipByName(ResolveAudioPath(music?.Enemy));
        }

        /// <summary>This chapter's background music config, or null if it defines none.</summary>
        private BackgroundMusicDefinition GetBackgroundMusic()
        {
            ChapterDefinition chapter = DefinitionStore.Instance.LoadChapter(ChapterId);
            return chapter != null ? chapter.BackgroundMusic : null;
        }

        /// <summary>
        /// Turns a chapter's bare clip name ("Battle_2_HD_Final_V3") into the Resources path
        /// under Audios/Musics; an empty name (a situation with no music) resolves to null, which
        /// PlayClipByName reads as "stop".
        /// </summary>
        private static string ResolveAudioPath(string clipName)
        {
            return string.IsNullOrEmpty(clipName) ? null : "Audios/Musics/" + clipName;
        }

        public void StopBackgroundMusic()
        {
            BackgroundMusic musicPlayer = FindFirstObjectByType<BackgroundMusic>();
            if (musicPlayer != null)
            {
                musicPlayer.StopMusic();
            }
        }

        #endregion

        #region Creature Related Operation

        private int GetLocalTaiId(FDCreature creature)
        {
            ShapeDefinition shape = gameMap.Map.Field.GetShapeAt(creature.Position);
            if (shape != null && shape.TaiId > 0)
                return shape.TaiId;

            ChapterDefinition chapter = DefinitionStore.Instance.LoadChapter(gameMap.Map.ChapterId);
            if (chapter != null && chapter.TaiId > 0)
                return chapter.TaiId;

            if (chapter?.DefaultTaiIds != null && chapter.DefaultTaiIds.Count > 0)
                return chapter.DefaultTaiIds[UnityEngine.Random.Range(0, chapter.DefaultTaiIds.Count)];

            return 0;
        }

        public void creatureMoveAsync(FDCreature creature, FDMovePath movePath)
        {
            this.PushActivity(ActivityFactory.CreatureWalkActivity(creature.Id, movePath, true));
        }

        public void creatureAttackAsync(FDCreature creature, FDCreature target)
        {
            Creature c = gameMap.GetCreature(creature);

            AttackResult result = BattleHandler.HandleCreatureAttack(creature, target, gameMap.Map.Field);
            
            // Play attack animation
            GlobalVariables.Set("LocalTaiId", GetLocalTaiId(creature));
            GlobalVariables.Set("AttackResult", result);
            SceneManager.LoadScene("GameBattleScene", LoadSceneMode.Additive);


            // Apply the results
            this.PushActivity((gameMain) =>
            {
                c.SetActioned(true);

                // Being hit is enough to rouse a creature that was lying in wait.
                (target as FDAICreature)?.WakeUpByAttack();

                BattleHandler.ApplyDamage(target, result.Damages.Last());
                if (result.BackDamages.Count > 0)
                {
                    BattleHandler.ApplyDamage(creature, result.BackDamages.Last());
                }
            });

            // Dying events (e.g. a boss's last words) go off as soon as the battle is over,
            // ahead of the dying animation and the experience.
            this.PushActivity((gameMain) =>
            {
                gameMain.notifyTriggeredEventsFirst();
            });

            // Check if the target is dead
            this.PushActivity((gameMain) =>
            {
                List<ActivityBase> dyingActivities = new List<ActivityBase>();
                if (target.IsDead())
                {
                    dyingActivities.Add(ActivityFactory.CreatureDyingActivity(target));
                }

                if (creature.IsDead())
                {
                    dyingActivities.Add(ActivityFactory.CreatureDyingActivity(creature));
                }

                if (dyingActivities.Count > 0)
                {
                    // Play dying animation
                    gameMain.InsertActivity(new ParallelActivity(dyingActivities));
                }
            });

            // Say about experience
            this.PushActivity((gameMain) =>
            {
                if (result.Experience > 0)
                {
                    applyExperienceAndLevelUp(creature, result.Experience);
                }
                if (result.BackExperience > 0)
                {
                    applyExperienceAndLevelUp(target, result.BackExperience);
                }
            });

            // Drop items: a target that fell leaves its drop to the attacker, and an attacker
            // that fell to the counter-attack leaves its own to the target.
            this.PushActivity((gameMain) =>
            {
                List<KeyValuePair<FDCreature, FDCreature>> kills = new List<KeyValuePair<FDCreature, FDCreature>>();
                if (target.IsDead())
                {
                    kills.Add(new KeyValuePair<FDCreature, FDCreature>(target, creature));
                }
                if (creature.IsDead())
                {
                    kills.Add(new KeyValuePair<FDCreature, FDCreature>(creature, target));
                }

                grantDropItems(kills, getDropTalker(creature, target, result.BackExperience > 0));
            });


            this.PushActivity((gameMain) =>
            {
                onCreatureEndTurn(creature);
            });
        }

        public void creatureMagic(FDCreature creature, FDPosition position, int magicId)
        {
            Creature c = gameMap.GetCreature(creature);
            MagicDefinition magic = DefinitionStore.Instance.GetMagicDefinition(magicId);

            FDRange magicScope = MagicAreaFinder.Scope(gameMap.Map.Field, creature.Position, position, magic);

            List<FDCreature> targetList = getMagicTargets(creature, magic, magicScope);

            MagicResult result = BattleHandler.HandleCreatureMagic(creature, targetList, position, magic, gameMap.Map.Field);
            c.SetActioned(true);

            // Play attack animation
            if (magic.hasAnimaion())
            {
                GlobalVariables.Set("LocalTaiId", GetLocalTaiId(creature));
                GlobalVariables.Set("MagicResult", result);
                SceneManager.LoadScene("GameBattleScene", LoadSceneMode.Additive);
            }
            else
            {
                // No battle scene: the spell is heard on the map instead.
                SoundEffects.PlayFieldMagic(magicId);
            }

            // Apply the results
            this.PushActivity((gameMain) =>
            {
                c.SetActioned(true);

                // An AI cast showed the blast outline on the cursor; back to the single tile.
                gameMap.SetCursorScope(0);

                // Pay the MP for the spell. The battle scene draws its MP drain from
                // MagicResult.MpBefore, so it does not matter whether this lands before or
                // after the animation gets there.
                creature.UpdateMp(-result.MpCost);

                // What each recovery / status spell did to its targets, floated over them
                // once every result is in. Attack spells show theirs in the battle scene,
                // except those with no battle scene (碎岩术、地震术、裂地术), whose damage floats here too.
                List<ActivityBase> floatingTexts = new List<ActivityBase>();

                foreach (var resultPair in result.Results)
                {
                    int targetCreatureId = resultPair.Key;
                    FDCreature target = targetList.Find(t => t.Id == targetCreatureId);
                    var soleResult = resultPair.Value;
                    if (soleResult.ResultType == SoloResultType.Damage)
                    {
                        DamageResult damageResult = (DamageResult)soleResult;

                        // Being hit is enough to rouse a creature that was lying in wait.
                        (target as FDAICreature)?.WakeUpByAttack();

                        BattleHandler.ApplyDamage(target, damageResult);

                        // An attack spell with no battle scene (碎岩术、地震术、裂地术) shows its damage here.
                        if (!magic.hasAnimaion())
                        {
                            Color textColor;
                            string text = MagicResultText.ForDamage(damageResult, out textColor);
                            floatingTexts.Add(ActivityFactory.CreatureFloatingTextActivity(target, text, textColor));
                        }
                    }
                    else if (soleResult.ResultType == SoloResultType.Recover)
                    {
                        RecoverResult recoverResult = (RecoverResult)soleResult;
                        int hpBefore = target.Hp;
                        int mpBefore = target.Mp;
                        if (recoverResult.Type == RecoverType.Mp)
                        {
                            target.UpdateMp(recoverResult.Amount);
                        }
                        else
                        {
                            target.UpdateHp(recoverResult.Amount);
                        }

                        // The amount is clamped to the maximum, so show what was really gained.
                        int gained = recoverResult.Type == RecoverType.Mp ? target.Mp - mpBefore : target.Hp - hpBefore;
                        Color textColor;
                        string text = MagicResultText.ForRecover(recoverResult.Type, gained, out textColor);
                        floatingTexts.Add(ActivityFactory.CreatureFloatingTextActivity(target, text, textColor));
                    }
                    else if (soleResult.ResultType == SoloResultType.Effect)
                    {
                        EffectResult effectResult = (EffectResult)soleResult;
                        target.ApplyEffect(effectResult);

                        // A fresh action also has to put the icon back to its un-greyed look,
                        // which lives on the map object rather than on the creature: the turn
                        // state is reset at once (neither acted nor moved), and the icon
                        // flickers from grey to normal alongside the floating text.
                        if (MagicResultText.Contains(effectResult, EffectType.StartAction))
                        {
                            gameMap.GetCreature(target)?.ResetTurnState();
                            floatingTexts.Add(ActivityFactory.CreatureActionRestoredActivity(target));
                        }

                        Color textColor;
                        string text = MagicResultText.ForEffect(effectResult, out textColor);
                        floatingTexts.Add(ActivityFactory.CreatureFloatingTextActivity(target, text, textColor));
                    }
                };

                if (floatingTexts.Count > 0)
                {
                    gameMain.InsertActivity(new ParallelActivity(floatingTexts));
                }
            });

            // Check dying events
            this.PushActivity((gameMain) =>
            {
                gameMain.notifyTriggeredEventsFirst();
            });

            // Check if the target is dead
            this.PushActivity((gameMain) =>
            {
                List<ActivityBase> dyingActivities = new List<ActivityBase>();
                foreach (var magicResult in result.Results)
                {
                    int targetCreatureId = magicResult.Key;
                    FDCreature target = targetList.Find(t => t.Id == targetCreatureId);
                    if (target.IsDead())
                    {
                        dyingActivities.Add(ActivityFactory.CreatureDyingActivity(target));
                    }
                };

                if (dyingActivities.Count > 0)
                {
                    // Play dying animation
                    gameMain.InsertActivity(new ParallelActivity(dyingActivities));
                }
            });

            // Say about experience
            this.PushActivity((gameMain) =>
            {
                if (result.Experience > 0)
                {
                    applyExperienceAndLevelUp(creature, result.Experience);
                }
            });

            // Drop items: every target the spell killed leaves its drop to the caster.
            this.PushActivity((gameMain) =>
            {
                List<KeyValuePair<FDCreature, FDCreature>> kills = new List<KeyValuePair<FDCreature, FDCreature>>();
                foreach (FDCreature target in targetList)
                {
                    if (result.Results.ContainsKey(target.Id) && target.IsDead())
                    {
                        kills.Add(new KeyValuePair<FDCreature, FDCreature>(target, creature));
                    }
                }

                FDCreature firstTarget = targetList.Count > 0 ? targetList[0] : null;
                grantDropItems(kills, getDropTalker(creature, firstTarget, false));
            });

            this.PushActivity((gameMain) =>
            {
                onCreatureEndTurn(creature);
            });
        }

        /// <summary>
        /// 传送术 (501): the caster puts a creature of its own side (picked in
        /// SelecteMagicTargetState) onto a free tile it can stand on (picked in
        /// SelectTransferToPositionState). It always lands. The MP is paid, then a column of
        /// light rises under the creature and it vanishes, and another rises on the new tile
        /// and it appears there (ActivityFactory.CreatureTeleportActivity). The target's own
        /// turn state is left alone: one that has not acted can still move and act from its
        /// new tile.
        /// </summary>
        public void creatureTransfer(FDCreature creature, FDCreature target, FDPosition position, int magicId)
        {
            Creature c = gameMap.GetCreature(creature);
            MagicDefinition magic = DefinitionStore.Instance.GetMagicDefinition(magicId);
            FDPosition from = target.Position;
            int experience = BattleHandler.CalculateTransmitExp(creature, target, magic);

            c.SetActioned(true);
            SoundEffects.PlayFieldMagic(magicId);

            this.PushActivity((gameMain) =>
            {
                creature.UpdateMp(-magic.MpCost);
            });

            this.PushActivity(ActivityFactory.CreatureTeleportActivity(target, from, false));
            this.PushActivity((gameMain) =>
            {
                gameMap.RelocateCreature(target.Id, position);
            });
            this.PushActivity(ActivityFactory.CreatureTeleportActivity(target, position, true));

            // Arriving on a tile can be what a chapter's event waits for.
            this.PushActivity((gameMain) =>
            {
                gameMain.notifyTriggeredEventsFirst();
            });

            this.PushActivity((gameMain) =>
            {
                if (experience > 0)
                {
                    applyExperienceAndLevelUp(creature, experience);
                }
            });

            this.PushActivity((gameMain) =>
            {
                onCreatureEndTurn(creature);
            });
        }

        /// <summary>
        /// Who announces the drops, as the original's talkerFriend: the acting creature if it
        /// is a living friend, otherwise the first target if it is a living friend that earned
        /// experience (a counter-attack). Null when neither is -- the drops are still handed
        /// over, just without a word.
        /// </summary>
        private static FDCreature getDropTalker(FDCreature creature, FDCreature target, bool targetGainedExperience)
        {
            if (creature != null && creature.Faction == CreatureFaction.Friend && !creature.IsDead())
            {
                return creature;
            }
            if (target != null && target.Faction == CreatureFaction.Friend && targetGainedExperience && !target.IsDead())
            {
                return target;
            }
            return null;
        }

        /// <summary>
        /// Hands each fallen enemy's drop item to the creature that killed it, as the
        /// original's attack/magic wrap-up did: money goes into the purse, anything else into
        /// the killer's bag. Each drop gets a "从敌人身上获得X！" line (message 21), said by the
        /// talker. A friend whose bag is full is asked "身上的物品满了，要交换吗？" (Confirm-07):
        /// yes opens the bag (CreatureInfoDialog, SelectAllItem) and the item picked is
        /// swapped for the drop without another word; no, or closing the bag without picking,
        /// gets "是吗？那么就不要了。" (Information-02) and the drop is lost. Anyone else with a
        /// full bag loses the drop with a "道具满了！" (message 22).
        /// </summary>
        /// <param name="kills">(the fallen creature, the one that killed it) pairs.</param>
        private void grantDropItems(List<KeyValuePair<FDCreature, FDCreature>> kills, FDCreature talker)
        {
            // Built in playing order, then inserted at the front of the queue.
            List<ActivityBase> activities = new List<ActivityBase>();
            bool cannotCarryMore = false;

            foreach (KeyValuePair<FDCreature, FDCreature> kill in kills)
            {
                FDAICreature fallen = kill.Key as FDAICreature;
                FDCreature receiver = kill.Value;
                if (fallen == null || fallen.Faction != CreatureFaction.Enemy || fallen.DropItemId <= 0 || receiver == null)
                {
                    continue;
                }

                ItemDefinition item = DefinitionStore.Instance.GetItemDefinition(fallen.DropItemId);
                fallen.DropItemId = 0;
                if (item == null)
                {
                    continue;
                }

                if (talker != null)
                {
                    FDMessage message = FDMessage.Create(FDMessage.MessageTypes.Information, 21, strParam1: item.Name);
                    activities.Add(new TalkActivity(message, talker));
                }

                if (item is MoneyItemDefinition money)
                {
                    gameMap.Map.TotalMoney += money.Amount;
                }
                else if (!receiver.IsItemsFull())
                {
                    receiver.AddItem(item.ItemId);
                }
                else if (receiver.Faction == CreatureFaction.Friend && !receiver.IsDead())
                {
                    activities.Add(createDropExchangeActivity(receiver, item.ItemId));
                }
                else
                {
                    cannotCarryMore = true;
                }
            }

            if (cannotCarryMore && talker != null)
            {
                activities.Add(new TalkActivity(FDMessage.Create(FDMessage.MessageTypes.Information, 22), talker));
            }

            // InsertActivity puts each one at the front of the queue, so go in reverse to
            // have them play in order.
            for (int i = activities.Count - 1; i >= 0; i--)
            {
                this.InsertActivity(activities[i]);
            }
        }

        /// <summary>
        /// A drop the receiver has no room for: Confirm-07, then the bag to pick the item
        /// to give up. The same exchange as a full-bag treasure chest (MenuActionState),
        /// except that the item given up is simply left behind.
        /// </summary>
        private ActivityBase createDropExchangeActivity(FDCreature receiver, int dropItemId)
        {
            return new TalkActivity(FDMessage.Create(FDMessage.MessageTypes.Confirm, 7), receiver, (confirmExchange) =>
            {
                if (confirmExchange != 1)
                {
                    this.InsertActivity(new TalkActivity(FDMessage.Create(FDMessage.MessageTypes.Information, 2), receiver));
                    return;
                }

                // The bag stays open until a pick is made or it is closed; the wrap-up waits.
                bool closed = false;
                this.InsertActivity(new DurationActivity(gameMain =>
                {
                    gameCanvas.ShowCreatureDialog(receiver, CreatureInfoType.SelectAllItem, (selectedIndex) =>
                    {
                        closed = true;
                        if (selectedIndex < 0 || selectedIndex >= receiver.Items.Count)
                        {
                            this.InsertActivity(new TalkActivity(FDMessage.Create(FDMessage.MessageTypes.Information, 2), receiver));
                            return;
                        }

                        receiver.RemoveItemAt(selectedIndex);
                        receiver.AddItem(dropItemId);
                    });
                },
                gameMain => closed));
            });
        }

        /// <summary>
        /// Fires the events that are due now, and makes whatever they queue (conversations
        /// and the like) run next instead of at the back of the queue, ahead of the steps
        /// of the action that is still being wrapped up.
        /// </summary>
        private void notifyTriggeredEventsFirst()
        {
            int queued = activityQueue.Count;
            eventHandler.notifyTriggeredEvents();
            activityQueue.MoveTailToFront(queued);
        }

        /// <summary>
        /// Who a spell lands on: everyone standing in its blast, on the side the spell is
        /// meant for. Healing and buffs go to the caster's own side (NPCs count as the
        /// player's side), everything else to the other one -- otherwise an enemy healer
        /// would spend the battle patching up the party.
        /// </summary>
        public List<FDCreature> getMagicTargets(FDCreature creature, MagicDefinition magic, FDRange magicScope)
        {
            List<FDPosition> positions = magicScope.ToList();

            bool ownSide = magic.Type == MagicType.Recover || magic.Type == MagicType.Defensive;
            bool casterIsEnemy = creature.Faction == CreatureFaction.Enemy;

            List<FDCreature> targets = new List<FDCreature>();
            if (ownSide == casterIsEnemy)
            {
                // The enemy side.
                targets.AddRange(gameMap.Map.GetCreaturesInRange(positions, CreatureFaction.Enemy));
            }
            else
            {
                targets.AddRange(gameMap.Map.GetCreaturesInRange(positions, CreatureFaction.Friend));
                targets.AddRange(gameMap.Map.GetCreaturesInRange(positions, CreatureFaction.Npc));
            }

            // 行动术 gives a fresh action, so only someone who has already acted this turn
            // can take it.
            if (magic.IsStartAction)
            {
                targets.RemoveAll(target => !target.HasActioned);
            }

            // Neither 行动术 nor 传送术 can be cast on the caster itself.
            if (magic.IsStartAction || magic.IsTransmit)
            {
                targets.RemoveAll(target => target.Id == creature.Id);
            }

            return targets;
        }

        /// <summary>
        /// An AI creature that is not ready to commit to its turn yet: it steps aside, and
        /// the handler comes back to it once the rest of its faction has acted.
        /// </summary>
        public void creaturePendAction(FDCreature creature)
        {
            if (creature is FDAICreature aiCreature)
            {
                aiCreature.PendingAction = true;
            }

            this.PushActivity((gameMain) =>
            {
                notifyAIHandler(creature.Faction);
            });
        }

        public void creatureUseItem(FDCreature creature, int itemIndex, FDCreature target)
        {
            int itemId = creature.Items[itemIndex];
            creature.RemoveItemAt(itemIndex);

            int hpBefore = target.Hp;
            int mpBefore = target.Mp;
            CreatureFormula.TakeItemEffect(target, itemId);

            Creature c = gameMap.GetCreature(creature);
            c.SetActioned(true);

            // What a restorative did, floated over the target the same way a healing
            // spell's is: the amount really gained, clamped to the maximum.
            ConsumableItemDefinition consumable = DefinitionStore.Instance.GetItemDefinition(itemId) as ConsumableItemDefinition;
            if (consumable != null)
            {
                SoundEffects.PlayItemUse(SoundEffectTable.KindOf(consumable.UseType));
            }

            if (consumable != null && (consumable.UseType == ItemUseType.Hp || consumable.UseType == ItemUseType.Mp))
            {
                RecoverType recoverType = consumable.UseType == ItemUseType.Mp ? RecoverType.Mp : RecoverType.Hp;
                int gained = recoverType == RecoverType.Mp ? target.Mp - mpBefore : target.Hp - hpBefore;
                Color textColor;
                string text = MagicResultText.ForRecover(recoverType, gained, out textColor);
                this.PushActivity(ActivityFactory.CreatureFloatingTextActivity(target, text, textColor));
            }
            else if (consumable != null)
            {
                // A stat potion: its permanent gain, in the potion's own shimmering colour.
                Color textColor;
                string text = MagicResultText.ForPotion(consumable.UseType, consumable.Quantity, out textColor);
                if (text != null)
                {
                    this.PushActivity(ActivityFactory.CreatureFloatingTextActivity(target, text, textColor, iridescent: true));
                }
            }

            this.PushActivity((gameMain) =>
            {
                onCreatureEndTurn(creature);
            });
        }

        /// <summary>
        /// Exchange Item onto a target with room in its bag: the item moves across, as the
        /// original's giveItem. The turn goes on -- the holder is back on its item menu.
        /// RemoveItemAt keeps the holder's equip indices right if it was wearing the item.
        /// </summary>
        public void creatureGiveItem(FDCreature creature, int itemIndex, FDCreature target)
        {
            int itemId = creature.GetItemAt(itemIndex);
            if (itemId <= 0 || target.IsItemsFull())
            {
                return;
            }

            creature.RemoveItemAt(itemIndex);
            target.AddItem(itemId);
        }

        /// <summary>
        /// Exchange Item onto a target with a full bag: the two picked items swap owners, as
        /// the original's exchangeItem -- each is taken out, then each lands at the end of the
        /// other's bag. The turn goes on.
        /// </summary>
        public void creatureExchangeItem(FDCreature creature, int itemIndex, FDCreature target, int backItemIndex)
        {
            int itemId = creature.GetItemAt(itemIndex);
            int backItemId = target.GetItemAt(backItemIndex);
            if (itemId <= 0 || backItemId <= 0)
            {
                return;
            }

            creature.RemoveItemAt(itemIndex);
            target.RemoveItemAt(backItemIndex);

            target.AddItem(itemId);
            creature.AddItem(backItemId);
        }

        public void creatureRest(FDCreature creature)
        {
            // Note: Don't check treature here.
            // Make animation for rest recovery

            this.PushActivity((gameMain) =>
            {
                onCreatureEndTurn(creature);
            });
        }

        #region March

        /// <summary>The march under way, or null when the party is not marching.</summary>
        private MarchSession marchSession = null;

        /// <summary>
        /// 行军: the party marches on the enemy on its own. The march point is the middle of
        /// every enemy's coordinates; then the friends who have not acted, in id order, each
        /// take a turn the way an enemy does -- the cursor goes to the creature's feet, then to
        /// where it will end up, and the creature walks there as far as its move points reach
        /// and ends its turn. No move range is shown and nobody attacks.
        ///
        /// The player calls it off with Cancel (Esc / Backspace): see CancelMarch.
        /// </summary>
        public void StartMarch()
        {
            FDPosition target = FindMarchPoint();
            if (target == null)
            {
                // Nobody to march on.
                return;
            }

            marchSession = new MarchSession(target);
            MarchSession session = marchSession;
            this.PushActivity((gameMain) =>
            {
                gameMain.marchNext(session);
            });
        }

        /// <summary>
        /// The tile the party marches on: the average of the enemies' positions, rounded onto
        /// the map, and if that tile cannot be walked on (water, a wall) the nearest one that
        /// can. Null when there is no enemy left to march on.
        /// </summary>
        private FDPosition FindMarchPoint()
        {
            List<FDCreature> enemies = gameMap.Map.Enemies.FindAll(c => c.Position != null && (!(c is FDAICreature ai) || ai.IsNoticable()));
            if (enemies.Count == 0)
            {
                return null;
            }

            FDField field = gameMap.Map.Field;
            int x = Mathf.Clamp(Mathf.RoundToInt((float)enemies.Average(c => c.Position.X)), 1, field.Width);
            int y = Mathf.Clamp(Mathf.RoundToInt((float)enemies.Average(c => c.Position.Y)), 1, field.Height);

            for (int radius = 0; radius <= Mathf.Max(field.Width, field.Height); radius++)
            {
                for (int dx = -radius; dx <= radius; dx++)
                {
                    for (int dy = -radius; dy <= radius; dy++)
                    {
                        if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy)) != radius)
                        {
                            continue;
                        }

                        FDPosition candidate = FDPosition.At(x + dx, y + dy);
                        if (candidate.X < 1 || candidate.X > field.Width || candidate.Y < 1 || candidate.Y > field.Height)
                        {
                            continue;
                        }

                        ShapeDefinition shape = field.GetShapeAt(candidate);
                        if (shape != null && shape.Type != ShapeType.Gap)
                        {
                            return candidate;
                        }
                    }
                }
            }

            return FDPosition.At(x, y);
        }

        /// <summary>
        /// The march's next step: the lowest-id friend who can still act goes out. Queued
        /// behind whatever finishes the last friend's turn, so it starts once that has played
        /// out. When nobody is left the march is over and the player has the field back.
        /// </summary>
        private void marchNext(MarchSession session)
        {
            if (session.Cancelled || marchSession != session)
            {
                return;
            }

            FDCreature next = null;
            foreach (FDCreature friend in gameMap.Map.Friends)
            {
                if (friend.CanTakeAction() && (next == null || friend.Id < next.Id))
                {
                    next = friend;
                }
            }

            if (next == null)
            {
                EndMarch(session);
                return;
            }

            session.Current = next;
            this.PushActivity(new MarchSlideActivity(session, next.Position));
            this.PushActivity(new MarchMoveActivity(session, next));
            this.PushActivity((gameMain) =>
            {
                gameMain.marchEndStep(session, next);
            });
        }

        /// <summary>
        /// Ends the marching creature's turn where it stopped, and sends the next one out --
        /// unless the march has been called off in the meantime, in which case a creature that
        /// had already finished its walk goes back to where it started, unspent.
        /// </summary>
        private void marchEndStep(MarchSession session, FDCreature creature)
        {
            if (session.Cancelled)
            {
                if (creature.HasMoved() && !creature.HasActioned)
                {
                    FDPosition origin = creature.PrePosition;
                    creature.ResetPosition();
                    gameMap.ResetCreaturePosition(creature, origin);
                    creature.PrePosition = null;
                    gameMap.SlideCursorTo(origin, GameCanvas.DialogPosition.Bottom);
                }

                return;
            }

            session.Current = null;
            creatureRest(creature);
        }

        private void EndMarch(MarchSession session)
        {
            if (marchSession == session)
            {
                marchSession = null;
            }

            PlayerInterface.getDefault().onUpdateState(new WindingTale.Scenes.GameFieldScene.ActionStates.IdleState(this));
        }

        /// <summary>
        /// Cancel (Esc / Backspace) during the march stops it: the friend on his way back to
        /// the tile he set out from, those who marched before him where they stopped and
        /// spent, and the game back in the idle state. Read straight from the keyboard --
        /// the map ignores the player's input while the march plays, and this is the one
        /// key it listens for.
        /// </summary>
        private void HandleMarchCancelKey()
        {
            if (marchSession == null || marchSession.Cancelled || Time.frameCount <= marchSession.StartFrame + 1)
            {
                return;
            }

            if (!Input.GetKeyDown(KeyCode.Escape) && !Input.GetKeyDown(KeyCode.Backspace))
            {
                return;
            }

            if (gameCanvas != null && gameCanvas.IsDialogOpened())
            {
                return;
            }

            CancelMarch();
        }

        private void CancelMarch()
        {
            marchSession.Cancelled = true;
            marchSession = null;

            PlayerInterface.getDefault().onUpdateState(new WindingTale.Scenes.GameFieldScene.ActionStates.IdleState(this));
        }

        #endregion

        public void endTurnForAll()
        {
            List<FDCreature> friends = gameMap.Map.Friends;
            foreach (FDCreature creature in friends)
            {
                if (!creature.HasActioned)
                {
                    onCreatureEndTurn(creature);
                }
            }
        }

        #endregion


        #region Internal Functions

        public void PushActivity(ActivityBase activity)
        {
            activityQueue.Push(activity);
        }

        public void PushActivity(Action<GameMain> action)
        {
            SimpleActivity activity = new SimpleActivity(action);
            PushActivity(activity);
        }

        public void PushActivity(Action<GameMain> startAction, Func<GameMain, bool> checkEnd)
        {
            DurationActivity activity = new DurationActivity(startAction, checkEnd);
            PushActivity(activity);
        }

        public void InsertActivity(ActivityBase activity)
        {
            activityQueue.Insert(activity);
        }

        public void InsertActivity(Action<GameMain> action)
        {
            SimpleActivity activity = new SimpleActivity(action);
            InsertActivity(activity);
        }

        public void InsertActivities(List<Action<GameMain>> actions)
        {
            List<ActivityBase> activities = actions.Select(action => { return new SimpleActivity(action); }).ToList<ActivityBase>();
            activityQueue.Insert(activities);
        }

        #endregion


        #region Game Loops Functions

        /// <summary>
        /// Step one of loading a battle: builds the chapter's static half and nothing
        /// else. That is the field (shapes and obstacles), the chest placements, and the
        /// chapter's event scripts -- all of it read from the chapter definition, none of
        /// it dependent on how far a battle has got.
        ///
        /// It deliberately leaves the map empty of creatures: a chapter's creatures
        /// appear through its turn events, so a new game gets them when turn 1 fires and
        /// a continued game gets them from the record instead (see ContinueFromRecord).
        /// </summary>
        private void LoadChapter(int chapterId)
        {
            this.chapterId = chapterId;

            // Tell the battle scene which chapter it is fighting in, so it can put up that
            // chapter's backdrop. Unlike LocalTaiId or AttackResult this is not a one-shot
            // handoff: it holds for every battle of the chapter, so it is set once here
            // and overwritten by the next chapter that loads.
            GlobalVariables.Set(BattleLoader.ChapterIdVariableName, chapterId);

            gameMap.Initialize(chapterId);

            // The sky the chapter names, the way it names its music.
            ChapterDefinition chapterDefinition = DefinitionStore.Instance.LoadChapter(chapterId);
            SkySphere sky = FindFirstObjectByType<SkySphere>();
            if (sky != null)
            {
                sky.SetSky(chapterDefinition != null ? chapterDefinition.Sky : null);
            }

            List<FDEvent> chapterEvents = ChapterLoader.LoadEvents(this, chapterId);
            eventHandler = new EventHandler(chapterEvents, this);
        }

        /// <summary>
        /// Starts a chapter from its beginning, with the party the village handed over.
        /// The other way into a battle is ContinueFromRecord, which resumes a saved one
        /// instead; this one always begins at turn 1 and lets the chapter script play.
        ///
        /// The record is what the party carries between chapters -- levels, items, magic,
        /// experience and the purse. It is not laid over the map here: a chapter decides
        /// for itself who takes the field and where, so each friend is restored from the
        /// record at the moment the chapter's script spawns it (ChapterEvents.AddCreatureToMap).
        /// The purse has nowhere else to be applied, so it is applied here.
        ///
        /// A null record -- a New Game, or the field scene opened on its own -- starts
        /// everyone from their definitions, which is where chapter 1 begins from anyway.
        /// </summary>
        public void LoadGame(GameRecord record)
        {
            this.PartyRecord = record;

            LoadChapter(ResolveChapterId(record));

            if (record != null)
            {
                gameMap.Map.TotalMoney = record.TotalMoney;
            }

            onKickOff();
        }

        /// <summary>
        /// Which chapter LoadGame opens: the party's own, if it walked in with one -- the
        /// won battle already advanced it, so it names the chapter to play, not the one
        /// just finished. Otherwise the chapter handed over on GlobalVariables (the title's
        /// New Game sets 1), and failing that the first.
        ///
        /// The variable is taken whether it is used or not, so a stale one cannot outlive
        /// the load it was set for.
        /// </summary>
        private static int ResolveChapterId(GameRecord record)
        {
            int handedOverChapterId = GlobalVariables.Take<int>(GameFiledSceneParams.ChapterIdVariableName);

            if (record != null && record.ChapterId > 0)
            {
                return record.ChapterId;
            }

            return handedOverChapterId > 0 ? handedOverChapterId : 1;
        }

        private void onKickOff()
        {
            enemyAIHandler = new AIHandler(this, CreatureFaction.Enemy);
            npcAIHandler = new AIHandler(this, CreatureFaction.Npc);
            activityQueue = new ActivityQueue(this);

            openOnHero = true;
            onStartNextTurn();
        }

        private void onStartNextTurn()
        {
            // A won battle has no next turn; only its closing scene is left to play.
            if (victoryReached)
            {
                return;
            }

            // Update the turn type and turn number
            switch(this.gameMap.Map.TurnType)
            {
                case CreatureFaction.Friend:
                    this.gameMap.Map.TurnType = CreatureFaction.Npc;
                    break;
                case CreatureFaction.Npc:
                    this.gameMap.Map.TurnType = CreatureFaction.Enemy;
                    break;
                case CreatureFaction.Enemy:
                    //// The end of the turn: the original's endEnemyTurn checked its
                    //// events once more here, with endOfTurn raised, before it moved
                    //// the turn number on. TurnEndEvent is what listens.
                    ////
                    //// Only from turn 1 on, though. A chapter is loaded sitting at turn 0
                    //// of the Enemy phase (FDMap.LoadFromChapter), so the kick-off walks
                    //// straight into this branch -- and that is not the end of anything:
                    //// the map is still empty, because everyone is spawned by the turn 1
                    //// event a few lines below. Checking conditions there means every
                    //// "team eliminated" event matches an empty team at once: chapter 2
                    //// loses the battle for its villagers being wiped out before a single
                    //// villager exists, and every chapter wins it for having no enemies.
                    ////
                    //// Nor straight after a load (isResumingFromRecord): a Friend-phase save
                    //// is rewound into the Enemy phase before it, but that round ended before
                    //// the save was written. Ending it again gave poison one more bite and
                    //// every effect one round less on every load -- enough loads and a
                    //// poisoned creature sat at the 1 HP poison stops at.
                    if (this.gameMap.Map.TurnNo > 0 && !isResumingFromRecord)
                    {
                        this.gameMap.Map.IsEndOfTurn = true;
                        eventHandler.notifyTriggeredEvents();
                        this.gameMap.Map.IsEndOfTurn = false;

                        if (victoryReached)
                        {
                            return;
                        }

                        // Status rounds, as the original's updateStatusInTurn right after
                        // those events: poison bites first, then every creature's effects
                        // lose a round, and the ones at 0 wear off (a paralysed creature can
                        // act again next round).
                        List<ActivityBase> poisonTexts = new List<ActivityBase>();
                        foreach (FDCreature creature in this.gameMap.Map.Creatures)
                        {
                            int poisonLoss = ApplyPoisonDamage(creature);
                            if (poisonLoss > 0)
                            {
                                poisonTexts.Add(ActivityFactory.CreatureFloatingTextActivity(
                                    creature, "-" + poisonLoss, PoisonTextColor));
                            }

                            creature.UpdateEffectsAtRoundEnd();
                        }

                        if (poisonTexts.Count > 0)
                        {
                            PushActivity(new ParallelActivity(poisonTexts));
                        }
                    }

                    this.gameMap.Map.TurnNo++;
                    this.gameMap.Map.TurnType = CreatureFaction.Friend;
                    break;
            }
            isResumingFromRecord = false;

            //// Main entry to notify the turn events
            eventHandler.notifyTurnEvents();

            //// The first turn after a chapter start or a load opens with the cursor and
            //// camera already on hero 001 -- placed by the turn events just fired, or by
            //// the record -- instead of sliding there from the default spot. Activities
            //// those events queued have not run yet, so they start from 001 too.
            if (openOnHero)
            {
                openOnHero = false;
                FDCreature openingHero = this.gameMap.Map.GetCreatureById(1);
                if (openingHero != null && openingHero.Position != null)
                {
                    this.gameMap.SnapCursorAndCameraTo(openingHero.Position);
                }
            }

            if (victoryReached)
            {
                return;
            }

            //// Turn-start banner. Only the player turn opens a new turn number, so that
            //// is the only one worth announcing. Runs as a duration activity so the turn
            //// waits for the animation to play out.
            if (this.gameMap.Map.TurnType == CreatureFaction.Friend)
            {
                int turnNo = this.gameMap.Map.TurnNo;
                this.PushActivity(
                    game => game.ShowTurnInfo(turnNo),
                    game => game.turnInfo == null || !game.turnInfo.IsPlaying
                );

                // Once the turn banner has finished, slide the cursor to hero #001 and
                // bring the camera there in the player's own height and angle, in one move
                // (the enemy turn left it in the follow framing). Only the player turn does
                // this, right after the banner -- the AI sub-turns must not yank the cursor
                // back to 001 while conversations and enemy moves are playing out. Runs as a
                // duration activity so the turn waits for the camera to land.
                this.PushActivity(
                    game =>
                    {
                        var hero = game.gameMap.Map.GetCreatureById(1);
                        if (hero != null && hero.Position != null)
                        {
                            game.gameMap.SlideCursorAndSettleCamera(hero.Position);
                        }
                    },
                    game => !game.gameMap.IsCameraSettling
                );
            }

            if (this.gameMap.Map.TurnType == CreatureFaction.Friend)
            {
                PushActivity(gameMain => onPlayerTurn());
            }
            else if (this.gameMap.Map.TurnType == CreatureFaction.Npc)
            {
                PushActivity(gameMain => onNpcTurn());
            }
            else if (this.gameMap.Map.TurnType == CreatureFaction.Enemy)
            {
                PushActivity(gameMain => onEnemyTurn());
            }
        }

        /// <summary>
        /// Spawns the turn banner and starts its animation. It destroys itself when done.
        /// </summary>
        private void ShowTurnInfo(int turnNo)
        {
            turnInfo = null;

            if (turnInfoPrefab == null)
            {
                return;
            }

            GameObject turnInfoObject = Instantiate(turnInfoPrefab);
            turnInfo = turnInfoObject.GetComponent<TurnInfo>();
            if (turnInfo == null)
            {
                Destroy(turnInfoObject);
                return;
            }

            turnInfo.Play(turnNo);
        }

        private static readonly Color PoisonTextColor = new Color(0.72f, 0.4f, 0.95f);

        /// <summary>
        /// A poisoned creature loses a random 1/20 .. 1/10 of its max HP at the end of the
        /// round (the original took a flat 1/10). Like the original, poison never kills: it
        /// stops at 1 HP. Returns the HP actually lost.
        /// </summary>
        private static int ApplyPoisonDamage(FDCreature creature)
        {
            if (creature.Hp <= 0 || !creature.HasEffect(CreatureEffects.Poisoned))
            {
                return 0;
            }

            int min = Math.Max(1, creature.HpMax / 20);
            int max = Math.Max(min, creature.HpMax / 10);
            int loss = UnityEngine.Random.Range(min, max + 1);

            int hpAfter = Math.Max(1, creature.Hp - loss);
            int lost = creature.Hp - hpAfter;
            creature.Hp = hpAfter;
            return lost;
        }

        private void onPlayerTurn()
        {
            // Back to the player's turn: bring the Field music back (a no-op if it is
            // already the track playing, e.g. after a turn with no enemy music).
            PlayFieldMusic();

            // Reactivate all the creatures
            gameMap.Map.Creatures.ForEach(creature =>
            {
                Creature c = gameMap.GetCreature(creature);
                c.ResetTurnState();
            });

            autoSavePending = true;

            // Show the Player turn dialog
            this.PushActivity((game) =>
            {
                //// gameCanvas.ShowNewTurnDialog(gameMap.Map.TurnNo, gameMap.Map.TurnType);
            });
        }

        private void onNpcTurn()
        {
            // The NPC turn carries on with the player's Field track (user 2026-09-28); the
            // enemy turn that follows swaps in the Enemy track.

            if (gameMap.Map.Npcs.Count > 0 && npcAIHandler.Notified())
            {
                // The NPCs are under way; their last one ends the turn.
            }
            else
            {
                onStartNextTurn();
            }
        }

        private void onEnemyTurn()
        {
            // The enemy's turn swaps in the Enemy track.
            PlayEnemyMusic();

            // Reactivate all the creatures
            gameMap.Map.Creatures.ForEach(creature =>
            {
                Creature c = gameMap.GetCreature(creature);
                c.ResetTurnState();
            });

            // Show the Enemy turn dialog
            this.PushActivity((game) =>
            {
                //// gameCanvas.ShowNewTurnDialog(gameMap.Map.TurnNo, gameMap.Map.TurnType);
            });

            if (gameMap.Map.Enemies.Count > 0)
            {
                //// Start AI Handler to process the enemy turn
                if (!enemyAIHandler.Notified())
                {
                    onStartNextTurn();
                }
            }
            else
            {
                // Not going to happen, since all enemies are eliminated, so game should be ended
                onStartNextTurn();
            }
        }

        /// <summary>
        /// Grants experience and, when it takes the creature over the threshold, applies
        /// the level up and queues the level-up dialog right behind the experience one.
        /// A single gain never exceeds 100 exp, so this can raise at most one level.
        /// </summary>
        private void applyExperienceAndLevelUp(FDCreature creature, int experience)
        {
            // A creature that died in the battle earns nothing from it, and one at the
            // level cap (40, robots 99) earns no experience any more -- not even the line.
            if (creature.IsDead() || creature.IsAtMaxLevel())
            {
                return;
            }

            LevelUpInfo levelUp = BattleHandler.ApplyExperience(creature, experience);
            if (levelUp != null)
            {
                BattleHandler.ApplyLevelUp(creature, levelUp);
            }

            // InsertActivity puts an activity at the FRONT of the queue, so these go in
            // back to front: the level-up line first, then the experience line on top of
            // it. The player then sees "+N exp" followed by the level-up summary.
            if (levelUp != null)
            {
                this.InsertActivity(new TalkActivity(buildLevelUpMessages(creature, levelUp), creature));
            }

            FDMessage expMessage = FDMessage.Create(FDMessage.MessageTypes.Information, 5, experience);
            this.InsertActivity(new TalkActivity(expMessage, creature));
        }

        /// <summary>
        /// The level-up dialog: "等级上升了！" followed by one line per stat that actually
        /// improved, and the newly learnt magic if there is one. Messages 12-17 all start
        /// with '#', so they read as separate lines of the same dialog.
        /// </summary>
        private static List<FDMessage> buildLevelUpMessages(FDCreature creature, LevelUpInfo levelUp)
        {
            List<FDMessage> messages = new List<FDMessage>
            {
                FDMessage.Create(FDMessage.MessageTypes.Information, 11)
            };

            if (levelUp.ImprovedHp > 0)
            {
                messages.Add(FDMessage.Create(FDMessage.MessageTypes.Information, 12, levelUp.ImprovedHp));
            }
            if (levelUp.ImprovedMp > 0)
            {
                messages.Add(FDMessage.Create(FDMessage.MessageTypes.Information, 13, levelUp.ImprovedMp));
            }
            if (levelUp.ImprovedAp > 0)
            {
                messages.Add(FDMessage.Create(FDMessage.MessageTypes.Information, 14, levelUp.ImprovedAp));
            }
            if (levelUp.ImprovedDp > 0)
            {
                messages.Add(FDMessage.Create(FDMessage.MessageTypes.Information, 15, levelUp.ImprovedDp));
            }
            if (levelUp.ImprovedDx > 0)
            {
                messages.Add(FDMessage.Create(FDMessage.MessageTypes.Information, 16, levelUp.ImprovedDx));
            }

            if (levelUp.LearntMagicId > 0)
            {
                MagicDefinition magic = DefinitionStore.Instance.GetMagicDefinition(levelUp.LearntMagicId);
                if (magic != null)
                {
                    messages.Add(FDMessage.Create(FDMessage.MessageTypes.Information, 17, 0, 0, magic.Name));
                }
            }

            return messages;
        }

        private void onCreatureEndTurn(FDCreature creature)
        {
            // Resting in place (neither moved nor acted this turn) recovers HP.
            bool hasRestRecover = !creature.HasMoved() && !creature.HasActioned;
            int recoveredHp = hasRestRecover
                ? CreatureFormula.GetRestRecoveredHp(creature.Hp, creature.HpMax) - creature.Hp
                : 0;

            // Always settled in data, even when the creature has no icon to grey out --
            // the turn cannot end while anyone is still flagged as not having acted.
            creature.HasActioned = true;

            if (creature is FDAICreature aiCreature)
            {
                // Whatever it was waiting for, its turn is over now.
                aiCreature.PendingAction = false;
            }

            Creature c = gameMap.GetCreature(creature);
            if (recoveredHp > 0)
            {
                // The HP gain, the flash and the visual greyout all happen inside the
                // activity. Queued rather than inserted so a whole batch of resting
                // creatures (endTurnForAll) flashes in order, one after another.
                this.PushActivity(ActivityFactory.CreatureRecoverActivity(creature, recoveredHp));
            }
            else if (c != null)
            {
                // Nothing to recover (already at full HP, or the creature moved/acted):
                // no animation, grey out right away.
                c.SetActioned(true);
            }

            if (c != null)
            {
                c.creature.PrePosition = null;
            }

            eventHandler.notifyTriggeredEvents();

            // That was the win: nobody else acts, the closing scene is all that is left.
            if (victoryReached)
            {
                marchSession = null;
                return;
            }

            if (gameMap.Map.HasAllCreaturesActioned(creature.Faction))
            {
                // Everyone has acted: a march has nobody left to send.
                marchSession = null;

                this.PushActivity((game) =>
                {
                    game.onStartNextTurn();
                });
                return;
            }

            if (marchSession != null && creature.Faction == CreatureFaction.Friend)
            {
                MarchSession session = marchSession;
                this.PushActivity((game) =>
                {
                    game.marchNext(session);
                });
                return;
            }

            notifyAIHandler(this.gameMap.Map.TurnType);
        }

        /// <summary>
        /// Hands control to the AI handler of that faction, so it can pick the next creature
        /// to act. Does nothing on the player's turn.
        /// </summary>
        private void notifyAIHandler(CreatureFaction faction)
        {
            // A handler with nobody able to act (a side made up of frozen captives, say) has
            // no creature whose end of turn would move the game on, so move it on here.
            if (faction == CreatureFaction.Enemy)
            {
                if (!enemyAIHandler.Notified())
                {
                    onStartNextTurn();
                }
            }
            else if (faction == CreatureFaction.Npc)
            {
                if (!npcAIHandler.Notified())
                {
                    onStartNextTurn();
                }
            }
        }

        #endregion
    }

}