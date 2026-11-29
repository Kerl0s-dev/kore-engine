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
