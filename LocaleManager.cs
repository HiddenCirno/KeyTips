using BepInEx.Configuration;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace KeyTips
{
    /// <summary>
    /// 本地化管理器
    /// </summary>
    public static class LocaleManager
    {
        /// <summary>
        /// 当前语言。
        /// 可空：Get() 可能在 Initialize() 之前被调用（例如某个补丁在配置就绪前就触发了）。
        /// </summary>
        public static ConfigEntry<string>? CurrentLanguage;

        /// <summary>
        /// 内存中的语言列表
        /// </summary>
        private static readonly Dictionary<string, Dictionary<string, string>> _loadedTranslations = new Dictionary<string, Dictionary<string, string>>();

        /// <summary>
        /// Fallback语言
        /// </summary>
        private const string FallbackLangName = "English";

        /// <summary>
        /// JSON 反序列化选项。
        ///
        /// ⚠ PropertyNameCaseInsensitive 必须开：Newtonsoft（4.1 用的）默认就大小写不敏感，
        ///   而 System.Text.Json **默认区分大小写**。直接替换而不加这一项，
        ///   一旦 json 的键大小写与 DTO 不一致，所有字段会静默保持默认值 ——
        ///   不抛异常、不留日志，表现为"语言列表为空、所有提示都是词条键"。
        /// </summary>
        private static readonly JsonSerializerOptions JsonOpts = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
        };

        public static void Initialize(ConfigFile config)
        {
            //扫描指定目录的所有语言文件
            string dirPath = Path.Combine(PluginsCore.pluginDir, "locales");

            _loadedTranslations.Clear();
            List<string> availableLanguages = new List<string>();

            // ⚠ 目录必须先判存在：插件目录里没有 locales 时 Directory.GetFiles 会直接抛异常，
            //   整个 Load() 中断（本项目真实踩过）。
            if (Directory.Exists(dirPath))
            {
                string[] jsonFiles = Directory.GetFiles(dirPath, "*.json");
                foreach (string file in jsonFiles)
                {
                    try
                    {
                        string json = File.ReadAllText(file);
                        LocaleData? data = JsonSerializer.Deserialize<LocaleData>(json, JsonOpts);

                        if (data != null && !string.IsNullOrEmpty(data.Language) && data.Translate != null)
                        {
                            _loadedTranslations[data.Language] = data.Translate;
                            availableLanguages.Add(data.Language);
                        }
                    }
                    catch (Exception e)
                    {
                        // 旧版这里是 Console.WriteLine —— 在 BepInEx IL2CPP 下是黑洞，
                        // 日志里一个字都看不到。一律走 BepInEx 的 Log。
                        PluginsCore.LogError($"[KeyTips] 语言文件 {file} 加载时发生错误! {e.Message}");
                    }
                }
            }
            else
            {
                PluginsCore.LogError($"[KeyTips] 语言目录不存在: {dirPath}");
            }

            //Fallback
            if (availableLanguages.Count == 0)
            {
                availableLanguages.Add(FallbackLangName);
                _loadedTranslations[FallbackLangName] = new Dictionary<string, string>();
            }

            //Cfg初始化
            CurrentLanguage = config.Bind(
                "Language / 语言",
                "Language Opinion / 语言设置",
                availableLanguages.Contains(FallbackLangName) ? FallbackLangName : availableLanguages[0],
                new ConfigDescription(
                    "Change language (Configuration menu's requires game restart). / 更改语言（F12菜单需要重启游戏生效）。",
                    new AcceptableValueList<string>(availableLanguages.ToArray())
                ));

            PluginsCore.LogInfo($"[KeyTips] 语言已加载，当前: {CurrentLanguage.Value}（可用: {string.Join(", ", availableLanguages.ToArray())}）");
        }

        /// <summary>
        /// 获取本地化
        /// </summary>
        /// <param name="key"></param>
        /// <returns></returns>
        public static string Get(string key)
        {
            if (CurrentLanguage != null &&
                _loadedTranslations.TryGetValue(CurrentLanguage.Value, out var currentDict))
            {
                if (currentDict.TryGetValue(key, out var text)) return text;
            }

            if (_loadedTranslations.TryGetValue(FallbackLangName, out var fallbackDict))
            {
                if (fallbackDict.TryGetValue(key, out var fallbackText)) return fallbackText;
            }

            return key;
        }

        /// <summary>
        /// 拓展语法糖
        /// </summary>
        /// <param name="key"></param>
        /// <returns></returns>
        public static string i18n(this string key)
        {
            return Get(key);
        }
    }
}
