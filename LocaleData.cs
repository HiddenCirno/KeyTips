using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace KeyTips
{
    /// <summary>
    /// 本地化文本结构定义（locales/*.json 的反序列化目标）
    ///
    /// ⚠ IL2CPP 移植要点：这里刻意使用 System.Text.Json 而非 Newtonsoft.Json。
    ///   BepInEx\interop\Newtonsoft.Json.dll 是 Il2CppInterop 生成的【代理程序集】：
    ///     · 其中的 JsonPropertyAttribute 继承自 Il2CppSystem.Attribute 而非
    ///       System.Attribute —— 标在 C# 侧根本不被识别（改用会报 CS0616 或被静默忽略）；
    ///     · Il2Cpp 版 JsonConvert 无法反序列化【托管】DTO。
    ///   System.Text.Json 属于 .NET 6 共享框架，零额外依赖。
    /// </summary>
    public class LocaleData
    {
        [JsonPropertyName("Language")]
        public string Language { get; set; }

        [JsonPropertyName("Translate")]
        public Dictionary<string, string> Translate { get; set; }
    }
}
