using System.Globalization;
using System.Text;

namespace KoreEngine;

/// <summary>Interpolation entre une clé et la suivante.</summary>
public enum Interpolation
{
    Linear,
    Step,     // valeur de la clé jusqu'à la clé suivante (frames de spritesheet, booléens)
    Smooth    // smoothstep (ease in/out)
}

public struct Keyframe
{
    public float Time;                       // secondes
    public float Value;
    public Interpolation Interpolation;      // s'applique au segment qui COMMENCE à cette clé
}

/// <summary>Courbe animant une propriété, désignée par un chemin "Composant.Membre[.Sous-membre]".</summary>
public class AnimationTrack
{
    /// <summary>Ex. "Transform.Rotation", "Transform.Position.X", "SpriteRenderer.Color.A", "SpriteRenderer.Frame".</summary>
    public string Path = "";
    public List<Keyframe> Keys = new();

    public void SortKeys() => Keys.Sort((a, b) => a.Time.CompareTo(b.Time));

    /// <summary>Insère ou met à jour la clé au temps donné (tolérance 0,5 ms). Renvoie son index.</summary>
    public int SetKey(float time, float value, Interpolation? interpolation = null)
    {
        for (int i = 0; i < Keys.Count; i++)
        {
            if (MathF.Abs(Keys[i].Time - time) >= 0.0005f) continue;
            var k = Keys[i];
            k.Value = value;
            if (interpolation.HasValue) k.Interpolation = interpolation.Value;
            Keys[i] = k;
            return i;
        }

        var nk = new Keyframe { Time = time, Value = value, Interpolation = interpolation ?? Interpolation.Linear };
        int at = Keys.FindIndex(k => k.Time > time);
        if (at < 0) { Keys.Add(nk); return Keys.Count - 1; }
        Keys.Insert(at, nk);
        return at;
    }

    public float Evaluate(float time)
    {
        int n = Keys.Count;
        if (n == 0) return 0f;
        if (n == 1 || time <= Keys[0].Time) return Keys[0].Value;
        if (time >= Keys[n - 1].Time) return Keys[n - 1].Value;

        // Recherche du segment [i, i+1] contenant 'time' (les pistes sont courtes : recherche linéaire)
        int i = 0;
        while (i < n - 2 && time >= Keys[i + 1].Time) i++;

        Keyframe a = Keys[i], b = Keys[i + 1];
        float span = b.Time - a.Time;
        if (span <= 1e-6f) return b.Value;

        float u = (time - a.Time) / span;
        switch (a.Interpolation)
        {
            case Interpolation.Step: return a.Value;
            case Interpolation.Smooth: u = u * u * (3f - 2f * u); break;
        }
        return a.Value + (b.Value - a.Value) * u;
    }
}

/// <summary>
/// Un clip d'animation (fichier .kanim) : une durée, un mode de boucle et des pistes de keyframes.
/// Format texte :
///
///   # commentaire
///   Name: Walk
///   Duration: 0.8
///   Loop: true
///   Track: Transform.Rotation
///     0    0   linear
///     0.4  15  smooth
///     0.8  0
///
/// Chaque ligne de clé est "temps valeur [linear|step|smooth]" (linear par défaut).
/// </summary>
public class AnimationClip
{
    public const string Extension = ".kanim";

    public string Name = "New Clip";
    public float Duration = 1f;
    public bool Loop = true;
    public List<AnimationTrack> Tracks = new();

    /// <summary>Durée effective : au moins celle de la dernière clé, jamais nulle.</summary>
    public float EffectiveDuration
    {
        get
        {
            float d = Duration;
            foreach (var t in Tracks)
                if (t.Keys.Count > 0) d = MathF.Max(d, t.Keys[^1].Time);
            return MathF.Max(d, 1e-3f);
        }
    }

    // ------------------------------------------------------------------
    // Texte
    // ------------------------------------------------------------------

    public static AnimationClip Parse(string text, List<string>? warnings = null)
    {
        var inv = CultureInfo.InvariantCulture;
        var clip = new AnimationClip();
        AnimationTrack? track = null;
        int lineNo = 0;

        foreach (var raw in text.Split('\n'))
        {
            lineNo++;
            string line = raw.Trim().TrimStart('\uFEFF');
            if (line.Length == 0 || line[0] == '#') continue;

            int colon = line.IndexOf(':');
            if (colon > 0 && !char.IsDigit(line[0]) && line[0] != '-' && line[0] != '.')
            {
                string key = line[..colon].Trim();
                string value = line[(colon + 1)..].Trim();
                switch (key.ToLowerInvariant())
                {
                    case "name": clip.Name = value; break;
                    case "duration":
                        if (float.TryParse(value, NumberStyles.Float, inv, out float d)) clip.Duration = d;
                        else warnings?.Add($"ligne {lineNo} : durée invalide « {value} »");
                        break;
                    case "loop": clip.Loop = value.Equals("true", StringComparison.OrdinalIgnoreCase); break;
                    case "track":
                        track = new AnimationTrack { Path = value };
                        clip.Tracks.Add(track);
                        break;
                    default: warnings?.Add($"ligne {lineNo} : clé inconnue « {key} »"); break;
                }
                continue;
            }

            // Ligne de keyframe
            if (track == null) { warnings?.Add($"ligne {lineNo} : keyframe hors d'une piste"); continue; }

            var p = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (p.Length < 2
                || !float.TryParse(p[0], NumberStyles.Float, inv, out float time)
                || !float.TryParse(p[1], NumberStyles.Float, inv, out float val))
            {
                warnings?.Add($"ligne {lineNo} : keyframe invalide « {line} »");
                continue;
            }

            var interp = Interpolation.Linear;
            if (p.Length >= 3 && !Enum.TryParse(p[2], true, out interp))
            {
                warnings?.Add($"ligne {lineNo} : interpolation inconnue « {p[2]} »");
                interp = Interpolation.Linear;
            }
            track.Keys.Add(new Keyframe { Time = time, Value = val, Interpolation = interp });
        }

        foreach (var t in clip.Tracks) t.SortKeys();
        return clip;
    }

    public string ToText()
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.Append("# KoreEngine animation clip\n");
        sb.Append($"Name: {Name}\n");
        sb.Append($"Duration: {Duration.ToString("0.###", inv)}\n");
        sb.Append($"Loop: {(Loop ? "true" : "false")}\n");
        foreach (var t in Tracks)
        {
            sb.Append($"Track: {t.Path}\n");
            foreach (var k in t.Keys)
            {
                sb.Append($"  {k.Time.ToString("0.###", inv)} {k.Value.ToString("0.####", inv)}");
                if (k.Interpolation != Interpolation.Linear) sb.Append($" {k.Interpolation.ToString().ToLowerInvariant()}");
                sb.Append('\n');
            }
        }
        return sb.ToString();
    }

    public static AnimationClip Load(string fullPath, List<string>? warnings = null)
    {
        var clip = Parse(File.ReadAllText(fullPath), warnings);
        if (clip.Name == "New Clip") clip.Name = System.IO.Path.GetFileNameWithoutExtension(fullPath);
        return clip;
    }

    public void Save(string fullPath) => File.WriteAllText(fullPath, ToText(), new UTF8Encoding(false));

    // ------------------------------------------------------------------
    // Fabriques
    // ------------------------------------------------------------------

    /// <summary>
    /// Clip de spritesheet : une piste "SpriteRenderer.Frame" en escalier. Les frames sont numérotées
    /// ligne par ligne dans la grille de la texture ; <paramref name="firstFrame"/> est l'index de départ.
    /// </summary>
    public static AnimationClip FromFrames(string name, int firstFrame, int frameCount, float frameDuration, bool loop = true)
    {
        var track = new AnimationTrack { Path = "SpriteRenderer.Frame" };
        for (int i = 0; i < frameCount; i++)
            track.Keys.Add(new Keyframe { Time = i * frameDuration, Value = firstFrame + i, Interpolation = Interpolation.Step });

        return new AnimationClip
        {
            Name = name,
            Duration = frameCount * frameDuration,
            Loop = loop,
            Tracks = { track }
        };
    }
}

/// <summary>Cache des clips .kanim, rechargés automatiquement quand le fichier change sur le disque.</summary>
public static class AnimationClipCache
{
    sealed class Entry
    {
        public AnimationClip Clip = null!;
        public DateTime WriteTimeUtc;
    }

    static readonly Dictionary<string, Entry> cache = new();

    /// <param name="path">Chemin de projet portable ("Assets/Anim/walk.kanim").</param>
    public static AnimationClip? Get(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;

        string full = Path.GetFullPath(TextureCache.Resolve(path));
        if (!File.Exists(full))
        {
            Logger.Warning($"Clip d'animation introuvable : {path}");
            return null;
        }

        DateTime stamp = File.GetLastWriteTimeUtc(full);
        if (cache.TryGetValue(full, out var e) && e.WriteTimeUtc == stamp) return e.Clip;

        var warnings = new List<string>();
        var clip = AnimationClip.Load(full, warnings);
        foreach (var w in warnings) Logger.Warning($"{path} : {w}");

        cache[full] = new Entry { Clip = clip, WriteTimeUtc = stamp };
        return clip;
    }

    public static void Clear() => cache.Clear();
}

public enum ParameterType
{ Bool, Float, Trigger }

public class AnimatorParameter
{
    public string Name = "param";
    public ParameterType Type = ParameterType.Bool;
    public float Default;                 // Bool : 0/1
}

public class AnimatorState
{
    public string Name = "State";
    public string ClipPath = "";          // "Assets/Anim/walk.kanim"
    public float Speed = 1f;
}

public enum ConditionOp
{ IsTrue, IsFalse, Greater, Less, Triggered }

public class AnimatorCondition
{
    public string Parameter = "";
    public ConditionOp Op = ConditionOp.IsTrue;
    public float Value;                   // seuil pour Greater / Less
}

public class AnimatorTransition
{
    public string From = "";              // "" = depuis n'importe quel état
    public string To = "";
    public bool HasExitTime;              // attendre une fraction du clip avant de partir
    public float ExitTime = 1f;           // temps normalisé depuis l'entrée dans l'état (1 = clip terminé)
    public List<AnimatorCondition> Conditions = new();
}

/// <summary>
/// Machine à états de l'Animator : paramètres (bool, float, trigger), états, transitions et temps de lecture.
/// Classe pure (aucune dépendance au moteur) : les clips sont fournis par <see cref="ClipProvider"/>.
/// </summary>
public sealed class AnimatorController
{
    public List<AnimatorParameter> Parameters = new();
    public List<AnimatorState> States = new();
    public List<AnimatorTransition> Transitions = new();
    public string DefaultState = "";

    /// <summary>Renvoie le clip d'un état (ou null s'il est introuvable).</summary>
    public Func<AnimatorState, AnimationClip?> ClipProvider = _ => null;

    readonly Dictionary<string, float> values = new();
    readonly HashSet<string> triggers = new();

    AnimatorState? current;
    AnimationClip? currentClip;
    float elapsed;

    public AnimatorState? CurrentState => current;
    public AnimationClip? CurrentClip => currentClip;

    /// <summary>Temps de lecture dans le clip courant, en secondes (bouclé si le clip boucle).</summary>
    public float PlayTime { get; private set; }

    /// <summary>Vrai quand un clip sans boucle est arrivé à sa fin.</summary>
    public bool IsFinished { get; private set; }

    /// <summary>Temps normalisé écoulé depuis l'entrée dans l'état (non bouclé).</summary>
    public float NormalizedTime => currentClip == null ? 0f : elapsed / currentClip.EffectiveDuration;

    // ------------------------------------------------------------------
    // Paramètres
    // ------------------------------------------------------------------

    public void ResetParameters()
    {
        values.Clear();
        triggers.Clear();
        foreach (var p in Parameters)
        {
            if (p.Type == ParameterType.Trigger) { if (p.Default >= 0.5f) triggers.Add(p.Name); }
            else values[p.Name] = p.Default;
        }
    }

    public void SetBool(string name, bool v) => values[name] = v ? 1f : 0f;
    public void SetFloat(string name, float v) => values[name] = v;
    public void SetTrigger(string name) => triggers.Add(name);
    public void ResetTrigger(string name) => triggers.Remove(name);
    public bool GetBool(string name) => values.TryGetValue(name, out float v) && v >= 0.5f;
    public float GetFloat(string name) => values.TryGetValue(name, out float v) ? v : 0f;
    public bool IsTriggerSet(string name) => triggers.Contains(name);

    // ------------------------------------------------------------------
    // Lecture
    // ------------------------------------------------------------------

    public AnimatorState? FindState(string name) => States.Find(s => s.Name == name);

    /// <summary>Passe immédiatement dans un état (temps remis à zéro). Renvoie false si l'état n'existe pas.</summary>
    public bool Play(string stateName)
    {
        var s = FindState(stateName);
        if (s == null) return false;
        Enter(s);
        return true;
    }

    void Enter(AnimatorState s)
    {
        current = s;
        currentClip = ClipProvider(s);
        elapsed = 0f;
        PlayTime = 0f;
        IsFinished = false;
    }

    /// <summary>Démarre dans l'état par défaut (ou le premier état). Les paramètres sont réinitialisés.</summary>
    public void Start()
    {
        ResetParameters();
        current = null;
        currentClip = null;
        var s = FindState(DefaultState) ?? (States.Count > 0 ? States[0] : null);
        if (s != null) Enter(s);
    }

    /// <summary>Évalue les transitions puis avance le temps. Après l'appel, <see cref="PlayTime"/> est à appliquer sur <see cref="CurrentClip"/>.</summary>
    public void Update()
    {
        if (current == null) return;

        // 1. Transitions (la première satisfaite l'emporte)
        foreach (var t in Transitions)
        {
            if (t.From != "" && t.From != current.Name) continue;
            if (t.To == current.Name) continue;
            var target = FindState(t.To);
            if (target == null) continue;
            if (!IsSatisfied(t)) continue;

            ConsumeTriggers(t);
            Enter(target);
            break;
        }

        // 2. Avance du temps
        if (currentClip == null) return;
        float duration = currentClip.EffectiveDuration;
        elapsed += Time.deltaTime * current.Speed;

        if (currentClip.Loop)
        {
            PlayTime = elapsed % duration;
            IsFinished = false;
        }
        else
        {
            PlayTime = MathF.Min(elapsed, duration);
            IsFinished = elapsed >= duration;
        }
    }

    bool IsSatisfied(AnimatorTransition t)
    {
        if (t.HasExitTime && NormalizedTime < t.ExitTime) return false;

        foreach (var c in t.Conditions)
        {
            switch (c.Op)
            {
                case ConditionOp.IsTrue: if (!GetBool(c.Parameter)) return false; break;
                case ConditionOp.IsFalse: if (GetBool(c.Parameter)) return false; break;
                case ConditionOp.Greater: if (!(GetFloat(c.Parameter) > c.Value)) return false; break;
                case ConditionOp.Less: if (!(GetFloat(c.Parameter) < c.Value)) return false; break;
                case ConditionOp.Triggered: if (!triggers.Contains(c.Parameter)) return false; break;
            }
        }
        return true;
    }

    void ConsumeTriggers(AnimatorTransition t)
    {
        foreach (var c in t.Conditions)
            if (c.Op == ConditionOp.Triggered) triggers.Remove(c.Parameter);
    }

    // ------------------------------------------------------------------
    // Vérification (affichée dans l'Inspector)
    // ------------------------------------------------------------------

    /// <summary>Liste les incohérences : états ou paramètres inconnus, doublons.</summary>
    public List<string> Validate()
    {
        var problems = new List<string>();
        var stateNames = new HashSet<string>();
        foreach (var s in States)
            if (!stateNames.Add(s.Name)) problems.Add($"état en double : {s.Name}");

        if (States.Count > 0 && DefaultState != "" && !stateNames.Contains(DefaultState))
            problems.Add($"état par défaut inconnu : {DefaultState}");

        var paramTypes = new Dictionary<string, ParameterType>();
        foreach (var p in Parameters)
            if (!paramTypes.TryAdd(p.Name, p.Type)) problems.Add($"paramètre en double : {p.Name}");

        for (int i = 0; i < Transitions.Count; i++)
        {
            var t = Transitions[i];
            if (t.From != "" && !stateNames.Contains(t.From)) problems.Add($"transition {i} : état source inconnu « {t.From} »");
            if (!stateNames.Contains(t.To)) problems.Add($"transition {i} : état cible inconnu « {t.To} »");
            foreach (var c in t.Conditions)
            {
                if (!paramTypes.TryGetValue(c.Parameter, out var type))
                {
                    problems.Add($"transition {i} : paramètre inconnu « {c.Parameter} »");
                    continue;
                }
                bool ok = c.Op switch
                {
                    ConditionOp.IsTrue or ConditionOp.IsFalse => type == ParameterType.Bool,
                    ConditionOp.Greater or ConditionOp.Less => type == ParameterType.Float,
                    ConditionOp.Triggered => type == ParameterType.Trigger,
                    _ => false
                };
                if (!ok) problems.Add($"transition {i} : « {c.Parameter} » ({type}) incompatible avec {c.Op}");
            }
        }
        return problems;
    }

    // ------------------------------------------------------------------
    // Sérialisation (lignes de scène)
    // ------------------------------------------------------------------

    /// <remarks>Les noms ne doivent contenir ni virgule, ni point-virgule, ni deux-points.</remarks>
    public IEnumerable<string> Serialize()
    {
        var inv = CultureInfo.InvariantCulture;
        yield return $"Default: {DefaultState}";
        foreach (var p in Parameters)
            yield return $"Param: {p.Name},{p.Type},{p.Default.ToString(inv)}";
        foreach (var s in States)
            yield return $"State: {s.Name},{s.ClipPath},{s.Speed.ToString(inv)}";
        foreach (var t in Transitions)
        {
            string conds = string.Join(';', t.Conditions.Select(c => $"{c.Parameter}:{c.Op}:{c.Value.ToString(inv)}"));
            yield return $"Transition: {t.From},{t.To},{(t.HasExitTime ? "true" : "false")},{t.ExitTime.ToString(inv)},{conds}";
        }
    }

    /// <summary>Renvoie les lignes non reconnues (compatibilité avec l'ancien format).</summary>
    public List<string> Deserialize(IEnumerable<string> lines)
    {
        var inv = CultureInfo.InvariantCulture;
        Parameters.Clear(); States.Clear(); Transitions.Clear(); DefaultState = "";
        var unknown = new List<string>();

        foreach (var line in lines)
        {
            int colon = line.IndexOf(':');
            if (colon < 0) continue;
            string key = line[..colon].Trim();
            string value = line[(colon + 1)..].Trim();
            var p = value.Split(',');

            try
            {
                switch (key)
                {
                    case "Default": DefaultState = value; break;

                    case "Param" when p.Length >= 3:
                        Parameters.Add(new AnimatorParameter
                        {
                            Name = p[0].Trim(),
                            Type = Enum.Parse<ParameterType>(p[1].Trim()),
                            Default = float.Parse(p[2], inv)
                        });
                        break;

                    case "State" when p.Length >= 3:
                        States.Add(new AnimatorState
                        {
                            Name = p[0].Trim(),
                            ClipPath = p[1].Trim(),
                            Speed = float.Parse(p[2], inv)
                        });
                        break;

                    case "Transition" when p.Length >= 4:
                        {
                            var t = new AnimatorTransition
                            {
                                From = p[0].Trim(),
                                To = p[1].Trim(),
                                HasExitTime = p[2].Trim() == "true",
                                ExitTime = float.Parse(p[3], inv)
                            };
                            if (p.Length >= 5 && p[4].Trim().Length > 0)
                            {
                                foreach (var cs in p[4].Split(';'))
                                {
                                    var cp = cs.Split(':');
                                    if (cp.Length < 3) continue;
                                    t.Conditions.Add(new AnimatorCondition
                                    {
                                        Parameter = cp[0].Trim(),
                                        Op = Enum.Parse<ConditionOp>(cp[1].Trim()),
                                        Value = float.Parse(cp[2], inv)
                                    });
                                }
                            }
                            Transitions.Add(t);
                            break;
                        }

                    default: unknown.Add(line); break;
                }
            }
            catch (FormatException) { unknown.Add(line); }
            catch (ArgumentException) { unknown.Add(line); }
        }
        return unknown;
    }
}
