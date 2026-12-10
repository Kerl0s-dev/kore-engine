namespace KoreEngine;

/// <summary>
/// Sur un champ string : l'Inspector affiche un sélecteur de fichiers du projet
/// (Assets + Packages) limité à ces extensions. Auto-draw uniquement.
///   [AssetPath(".ttf", ".otf")] public string FontPath = "";
/// </summary>
[AttributeUsage(AttributeTargets.Field)]
public sealed class AssetPathAttribute : Attribute
{
    public string[] Extensions { get; }

    public AssetPathAttribute(params string[] extensions)
    {
        Extensions = extensions;
    }

    public override string ToString() => $"{string.Join(", ", Extensions)}";
}

/// <summary>
/// Empêche un champ public d'apparaître dans l'inspector de l'éditeur.
/// Fonctionne uniquement avec l'auto-draw par réflexion — n'a pas d'effet
/// si le composant surcharge DrawInspector() manuellement.
///
/// Utilisation :
///   [HideInInspector]
///   public float internalValue;
/// </summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
public sealed class HideInInspectorAttribute : Attribute { }

/// <summary>
/// Limite un champ numérique (float, int, byte) à [Min, Max] et l'affiche
/// sous forme de slider dans l'inspector. Fonctionne avec l'auto-draw par
/// réflexion, pas avec un GetInspectorFields() manuel (voir plus bas).
///
/// Utilisation :
///   [Range(0, 1)]
///   public float Volume = 1f;
/// </summary>
[AttributeUsage(AttributeTargets.Field)]
public sealed class RangeAttribute : Attribute
{
    public float Min { get; }
    public float Max { get; }

    public RangeAttribute(float min, float max)
    {
        Min = min;
        Max = max;
    }
}

/// <summary>
/// <see cref="UnremovableComponentAttribute"/> est un attribut qui peut être appliqué à une classe dérivée de <see cref="Component"/> pour indiquer que ce composant ne doit pas être supprimé par l'utilisateur dans l'éditeur.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = false)]
public sealed class UnremovableComponentAttribute : Attribute { }
