using System.Globalization;

namespace KoreEngine;

public enum TextureFilterMode { Nearest, Linear }   // l'ordre = l'index du combo

public class TextureImportSettings
{
    // Linear = le comportement historique (défaut SDL) : les textures existantes ne changent pas d'aspect.
    public const TextureFilterMode Default = TextureFilterMode.Linear;
    public TextureFilterMode FilterMode = Default;

    public static TextureImportSettings Load(string assetPath)
    {
        var s = new TextureImportSettings();
        var values = AssetMeta.Read(TextureCache.Resolve(assetPath));
        if (values.TryGetValue("FilterMode", out var v) && Enum.TryParse<TextureFilterMode>(v, true, out var mode))
            s.FilterMode = mode;
        return s;
    }

    public void Save(string assetPath)
    {
        string resolved = TextureCache.Resolve(assetPath);
        // Pas de .kmeta créé tant que tout est au défaut : évite d'en semer un par texture.
        if (FilterMode == Default && !File.Exists(AssetMeta.PathFor(resolved))) return;
        AssetMeta.Write(resolved, new[] { new KeyValuePair<string, string>("FilterMode", FilterMode.ToString()) });
    }

    public IEnumerable<InspectorField> GetInspectorFields(string assetPath)
    {
        yield return new EnumField
        {
            Label = "Filter Mode",
            Names = Enum.GetNames<TextureFilterMode>(),
            Get = () => (int)FilterMode,
            Set = v =>
            {
                FilterMode = (TextureFilterMode)v;
                Save(assetPath);
                TextureCache.SetFilter(assetPath, FilterMode);   // effet immédiat, sans recharger
            }
        };
    }
}

public enum AudioLoadMode { InMemory, Streaming }   // l'ordre = l'index du combo

public class AudioImportSettings
{
    public static readonly string[] SupportedExtensions = { ".wav", ".mp3", ".ogg", ".flac" };

    public const float DefaultVolume = 1f;

    // Streaming = le comportement historique (AudioManager.LoadAudio avait predecode = false) :
    // les clips sans .kmeta ne changent pas de comportement.
    public const AudioLoadMode DefaultLoadMode = AudioLoadMode.Streaming;

    /// <summary>Volume appliqué par défaut à ce clip (0 à 1) ; le volume d'une source s'y multiplie.</summary>
    public float Volume = DefaultVolume;
    public AudioLoadMode LoadMode = DefaultLoadMode;

    public static AudioImportSettings Load(string assetPath)
    {
        var s = new AudioImportSettings();
        var values = AssetMeta.Read(TextureCache.Resolve(assetPath));

        if (values.TryGetValue("Volume", out var v) &&
            float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var vol))
            s.Volume = Math.Clamp(vol, 0f, 1f);

        if (values.TryGetValue("LoadMode", out var m) && Enum.TryParse<AudioLoadMode>(m, true, out var mode))
            s.LoadMode = mode;

        return s;
    }

    public void Save(string assetPath)
    {
        string resolved = TextureCache.Resolve(assetPath);

        // Pas de .kmeta créé tant que tout est au défaut.
        bool isDefault = Volume == DefaultVolume && LoadMode == DefaultLoadMode;
        if (isDefault && !File.Exists(AssetMeta.PathFor(resolved))) return;

        AssetMeta.Write(resolved,
        [
            new KeyValuePair<string, string>("Volume", Volume.ToString(CultureInfo.InvariantCulture)),
            new KeyValuePair<string, string>("LoadMode", LoadMode.ToString()),
        ]);
    }

    public IEnumerable<InspectorField> GetInspectorFields(string assetPath)
    {
        yield return new FloatField
        {
            Label = "Default Volume",
            Get = () => Volume,
            Set = v => { Volume = Math.Clamp(v, 0f, 1f); Save(assetPath); },
            Slider = true,
            Min = 0f,
            Max = 1f
        };

        yield return new EnumField
        {
            Label = "Load Mode",
            Names = Enum.GetNames<AudioLoadMode>(),
            Get = () => (int)LoadMode,
            Set = v => { LoadMode = (AudioLoadMode)v; Save(assetPath); }
        };
    }
}
