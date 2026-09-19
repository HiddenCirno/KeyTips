using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using EFT;
using HarmonyLib;
using System;
using System.IO;

namespace KeyTips
{
    /// <summary>
    /// 插件入口。
    ///
    /// ══════════════ 与 4.1 (Mono) 的架构差异 ══════════════
    ///
    ///   1. `BaseUnityPlugin` → `BasePlugin`，入口 `Awake()` → `Load()`。
    ///      **BasePlugin 不是 MonoBehaviour** —— 原版那几个空的 Start/Update/OnGUI
    ///      在 5.0 下根本不会被调用，已直接删除。
    ///
    ///   2. `harmony.PatchAll()`（无参扫全程序集）→ 显式列表 + 逐个 try/catch。
    ///      PatchAll 一旦遇到任一解析不到的目标就**整体抛出**，导致全部补丁静默失效；
    ///      本模组有 6 个目标，用 PatchAll 会是"加载成功、什么都没坏、但什么都没工作"。
    ///
    ///   3. `Console.WriteLine` → BepInEx `Log` —— 前者在 BepInEx IL2CPP 下是黑洞。
    /// </summary>
    [BepInPlugin(PluginsInfo.GUID, PluginsInfo.NAME, PluginsInfo.VERSION)]
    [BepInProcess("EscapeFromTarkov.exe")]
    public class PluginsCore : BasePlugin
    {
        /// <summary>战局内主玩家（GameStartPatch 捕获）</summary>
        public static Player? CorrectPlayer { get; set; }

        /// <summary>战局内小队 ID（GameStartPatch 捕获）</summary>
        public static string CorrectGroupId { get; set; } = string.Empty;

        /// <summary>当前 GameWorld（GameStartPatch 捕获）</summary>
        public static GameWorld? CorrectGameWorld { get; set; }

        /// <summary>插件程序集路径</summary>
        public static string dllPath => ResolveDllPath();

        /// <summary>插件自身所在目录（locales/ 的父目录）</summary>
        public static string pluginDir => ResolvePluginDir();

        /// <summary>
        /// 静态日志出口。BasePlugin.Log 是**实例**成员，而补丁方法都是静态的，
        /// 所以在这里缓存一份。
        /// </summary>
        private static ManualLogSource? LogSource;

        internal static void LogInfo(string msg)
        {
            try { LogSource?.LogInfo(msg); } catch { }
        }

        internal static void LogError(string msg)
        {
            try { LogSource?.LogError(msg); } catch { }
        }

        /// <summary>
        /// 所有游戏侧补丁的显式列表。
        /// ⚠ 新增补丁必须加到这里 —— 本模组不用无参 PatchAll()（原因见类注释）。
        /// </summary>
        private static readonly Type[] PatchTypes =
        {
            // ── 实例捕获 ──
            typeof(GameStartPatch),

            // ── 上锁的门 / 钥匙卡门：提示需要哪把钥匙 ──
            typeof(DoorLockedNoticePatch),
            // 5.0 新增了 (GamePlayerOwner, Door) 重载，普通门可能改走它，
            // 与上面那个 WorldInteractiveObject 重载并存（见类内注释）
            typeof(PlainDoorLockedNoticePatch),
            typeof(KeyCardDoorLockedNoticePatch),

            // ── 用钥匙开门/开卡：提示剩余次数 ──
            typeof(DoorOpenNoticePatch),
            typeof(KeyCardDoorOpenNoticePatch),
        };

        public override void Load()
        {
            LogSource = Log;
            Log.LogInfo($"[KeyTips] {PluginsInfo.VERSION} 正在加载...");

            // 顺序不可颠倒：LocaleManager 初始化里用了 .i18n()，语言必须先就绪
            try
            {
                LocaleManager.Initialize(Config);
            }
            catch (Exception ex)
            {
                // 语言层挂掉不该让整个插件不加载 —— 退化成"i18n 返回词条键"，功能仍在
                Log.LogError($"[KeyTips] 语言初始化失败，提示将退回词条键原文: {ex}");
            }

            InitializePatches();

            Log.LogInfo("[KeyTips] 加载完成");
        }

        /// <summary>
        /// 逐个注册补丁，每个独立 try/catch —— 单个目标失效只影响它自己。
        /// ⚠ 失败**必须**吵出来：静默失效是本项目最难查的一类问题
        ///   （补丁"注册成功"但目标在 5.0 已改签名 → 什么都不发生、一行日志都没有）。
        /// </summary>
        private void InitializePatches()
        {
            var harmony = new Harmony(PluginsInfo.GUID);
            int ok = 0, fail = 0;

            foreach (Type patchType in PatchTypes)
            {
                try
                {
                    harmony.PatchAll(patchType);
                    ok++;
                    Log.LogInfo($"[KeyTips] 补丁成功: {patchType.Name}");
                }
                catch (Exception ex)
                {
                    fail++;
                    Log.LogError($"[KeyTips] 补丁失败 {patchType.Name}: {ex.Message}");
                }
            }

            Log.LogInfo($"[KeyTips] 补丁注册完成: 成功 {ok}, 失败 {fail}");
        }

        // ══════════════ 路径解析 ══════════════
        //
        // 4.1 直接写 Assembly.GetExecutingAssembly().Location。
        // IL2CPP 下 BepInEx 6 的 BasePlugin 不提供 Info.Location（与 BepInEx 5 不同），
        // 但插件程序集本身仍由 CoreCLR 从磁盘加载，Assembly.Location 是可用的 ——
        // 仍保留回退路径，避免返回空串导致 locales/ 目录静默失效。

        private static string? _dllPath;
        private static string? _pluginDir;

        private static string ResolveDllPath()
        {
            if (_dllPath != null) return _dllPath;
            try
            {
                _dllPath = typeof(PluginsCore).Assembly.Location ?? string.Empty;
            }
            catch
            {
                _dllPath = string.Empty;
            }
            return _dllPath;
        }

        private static string ResolvePluginDir()
        {
            if (_pluginDir != null) return _pluginDir;

            // 首选：插件程序集自身的位置
            try
            {
                string location = ResolveDllPath();
                if (!string.IsNullOrEmpty(location))
                {
                    string? dir = Path.GetDirectoryName(location);
                    if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                    {
                        _pluginDir = dir!;
                        return _pluginDir;
                    }
                }
            }
            catch
            {
                // 某些加载上下文下 Location 会抛异常，落到回退分支
            }

            // 回退：BepInEx 插件根目录下的 KeyTips 子目录
            try
            {
                _pluginDir = Path.Combine(BepInEx.Paths.PluginPath, "KeyTips");
            }
            catch
            {
                _pluginDir = AppDomain.CurrentDomain.BaseDirectory;
            }
            return _pluginDir;
        }
    }

    /// <summary>
    /// 游戏启动 Patch, 用于捕获关键实例
    ///
    /// ⚠ 这里【只有一个】补丁：GameWorld.OnGameStarted 在 5.0 仍是 public virtual 方法，
    ///   Oracle5 / EternalHUD 两个已完成移植都用同一目标，属已验证可行的挂钩点。
    ///   反面教材见 Oracle5 的 GameEndPatch —— 挂 GameWorld.OnDestroy 时被 IL2CPP 的
    ///   方法体合并波及，主菜单里被调用 64 万次。**不要挂钩空实现/Unity 生命周期方法。**
    /// </summary>
    [HarmonyPatch(typeof(GameWorld), nameof(GameWorld.OnGameStarted))]
    public static class GameStartPatch
    {
        [HarmonyPostfix]
        public static void Postfix(GameWorld __instance)
        {
            try
            {
                if (__instance == null) return;

                PluginsCore.CorrectGameWorld = __instance;
                PluginsCore.CorrectPlayer = __instance.MainPlayer;
                PluginsCore.CorrectGroupId = __instance.MainPlayer?.Profile?.Info?.GroupId ?? string.Empty;

                PluginsCore.LogInfo($"[KeyTips] 进入战局: player={PluginsCore.CorrectPlayer?.Profile?.Info?.Nickname ?? "<null>"}");
            }
            catch (Exception ex)
            {
                // 补丁体内抛异常会顺着原生调用栈炸回游戏侧，必须自己兜住
                PluginsCore.LogError($"[KeyTips] 战局启动处理异常: {ex}");
            }
        }
    }
}
