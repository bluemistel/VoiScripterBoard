using System.Reflection;
using System.Text.Json.Nodes;

namespace VoiScripterBoard.Core.Ymmp;

/// <summary>
/// YMM4 のアイテムの雛形。ユーザー提供のサンプル ymmp から取り出した JSON を埋め込んである。
/// 値だけ差し替えて使い、雛形にない項目は作らない（YMM4 の既定値に任せる）。
/// </summary>
internal static class YmmpTemplates
{
    private static readonly Dictionary<string, JsonObject> Cache = [];

    public static JsonObject Timeline() => Load("Timeline");
    public static JsonObject ImageItem() => Load("ImageItem");
    public static JsonObject AudioItem() => Load("AudioItem");
    public static JsonObject TextItem() => Load("TextItem");
    public static JsonObject TransitionItem() => Load("TransitionItem");
    public static JsonObject InOutFadeEffect() => Load("InOutFadeEffect");

    private static JsonObject Load(string name)
    {
        lock (Cache)
        {
            if (!Cache.TryGetValue(name, out var template))
            {
                var resource = $"VoiScripterBoard.Core.Ymmp.Templates.{name}.json";
                using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource)
                    ?? throw new InvalidOperationException($"雛形 {resource} が見つかりません。");
                template = JsonNode.Parse(stream)!.AsObject();
                Cache[name] = template;
            }
            return template.DeepClone().AsObject();
        }
    }
}
