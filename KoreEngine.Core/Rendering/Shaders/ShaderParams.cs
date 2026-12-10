using System.Globalization;

namespace KoreEngine;

public enum ShaderParamType
{ Float, Float2, Float3, Float4, Color }

public sealed class ShaderParam
{
    public string Name = "";
    public string DisplayName = "";
    public ShaderParamType Type;
    public int Slot;
    public float[] Default = new float[4];
    public bool HasRange;
    public float Min, Max;

    public int Components => Type switch
    {
        ShaderParamType.Float => 1,
        ShaderParamType.Float2 => 2,
        ShaderParamType.Float3 => 3,
        _ => 4
    };
}

public sealed class ShaderTextureParam
{
    public string Name = "";
    public string DisplayName = "";
    public int Slot;
    public string DefaultTexture = "white";
}

public static class ShaderParams
{
    public const int MaxParams = ShaderTemplate.MaxParams;
    static readonly char[] Separators = { ' ', '\t', ',', '/', '(', ')' };

    public static List<ShaderParam> Parse(string source, string shaderName)
        => ShaderTemplate.Compile(source, shaderName).Params;

    public static void FillValue(float[] target, string text, int count)
    {
        var parts = text.Split(Separators, StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < Math.Min(count, parts.Length); i++)
            if (float.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out float v))
                target[i] = v;
    }

    public static float[] Pack(IReadOnlyList<ShaderParam> parameters, Func<ShaderParam, float[]> valueOf)
    {
        var data = new float[parameters.Count * 4];
        for (int i = 0; i < parameters.Count; i++)
        {
            var p = parameters[i];
            var v = valueOf(p);
            for (int k = 0; k < Math.Min(4, v.Length); k++)
                data[p.Slot * 4 + k] = p.Type == ShaderParamType.Color ? v[k] / 255f : v[k];
        }
        return data;
    }

    public static Dictionary<string, float[]> ParseOverrides(string text)
    {
        var result = new Dictionary<string, float[]>();
        if (string.IsNullOrEmpty(text)) return result;

        foreach (var entry in text.Split('|', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = entry.IndexOf('=');
            if (eq <= 0) continue;

            var values = new float[4];
            FillValue(values, entry[(eq + 1)..], 4);
            result[entry[..eq]] = values;
        }
        return result;
    }

    public static string FormatOverrides(Dictionary<string, float[]> overrides)
    {
        var inv = CultureInfo.InvariantCulture;
        return string.Join("|", overrides.Select(kv =>
            kv.Key + "=" + string.Join("/", kv.Value.Select(v => v.ToString("0.#####", inv)))));
    }
}
