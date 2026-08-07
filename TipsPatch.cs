using Diz.LanguageExtensions;
using EFT;
using EFT.Communications;
using EFT.Interactive;
using EFT.InventoryLogic;
using EFT.UI;
using HarmonyLib;
using System;

namespace KeyTips
{
    [HarmonyPatch(typeof(InteractionContextHelper), nameof(InteractionContextHelper.GetAvailableActions), new Type[] { typeof(GamePlayerOwner), typeof(WorldInteractiveObject) })]
    public class DoorLockedNoticePatch
    {
        [HarmonyPostfix]
        public static void Postfix(GamePlayerOwner owner, WorldInteractiveObject worldInteractiveObject, ref AvailableInteractionState __result)
        {
            if (worldInteractiveObject.DoorState == EDoorState.Locked && !string.IsNullOrEmpty(worldInteractiveObject.KeyId))
            {
                if (__result != null && !string.IsNullOrEmpty(__result.Error))
                {
                    string keyName = LocalizationManager._instance.LocalizedValue(worldInteractiveObject.KeyId + " Name");

                    if (string.IsNullOrEmpty(keyName) || keyName == (worldInteractiveObject.KeyId + " Name"))
                    {
                        keyName = worldInteractiveObject.KeyId;
                    }

                    NotificationManager.DisplayMessageNotification(
                        string.Format("door_locked".i18n(), keyName),
                        ENotificationDurationType.Default,
                        ENotificationIconType.Alert,
                        null
                    );
                }
            }
        }
    }

    [HarmonyPatch(typeof(InteractionContextHelper), nameof(InteractionContextHelper.GetAvailableActions), new Type[] { typeof(GamePlayerOwner), typeof(KeycardDoor), typeof(bool) })]
    public class KeyCardDoorLockedNoticePatch
    {
        [HarmonyPostfix]
        public static void Postfix(GamePlayerOwner owner, KeycardDoor door, bool isProxy, ref AvailableInteractionState __result)
        {
            if (door.DoorState == EDoorState.Locked && !string.IsNullOrEmpty(door.KeyId))
            {
                string keyName = LocalizationManager._instance.LocalizedValue(door.KeyId + " Name");

                if (string.IsNullOrEmpty(keyName) || keyName == (door.KeyId + " Name"))
                {
                    keyName = door.KeyId;
                }

                NotificationManager.DisplayMessageNotification(
                    string.Format("keycard_door_locked".i18n(), keyName),
                    ENotificationDurationType.Default,
                    ENotificationIconType.Alert,
                    null
                );
            }
        }
    }

    [HarmonyPatch(typeof(KeycardDoor), nameof(KeycardDoor.UnlockOperation))]
    public class KeyCardDoorOpenNoticePatch
    {
        [HarmonyPostfix]
        public static void Postfix(KeyComponent key, Player player, ref Option<UnlockResult> __result)
        {
            if (__result.Failed || __result.Value == null || !__result.Value.Succeed || player==null)
            {
                return;
            }

            string keyName = LocalizationManager._instance.LocalizedValue(key.Template.KeyId + " Name");
            int maxUsage = key.Template.MaximumNumberOfUsage;
            string usageTip = maxUsage > 0 ? string.Format("key_and_keycard_usage".i18n(), maxUsage - key.NumberOfUsages, maxUsage) : "";
            if (player.IsYourPlayer)
            {
                //明天加个玩家兼容
                NotificationManager.DisplayMessageNotification(
                    string.Format("key_and_keycard_using".i18n(), keyName, usageTip),
                    ENotificationDurationType.Default,
                    ENotificationIconType.Default,
                    null
                );

                if (maxUsage > 0 && key.NumberOfUsages >= maxUsage)
                {
                    NotificationManager.DisplayMessageNotification(
                        string.Format("key_and_keycard_broken".i18n(), keyName),
                        ENotificationDurationType.Default,
                        ENotificationIconType.Alert,
                        null
                    );
                }
            }
            else
            {
                var name = player.Profile.Info.Nickname ?? "Nikita Buyanov";

                NotificationManager.DisplayMessageNotification(
                    string.Format("teammate_key_and_keycard_using".i18n(), name, keyName, usageTip),
                    ENotificationDurationType.Default,
                    ENotificationIconType.Default,
                    null
                );
            }
        }
    }

    [HarmonyPatch(typeof(WorldInteractiveObject), nameof(WorldInteractiveObject.UnlockOperation))]
    public class DoorOpenNoticePatch
    {
        [HarmonyPostfix]
        public static void Postfix(KeyComponent key, Player player, ref Option<UnlockResult> __result)
        {
            if (__result.Failed || __result.Value == null || !__result.Value.Succeed || player == null)
            {
                return;
            }

            string keyName = LocalizationManager._instance.LocalizedValue(key.Template.KeyId + " Name");
            int maxUsage = key.Template.MaximumNumberOfUsage;
            string usageTip = maxUsage > 0 ? string.Format("key_and_keycard_usage".i18n(), maxUsage - key.NumberOfUsages, maxUsage) : "";

            if (player.IsYourPlayer)
            {
                NotificationManager.DisplayMessageNotification(
                string.Format("key_and_keycard_using".i18n(), keyName, usageTip),
                ENotificationDurationType.Default,
                ENotificationIconType.Default,
                null
            );

                if (maxUsage > 0 && key.NumberOfUsages >= maxUsage)
                {
                    NotificationManager.DisplayMessageNotification(
                        string.Format("key_and_keycard_broken".i18n(), keyName),
                        ENotificationDurationType.Default,
                        ENotificationIconType.Alert,
                        null
                    );
                }
            }
            else
            {
                var name = player.Profile.Info.Nickname ?? "Nikita Buyanov";

                NotificationManager.DisplayMessageNotification(
                    string.Format("teammate_key_and_keycard_using".i18n(), name, keyName, usageTip),
                    ENotificationDurationType.Default,
                    ENotificationIconType.Default,
                    null
                );
            }
        }
    }
}