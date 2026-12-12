# Settings coverage on patch 26.24

On December 11, 2026, the sync reader was checked with League idle and during a private Summoner's Rift Practice Tool match (game build `16.24.8469498`). The match capture contained 214 game settings, 292 hotkey fields and 10 local graphics fields. The idle capture contained 211 game settings, 315 hotkey fields and 10 graphics fields. Accounts can have different saved overrides. These counts measure fields read. Cross-account writes are covered by automated tests.

The lists combine the field names from both captures. The section names match the setup file. The client API supplies current values, local configuration and the persisted profile fill gaps, and the installed game archive supplies missing defaults for supported player shortcuts. A per-setting exclusion or an account override can change what gets applied.

## Hotkeys

League's client directs players to Practice Tool for hotkey editing. In the match, changing Annie's Q quick-cast setting wrote `Quickbinds.Annie.evtCastSpell1smart`. Clearing the override wrote an empty string and restored Global. A global unbound action is represented by `[<Unbound>]`. The editor identifies champion-specific rows by champion name.

### `GameEvents`

`evntPlayerPing`, `evntPlayerPingCursor`, `evntPlayerPingCursorDanger`, `evntPlayerPingDanger`, `evtCameraLockToggle`, `evtCameraSnap`, `evtCastAvatarSpell1`, `evtCastAvatarSpell2`,
`evtCastRoleBound`, `evtCastSpell1`, `evtCastSpell2`, `evtCastSpell3`, `evtCastSpell4`, `evtChampionOnly`, `evtChampionSpecificInteractionButton1Click`, `evtChampionSpecificInteractionButton2Click`,
`evtChampionSpecificInteractionButton3Click`, `evtChampionSpecificInteractionButton4Click`, `evtChampionSpecificInteractionButton5Click`, `evtChampionSpecificInteractionButton6Click`, `evtChampMasteryDisplay`, `evtChatHistory`, `evtDecreaseReplaySpeed`, `evtDefaultReplaySpeed`,
`evtDisableDirectedCamera`, `evtDragScrollLock`, `evtDrawHud`, `evtEmoteDance`, `evtEmoteJoke`, `evtEmoteLaugh`, `evtEmoteTaunt`, `evtEmoteToggle`,
`evtEnableDirectedCamera`, `evtEnableFPSCamera`, `evtIncreaseReplaySpeed`, `evtJumpBack`, `evtJumpForward`, `evtLevelSpell1`, `evtLevelSpell2`, `evtLevelSpell3`,
`evtLevelSpell4`, `evtNormalCastAvatarSpell1`, `evtNormalCastAvatarSpell2`, `evtNormalCastItem1`, `evtNormalCastItem2`, `evtNormalCastItem3`, `evtNormalCastItem4`, `evtNormalCastItem5`,
`evtNormalCastItem6`, `evtNormalCastRoleBound`, `evtNormalCastSpell1`, `evtNormalCastSpell2`, `evtNormalCastSpell3`, `evtNormalCastSpell4`, `evtNormalCastVisionItem`, `evtOnUIMouse4Pan`,
`evtOpenChat`, `evtOpenChatAll`, `evtOpenShop`, `evtPetMoveClick`, `evtPlayerAttackMove`, `evtPlayerAttackMoveClick`, `evtPlayerAttackOnlyClick`, `evtPlayerCursorPingAreaIsWarded`,
`evtPlayerHoldPosition`, `evtPlayerMoveClick`, `evtPlayerPingAllIn`, `evtPlayerPingAreaIsWarded`, `evtPlayerPingBait`, `evtPlayerPingComeHere`, `evtPlayerPingHold`, `evtPlayerPingMIA`,
`evtPlayerPingOMW`, `evtPlayerPingPush`, `evtPlayerPingRadialDanger`, `evtPlayerPingVisionCleared`, `evtPlayerPingVisionNeeded`, `evtPlayerReleaseMoveClick`, `evtPlayerSelectClick`, `evtPlayerSelectHoldClick`,
`evtPlayerStopPosition`, `evtPracticeToolIncGameClock`, `evtPracticeToolIncGold`, `evtPracticeToolIncLevel`, `evtPracticeToolLockLevel`, `evtPracticeToolRemoveTargetDummy`, `evtPracticeToolResetCooldown`, `evtPracticeToolResetGame`,
`evtPracticeToolResetHP`, `evtPracticeToolResetPAR`, `evtPracticeToolRevive`, `evtPracticeToolSpawnAlliedTargetDummy`, `evtPracticeToolSpawnDragonAir`, `evtPracticeToolSpawnDragonEarth`, `evtPracticeToolSpawnDragonElder`, `evtPracticeToolSpawnDragonFire`,
`evtPracticeToolSpawnDragonOcean`, `evtPracticeToolSpawnEnemyTargetDummy`, `evtPracticeToolSpawnJungle`, `evtPracticeToolSpawnJunglePlants`, `evtPracticeToolTeleport`, `evtPracticeToolToggleMinions`, `evtPracticeToolToggleTurrets`, `evtPracticeToolTurretInv`,
`evtPushToTalk`, `evtPushToTalkTeam`, `evtRadialEmoteInstantOpen`, `evtRadialEmoteOpen`, `evtRadialEmotePlaySlot0`, `evtRadialEmotePlaySlot1`, `evtRadialEmotePlaySlot2`, `evtRadialEmotePlaySlot3`,
`evtRadialEmotePlaySlot4`, `evtRadialEmotePlaySlot5`, `evtRadialEmotePlaySlot6`, `evtRadialEmotePlaySlot7`, `evtRadialEmotePlaySlot8`, `evtReciprocityMyBadTrigger`, `evtReciprocityTrigger`, `evtScrollDown`,
`evtScrollLeft`, `evtScrollRight`, `evtScrollUp`, `evtSelectAlly1`, `evtSelectAlly2`, `evtSelectAlly3`, `evtSelectAlly4`, `evtSelectSelf`,
`evtSelfCastAvatarSpell1`, `evtSelfCastAvatarSpell2`, `evtSelfCastItem1`, `evtSelfCastItem2`, `evtSelfCastItem3`, `evtSelfCastItem4`, `evtSelfCastItem5`, `evtSelfCastItem6`,
`evtSelfCastRoleBound`, `evtSelfCastSpell1`, `evtSelfCastSpell2`, `evtSelfCastSpell3`, `evtSelfCastSpell4`, `evtSelfCastVisionItem`, `evtShowCharacterMenu`, `evtShowHealthBars`,
`evtShowHideTeamfightUI`, `evtShowScoreBoard`, `evtShowSummonerNames`, `evtShowVoicePanel`, `evtSmartCastAvatarSpell1`, `evtSmartCastAvatarSpell2`, `evtSmartCastItem1`, `evtSmartCastItem2`,
`evtSmartCastItem3`, `evtSmartCastItem4`, `evtSmartCastItem5`, `evtSmartCastItem6`, `evtSmartCastRoleBound`, `evtSmartCastSpell1`, `evtSmartCastSpell2`, `evtSmartCastSpell3`,
`evtSmartCastSpell4`, `evtSmartCastVisionItem`, `evtSmartCastWithIndicatorAvatarSpell1`, `evtSmartCastWithIndicatorAvatarSpell2`, `evtSmartCastWithIndicatorItem1`, `evtSmartCastWithIndicatorItem2`, `evtSmartCastWithIndicatorItem3`, `evtSmartCastWithIndicatorItem4`,
`evtSmartCastWithIndicatorItem5`, `evtSmartCastWithIndicatorItem6`, `evtSmartCastWithIndicatorRoleBound`, `evtSmartCastWithIndicatorSpell1`, `evtSmartCastWithIndicatorSpell2`, `evtSmartCastWithIndicatorSpell3`, `evtSmartCastWithIndicatorSpell4`, `evtSmartCastWithIndicatorVisionItem`,
`evtSmartPlusSelfCastAvatarSpell1`, `evtSmartPlusSelfCastAvatarSpell2`, `evtSmartPlusSelfCastItem1`, `evtSmartPlusSelfCastItem2`, `evtSmartPlusSelfCastItem3`, `evtSmartPlusSelfCastItem4`, `evtSmartPlusSelfCastItem5`, `evtSmartPlusSelfCastItem6`,
`evtSmartPlusSelfCastRoleBound`, `evtSmartPlusSelfCastSpell1`, `evtSmartPlusSelfCastSpell2`, `evtSmartPlusSelfCastSpell3`, `evtSmartPlusSelfCastSpell4`, `evtSmartPlusSelfCastVisionItem`, `evtSmartPlusSelfCastWithIndicatorAvatarSpell1`, `evtSmartPlusSelfCastWithIndicatorAvatarSpell2`,
`evtSmartPlusSelfCastWithIndicatorItem1`, `evtSmartPlusSelfCastWithIndicatorItem2`, `evtSmartPlusSelfCastWithIndicatorItem3`, `evtSmartPlusSelfCastWithIndicatorItem4`, `evtSmartPlusSelfCastWithIndicatorItem5`, `evtSmartPlusSelfCastWithIndicatorItem6`, `evtSmartPlusSelfCastWithIndicatorRoleBound`, `evtSmartPlusSelfCastWithIndicatorSpell1`,
`evtSmartPlusSelfCastWithIndicatorSpell2`, `evtSmartPlusSelfCastWithIndicatorSpell3`, `evtSmartPlusSelfCastWithIndicatorSpell4`, `evtSmartPlusSelfCastWithIndicatorVisionItem`, `evtSysMenu`, `evtTFTCycleCombatRecapMode`, `evtTFTMoveCameraClockwise`, `evtTFTMoveCameraCounterClockwise`,
`evtTFTMoveCameraToCarousel`, `evtTFTMoveCameraToScoreboard1`, `evtTFTMoveCameraToScoreboard2`, `evtTFTMoveCameraToScoreboard3`, `evtTFTMoveCameraToScoreboard4`, `evtTFTMoveCameraToScoreboard5`, `evtTFTMoveCameraToScoreboard6`, `evtTFTMoveCameraToScoreboard7`,
`evtTFTMoveCameraToScoreboard8`, `evtTFTMoveCameraToScoreboardNext`, `evtTFTMoveCameraToScoreboardPrev`, `evtTFTMoveCameraToSelf`, `evtTFTPlaceUnit`, `evtTFTPurchaseXP`, `evtTFTRerollShop`, `evtTFTSellUnit`,
`evtTFTToggleCombatRecap`, `evtTFTToggleCombatRecapOpponent`, `evtToggleFogOfWar`, `evtToggleMinionHealthBars`, `evtToggleReplayNeutralTimers`, `evtToggleReplayPause`, `evtToggleReplayTimeControls`, `evtToggleReplayUI`,
`evtToggleReplayVisibilityPanel`, `evtToggleScoreboardGoldDisplay`, `evtUseItem1`, `evtUseItem2`, `evtUseItem3`, `evtUseItem4`, `evtUseItem5`, `evtUseItem6`,
`evtUseItem7`, `evtUseVisionItem`.

### `HUDEvents`

`evntHudMoveableSelect`, `evtHoldShowScoreBoard`, `evtOnUIMouse1`, `evtToggleDeathRecapShowcase`, `evtToggleFPSAndLatency`, `evtToggleMouseClip`, `evtTogglePlayerStats`.

### `PracticeToolEvents`

`evtPracticeToolDec100Health`, `evtPracticeToolDec10Resistance`, `evtPracticeToolInc100Health`, `evtPracticeToolInc10Resistance`, `evtPracticeToolIncGameClock`, `evtPracticeToolIncGameClock600Seconds`, `evtPracticeToolIncGold`, `evtPracticeToolIncLevel`,
`evtPracticeToolLockLevel`, `evtPracticeToolRemoveTargetDummy`, `evtPracticeToolResetCooldown`, `evtPracticeToolResetGame`, `evtPracticeToolResetHP`, `evtPracticeToolResetPAR`, `evtPracticeToolRevive`, `evtPracticeToolSetGameClockSpeed0_25x`,
`evtPracticeToolSetGameClockSpeed0_5x`, `evtPracticeToolSetGameClockSpeed1_0x`, `evtPracticeToolSetGameClockSpeed2_0x`, `evtPracticeToolSpawnAlliedTargetDummy`, `evtPracticeToolSpawnDragonAir`, `evtPracticeToolSpawnDragonChemtech`, `evtPracticeToolSpawnDragonEarth`, `evtPracticeToolSpawnDragonElder`,
`evtPracticeToolSpawnDragonFire`, `evtPracticeToolSpawnDragonHextech`, `evtPracticeToolSpawnDragonOcean`, `evtPracticeToolSpawnEnemyTargetDummy`, `evtPracticeToolSpawnJungle`, `evtPracticeToolSpawnJunglePlants`, `evtPracticeToolStackTear`, `evtPracticeToolSuicide`,
`evtPracticeToolTeleport`, `evtPracticeToolToggleMinions`, `evtPracticeToolToggleTurrets`, `evtPracticeToolTurretInv`, `evtPracticeToolWinTheGame`.

### `Quickbinds`

`evtCastAvatarSpell1smart`, `evtCastAvatarSpell2smart`, `evtCastRoleBoundsmart`, `evtCastSpell1smart`, `evtCastSpell2smart`, `evtCastSpell3smart`, `evtCastSpell4smart`, `evtUseItem1smart`,
`evtUseItem2smart`, `evtUseItem3smart`, `evtUseItem4smart`, `evtUseItem5smart`, `evtUseItem6smart`, `evtUseVisionItemsmart`.

### `Quickbinds.Annie`

`evtCastSpell1smart`.

### `ShopEvents`

`evtShopEnterKey`, `evtShopFocusSearch`, `evtShopNextItem`, `evtShopPrevItem`, `evtShopSelectInventory1`, `evtShopSelectInventory2`, `evtShopSelectInventory3`, `evtShopSelectInventory4`,
`evtShopSelectInventory5`, `evtShopSelectInventory6`, `evtShopSelectInventory7`, `evtShopSwitchTabs`.

### `WASD`

`CancelCurrentActions`, `ChatHistory`, `evtPushToTalkTeam`, `PlayerPingCursorDanger`.

## Interface

Includes HUD and chat layout, accessibility colors, combat text, replay overlays, shop panels and Practice Tool panel size. League stores some camera controls here, including camera lock mode, mouse and keyboard scroll speeds, and smooth scrolling.

### `Accessibility`

`ColorBrightness`, `ColorContrast`, `ColorGamma`, `ColorLevel`.

### `Chat`

`EnableChatFilter`, `NativeOffsetX`, `NativeOffsetY`, `PanelHeightRatio`, `PanelWidthRatio`, `ReplayNativeOffsetX`, `ReplayNativeOffsetY`, `ReplayPanelHeightRatio`,
`ReplayPanelWidthRatio`.

### `ColorPalette`

`ColorPalette`.

### `FloatingText`

`Damage_Enabled`, `Dodge_Enabled`, `EnemyDamage_Enabled`, `EnemyPhysicalDamage_Enabled`, `Experience_Enabled`, `Gold_Enabled`, `Heal_Enabled`, `Invulnerable_Enabled`,
`Level_Enabled`, `ManaDamage_Enabled`, `PhysicalDamage_Enabled`, `QuestReceived_Enabled`, `Score_Enabled`, `Special_Enabled`.

### `GameModes`

`ModesObjectivesPanelExpanded`.

### `HUD`

`AutoDisplayTarget`, `CameraLockMode`, `ChatChannelVisibility`, `ChatScale`, `DeathRecapScale`, `DisableHudSpellClick`, `DrawHealthBars`, `DynamicCameraLockMode`,
`EmotePopupUIDisplayMode`, `EmoteSize`, `EnableItemComponentPurchasing`, `EnableLineMissileVis`, `EternalsMilestoneDisplayMode`, `FlashScreenWhenDamaged`, `FlashScreenWhenStunned`, `FlipMiniMap`,
`GlobalScale`, `GlobalScaleReplay`, `HideEnemySummonerEmotes`, `HidePlayerNames`, `HideReciprocityFist`, `KeyboardScrollSpeed`, `MapScrollSpeed`, `MiddleClickDragScrollEnabled`,
`MiddleMouseScrollSpeed`, `MinimapEnableAllTimers`, `MinimapMoveSelf`, `MinimapOpacity`, `MinimapScale`, `MinimapScaleSpectator`, `MirroredScoreboard`, `Movement Mode`,
`NameTagDisplay`, `NumericCooldownFormat`, `ObjectiveVoteScale`, `ObjectTooltips`, `PracticeToolScale`, `ReplayMiddleMouseScrollSpeed`, `ReplayScrollSmoothingEnabled`, `ScrollSmoothingEnabled`,
`ShopScale`, `ShowAllChannelChat`, `ShowAllChannelChatSpectator`, `ShowAlliedChat`, `ShowAttackRadius`, `ShowAutoAttackRangeIndicatorLine`, `ShowChampionIndicator`, `ShowFPSAndLatency`,
`ShowHealthBarShake`, `ShowLastHitAssist`, `ShowLoadingScreenBackground`, `ShowNeutralCamps`, `ShowOffScreenPointsOfInterest`, `ShowPlayerPerks`, `ShowPlayerStats`, `ShowSpellCosts`,
`ShowSpellRecommendation`, `ShowSpellRecommendations`, `ShowStatsPanel_StatStones`, `ShowSummonerNames`, `ShowSummonerNamesInScoreboard`, `ShowTeamFramesOnLeft`, `ShowTimestamps`, `SmartCastOnKeyRelease`,
`SmartCastWithIndicator_CastWhenNewSpellSelected`.

### `Highlights`

`AudioQuality`, `ScaleVideo`, `VideoFrameRate`, `VideoQuality`.

### `ItemShop`

`BootsPanelPinned`, `ConsumablesPanelPinned`, `InventoryPanelPinned`, `InvertDisplayOrder`, `NativeOffsetX`, `NativeOffsetY`.

### `LossOfControl`

`LossOfControlEnabled`, `ShowSlows`.

### `MapSkinOptions`

`MapSkinOptionDisableArcade`, `MapSkinOptionDisableLunarRevel`, `MapSkinOptionDisableMSI`, `MapSkinOptionDisableOdyssey`, `MapSkinOptionDisablePoolParty`, `MapSkinOptionDisablePopstar`, `MapSkinOptionDisableProject`, `MapSkinOptionDisableSnowdown`,
`MapSkinOptionDisableStarGuardian`, `MapSkinOptionDisableURF`, `MapSkinOptionDisableWorlds`.

### `Performance`

`EnableHUDAnimations`.

### `Replay`

`EnableDirectedCamera`, `MinimapBackgroundOpacity`, `MinimapFrameEnabled`, `MinimapMapOpacity`, `MinimapOptionsButtonEnabled`, `ShowReplayScoreboard`, `ShowReplayTimeControls`.

### `Swarm`

`CursorAimEnabled`.

### `TFT`

`AlwaysShowExtendedTooltipTFT`, `kTFTEnableUnlockMilestoneNotification`, `TFT16FTETooltipShows`, `TFTDisableArenaMusicSourceInfo`, `TFTEnablePushNotifications`, `TFTUnlockTrackerTab`.

### `TFTChat`

`NativeOffsetX`, `NativeOffsetY`.

### `TFTHUD`

`EnableChat`.

## Game

Includes camera behavior, mouse speed, cursor, targeting, movement prediction, spell range, and options stored in League's General section.

### `General`

`AlwaysShowExtendedTooltip`, `AutoAcquireTarget`, `BindSysKeys`, `CameraMode`, `CameraModeWASD`, `CameraOffsetScale`, `CameraZoomOnMouseScroll`, `ClampCastTargetLocationWithinMaxRange`,
`CursorOverride`, `CursorScale`, `DashHandlingType`, `DynamicCameraSpeed`, `EnableAllCosmeticArenaAudioTFT`, `EnableAudio`, `EnableChampionSpellPreview`, `EnableCosmeticArenaAudioTFT`,
`EnableCustomAnnouncer`, `EnableGlobalSpellCastNotifications`, `EnableLeftMouseButtonAttackMove`, `EnableLightFx`, `EnableReplayApi`, `EnableScoutAheadPopOut`, `EnableScreenShake`, `EnableTargetedAttackMove`,
`FlashHandlingType`, `GameMouseSpeed`, `HideExternalBrowserPrompt`, `HideEyeCandy`, `LearnSpellOnCast`, `MinimizeCameraMotion`, `OffsetEdgepanSpeed`, `OSXMouseAcceleration`,
`PointAndClickUsesNewKeybinds`, `PredictMovement`, `RecommendJunglePaths`, `RelativeTeamColors`, `ShowCursorLocator`, `ShowGodray`, `ShowTurretRangeIndicators`, `SnapCameraOnRespawn`,
`TargetChampionsOnlyAsToggle`, `ThemeMusic`, `WASDMovementRotation`.

## Sound

Includes channel levels and mutes, voice input, activation and in-game voice indicators. The separate Client settings group covers the launcher's own mixer and party/team voice preferences.

### `Voice`

`ActivationSensitivity`, `AutoJoinParty`, `AutoJoinTeam`, `InputMode`, `InputVolume`, `MuteOnConnect`, `ShowVoiceChatHalos`, `ShowVoicePanelWithScoreboard`,
`VoiceFontAudience`, `VoiceFontSelection`.

### `Volume`

`AmbienceMute`, `AmbienceVolume`, `AnnouncerMute`, `AnnouncerVolume`, `AroundGameMasterMute`, `AroundGameMasterVolume`, `AroundGameMusicMute`, `AroundGameMusicVolume`,
`AroundGameSfxMute`, `AroundGameSfxVolume`, `AroundGameVoiceMute`, `AroundGameVoiceVolume`, `MasterMute`, `MasterVolume`, `MusicMute`, `MusicVolume`,
`NotificationsMute`, `NotificationsVolume`, `PingsMute`, `PingsVolume`, `PlayerVoiceMute`, `PlayerVoiceVolume`, `SfxMute`, `SfxVolume`,
`VoiceMute`, `VoiceVolume`.

## Graphics

These display settings come from game.cfg on this PC. Window mode and V-Sync have a single owner even when the game API also returns them.

### `General`

`Height`, `WaitForVerticalSync`, `Width`, `WindowMode`.

### `Performance`

`CharacterQuality`, `EffectsQuality`, `EnableFXAA`, `EnvironmentQuality`, `FrameCapType`, `ShadowQuality`.

## Client settings

Each row is a preference category and its top-level data fields. Some fields contain structured values, such as loadout slots or role choices. Available fields can vary by client build, saved selections and region. Local audio also carries voiceEnabled and voiceVolume when explicitly stored.

### `champ-select`

`skins`, `spells`.

### `custom-spell-selections`

`custom-spell-selections`.

### `local:lol-audio`

`ambienceMusicEnabled`, `ambientSfxEnabled`, `banChampVoEnabled`, `championSelectionMusicEnabled`, `clientAmbienceMusicEnabled`, `loginMusicEnabled`, `masterSoundEnabled`, `masterVolume`,
`musicEnabled`, `musicVolume`, `pickChampVoEnabled`, `sfxEnabled`, `sfxVolume`.

### `local:lol-premade-voice`

`inputVolume`, `noiseSuppressionEnabled`, `vadAuto`, `vadSensitivity`.

### `local:lol-user-experience`

`abilityPreviewsDisabled`, `closeLeagueClientDuringGame`, `motionEffectsDisabled`, `potatoModeEnabled`.

### `local:video`

`ZoomScale`.

### `lol-champ-select`

`favorites`.

### `lol-chat`

`chatFilterDisabled`, `friendRequestToastsDisabled`, `linkClickWarningEnabled`, `moreUnreadsEnabled`.

### `lol-collection-champions`

`groupingDropdownKey`, `sortingDropdownKey`, `unownedFilter`.

### `lol-collection-chromas`

`groupingDropdownKey`, `sortingDropdownKey`, `unavailableFilter`, `unownedFilter`.

### `lol-collection-finishers`

`groupingDropdownKey`, `sortingDropdownKey`, `unavailableFilter`, `unownedFilter`.

### `lol-collection-summoner-icons`

`groupingDropdownKey`, `sortingDropdownKey`, `unavailableFilter`, `unownedFilter`.

### `lol-collection-wards`

`groupingDropdownKey`, `sortingDropdownKey`, `unavailableFilter`, `unownedFilter`.

### `lol-general`

`displayLegacyPatchNumbers`, `uploadCrashReports`.

### `lol-home`

`useTFTOverride`.

### `lol-notifications`

`blockNonFriendGameInvites`, `disableCollectionsNotifications`, `disableEsportsNotifications`.

### `lol-perks`

`playerFlashOnFPreference`, `shouldIncludeSummonerSpells`.

### `lol-premade-voice`

`autoJoin`, `autoJoinTeamVoice`, `inputMode`, `muteOnConnect`, `pushToTalkKey`, `pushToTalkTeamKey`, `teamVoiceEnabled`, `voiceFontEnabledForParty`,
`voiceFontEnabledForTeam`.

### `lol-publishing-content`

`publishingLocale`.

### `lol-quick-play`

`slots`, `slotsByQueueId`.

### `lol-skins-viewer`

`groupingDropdownKey`, `sortingDropdownKey`, `unownedFilter`.

### `lol-tft`

`iconOverride`, `TFTRandomFavoritesToggle`.

### `parties-settings`

`Parties`.

### `partiesPositionPreferences`

`fifthPreference`, `firstPreference`, `fourthPreference`, `secondPreference`, `thirdPreference`.

### `social:roster`

`bounceDockIconEnabled`, `chatGBG`, `chatGroupDiscord`, `chatGroupMobile`, `chatGroupOffline`, `messageNotificationsEnabled`, `showWhenTypingEnabled`, `sortBy`.

## Rune pages

Editable page names, primary and secondary style IDs, selected perk IDs (including stat shards), and page ordering within the target account's available capacity. Normal sync respects configured tool-page prefixes and reserved slots. Restoring a backup also restores the active-page flag.

## Item sets

League's account item-set list, including titles, blocks, item IDs and counts, champion and map associations, ordering and preferred item slots where present. The destination account ID is supplied when applying its list.

## Other controls in League

The block list, account identity, linked accounts, conversations, and profile privacy stay with each account. Microphone device handles and replay/highlight folder paths stay with the installation. Practice Tool actions such as adding gold or spawning a dummy last for a match. Their keyboard shortcuts and the panel scale are saved settings.
