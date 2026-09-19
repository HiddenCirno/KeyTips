using Diz.LanguageExtensions;
using EFT;
using EFT.Communications;
using EFT.Interactive;
using EFT.InventoryLogic;
using EFT.UI;
using HarmonyLib;
using Il2CppInterop.Runtime;
using System;

namespace KeyTips
{
    /// <summary>
    /// 提示逻辑的公共出口。
    ///
    /// ⚠ IL2CPP 移植要点汇总（下面每处签名都以 MetaDump 读 interop 元数据为准，
    ///   并有 net6.0 编译通过作旁证；但**未经实机验证** —— 本机没有跑游戏）：
    ///
    /// 1. NotificationManager.DisplayMessageNotification 在 5.0 是 **5 参**，
    ///    比 4.1 多一个尾参 rawText。
    ///
    /// 2. 第 4 参是 Il2CppSystem.Nullable&lt;Color&gt;，**绝对不能传 null**：
    ///    它能通过编译，但运行时会在原生封送（Il2CppObjectBaseToPtrNotNull）
    ///    处空指针崩溃，且 catch 不住。必须传实际实例 ——
    ///    new Il2CppSystem.Nullable&lt;Color&gt;() 即 HasValue=false，
    ///    语义完全等价于 4.1 的 Color? textColor = null。
    ///    （同一处理见 Oracle5/Utils/OracleNotify.cs）
    ///
    /// 3. LocalizationManager 在 5.0 用公开静态属性 Instance（4.1 是 _instance），
    ///    且 1 参重载 LocalizedValue(string) 仍存在。
    ///
    /// 4. 旧版读 KeyComponent.Template.KeyId 时 Template 是具体类型 KeyTemplate；
    ///    5.0 变成了接口 IKeyComponentTemplate，且 KeyTemplate 上这两个成员是
    ///    **显式实现**（interop 里表现为 get:Private）。走接口访问可以正确落到
    ///    原生 getter（MetaDump --il 确认显式实现体是真实的 il2cpp_runtime_invoke 代理，
    ///    不是 throw null）。
    /// </summary>
    internal static class KeyTipNotifier
    {
        // ══════════════ 去重 ══════════════
        //
        // 5.0 的 InteractionContextHelper.GetAvailableActions 同时存在
        // (GamePlayerOwner, WorldInteractiveObject) 与 (GamePlayerOwner, Door) 两个重载，
        // 而 DoorState/KeyId 都声明在 WorldInteractiveObject 上、两者都能命中。
        // 同一个交互具体走哪个重载由游戏侧静态分派决定，编译期无法判定，
        // 所以两个都挂上（宁可覆盖全）+ 这里按"实例指针 + 文案"在 1 秒内去重，
        // 避免同一扇门在同一帧被弹两次。
        private static readonly object _dedupLock = new object();
        private static long _lastPointer;
        private static string? _lastMessage;
        private static int _lastTick;

        private const int DedupWindowMs = 1000;

        private static bool ShouldSkip(WorldInteractiveObject wio, string message)
        {
            long ptr;
            try { ptr = wio.Pointer.ToInt64(); }
            catch { return false; }   // 拿不到原生指针就不去重，宁可重复也不能漏

            int now = Environment.TickCount;
            lock (_dedupLock)
            {
                if (_lastPointer == ptr && _lastMessage == message &&
                    unchecked(now - _lastTick) < DedupWindowMs)
                {
                    return true;
                }
                _lastPointer = ptr;
                _lastMessage = message;
                _lastTick = now;
                return false;
            }
        }

        /// <summary>
        /// 把钥匙的本地化 ID（形如 "5b0e5b0e... Name"）翻成可读名字。
        /// 查不到时退回 KeyId 原文 —— 4.1 的门提示就是这么兜的，
        /// 这里统一到一处，避免"Used 5b0e5b0e... Name"这种半截文本。
        /// </summary>
        private static string ResolveKeyName(string keyId)
        {
            if (string.IsNullOrEmpty(keyId)) return keyId;

            string localeId = keyId + " Name";
            try
            {
                var manager = LocalizationManager.Instance;
                if (manager != null)
                {
                    string value = manager.LocalizedValue(localeId);
                    if (!string.IsNullOrEmpty(value) && value != localeId) return value;
                }
            }
            catch (Exception ex)
            {
                PluginsCore.LogError($"[KeyTips] 本地化查名失败 ({localeId}): {ex.Message}");
            }

            return keyId;
        }

        /// <summary>弹出通知（含 4.1 → 5.0 的参数适配，见类注释 §1 §2）</summary>
        private static void Show(string message, ENotificationIconType iconType)
        {
            try
            {
                NotificationManager.DisplayMessageNotification(
                    message,
                    ENotificationDurationType.Default,
                    iconType,
                    // HasValue = false，等价于 4.1 的 Color? textColor = null
                    new Il2CppSystem.Nullable<UnityEngine.Color>(),
                    // rawText：文案已由本插件 .i18n() + string.Format 处理完毕。
                    // 取 true 的依据：4.1 的 4 参重载 body 是
                    //   DisplayNotification(new CustomNotification(message, duration, iconType, textColor))
                    // —— 原文直通、不做任何本地化。rawText = true 才是它的等价语义。
                    true);
            }
            catch (Exception ex)
            {
                PluginsCore.LogError($"[KeyTips] 弹出通知失败: {ex}");
            }
        }

        /// <summary>
        /// "门被锁了，需要某把钥匙"提示。
        /// KeyId 为空（例如 LootableContainer 这类非门对象）时不提示。
        /// </summary>
        public static void NotifyDoorLocked(WorldInteractiveObject wio, string localeKey)
        {
            try
            {
                if (wio == null) return;

                // ⚠ DoorState 在 5.0 的 WorldInteractiveObject 上**仍然存在**
                //   （MetaDump --member 确认：PROP get:Public set:Public EDoorState DoorState，
                //    且 --il 显示 get_DoorState 是带 il2cpp_object_get_virtual_method 的
                //    真实代理，不是抽象桩），所以不需要 TryCast<Door>() 再读。
                //   走虚调用还能自动分派到 Door/KeycardDoor 的覆写。
                if (wio.DoorState != EDoorState.Locked) return;

                string keyId = wio.KeyId;
                if (string.IsNullOrEmpty(keyId)) return;

                string message = string.Format(localeKey.i18n(), ResolveKeyName(keyId));
                if (ShouldSkip(wio, message)) return;

                Show(message, ENotificationIconType.Alert);
            }
            catch (Exception ex)
            {
                PluginsCore.LogError($"[KeyTips] 门锁提示失败: {ex}");
            }
        }

        /// <summary>
        /// "用了某把钥匙/钥匙卡，还剩几次"提示。
        /// </summary>
        public static void NotifyKeyUsed(KeyComponent key, Player player)
        {
            try
            {
                if (key == null || player == null) return;

                // 5.0：Template 是接口 IKeyComponentTemplate（4.1 是具体类型 KeyTemplate）
                var template = key.Template;
                if (template == null) return;

                string keyName = ResolveKeyName(template.KeyId);
                int maxUsage = template.MaximumNumberOfUsage;
                int remain = maxUsage - key.NumberOfUsages;
                string usageTip = maxUsage > 0
                    ? string.Format("key_and_keycard_usage".i18n(), remain, maxUsage)
                    : string.Empty;

                if (player.IsYourPlayer)
                {
                    Show(string.Format("key_and_keycard_using".i18n(), keyName, usageTip),
                         ENotificationIconType.Default);

                    if (maxUsage > 0 && key.NumberOfUsages >= maxUsage)
                    {
                        Show(string.Format("key_and_keycard_broken".i18n(), keyName),
                             ENotificationIconType.Alert);
                    }
                }
                else
                {
                    // 队友用钥匙也提示（4.1 留下的分支；名字取不到时用占位昵称）
                    string name = player.Profile?.Info?.Nickname ?? "Nikita Buyanov";

                    Show(string.Format("teammate_key_and_keycard_using".i18n(), name, keyName, usageTip),
                         ENotificationIconType.Default);
                }
            }
            catch (Exception ex)
            {
                PluginsCore.LogError($"[KeyTips] 钥匙使用提示失败: {ex}");
            }
        }
    }

    /// <summary>
    /// 上锁的门 —— 提示"Locked (Needs XXX)"。
    ///
    /// 5.0 复核结论：InteractionContextHelper.GetAvailableActions 的重载集合与 4.1 不同，
    /// 但 **(GamePlayerOwner, WorldInteractiveObject)** 与 **(GamePlayerOwner, KeycardDoor, bool)**
    /// 两个 4.1 就存在的重载在 5.0 依然存在（MetaDump 列出全部 40 个重载确认），
    /// 另外新增了 (GamePlayerOwner, Door) 与 (GamePlayerOwner, IInteractive)。
    /// 因此本类保持原签名不变，只是补丁注册方式改成了显式列表。
    ///
    /// ⚠ 参数名 owner / worldInteractiveObject 必须与 interop 里的参数名一致 ——
    ///   Harmony 的注入是按**参数名**匹配的，改名会静默取不到值。
    /// </summary>
    [HarmonyPatch(typeof(InteractionContextHelper), nameof(InteractionContextHelper.GetAvailableActions),
        new Type[] { typeof(GamePlayerOwner), typeof(WorldInteractiveObject) })]
    public static class DoorLockedNoticePatch
    {
        [HarmonyPostfix]
        public static void Postfix(GamePlayerOwner owner, WorldInteractiveObject worldInteractiveObject, ref AvailableInteractionState __result)
        {
            // 4.1 的语义就是"交互返回了错误时才提示"，保持不变
            if (__result == null || string.IsNullOrEmpty(__result.Error)) return;

            KeyTipNotifier.NotifyDoorLocked(worldInteractiveObject, "door_locked");
        }
    }

    /// <summary>
    /// 普通门（EFT.Interactive.Door）—— 5.0 **新增**的 GetAvailableActions 重载。
    ///
    /// ⚠ 这是一个覆盖性补丁，不是 4.1 的直译：
    ///   4.1 时门走的是 (GamePlayerOwner, WorldInteractiveObject) 重载，
    ///   5.0 把 Door 单独分了出来，静态分派到底走哪个由游戏侧决定、编译期看不到。
    ///   为避免"上锁的门不再提示"这种静默功能回退，这里把 Door 重载也挂上；
    ///   若游戏实际仍走 WorldInteractiveObject 重载，本补丁永不触发（无害），
    ///   若两个都触发，KeyTipNotifier 的 1 秒去重会吃掉重复的那条。
    ///
    /// KeycardDoor 是 Door 的子类但有自己的重载，这里用 TryCast 排除，
    /// 免得钥匙卡门被降级提示成普通门（is/as 在 interop 代理上不可靠，必须 TryCast）。
    /// </summary>
    [HarmonyPatch(typeof(InteractionContextHelper), nameof(InteractionContextHelper.GetAvailableActions),
        new Type[] { typeof(GamePlayerOwner), typeof(Door) })]
    public static class PlainDoorLockedNoticePatch
    {
        [HarmonyPostfix]
        public static void Postfix(GamePlayerOwner owner, Door door, ref AvailableInteractionState __result)
        {
            if (door == null) return;
            if (door.TryCast<KeycardDoor>() != null) return;

            if (__result == null || string.IsNullOrEmpty(__result.Error)) return;

            KeyTipNotifier.NotifyDoorLocked(door, "door_locked");
        }
    }

    /// <summary>
    /// 钥匙卡门 —— 提示"Access Denied (Needs XXX)"。
    /// 4.1 → 5.0 签名未变（owner, door, isProxy），保持原样。
    /// </summary>
    [HarmonyPatch(typeof(InteractionContextHelper), nameof(InteractionContextHelper.GetAvailableActions),
        new Type[] { typeof(GamePlayerOwner), typeof(KeycardDoor), typeof(bool) })]
    public static class KeyCardDoorLockedNoticePatch
    {
        [HarmonyPostfix]
        public static void Postfix(GamePlayerOwner owner, KeycardDoor door, bool isProxy, ref AvailableInteractionState __result)
        {
            // 与 4.1 一致：这里不检查 __result.Error
            if (door == null) return;
            if (door.DoorState != EDoorState.Locked) return;

            KeyTipNotifier.NotifyDoorLocked(door, "keycard_door_locked");
        }
    }

    /// <summary>
    /// 用钥匙开门 —— 提示剩余使用次数。
    ///
    /// ⚠ 签名变化（5.0）：WorldInteractiveObject.UnlockOperation 从
    ///   (KeyComponent, Player) 变成 **(KeyComponent, Player, WorldInteractiveObject wio)**，
    ///   多了第三个参数。postfix 的参数名必须跟着写成 key / player / wio，
    ///   Harmony 按名字注入，少写或改名都拿不到值（可能为 null），且不会报错。
    ///   Door / KeycardDoor 的子类分派：Door 没有覆写 UnlockOperation，
    ///   普通门会落到 WorldInteractiveObject 的实现上，所以本补丁管普通门。
    /// </summary>
    [HarmonyPatch(typeof(WorldInteractiveObject), nameof(WorldInteractiveObject.UnlockOperation))]
    public static class DoorOpenNoticePatch
    {
        [HarmonyPostfix]
        public static void Postfix(KeyComponent key, Player player, WorldInteractiveObject wio, ref Option<UnlockResult> __result)
        {
            if (__result.Failed || __result.Value == null || !__result.Value.Succeed || player == null) return;

            KeyTipNotifier.NotifyKeyUsed(key, player);
        }
    }

    /// <summary>
    /// 用钥匙卡开门 —— 提示剩余使用次数。
    ///
    /// ⚠ KeycardDoor 覆写了自己的 UnlockOperation（interop 里是独立的原生入口
    ///   KeycardDoor::UnlockOperation），不会命中基类的补丁，所以必须单独挂一个。
    ///   5.0 与基类一样多了第三个参数 wio。
    /// </summary>
    [HarmonyPatch(typeof(KeycardDoor), nameof(KeycardDoor.UnlockOperation))]
    public static class KeyCardDoorOpenNoticePatch
    {
        [HarmonyPostfix]
        public static void Postfix(KeyComponent key, Player player, WorldInteractiveObject wio, ref Option<UnlockResult> __result)
        {
            if (__result.Failed || __result.Value == null || !__result.Value.Succeed || player == null) return;

            KeyTipNotifier.NotifyKeyUsed(key, player);
        }
    }
}
